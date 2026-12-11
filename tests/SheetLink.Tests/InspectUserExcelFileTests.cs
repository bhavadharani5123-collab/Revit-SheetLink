using System;
using System.IO;
using ClosedXML.Excel;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace SheetLink.Tests;

[TestClass]
public class InspectUserExcelFileTests
{
    [TestMethod]
    public void InspectUserFile()
    {
        string filePath = @"C:\Users\jse2465\Desktop\SheetLink_Schedules_20261020_1102.xlsx";
        if (!File.Exists(filePath))
        {
            Assert.Inconclusive("File not found: " + filePath);
            return;
        }

        using var wb = new XLWorkbook(filePath);
        Console.WriteLine($"Worksheets count: {wb.Worksheets.Count}");
        foreach (var ws in wb.Worksheets)
        {
            Console.WriteLine($"\n--- Worksheet: '{ws.Name}' ---");
            var firstRow = ws.FirstRowUsed();
            var lastRow = ws.LastRowUsed();
            var firstCol = ws.FirstColumnUsed();
            var lastCol = ws.LastColumnUsed();

            Console.WriteLine($"FirstRowUsed: {firstRow?.RowNumber()}, LastRowUsed: {lastRow?.RowNumber()}");
            Console.WriteLine($"FirstColumnUsed: {firstCol?.ColumnNumber()}, LastColumnUsed: {lastCol?.ColumnNumber()}");

            int rMax = Math.Min(10, lastRow?.RowNumber() ?? 10);
            int cMax = Math.Min(15, lastCol?.ColumnNumber() ?? 15);

            for (int r = 1; r <= rMax; r++)
            {
                var rowTexts = new System.Collections.Generic.List<string>();
                for (int c = 1; c <= cMax; c++)
                {
                    rowTexts.Add($"[R{r}C{c}/{ws.Cell(r, c).Address.ToString()}='{ws.Cell(r, c).GetString()}']");
                }
                Console.WriteLine($"Row {r}: " + string.Join(", ", rowTexts));
            }
        }
    }
}
