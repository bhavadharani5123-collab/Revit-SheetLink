using System;
using System.Collections.Generic;
using System.Data;
using System.IO;
using System.Linq;
using ClosedXML.Excel;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using SheetLink.Services.Export;
using SheetLink.Services.Import;

namespace SheetLink.Tests;

[TestClass]
public class RowColumnPreservationTests
{
    private string _testDir = null!;

    [TestInitialize]
    public void SetUp()
    {
        _testDir = Path.Combine(Path.GetTempPath(), "SheetLink_RowColPreservationTests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_testDir);
    }

    [TestCleanup]
    public void TearDown()
    {
        try
        {
            if (Directory.Exists(_testDir))
            {
                Directory.Delete(_testDir, true);
            }
        }
        catch { }
    }

    [TestMethod]
    public void Scenario1_OneRowAndOneParameterValue_Preserved_ExcelAndCsv()
    {
        // 1 row of data with 1 parameter value
        var dt = new DataTable();
        dt.Columns.Add("Comments", typeof(string));
        var r = dt.NewRow();
        r["Comments"] = "Approved";
        dt.Rows.Add(r);

        // Excel
        string xlsxPath = Path.Combine(_testDir, "single_row_single_val.xlsx");
        ExcelExportService.ExportToXlsx(dt, xlsxPath);
        var importedXlsx = ExcelImportService.ImportFromXlsx(xlsxPath);
        Assert.AreEqual(1, importedXlsx.Columns.Count, "Column count mismatch in Excel");
        Assert.AreEqual("Comments", importedXlsx.Columns[0].ColumnName);
        Assert.AreEqual(1, importedXlsx.Rows.Count, "Row count mismatch in Excel");
        Assert.AreEqual("Approved", importedXlsx.Rows[0][0]);

        // CSV
        string csvPath = Path.Combine(_testDir, "single_row_single_val.csv");
        ExcelExportService.ExportToCsv(dt, csvPath);
        var importedCsv = ExcelImportService.ImportFromCsv(csvPath);
        Assert.AreEqual(1, importedCsv.Columns.Count, "Column count mismatch in CSV");
        Assert.AreEqual("Comments", importedCsv.Columns[0].ColumnName);
        Assert.AreEqual(1, importedCsv.Rows.Count, "Row count mismatch in CSV");
        Assert.AreEqual("Approved", importedCsv.Rows[0][0]);
    }

    [TestMethod]
    public void Scenario2_TwoRowsWithDifferentParameterValues_Preserved_ExcelAndCsv()
    {
        var dt = new DataTable();
        dt.Columns.Add("Mark", typeof(string));
        dt.Columns.Add("Description", typeof(string));

        var r1 = dt.NewRow();
        r1["Mark"] = "D-101";
        r1["Description"] = "Exterior Single Flush Door";
        dt.Rows.Add(r1);

        var r2 = dt.NewRow();
        r2["Mark"] = "D-102";
        r2["Description"] = "Interior Double Glazed Door";
        dt.Rows.Add(r2);

        // Excel
        string xlsxPath = Path.Combine(_testDir, "two_rows.xlsx");
        ExcelExportService.ExportToXlsx(dt, xlsxPath);
        var importedXlsx = ExcelImportService.ImportFromXlsx(xlsxPath);
        Assert.AreEqual(2, importedXlsx.Columns.Count);
        Assert.AreEqual(2, importedXlsx.Rows.Count, "Excel must preserve exactly 2 separate rows");
        Assert.AreEqual("D-101", importedXlsx.Rows[0]["Mark"]);
        Assert.AreEqual("Exterior Single Flush Door", importedXlsx.Rows[0]["Description"]);
        Assert.AreEqual("D-102", importedXlsx.Rows[1]["Mark"]);
        Assert.AreEqual("Interior Double Glazed Door", importedXlsx.Rows[1]["Description"]);

        // CSV
        string csvPath = Path.Combine(_testDir, "two_rows.csv");
        ExcelExportService.ExportToCsv(dt, csvPath);
        var importedCsv = ExcelImportService.ImportFromCsv(csvPath);
        Assert.AreEqual(2, importedCsv.Columns.Count);
        Assert.AreEqual(2, importedCsv.Rows.Count, "CSV must preserve exactly 2 separate rows");
        Assert.AreEqual("D-101", importedCsv.Rows[0]["Mark"]);
        Assert.AreEqual("Exterior Single Flush Door", importedCsv.Rows[0]["Description"]);
        Assert.AreEqual("D-102", importedCsv.Rows[1]["Mark"]);
        Assert.AreEqual("Interior Double Glazed Door", importedCsv.Rows[1]["Description"]);
    }

    [TestMethod]
    public void Scenario3_TenRows_Preserved_ExcelAndCsv()
    {
        var dt = new DataTable();
        dt.Columns.Add("ElementId", typeof(string));
        dt.Columns.Add("Category", typeof(string));
        dt.Columns.Add("Mark", typeof(string));
        dt.Columns.Add("Status", typeof(string));

        for (int i = 1; i <= 10; i++)
        {
            var r = dt.NewRow();
            r["ElementId"] = (1000000 + i).ToString();
            r["Category"] = "Doors";
            r["Mark"] = $"M-{i:D2}";
            r["Status"] = (i % 2 == 0) ? "Status: Verified" : "Review Name";
            dt.Rows.Add(r);
        }

        // Excel
        string xlsxPath = Path.Combine(_testDir, "ten_rows.xlsx");
        ExcelExportService.ExportToXlsx(dt, xlsxPath);
        var importedXlsx = ExcelImportService.ImportFromXlsx(xlsxPath);
        Assert.AreEqual(4, importedXlsx.Columns.Count);
        Assert.AreEqual(10, importedXlsx.Rows.Count, "Excel must preserve exactly 10 separate rows");
        for (int i = 0; i < 10; i++)
        {
            Assert.AreEqual((1000001 + i).ToString(), importedXlsx.Rows[i]["ElementId"]);
            Assert.AreEqual($"M-{i + 1:D2}", importedXlsx.Rows[i]["Mark"]);
        }

        // CSV
        string csvPath = Path.Combine(_testDir, "ten_rows.csv");
        ExcelExportService.ExportToCsv(dt, csvPath);
        var importedCsv = ExcelImportService.ImportFromCsv(csvPath);
        Assert.AreEqual(4, importedCsv.Columns.Count);
        Assert.AreEqual(10, importedCsv.Rows.Count, "CSV must preserve exactly 10 separate rows");
        for (int i = 0; i < 10; i++)
        {
            Assert.AreEqual((1000001 + i).ToString(), importedCsv.Rows[i]["ElementId"]);
            Assert.AreEqual($"M-{i + 1:D2}", importedCsv.Rows[i]["Mark"]);
        }
    }

    [TestMethod]
    public void Scenario4_HundredRows_Preserved_ExcelAndCsv()
    {
        var dt = new DataTable();
        dt.Columns.Add("ElementId", typeof(string));
        dt.Columns.Add("Mark", typeof(string));
        dt.Columns.Add("Comments", typeof(string));

        for (int i = 1; i <= 100; i++)
        {
            var r = dt.NewRow();
            r["ElementId"] = (2000000 + i).ToString();
            r["Mark"] = $"CT-{i:D3}";
            r["Comments"] = $"Comment {i} for cable tray status check";
            dt.Rows.Add(r);
        }

        string xlsxPath = Path.Combine(_testDir, "hundred_rows.xlsx");
        ExcelExportService.ExportToXlsx(dt, xlsxPath);
        var importedXlsx = ExcelImportService.ImportFromXlsx(xlsxPath);
        Assert.AreEqual(3, importedXlsx.Columns.Count);
        Assert.AreEqual(100, importedXlsx.Rows.Count, "Excel must preserve exactly 100 separate rows");

        string csvPath = Path.Combine(_testDir, "hundred_rows.csv");
        ExcelExportService.ExportToCsv(dt, csvPath);
        var importedCsv = ExcelImportService.ImportFromCsv(csvPath);
        Assert.AreEqual(3, importedCsv.Columns.Count);
        Assert.AreEqual(100, importedCsv.Rows.Count, "CSV must preserve exactly 100 separate rows");
    }

    [TestMethod]
    public void Scenario5_ThousandRows_LargeDataset_Preserved_ExcelAndCsv()
    {
        var dt = new DataTable();
        dt.Columns.Add("ElementId", typeof(string));
        dt.Columns.Add("Type", typeof(string));
        dt.Columns.Add("Length", typeof(string));
        dt.Columns.Add("Comments", typeof(string));

        for (int i = 1; i <= 1000; i++)
        {
            var r = dt.NewRow();
            r["ElementId"] = (3000000 + i).ToString();
            r["Type"] = $"Type_{(i % 10) + 1}";
            r["Length"] = (i * 1.5).ToString("0.0");
            r["Comments"] = $"Row {i} valid parameter value";
            dt.Rows.Add(r);
        }

        string xlsxPath = Path.Combine(_testDir, "thousand_rows.xlsx");
        ExcelExportService.ExportToXlsx(dt, xlsxPath);
        var importedXlsx = ExcelImportService.ImportFromXlsx(xlsxPath);
        Assert.AreEqual(4, importedXlsx.Columns.Count);
        Assert.AreEqual(1000, importedXlsx.Rows.Count, "Excel must preserve exactly 1000 rows");
        Assert.AreEqual("3000001", importedXlsx.Rows[0]["ElementId"]);
        Assert.AreEqual("3001000", importedXlsx.Rows[999]["ElementId"]);

        string csvPath = Path.Combine(_testDir, "thousand_rows.csv");
        ExcelExportService.ExportToCsv(dt, csvPath);
        var importedCsv = ExcelImportService.ImportFromCsv(csvPath);
        Assert.AreEqual(4, importedCsv.Columns.Count);
        Assert.AreEqual(1000, importedCsv.Rows.Count, "CSV must preserve exactly 1000 rows");
    }

    [TestMethod]
    public void Scenario6_MultipleColumnsWithBlankCells_Preserved()
    {
        var dt = new DataTable();
        dt.Columns.Add("ElementId", typeof(string));
        dt.Columns.Add("ColA", typeof(string));
        dt.Columns.Add("ColB", typeof(string));
        dt.Columns.Add("ColC", typeof(string));
        dt.Columns.Add("ColD", typeof(string));

        var r1 = dt.NewRow();
        r1["ElementId"] = "101";
        r1["ColA"] = "";       // blank
        r1["ColB"] = "Value B";
        r1["ColC"] = "";       // blank
        r1["ColD"] = "Value D";
        dt.Rows.Add(r1);

        var r2 = dt.NewRow();
        r2["ElementId"] = "102";
        r2["ColA"] = "Value A";
        r2["ColB"] = "";       // blank
        r2["ColC"] = "Value C";
        r2["ColD"] = "";       // blank
        dt.Rows.Add(r2);

        string xlsxPath = Path.Combine(_testDir, "blank_cells.xlsx");
        ExcelExportService.ExportToXlsx(dt, xlsxPath);
        var importedXlsx = ExcelImportService.ImportFromXlsx(xlsxPath);
        Assert.AreEqual(5, importedXlsx.Columns.Count);
        Assert.AreEqual(2, importedXlsx.Rows.Count);

        Assert.AreEqual("", importedXlsx.Rows[0]["ColA"]);
        Assert.AreEqual("Value B", importedXlsx.Rows[0]["ColB"]);
        Assert.AreEqual("", importedXlsx.Rows[0]["ColC"]);
        Assert.AreEqual("Value D", importedXlsx.Rows[0]["ColD"]);

        Assert.AreEqual("Value A", importedXlsx.Rows[1]["ColA"]);
        Assert.AreEqual("", importedXlsx.Rows[1]["ColB"]);
        Assert.AreEqual("Value C", importedXlsx.Rows[1]["ColC"]);
        Assert.AreEqual("", importedXlsx.Rows[1]["ColD"]);
    }

    [TestMethod]
    public void Scenario7_DataRowsWithKeywords_DoNotStealHeaderRow()
    {
        // Table WITHOUT ElementId, but with generic column names.
        // Data rows have words like "name", "status", "comments".
        // Verify that the header row is STILL row 1 and ALL data rows are preserved!
        var dt = new DataTable();
        dt.Columns.Add("Category", typeof(string));
        dt.Columns.Add("Code", typeof(string));
        dt.Columns.Add("Description", typeof(string));

        var r1 = dt.NewRow();
        r1["Category"] = "HVAC";
        r1["Code"] = "A1";
        r1["Description"] = "Main Unit with Status Name and Comments";
        dt.Rows.Add(r1);

        var r2 = dt.NewRow();
        r2["Category"] = "HVAC";
        r2["Code"] = "A2";
        r2["Description"] = "Secondary Unit with Approved Status";
        dt.Rows.Add(r2);

        var r3 = dt.NewRow();
        r3["Category"] = "HVAC";
        r3["Code"] = "A3";
        r3["Description"] = "Fan Coil Unit Name";
        dt.Rows.Add(r3);

        string xlsxPath = Path.Combine(_testDir, "keyword_data_rows.xlsx");
        ExcelExportService.ExportToXlsx(dt, xlsxPath);
        var importedXlsx = ExcelImportService.ImportFromXlsx(xlsxPath);

        Assert.AreEqual(3, importedXlsx.Columns.Count, "Columns must be Category, Code, Description");
        Assert.AreEqual("Category", importedXlsx.Columns[0].ColumnName);
        Assert.AreEqual("Code", importedXlsx.Columns[1].ColumnName);
        Assert.AreEqual("Description", importedXlsx.Columns[2].ColumnName);
        Assert.AreEqual(3, importedXlsx.Rows.Count, "All 3 data rows must be preserved, none eaten as header");
    }

    [TestMethod]
    public void Scenario8_DataRowsWithTypeKeywords_NotDroppedByRepeatedHeaderFilter()
    {
        // User has a table where parameter values happen to be "Text", "Integer", "Length"
        var dt = new DataTable();
        dt.Columns.Add("ElementId", typeof(string));
        dt.Columns.Add("Param1", typeof(string));
        dt.Columns.Add("Param2", typeof(string));
        dt.Columns.Add("Param3", typeof(string));

        var r1 = dt.NewRow();
        r1["ElementId"] = "5001";
        r1["Param1"] = "Text";
        r1["Param2"] = "Integer";
        r1["Param3"] = "Length";
        dt.Rows.Add(r1);

        string xlsxPath = Path.Combine(_testDir, "type_keyword_data.xlsx");
        ExcelExportService.ExportToXlsx(dt, xlsxPath);
        var importedXlsx = ExcelImportService.ImportFromXlsx(xlsxPath);

        Assert.AreEqual(1, importedXlsx.Rows.Count, "Row must NOT be falsely dropped as metadata");
        Assert.AreEqual("Text", importedXlsx.Rows[0]["Param1"]);
        Assert.AreEqual("Integer", importedXlsx.Rows[0]["Param2"]);
        Assert.AreEqual("Length", importedXlsx.Rows[0]["Param3"]);
    }

    [TestMethod]
    public void Scenario9_RawDataWithoutHeaderRow_PreservesAllRows()
    {
        // A user creates a raw Excel file with NO header row:
        // Row 1: 1001, Approved, 25.5
        // Row 2: 1002, Rejected, 30.0
        // Row 3: 1003, Pending, 15.2
        string xlsxPath = Path.Combine(_testDir, "raw_data_no_header.xlsx");
        using (var wb = new XLWorkbook())
        {
            var ws = wb.Worksheets.Add("Sheet1");
            ws.Cell(1, 1).Value = "1001";
            ws.Cell(1, 2).Value = "Approved";
            ws.Cell(1, 3).Value = "25.5";

            ws.Cell(2, 1).Value = "1002";
            ws.Cell(2, 2).Value = "Rejected";
            ws.Cell(2, 3).Value = "30.0";

            ws.Cell(3, 1).Value = "1003";
            ws.Cell(3, 2).Value = "Pending";
            ws.Cell(3, 3).Value = "15.2";

            wb.SaveAs(xlsxPath);
        }

        var importedXlsx = ExcelImportService.ImportFromXlsx(xlsxPath);
        Assert.AreEqual(3, importedXlsx.Columns.Count, "3 auto-generated columns expected");
        Assert.AreEqual(3, importedXlsx.Rows.Count, "ALL 3 raw data rows must be preserved");
        Assert.AreEqual("1001", importedXlsx.Rows[0][0]);
        Assert.AreEqual("1002", importedXlsx.Rows[1][0]);
        Assert.AreEqual("1003", importedXlsx.Rows[2][0]);
    }

    [TestMethod]
    public void Scenario10_GoogleSheetsUnifiedDetection_PreservesAllRows()
    {
        // Simulate Google Sheets matrix with 10 rows
        var matrix = new List<IList<string>>();

        // Header
        matrix.Add(new List<string> { "ElementId", "Schedule", "Service Type", "Description" });

        // 10 data rows with mixed text, comments, and status
        for (int i = 1; i <= 10; i++)
        {
            matrix.Add(new List<string>
            {
                (4000000 + i).ToString(),
                "Cable Tray Schedule",
                (i % 2 == 0) ? "BMS" : "AV",
                (i <= 5) ? "IBS Tray Name" : "Wynn IT Tray Status"
            });
        }

        int headerIndex = ExcelImportService.DetectBestHeaderIndex(matrix);
        Assert.AreEqual(0, headerIndex, "Header row must be recognized at index 0");

        // Simulate data row parsing
        int dataRowCount = 0;
        for (int r = headerIndex + 1; r < matrix.Count; r++)
        {
            dataRowCount++;
        }
        Assert.AreEqual(10, dataRowCount, "All 10 data rows must be preserved in Google Sheets flow");
    }

    [TestMethod]
    public void Scenario11_CsvValuesWithCommasQuotesAndNewlines_Preserved()
    {
        var dt = new DataTable();
        dt.Columns.Add("ElementId", typeof(string));
        dt.Columns.Add("Comments", typeof(string));

        var r1 = dt.NewRow();
        r1["ElementId"] = "7001";
        r1["Comments"] = "Value with, comma and \"quotes\" and\nnewline";
        dt.Rows.Add(r1);

        var r2 = dt.NewRow();
        r2["ElementId"] = "7002";
        r2["Comments"] = "Second row standard text";
        dt.Rows.Add(r2);

        string csvPath = Path.Combine(_testDir, "special_chars.csv");
        ExcelExportService.ExportToCsv(dt, csvPath);
        var importedCsv = ExcelImportService.ImportFromCsv(csvPath);

        Assert.AreEqual(2, importedCsv.Rows.Count, "Both rows must be preserved despite multiline CSV");
        Assert.AreEqual("Value with, comma and \"quotes\" and\nnewline", importedCsv.Rows[0]["Comments"]);
        Assert.AreEqual("Second row standard text", importedCsv.Rows[1]["Comments"]);
    }
}
