using System;
using System.Collections.Generic;
using System.Data;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using ClosedXML.Excel;

namespace SheetLink.Services.Import;

/// <summary>
///     Provides robust Excel (.xlsx) and CSV import services with smart header row detection,
///     table range awareness, automatic detection of table column boundaries to prevent offset bugs,
///     and filtering of secondary/repeated header rows.
/// </summary>
public static class ExcelImportService
{
    public static DataTable ImportFromXlsx(string filePath, string? preferredSheetName = null)
    {
        var dt = new DataTable();
        if (!File.Exists(filePath)) throw new FileNotFoundException("File not found", filePath);

        int detectedHeaderRow = -1;

        using (var workbook = new XLWorkbook(filePath))
        {
            IXLWorksheet? worksheet = null;
            if (!string.IsNullOrWhiteSpace(preferredSheetName) && workbook.Worksheets.Contains(preferredSheetName))
            {
                worksheet = workbook.Worksheet(preferredSheetName);
            }
            else
            {
                worksheet = workbook.Worksheets.FirstOrDefault();
            }

            if (worksheet == null) return dt;

            var firstRowUsed = worksheet.FirstRowUsed();
            if (firstRowUsed == null) return dt;

            var lastRowUsed = worksheet.LastRowUsed();
            var firstColUsed = worksheet.FirstColumnUsed();
            var lastColUsed = worksheet.LastColumnUsed();
            if (lastRowUsed == null || firstColUsed == null || lastColUsed == null) return dt;

            int totalFirstCol = firstColUsed.ColumnNumber();
            int totalLastCol = lastColUsed.ColumnNumber();
            int totalFirstRow = firstRowUsed.RowNumber();
            int totalLastRow = lastRowUsed.RowNumber();

            ImportPipelineLogger.RecordSourceRead("Excel", filePath, totalLastRow - totalFirstRow + 1, totalLastCol - totalFirstCol + 1);

            int headerRowNumber;
            int startCol;
            int endCol;
            int endRow = totalLastRow;

            // Check if there is an explicit Excel Table (ListObject) in the worksheet
            IXLTable? table = worksheet.Tables.FirstOrDefault();

            if (table != null)
            {
                headerRowNumber = table.RangeAddress.FirstAddress.RowNumber;
                detectedHeaderRow = headerRowNumber;
                startCol = Math.Min(totalFirstCol, table.RangeAddress.FirstAddress.ColumnNumber);
                endCol = Math.Max(totalLastCol, table.RangeAddress.LastAddress.ColumnNumber);
                endRow = Math.Max(totalLastRow, table.RangeAddress.LastAddress.RowNumber);
            }
            else
            {
                int maxScanRow = Math.Min(totalFirstRow + 15, totalLastRow);
                headerRowNumber = DetectBestHeaderRow(worksheet, totalFirstRow, maxScanRow, totalFirstCol, totalLastCol);
                detectedHeaderRow = headerRowNumber;

                if (headerRowNumber == -1)
                {
                    // No header row detected (e.g. all rows are raw data, or only 1 row entered).
                    // Preserve ALL rows as data rows with default Column_1..N headers.
                    int minCol = int.MaxValue;
                    int maxCol = int.MinValue;
                    for (int r = totalFirstRow; r <= endRow; r++)
                    {
                        for (int col = totalFirstCol; col <= totalLastCol; col++)
                        {
                            string cellVal = GetCellTextSafely(worksheet.Cell(r, col)).Trim();
                            if (!string.IsNullOrEmpty(cellVal))
                            {
                                if (col < minCol) minCol = col;
                                if (col > maxCol) maxCol = col;
                            }
                        }
                    }

                    startCol = (minCol <= maxCol) ? minCol : totalFirstCol;
                    endCol = (minCol <= maxCol) ? maxCol : totalLastCol;

                    var rawHeaders = new List<string>();
                    for (int col = startCol; col <= endCol; col++)
                    {
                        string headerName = $"Column_{col - startCol + 1}";
                        dt.Columns.Add(headerName);
                        rawHeaders.Add(headerName);
                    }

                    for (int row = totalFirstRow; row <= endRow; row++)
                    {
                        var rowValues = new List<string>(rawHeaders.Count);
                        bool rowHasData = false;
                        for (int col = startCol; col <= endCol; col++)
                        {
                            var cell = worksheet.Cell(row, col);
                            string cellVal = GetCellTextSafely(cell);
                            if (!string.IsNullOrWhiteSpace(cellVal)) rowHasData = true;
                            rowValues.Add(cellVal);
                        }

                        if (!rowHasData) continue;

                        var dr = dt.NewRow();
                        for (int i = 0; i < rowValues.Count; i++) dr[i] = rowValues[i];
                        dt.Rows.Add(dr);
                    }

                    ImportPipelineLogger.RecordParsing(-1, dt.Rows.Count, dt.Columns.Count);
                    return dt;
                }

                // Determine effective table column bounds (startCol, endCol) for this header row and its data rows.
                // If a table starts at column C (3) and columns A and B are blank, we start at column 3,
                // eliminating artificial "Column_1" and "Column_2" offsets, while preserving legitimate columns.
                int minColBound = int.MaxValue;
                int maxColBound = int.MinValue;

                // 1. Scan non-empty cells in the detected header row
                for (int col = totalFirstCol; col <= totalLastCol; col++)
                {
                    string headerVal = GetCellTextSafely(worksheet.Cell(headerRowNumber, col)).Trim();
                    if (!string.IsNullOrEmpty(headerVal))
                    {
                        if (col < minColBound) minColBound = col;
                        if (col > maxColBound) maxColBound = col;
                    }
                }

                // 2. Scan all data rows below header to ensure any column with data is included
                for (int row = headerRowNumber + 1; row <= endRow; row++)
                {
                    for (int col = totalFirstCol; col <= totalLastCol; col++)
                    {
                        string val = GetCellTextSafely(worksheet.Cell(row, col)).Trim();
                        if (!string.IsNullOrEmpty(val))
                        {
                            if (col < minColBound) minColBound = col;
                            if (col > maxColBound) maxColBound = col;
                        }
                    }
                }

                if (minColBound <= maxColBound)
                {
                    startCol = minColBound;
                    endCol = maxColBound;
                }
                else
                {
                    startCol = totalFirstCol;
                    endCol = totalLastCol;
                }
            }

            // Headers from the detected header row within [startCol .. endCol]
            var headers = new List<string>();
            for (int col = startCol; col <= endCol; col++)
            {
                string headerName = GetCellTextSafely(worksheet.Cell(headerRowNumber, col)).Trim();
                if (string.IsNullOrWhiteSpace(headerName))
                {
                    headerName = $"Column_{col - startCol + 1}";
                }
                string uniqueHeader = headerName;
                int suffix = 1;
                while (dt.Columns.Contains(uniqueHeader))
                {
                    uniqueHeader = $"{headerName}_{suffix++}";
                }
                dt.Columns.Add(uniqueHeader);
                headers.Add(uniqueHeader);
            }

            // Data rows: iterate from headerRowNumber + 1 through endRow
            for (int row = headerRowNumber + 1; row <= endRow; row++)
            {
                var rowValues = new List<string>(headers.Count);
                bool rowHasData = false;

                for (int col = startCol; col <= endCol; col++)
                {
                    var cell = worksheet.Cell(row, col);
                    string cellVal = GetCellTextSafely(cell);
                    if (!string.IsNullOrWhiteSpace(cellVal)) rowHasData = true;
                    rowValues.Add(cellVal);
                }

                if (!rowHasData) continue;

                // Check if this row is a secondary header, repeated header row, or metadata type row
                if (IsRepeatedHeaderOrMetadataRow(rowValues, headers))
                {
                    continue; // Skip secondary/repeated header row
                }

                var dr = dt.NewRow();
                for (int i = 0; i < rowValues.Count; i++)
                {
                    dr[i] = rowValues[i];
                }
                dt.Rows.Add(dr);
            }
        }

        ImportPipelineLogger.RecordParsing(detectedHeaderRow, dt.Rows.Count, dt.Columns.Count);
        return dt;
    }

    /// <summary>
    ///     Safely extracts cell text from ClosedXML cell, handling strings, numbers, dates,
    ///     formulas, and empty cells without throwing exceptions.
    /// </summary>
    public static string GetCellTextSafely(IXLCell? cell)
    {
        if (cell == null || cell.IsEmpty()) return string.Empty;
        try
        {
            if (cell.HasFormula)
            {
                try
                {
                    return cell.Value.ToString() ?? string.Empty;
                }
                catch
                {
                    return cell.FormulaA1;
                }
            }
            if (cell.DataType == XLDataType.Text)
            {
                return cell.GetString();
            }
            return cell.GetFormattedString() ?? cell.Value.ToString() ?? string.Empty;
        }
        catch
        {
            try
            {
                return cell.Value.ToString() ?? string.Empty;
            }
            catch
            {
                return string.Empty;
            }
        }
    }

    /// <summary>
    ///     Reads CSV text with smart encoding detection:
    ///     1. Byte Order Marks (BOM) for UTF-8, UTF-16 LE/BE
    ///     2. Strict UTF-8 verification for standard UTF-8 files without BOM
    ///     3. Windows-1256 (Arabic ANSI) and system ANSI fallback for files edited in Excel on Windows
    /// </summary>
    public static string ReadCsvTextWithEncodingDetection(string filePath)
    {
        if (!File.Exists(filePath)) return string.Empty;
        byte[] bytes = File.ReadAllBytes(filePath);
        if (bytes.Length == 0) return string.Empty;

        // 1. Check for standard Byte Order Marks (BOM)
        if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
        {
            return Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3);
        }
        if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE)
        {
            return Encoding.Unicode.GetString(bytes, 2, bytes.Length - 2);
        }
        if (bytes.Length >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF)
        {
            return Encoding.BigEndianUnicode.GetString(bytes, 2, bytes.Length - 2);
        }

        // 2. Strict UTF-8 validation (without BOM, e.g. Google Sheets export or standard UTF-8)
        try
        {
            var strictUtf8 = new UTF8Encoding(false, true);
            return strictUtf8.GetString(bytes);
        }
        catch (DecoderFallbackException)
        {
            // Not valid UTF-8: file was saved using legacy ANSI/single-byte encoding (e.g. Windows-1256 from Excel).
        }

        // 3. Fallback for non-UTF-8: Register CodePages if available and try Windows-1256 (Arabic) or Encoding.Default
        try
        {
            var providerType = Type.GetType("System.Text.CodePagesEncodingProvider, System.Text.Encoding.CodePages");
            if (providerType != null)
            {
                var instanceProp = providerType.GetProperty("Instance", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static);
                if (instanceProp?.GetValue(null) is EncodingProvider provider)
                {
                    Encoding.RegisterProvider(provider);
                }
            }
        }
        catch { }

        try
        {
            bool hasArabicAnsiBytes = false;
            foreach (byte b in bytes)
            {
                if (b >= 0xC1 && b <= 0xFE)
                {
                    hasArabicAnsiBytes = true;
                    break;
                }
            }

            if (hasArabicAnsiBytes)
            {
                var arabicEnc = Encoding.GetEncoding(1256);
                return arabicEnc.GetString(bytes);
            }
        }
        catch { }

        try
        {
            return Encoding.Default.GetString(bytes);
        }
        catch
        {
            return Encoding.UTF8.GetString(bytes);
        }
    }

    public static DataTable ImportFromCsv(string filePath)
    {
        var dt = new DataTable();
        if (!File.Exists(filePath)) return dt;

        string csvText = ReadCsvTextWithEncodingDetection(filePath);
        if (string.IsNullOrWhiteSpace(csvText)) return dt;

        char delimiter = DetectCsvDelimiterFromText(csvText);
        var records = ParseCsvRecords(csvText, delimiter);
        if (records.Count == 0) return dt;

        ImportPipelineLogger.RecordSourceRead("CSV", filePath, records.Count, records.Count > 0 ? records.Max(r => r.Count) : 0);

        int headerLineIndex = DetectBestHeaderIndex(records);

        if (headerLineIndex == -1)
        {
            // No header row detected (e.g. all records are raw data, or single record entered).
            // Preserve ALL records as data rows with default Column_1..N headers.
            int minCol = int.MaxValue;
            int maxCol = int.MinValue;
            foreach (var rec in records)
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
            int endCol = (minCol <= maxCol) ? maxCol : (records.Count > 0 ? records[0].Count - 1 : 0);

            var headers = new List<string>();
            for (int c = startCol; c <= endCol; c++)
            {
                string colName = $"Column_{c - startCol + 1}";
                dt.Columns.Add(colName);
                headers.Add(colName);
            }

            foreach (var rec in records)
            {
                var rowVals = new List<string>(headers.Count);
                bool hasData = false;
                for (int c = startCol; c <= endCol; c++)
                {
                    string v = (c < rec.Count) ? rec[c] : string.Empty;
                    if (!string.IsNullOrWhiteSpace(v)) hasData = true;
                    rowVals.Add(v);
                }
                if (!hasData) continue;

                var row = dt.NewRow();
                for (int j = 0; j < rowVals.Count; j++) row[j] = rowVals[j];
                dt.Rows.Add(row);
            }

            ImportPipelineLogger.RecordParsing(-1, dt.Rows.Count, dt.Columns.Count);
            return dt;
        }

        var headerRow = records[headerLineIndex];

        // Determine effective column boundaries [startCol .. endCol] across header and data records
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

        for (int r = headerLineIndex + 1; r < records.Count; r++)
        {
            var rVals = records[r];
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

        var headerNames = new List<string>();
        for (int c = startColIdx; c <= endColIdx; c++)
        {
            string colName = c < headerRow.Count ? headerRow[c].Trim() : string.Empty;
            if (string.IsNullOrWhiteSpace(colName))
            {
                colName = $"Column_{c - startColIdx + 1}";
            }
            string uniqueColName = colName;
            int suffix = 1;
            while (dt.Columns.Contains(uniqueColName))
            {
                uniqueColName = $"{colName}_{suffix++}";
            }
            dt.Columns.Add(uniqueColName);
            headerNames.Add(uniqueColName);
        }

        // Parse data rows
        for (int i = headerLineIndex + 1; i < records.Count; i++)
        {
            var values = records[i];
            var rowVals = new List<string>(headerNames.Count);
            bool rowHasData = false;

            for (int c = startColIdx; c <= endColIdx; c++)
            {
                string val = (c < values.Count) ? values[c] : string.Empty;
                if (!string.IsNullOrWhiteSpace(val)) rowHasData = true;
                rowVals.Add(val);
            }

            if (!rowHasData) continue;

            if (IsRepeatedHeaderOrMetadataRow(rowVals, headerNames))
            {
                continue;
            }

            var row = dt.NewRow();
            for (int j = 0; j < rowVals.Count; j++)
            {
                row[j] = rowVals[j];
            }
            dt.Rows.Add(row);
        }

        ImportPipelineLogger.RecordParsing(headerLineIndex, dt.Rows.Count, dt.Columns.Count);
        return dt;
    }

    public static int DetectBestHeaderIndex<T>(IList<T> rows) where T : IList<string>
    {
        if (rows == null || rows.Count == 0) return -1;

        if (rows.Count == 1)
        {
            var singleRow = rows[0];
            int singleScore = ScoreHeaderCandidate(singleRow);
            if (singleScore > 0)
            {
                return 0; // The single row is a valid header row (empty dataset with headers)
            }
            return -1; // Not a header row, treat as a single data row
        }

        int firstNonEmptyIndex = -1;
        int bestIndex = -1;
        int bestScore = 0;

        int scanLimit = Math.Min(rows.Count, 15);
        for (int i = 0; i < scanLimit; i++)
        {
            var row = rows[i];
            int nonEmpty = row.Count(v => !string.IsNullOrWhiteSpace(v));
            if (nonEmpty == 0) continue;

            if (firstNonEmptyIndex == -1)
            {
                firstNonEmptyIndex = i;
                // If the very first non-empty row has an explicit ID column, it is definitely the header!
                if (row.Any(v => ParameterMappingService.NormalizeKey(v) is "elementid" or "uniqueid" or "id"))
                {
                    return i;
                }
            }

            int score = ScoreHeaderCandidate(row);

            // An explicit ID column is an instant winner
            if (row.Any(v => ParameterMappingService.NormalizeKey(v) is "elementid" or "uniqueid" or "id"))
            {
                return i;
            }

            if (score > bestScore)
            {
                bestScore = score;
                bestIndex = i;
            }
        }

        // If the first non-empty row has multiple columns and scored positively, it should be
        // strongly preferred as the header row over subsequent data rows.
        if (firstNonEmptyIndex != -1)
        {
            var firstRow = rows[firstNonEmptyIndex];
            int firstScore = ScoreHeaderCandidate(firstRow);
            int firstNonEmpty = firstRow.Count(v => !string.IsNullOrWhiteSpace(v));

            if (firstScore > 0 && firstNonEmpty >= 2)
            {
                return firstNonEmptyIndex;
            }
        }

        if (bestIndex != -1 && bestScore > 0) return bestIndex;

        // Check if first non-empty row looks like data; if so, return -1 (no header row exists)
        if (firstNonEmptyIndex != -1)
        {
            int firstScore = ScoreHeaderCandidate(rows[firstNonEmptyIndex]);
            if (firstScore <= 0) return -1;
            return firstNonEmptyIndex;
        }

        return -1;
    }

    public static int DetectBestHeaderRow(IXLWorksheet ws, int minRow, int maxRow, int startCol, int endCol)
    {
        var candidateRows = new List<IList<string>>();
        var rowNumberMap = new List<int>();

        for (int r = minRow; r <= maxRow; r++)
        {
            var cellValues = new List<string>();
            int nonEmptyInRow = 0;
            for (int c = startCol; c <= endCol; c++)
            {
                string val = GetCellTextSafely(ws.Cell(r, c)).Trim();
                if (!string.IsNullOrEmpty(val)) nonEmptyInRow++;
                cellValues.Add(val);
            }

            if (nonEmptyInRow == 0) continue;

            candidateRows.Add(cellValues);
            rowNumberMap.Add(r);
        }

        if (candidateRows.Count == 0) return -1;

        int bestIndex = DetectBestHeaderIndex(candidateRows);
        return (bestIndex >= 0 && bestIndex < rowNumberMap.Count) ? rowNumberMap[bestIndex] : -1;
    }

    public static int ScoreHeaderCandidate(IList<string> values)
    {
        if (values == null || values.Count == 0) return 0;

        int score = 0;
        int nonEmptyCount = 0;
        int numericOrDataCount = 0;
        bool hasExplicitId = false;

        foreach (var val in values)
        {
            if (string.IsNullOrWhiteSpace(val)) continue;
            nonEmptyCount++;

            string trimmed = val.Trim();

            // Check if cell is an explicit Revit identity column name
            string clean = ParameterMappingService.NormalizeKey(trimmed);
            if (clean is "elementid" or "uniqueid" or "id")
            {
                hasExplicitId = true;
                score += 50;
                continue;
            }

            // Numeric or unit-bearing values (e.g. "25 mm", "1500") indicate data rows
            bool looksNumeric = double.TryParse(trimmed, System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out _) ||
                double.TryParse(trimmed.TrimEnd('m', ' ').Replace(" ", ""), System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out _);

            bool looksLikeData =
                looksNumeric ||
                System.Text.RegularExpressions.Regex.IsMatch(trimmed, @"^\d+[\s.]*\w{0,4}$") ||
                ParameterMappingService.LooksLikeUniqueId(trimmed) ||
                System.Text.RegularExpressions.Regex.IsMatch(trimmed, @"^PKG-\w+$", System.Text.RegularExpressions.RegexOptions.IgnoreCase) ||
                System.Text.RegularExpressions.Regex.IsMatch(trimmed, @"^Zone\s+\w", System.Text.RegularExpressions.RegexOptions.IgnoreCase) ||
                System.Text.RegularExpressions.Regex.IsMatch(trimmed, @"^Level\s+\d", System.Text.RegularExpressions.RegexOptions.IgnoreCase);

            if (looksLikeData)
            {
                numericOrDataCount++;
                score -= 10; // Strong penalty for data cells
                continue;
            }

            // Sentence-like text (>35 characters or >=4 spaces) is data, not a parameter header
            if (trimmed.Length > 35 || trimmed.Count(c => c == ' ') >= 4)
            {
                numericOrDataCount++;
                score -= 5;
                continue;
            }

            if (clean is "category" or "categoryname" or "schedule" or "family" or "familyname" or "familyandtype" or "type" or "typename")
            {
                score += 20;
            }
            else if (clean.StartsWith("alm") ||
                     clean is "status" or "name" or "comments" or "mark" or "description" or "level" or "phase" or "area" or "volume" or "length" ||
                     clean.EndsWith("status") || clean.EndsWith("name") || clean.EndsWith("code"))
            {
                score += 10;
            }
            else
            {
                score += 2;
            }
        }

        // Title banner penalty: 1 cell filled capped at 5 unless it has an explicit ID
        if (nonEmptyCount <= 1 && !hasExplicitId)
            score = Math.Min(score, 5);

        // If majority of non-empty cells look like data, this cannot be a header
        if (nonEmptyCount > 0 && numericOrDataCount >= (nonEmptyCount + 1) / 2)
            score = Math.Min(score, -1);

        return score;
    }

    public static bool IsRepeatedHeaderOrMetadataRow(IList<string> rowValues, IList<string> headers)
    {
        if (rowValues == null || headers == null || rowValues.Count == 0) return false;

        // 1. Check if the ElementId/UniqueId column cell itself contains header text.
        int idColIdx = -1;
        for (int i = 0; i < headers.Count; i++)
        {
            string norm = ParameterMappingService.NormalizeKey(headers[i]);
            if (norm is "elementid" or "uniqueid" or "id")
            {
                idColIdx = i;
                break;
            }
        }

        if (idColIdx >= 0 && idColIdx < rowValues.Count)
        {
            string val = ParameterMappingService.NormalizeKey(rowValues[idColIdx]);
            if (val is "elementid" or "uniqueid" or "id" or "schedule" or "category")
            {
                return true;
            }
        }

        // 2. Check if non-empty cells match column headers
        int matches = 0;
        int evaluated = 0;
        int typeKeywordMatches = 0;
        int numericCellCount = 0;

        for (int i = 0; i < Math.Min(rowValues.Count, headers.Count); i++)
        {
            string cellVal = rowValues[i]?.Trim() ?? string.Empty;
            if (string.IsNullOrEmpty(cellVal)) continue;

            evaluated++;
            string normCell = ParameterMappingService.NormalizeKey(cellVal);
            string normHeader = ParameterMappingService.NormalizeKey(headers[i]);

            if (normCell == normHeader)
            {
                matches++;
            }

            if (normCell is "text" or "string" or "integer" or "double" or "length" or "area" or "volume" or "yesno" or "boolean")
            {
                typeKeywordMatches++;
            }

            if (double.TryParse(cellVal, System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out _) ||
                System.Text.RegularExpressions.Regex.IsMatch(cellVal, @"^\d"))
            {
                numericCellCount++;
            }
        }

        if (numericCellCount > 0) return false;

        // Require at least 2 headers, at least 2 matches, and >= 80% matching
        if (headers.Count >= 2 && matches >= 2 && evaluated > 0 && (double)matches / evaluated >= 0.80)
        {
            return true;
        }

        // A Revit type-descriptor row has 100% of cells as type keywords
        if (evaluated >= 3 && numericCellCount == 0 && typeKeywordMatches == evaluated)
        {
            return true;
        }

        return false;
    }

    /// <summary>
    ///     RFC 4180 compliant CSV parser supporting quoted newlines, escaped quotes,
    ///     and custom delimiters.
    /// </summary>
    public static List<List<string>> ParseCsvRecords(string text, char delimiter)
    {
        var records = new List<List<string>>();
        if (string.IsNullOrEmpty(text)) return records;

        var currentRecord = new List<string>();
        var currentField = new StringBuilder();
        bool inQuotes = false;

        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];

            if (c == '\"')
            {
                if (inQuotes && i + 1 < text.Length && text[i + 1] == '\"')
                {
                    currentField.Append('\"');
                    i++; // Skip escaped quote
                }
                else
                {
                    inQuotes = !inQuotes;
                }
            }
            else if (c == delimiter && !inQuotes)
            {
                currentRecord.Add(currentField.ToString());
                currentField.Clear();
            }
            else if ((c == '\r' || c == '\n') && !inQuotes)
            {
                if (c == '\r' && i + 1 < text.Length && text[i + 1] == '\n')
                {
                    i++; // Skip \n of \r\n
                }
                currentRecord.Add(currentField.ToString());
                currentField.Clear();
                records.Add(currentRecord);
                currentRecord = new List<string>();
            }
            else
            {
                currentField.Append(c);
            }
        }

        if (currentField.Length > 0 || currentRecord.Count > 0)
        {
            currentRecord.Add(currentField.ToString());
            records.Add(currentRecord);
        }

        return records;
    }

    public static char DetectCsvDelimiterFromText(string text)
    {
        int commaCount = 0;
        int semicolonCount = 0;
        int tabCount = 0;

        bool inQuotes = false;
        int inspectedChars = Math.Min(text.Length, 8192);

        for (int i = 0; i < inspectedChars; i++)
        {
            char c = text[i];
            if (c == '\"')
            {
                if (inQuotes && i + 1 < inspectedChars && text[i + 1] == '\"')
                {
                    i++;
                }
                else
                {
                    inQuotes = !inQuotes;
                }
            }
            else if (!inQuotes)
            {
                if (c == ',') commaCount++;
                else if (c == ';') semicolonCount++;
                else if (c == '\t') tabCount++;
            }
        }

        if (tabCount > commaCount && tabCount > semicolonCount) return '\t';
        if (semicolonCount > commaCount) return ';';
        return ',';
    }

    public static char DetectCsvDelimiter(string[] lines)
    {
        return DetectCsvDelimiterFromText(string.Join("\n", lines));
    }

    public static List<string> ParseCsvLine(string line, char delimiter = ',')
    {
        var records = ParseCsvRecords(line, delimiter);
        return records.Count > 0 ? records[0] : new List<string>();
    }
}
