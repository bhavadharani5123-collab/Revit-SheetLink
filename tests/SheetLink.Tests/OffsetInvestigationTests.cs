using System;
using System.Data;
using System.IO;
using ClosedXML.Excel;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using SheetLink.Services.Export;
using SheetLink.Services.Import;

namespace SheetLink.Tests;

[TestClass]
public class OffsetInvestigationTests
{
    private DataTable CreateSampleTable()
    {
        var dt = new DataTable();
        dt.Columns.Add("ElementId");
        dt.Columns.Add("Schedule");
        dt.Columns.Add("Family and Type");
        dt.Columns.Add("Insulation Thickness");
        dt.Columns.Add("Length");
        dt.Columns.Add("Count");
        dt.Columns.Add("ADC_QTO_LEVEL");
        dt.Columns.Add("ADC_QTO_PACKAGE");
        dt.Columns.Add("ADC_QTO_ZONE");

        var row = dt.NewRow();
        row["ElementId"] = "301201";
        row["Schedule"] = "Pipe Schedule";
        row["Family and Type"] = "Rectangular Duct";
        row["Insulation Thickness"] = "25 mm";
        row["Length"] = "1500";
        row["Count"] = "1";
        row["ADC_QTO_LEVEL"] = "Level 1";
        row["ADC_QTO_PACKAGE"] = "PKG-01";
        row["ADC_QTO_ZONE"] = "Zone A";
        dt.Rows.Add(row);

        return dt;
    }

    [TestMethod]
    public void Test_StandardExport_CellPositions()
    {
        var dt = CreateSampleTable();
        string tempPath = Path.Combine(Path.GetTempPath(), $"test_export_{Guid.NewGuid()}.xlsx");

        try
        {
            ExcelExportService.ExportToXlsx(dt, tempPath);

            using var wb = new XLWorkbook(tempPath);
            var ws = wb.Worksheet(1);

            Console.WriteLine($"FirstRowUsed: {ws.FirstRowUsed()?.RowNumber()}");
            Console.WriteLine($"FirstColumnUsed: {ws.FirstColumnUsed()?.ColumnNumber()}");
            Console.WriteLine($"A1: '{ws.Cell("A1").GetString()}'");
            Console.WriteLine($"B1: '{ws.Cell("B1").GetString()}'");
            Console.WriteLine($"C1: '{ws.Cell("C1").GetString()}'");
            Console.WriteLine($"A2: '{ws.Cell("A2").GetString()}'");
            Console.WriteLine($"B2: '{ws.Cell("B2").GetString()}'");
            Console.WriteLine($"C2: '{ws.Cell("C2").GetString()}'");

            Assert.AreEqual("ElementId", ws.Cell("A1").GetString());
            Assert.AreEqual("Schedule", ws.Cell("B1").GetString());
            Assert.AreEqual("Family and Type", ws.Cell("C1").GetString());
            Assert.AreEqual("301201", ws.Cell("A2").GetString());
            Assert.AreEqual("Pipe Schedule", ws.Cell("B2").GetString());
            Assert.AreEqual("Rectangular Duct", ws.Cell("C2").GetString());

            // Now import back
            var imported = ExcelImportService.ImportFromXlsx(tempPath);
            Console.WriteLine($"Imported columns count: {imported.Columns.Count}");
            for (int i = 0; i < imported.Columns.Count; i++)
            {
                Console.WriteLine($"Col {i}: '{imported.Columns[i].ColumnName}'");
            }
            Console.WriteLine($"Imported rows count: {imported.Rows.Count}");
            if (imported.Rows.Count > 0)
            {
                for (int i = 0; i < imported.Columns.Count; i++)
                {
                    Console.WriteLine($"Row 0, Col {i} ('{imported.Columns[i].ColumnName}'): '{imported.Rows[0][i]}'");
                }
            }

            Assert.AreEqual("ElementId", imported.Columns[0].ColumnName);
            Assert.AreEqual("Schedule", imported.Columns[1].ColumnName);
            Assert.AreEqual("Family and Type", imported.Columns[2].ColumnName);
            Assert.AreEqual("301201", imported.Rows[0][0].ToString());
        }
        finally
        {
            if (File.Exists(tempPath)) File.Delete(tempPath);
        }
    }
}
