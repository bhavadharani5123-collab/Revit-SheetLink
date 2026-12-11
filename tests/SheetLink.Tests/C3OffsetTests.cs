using System;
using System.Data;
using System.IO;
using ClosedXML.Excel;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using SheetLink.Services.Export;
using SheetLink.Services.Import;

namespace SheetLink.Tests;

[TestClass]
public class C3OffsetTests
{
    [TestMethod]
    public void Test_Import_TableStartingAtC3()
    {
        string tempPath = Path.Combine(Path.GetTempPath(), $"test_c3_{Guid.NewGuid()}.xlsx");

        try
        {
            using (var wb = new XLWorkbook())
            {
                var ws = wb.Worksheets.Add("Sheet1");
                // Row 1: Title in C1 or A1
                ws.Cell("C1").Value = "Project Schedule";
                // Row 2: Empty
                // Row 3: Headers starting at C3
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

            Assert.AreEqual("ElementId", imported.Columns[0].ColumnName);
        }
        finally
        {
            if (File.Exists(tempPath)) File.Delete(tempPath);
        }
    }
}
