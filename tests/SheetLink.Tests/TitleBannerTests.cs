using System;
using System.Data;
using System.IO;
using ClosedXML.Excel;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using SheetLink.Services.Export;
using SheetLink.Services.Import;

namespace SheetLink.Tests;

[TestClass]
public class TitleBannerTests
{
    [TestMethod]
    public void Test_Import_FileWithTitleAndBlankRow()
    {
        string tempPath = Path.Combine(Path.GetTempPath(), $"test_title_{Guid.NewGuid()}.xlsx");

        try
        {
            using (var wb = new XLWorkbook())
            {
                var ws = wb.Worksheets.Add("Sheet1");
                // Row 1: Title
                ws.Cell("A1").Value = "Project Duct Schedule Export";
                // Row 2: Blank
                // Row 3: Headers starting at C3 or A3
                ws.Cell("A3").Value = "ElementId";
                ws.Cell("B3").Value = "Schedule";
                ws.Cell("C3").Value = "Family and Type";
                ws.Cell("D3").Value = "Insulation Thickness";

                // Data starts at Row 4
                ws.Cell("A4").Value = "301201";
                ws.Cell("B4").Value = "Pipe Schedule";
                ws.Cell("C4").Value = "Rectangular Duct";
                ws.Cell("D4").Value = "25 mm";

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
        }
        finally
        {
            if (File.Exists(tempPath)) File.Delete(tempPath);
        }
    }
}
