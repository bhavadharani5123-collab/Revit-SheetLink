using System;
using System.IO;
using ClosedXML.Excel;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using SheetLink.Services.Import;

namespace SheetLink.Tests;

[TestClass]
public class ImportUserExcelFileTests
{
    [TestMethod]
    public void ImportUserFile()
    {
        string filePath = @"C:\Users\jse2465\Desktop\SheetLink_Schedules_20261026_1752.xlsx";
        if (!File.Exists(filePath))
        {
            Assert.Inconclusive("File not found: " + filePath);
            return;
        }

        Console.WriteLine("Testing with file: " + filePath);
        var dt = ExcelImportService.ImportFromXlsx(filePath);
        Console.WriteLine($"Imported Table Columns: {dt.Columns.Count}");
        for (int i = 0; i < dt.Columns.Count; i++)
        {
            Console.WriteLine($"Col {i}: '{dt.Columns[i].ColumnName}'");
        }
        Console.WriteLine($"Imported Table Rows: {dt.Rows.Count}");
        for (int r = 0; r < Math.Min(5, dt.Rows.Count); r++)
        {
            var rowVals = new System.Collections.Generic.List<string>();
            for (int c = 0; c < dt.Columns.Count; c++)
            {
                rowVals.Add($"'{dt.Rows[r][c]}'");
            }
            Console.WriteLine($"Row {r}: " + string.Join(", ", rowVals));
        }
    }
}
