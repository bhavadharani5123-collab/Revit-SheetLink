using System;
using System.Data;
using System.IO;
using ClosedXML.Excel;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using SheetLink.Services.Export;
using SheetLink.Services.Import;

namespace SheetLink.Tests;

[TestClass]
public class LeadingBlankCellsTests
{
    [TestMethod]
    public void Test_Import_FileWithLeadingBlankRowsAndColumns()
    {
        string tempPath = Path.Combine(Path.GetTempPath(), $"test_leading_{Guid.NewGuid()}.xlsx");

        try
        {
            using (var wb = new XLWorkbook())
            {
                var ws = wb.Worksheets.Add("Sheet1");
                // Suppose headers start at C3 (Row 3, Col 3)
                // Row 1 & 2 are blank.
                // Col 1 (A) & Col 2 (B) are blank.
                ws.Cell("C3").Value = "ElementId";
                ws.Cell("D3").Value = "Schedule";
                ws.Cell("E3").Value = "Family and Type";
                ws.Cell("F3").Value = "Insulation Thickness";

                // Data starts at C4
                ws.Cell("C4").Value = "301201";
                ws.Cell("D4").Value = "Pipe Schedule";
                ws.Cell("E4").Value = "Rectangular Duct";
                ws.Cell("F4").Value = "25 mm";

                wb.SaveAs(tempPath);
            }

            var imported = ExcelImportService.ImportFromXlsx(tempPath);
            Console.WriteLine($"Imported columns count: {imported.Columns.Count}");
            for (int i = 0; i < imported.Columns.Count; i++)
            {
                Console.WriteLine($"Col {i}: '{imported.Columns[i].ColumnName}'");
            }
            Console.WriteLine($"Imported rows count: {imported.Rows.Count}");
            for (int r = 0; r < imported.Rows.Count; r++)
            {
                var rowVals = new System.Collections.Generic.List<string>();
                for (int c = 0; c < imported.Columns.Count; c++)
                {
                    rowVals.Add($"'{imported.Rows[r][c]}'");
                }
                Console.WriteLine($"Row {r}: " + string.Join(", ", rowVals));
            }

            // If the bug exists:
            // Col 0 will be "Column_1"
            // Col 1 will be "Column_2"
            // Col 2 will be "ElementId"
            // etc.
        }
        finally
        {
            if (File.Exists(tempPath)) File.Delete(tempPath);
        }
    }
}
