using System;
using System.Collections.Generic;
using System.Data;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Google.Apis.Auth.OAuth2;
using Google.Apis.Services;
using Google.Apis.Sheets.v4;
using Google.Apis.Sheets.v4.Data;
using Google.Apis.Util.Store;
using SheetLink.Services.Import;
using SheetLink.Services.Settings;

namespace SheetLink.Services.Google;

/// <summary>
///     Integrates with official Google Sheets API v4 for real import and export.
///     Supports Service Account and OAuth 2.0 client credentials, sheet creation,
///     safe worksheet quoting, URL parsing, and full Unicode preservation.
/// </summary>
public static class GoogleSheetsService
{
    private static readonly string[] Scopes = { SheetsService.Scope.Spreadsheets };
    private const string ApplicationName = "SheetLink Revit Add-in";

    public static string ExtractSpreadsheetId(string? input)
    {
        if (string.IsNullOrWhiteSpace(input)) return string.Empty;
        string trimmed = input!.Trim();

        // Extract ID from full URL: https://docs.google.com/spreadsheets/d/{id}/edit...
        var match = Regex.Match(trimmed, @"/spreadsheets/d/([a-zA-Z0-9-_]+)", RegexOptions.IgnoreCase);
        if (match.Success)
        {
            return match.Groups[1].Value;
        }

        return trimmed;
    }

    private static string EscapeSheetNameForA1(string sheetName)
    {
        if (string.IsNullOrWhiteSpace(sheetName)) return "Sheet1";
        // Google Sheets A1 notation requires single quotes around sheet names with spaces or special characters
        return sheetName.Replace("'", "''");
    }

    private static async Task<SheetsService> GetSheetsServiceAsync(string credentialsPath)
    {
        if (string.IsNullOrWhiteSpace(credentialsPath) || !File.Exists(credentialsPath))
        {
            throw new FileNotFoundException("Google credentials JSON file was not found. Please configure Google Credentials in Settings.");
        }

        string jsonContent = File.ReadAllText(credentialsPath);
        bool isServiceAccount = jsonContent.Contains("\"type\": \"service_account\"") ||
                               jsonContent.Contains("\"type\":\"service_account\"");

        if (isServiceAccount)
        {
            using var stream = new FileStream(credentialsPath, FileMode.Open, FileAccess.Read);
            var credential = GoogleCredential.FromStream(stream).CreateScoped(Scopes);
            return new SheetsService(new BaseClientService.Initializer
            {
                HttpClientInitializer = credential,
                ApplicationName = ApplicationName
            });
        }
        else
        {
            // OAuth Client ID (installed/web)
            using var stream = new FileStream(credentialsPath, FileMode.Open, FileAccess.Read);
            var clientSecrets = GoogleClientSecrets.FromStream(stream).Secrets;
            var tokenFolder = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "SheetLink", "GoogleToken");

            var userCredential = await GoogleWebAuthorizationBroker.AuthorizeAsync(
                clientSecrets,
                Scopes,
                "user",
                CancellationToken.None,
                new FileDataStore(tokenFolder, true));

            return new SheetsService(new BaseClientService.Initializer
            {
                HttpClientInitializer = userCredential,
                ApplicationName = ApplicationName
            });
        }
    }

    public static async Task<DataTable> ImportFromGoogleSheetsAsync(string spreadsheetId, string sheetName, string credentialsPath)
    {
        var dt = new DataTable();
        string cleanId = ExtractSpreadsheetId(spreadsheetId);
        if (string.IsNullOrWhiteSpace(cleanId))
        {
            throw new ArgumentException("Spreadsheet ID cannot be empty.");
        }

        var service = await GetSheetsServiceAsync(credentialsPath);

        // Fetch spreadsheet metadata to verify sheets
        Spreadsheet spreadsheet;
        try
        {
            var metaRequest = service.Spreadsheets.Get(cleanId);
            spreadsheet = await metaRequest.ExecuteAsync();
        }
        catch (Exception ex)
        {
            throw new InvalidOperationException($"Failed to access Google Spreadsheet '{cleanId}'. Verify spreadsheet ID, sharing permissions, and credentials: {ex.Message}", ex);
        }

        string targetSheet = sheetName?.Trim() ?? string.Empty;
        var existingSheet = spreadsheet.Sheets?.FirstOrDefault(s =>
            string.Equals(s.Properties.Title, targetSheet, StringComparison.OrdinalIgnoreCase));

        if (existingSheet == null)
        {
            // Fall back to first sheet if target sheet not found
            var firstSheet = spreadsheet.Sheets?.FirstOrDefault();
            targetSheet = firstSheet?.Properties.Title ?? "Sheet1";
        }
        else
        {
            targetSheet = existingSheet.Properties.Title;
        }

        string safeName = EscapeSheetNameForA1(targetSheet);
        string range = $"'{safeName}'"; // Read entire worksheet

        var request = service.Spreadsheets.Values.Get(cleanId, range);
        var response = await request.ExecuteAsync();
        var values = response.Values;

        if (values == null || values.Count == 0)
        {
            return dt;
        }

        ImportPipelineLogger.RecordSourceRead("GoogleSheets", cleanId, values.Count, values.Count > 0 ? values.Max(r => r.Count) : 0);

        // Convert values to rectangular string records
        var stringRecords = new List<IList<string>>();
        int maxCols = 0;
        foreach (var r in values)
        {
            if (r != null && r.Count > maxCols) maxCols = r.Count;
        }

        for (int r = 0; r < values.Count; r++)
        {
            var rowVals = new List<string>(maxCols);
            var sourceRow = values[r];
            for (int c = 0; c < maxCols; c++)
            {
                string cellText = (sourceRow != null && c < sourceRow.Count)
                    ? sourceRow[c]?.ToString() ?? string.Empty
                    : string.Empty;
                rowVals.Add(cellText);
            }
            stringRecords.Add(rowVals);
        }

        int headerRowIndex = ExcelImportService.DetectBestHeaderIndex(stringRecords);

        if (headerRowIndex == -1)
        {
            // All rows are data rows
            int minCol = int.MaxValue;
            int maxCol = int.MinValue;
            foreach (var rec in stringRecords)
            {
                for (int c = 0; c < rec.Count; c++)
                {
                    if (!string.IsNullOrWhiteSpace(rec[c]))
                    {
                        if (c < minCol) minCol = c;
                        if (c > maxCol) maxCol = c;
                    }
                }
            }

            int startCol = (minCol <= maxCol) ? minCol : 0;
            int endCol = (minCol <= maxCol) ? maxCol : (stringRecords.Count > 0 ? stringRecords[0].Count - 1 : 0);

            var headersList = new List<string>();
            for (int c = startCol; c <= endCol; c++)
            {
                string colName = $"Column_{c - startCol + 1}";
                dt.Columns.Add(colName);
                headersList.Add(colName);
            }

            foreach (var rec in stringRecords)
            {
                var rowVals = new List<string>(headersList.Count);
                bool rowHasData = false;
                for (int c = startCol; c <= endCol; c++)
                {
                    string val = (c < rec.Count) ? rec[c] : string.Empty;
                    if (!string.IsNullOrWhiteSpace(val)) rowHasData = true;
                    rowVals.Add(val);
                }
                if (!rowHasData) continue;

                var dr = dt.NewRow();
                for (int c = 0; c < headersList.Count; c++) dr[c] = rowVals[c];
                dt.Rows.Add(dr);
            }

            ImportPipelineLogger.RecordParsing(-1, dt.Rows.Count, dt.Columns.Count);
            return dt;
        }

        // Header row
        var headerRow = stringRecords[headerRowIndex];

        // Determine effective column boundaries [startCol .. endCol]
        int minColBound = int.MaxValue;
        int maxColBound = int.MinValue;

        for (int c = 0; c < headerRow.Count; c++)
        {
            if (!string.IsNullOrWhiteSpace(headerRow[c]))
            {
                if (c < minColBound) minColBound = c;
                if (c > maxColBound) maxColBound = c;
            }
        }

        for (int r = headerRowIndex + 1; r < stringRecords.Count; r++)
        {
            var rVals = stringRecords[r];
            for (int c = 0; c < rVals.Count; c++)
            {
                if (!string.IsNullOrWhiteSpace(rVals[c]))
                {
                    if (c < minColBound) minColBound = c;
                    if (c > maxColBound) maxColBound = c;
                }
            }
        }

        int startColIdx = (minColBound <= maxColBound) ? minColBound : 0;
        int endColIdx = (minColBound <= maxColBound) ? maxColBound : headerRow.Count - 1;

        var detectedHeaders = new List<string>();
        for (int c = startColIdx; c <= endColIdx; c++)
        {
            string colName = (c < headerRow.Count) ? headerRow[c].Trim() : string.Empty;
            if (string.IsNullOrWhiteSpace(colName)) colName = $"Column_{c - startColIdx + 1}";
            string uniqueCol = colName;
            int suffix = 1;
            while (dt.Columns.Contains(uniqueCol))
            {
                uniqueCol = $"{colName}_{suffix++}";
            }
            dt.Columns.Add(uniqueCol);
            detectedHeaders.Add(uniqueCol);
        }

        // Data Rows
        for (int r = headerRowIndex + 1; r < stringRecords.Count; r++)
        {
            var rowData = stringRecords[r];
            var rowVals = new List<string>(detectedHeaders.Count);
            bool rowHasData = false;

            for (int c = startColIdx; c <= endColIdx; c++)
            {
                string val = (c < rowData.Count) ? rowData[c] : string.Empty;
                if (!string.IsNullOrWhiteSpace(val)) rowHasData = true;
                rowVals.Add(val);
            }

            if (!rowHasData) continue;

            if (ExcelImportService.IsRepeatedHeaderOrMetadataRow(rowVals, detectedHeaders))
            {
                continue;
            }

            var dr = dt.NewRow();
            for (int c = 0; c < detectedHeaders.Count; c++)
            {
                dr[c] = rowVals[c];
            }
            dt.Rows.Add(dr);
        }

        ImportPipelineLogger.RecordParsing(headerRowIndex, dt.Rows.Count, dt.Columns.Count);
        return dt;
    }

    public static async Task ExportToGoogleSheetsAsync(string spreadsheetId, string sheetName, DataTable dataTable, string credentialsPath)
    {
        string cleanId = ExtractSpreadsheetId(spreadsheetId);
        if (string.IsNullOrWhiteSpace(cleanId))
        {
            throw new ArgumentException("Spreadsheet ID cannot be empty.");
        }
        if (dataTable == null)
        {
            throw new ArgumentNullException(nameof(dataTable));
        }

        var service = await GetSheetsServiceAsync(credentialsPath);
        var targetSheet = string.IsNullOrWhiteSpace(sheetName) ? "Sheet1" : sheetName.Trim();

        // Check if worksheet exists, if not create it
        Spreadsheet spreadsheet;
        try
        {
            var metaRequest = service.Spreadsheets.Get(cleanId);
            spreadsheet = await metaRequest.ExecuteAsync();
        }
        catch (Exception ex)
        {
            throw new InvalidOperationException($"Failed to access Google Spreadsheet '{cleanId}'. Verify spreadsheet ID, sharing permissions, and credentials: {ex.Message}", ex);
        }

        bool sheetExists = spreadsheet.Sheets?.Any(s =>
            string.Equals(s.Properties.Title, targetSheet, StringComparison.OrdinalIgnoreCase)) ?? false;

        if (!sheetExists)
        {
            try
            {
                var addSheetReq = new BatchUpdateSpreadsheetRequest
                {
                    Requests = new List<Request>
                    {
                        new Request
                        {
                            AddSheet = new AddSheetRequest
                            {
                                Properties = new SheetProperties { Title = targetSheet }
                            }
                        }
                    }
                };
                await service.Spreadsheets.BatchUpdate(addSheetReq, cleanId).ExecuteAsync();
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Could not add worksheet '{targetSheet}': {ex.Message}");
            }
        }

        string safeName = EscapeSheetNameForA1(targetSheet);

        // Prepare 2D matrix
        var valueRange = new ValueRange();
        var rowsList = new List<IList<object>>();

        // Header
        var headerList = new List<object>();
        foreach (DataColumn col in dataTable.Columns)
        {
            headerList.Add(col.ColumnName);
        }
        rowsList.Add(headerList);

        // Data Rows
        foreach (DataRow row in dataTable.Rows)
        {
            var rowList = new List<object>();
            foreach (DataColumn col in dataTable.Columns)
            {
                rowList.Add(row[col]?.ToString() ?? string.Empty);
            }
            rowsList.Add(rowList);
        }

        valueRange.Values = rowsList;

        // Clear existing worksheet
        try
        {
            var clearRequest = service.Spreadsheets.Values.Clear(new ClearValuesRequest(), cleanId, $"'{safeName}'");
            await clearRequest.ExecuteAsync();
        }
        catch
        {
            // Ignore if sheet is new or empty
        }

        // Write new values
        var updateRequest = service.Spreadsheets.Values.Update(valueRange, cleanId, $"'{safeName}'!A1");
        updateRequest.ValueInputOption = SpreadsheetsResource.ValuesResource.UpdateRequest.ValueInputOptionEnum.USERENTERED;
        await updateRequest.ExecuteAsync();
    }
}
