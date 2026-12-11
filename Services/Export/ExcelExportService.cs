using System;
using System.Collections.Generic;
using System.Data;
using System.IO;
using System.Text;
using ClosedXML.Excel;

namespace SheetLink.Services.Export;

/// <summary>
///     Provides real Excel (.xlsx) and CSV export services.
/// </summary>
public static class ExcelExportService
{
    public static void ExportToXlsx(DataTable dataTable, string filePath, string sheetName = "SheetLink", ISet<string>? readOnlyColumns = null)
    {
        if (dataTable == null) throw new ArgumentNullException(nameof(dataTable));
        if (string.IsNullOrWhiteSpace(filePath)) throw new ArgumentException("File path cannot be empty", nameof(filePath));

        readOnlyColumns ??= new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        var validSheetName = string.IsNullOrWhiteSpace(sheetName) ? "SheetLink" : sheetName;
        // Excel sheet names cannot exceed 31 chars or contain invalid chars
        if (validSheetName.Length > 30) validSheetName = validSheetName.Substring(0, 30);
        foreach (char invalidChar in new[] { ':', '\\', '/', '?', '*', '[', ']' })
        {
            validSheetName = validSheetName.Replace(invalidChar, '_');
        }

        XLWorkbook workbook;
        if (File.Exists(filePath))
        {
            try
            {
                workbook = new XLWorkbook(filePath);
            }
            catch
            {
                workbook = new XLWorkbook();
            }
        }
        else
        {
            workbook = new XLWorkbook();
        }

        using (workbook)
        {
            IXLWorksheet ws;
            if (workbook.Worksheets.Contains(validSheetName))
            {
                ws = workbook.Worksheet(validSheetName);
                ws.Clear(); // Clear contents and formatting of target sheet, preserving other sheets
            }
            else
            {
                ws = workbook.Worksheets.Add(validSheetName);
            }

            // Write Header
            for (int colIndex = 0; colIndex < dataTable.Columns.Count; colIndex++)
            {
                string colName = dataTable.Columns[colIndex].ColumnName;
                bool isReadOnly = string.Equals(colName, "ElementId", StringComparison.OrdinalIgnoreCase) ||
                                  string.Equals(colName, "Id", StringComparison.OrdinalIgnoreCase) ||
                                  string.Equals(colName, "Category", StringComparison.OrdinalIgnoreCase) ||
                                  string.Equals(colName, "Schedule", StringComparison.OrdinalIgnoreCase) ||
                                  readOnlyColumns.Contains(colName);

                var cell = ws.Cell(1, colIndex + 1);
                cell.Value = colName;
                cell.Style.Font.Bold = true;
                cell.Style.Font.FontColor = XLColor.White;
                cell.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Left;

                // Grey background for technical/read-only headers, blue for editable
                cell.Style.Fill.BackgroundColor = isReadOnly
                    ? XLColor.FromHtml("#5F6368")
                    : XLColor.FromHtml("#1A73E8");
            }

            // Write Data
            for (int rowIndex = 0; rowIndex < dataTable.Rows.Count; rowIndex++)
            {
                var row = dataTable.Rows[rowIndex];
                for (int colIndex = 0; colIndex < dataTable.Columns.Count; colIndex++)
                {
                    string colName = dataTable.Columns[colIndex].ColumnName;
                    bool isReadOnly = string.Equals(colName, "ElementId", StringComparison.OrdinalIgnoreCase) ||
                                      string.Equals(colName, "Id", StringComparison.OrdinalIgnoreCase) ||
                                      string.Equals(colName, "Category", StringComparison.OrdinalIgnoreCase) ||
                                      string.Equals(colName, "Schedule", StringComparison.OrdinalIgnoreCase) ||
                                      readOnlyColumns.Contains(colName);

                    var cell = ws.Cell(rowIndex + 2, colIndex + 1);
                    var val = row[colIndex];
                    if (val != null && val != DBNull.Value)
                    {
                        string strVal = val.ToString() ?? string.Empty;
                        if (strVal.StartsWith("="))
                        {
                            try
                            {
                                cell.FormulaA1 = strVal.Substring(1);
                            }
                            catch
                            {
                                cell.Value = strVal;
                            }
                        }
                        else
                        {
                            cell.Value = strVal;
                        }
                    }
                    else
                    {
                        cell.Value = string.Empty;
                    }

                    if (isReadOnly)
                    {
                        cell.Style.Fill.BackgroundColor = XLColor.FromHtml("#F8F9FA");
                    }
                }
            }

            // Auto-fit columns
            ws.Columns().AdjustToContents();

            // Freeze header
            ws.SheetView.FreezeRows(1);

            workbook.SaveAs(filePath);
        }
    }

    public static void ExportToCsv(DataTable dataTable, string filePath)
    {
        var sb = new StringBuilder();

        // Header
        var columnNames = new List<string>();
        foreach (DataColumn column in dataTable.Columns)
        {
            columnNames.Add(EscapeCsvValue(column.ColumnName));
        }
        sb.AppendLine(string.Join(",", columnNames));

        // Rows
        foreach (DataRow row in dataTable.Rows)
        {
            var rowValues = new List<string>();
            foreach (DataColumn column in dataTable.Columns)
            {
                rowValues.Add(EscapeCsvValue(row[column]?.ToString() ?? string.Empty));
            }
            sb.AppendLine(string.Join(",", rowValues));
        }

        File.WriteAllText(filePath, sb.ToString(), new UTF8Encoding(true));
    }

    private static string EscapeCsvValue(string? value)
    {
        if (value == null || value.Length == 0) return string.Empty;
        if (value.Contains(",") || value.Contains(";") || value.Contains("\t") || value.Contains("\"") || value.Contains("\n") || value.Contains("\r") ||
            (value.Length > 1 && value[0] == '0' && char.IsDigit(value[1])))
        {
            return $"\"{value.Replace("\"", "\"\"")}\"";
        }
        return value;
    }
}
