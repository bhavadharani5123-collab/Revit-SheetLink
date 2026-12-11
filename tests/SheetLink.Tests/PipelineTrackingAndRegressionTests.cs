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
[DoNotParallelize]
public class PipelineTrackingAndRegressionTests
{
    private string _testDir = null!;

    [TestInitialize]
    public void SetUp()
    {
        _testDir = Path.Combine(Path.GetTempPath(), "SheetLink_PipelineTests_" + Guid.NewGuid().ToString("N"));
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
    public void Regression_1Row_RepeatedParameterNames_And_BlankCells_Preserved()
    {
        // 1 row of data with repeated parameter names and blank cells
        var dt = new DataTable();
        dt.Columns.Add("ElementId", typeof(string));
        dt.Columns.Add("Comments", typeof(string));
        dt.Columns.Add("Comments_1", typeof(string));
        dt.Columns.Add("Mark", typeof(string));

        var row = dt.NewRow();
        row["ElementId"] = "500001";
        row["Comments"] = "Primary Note";
        row["Comments_1"] = string.Empty; // blank cell
        row["Mark"] = "M-01";
        dt.Rows.Add(row);

        // 1. Excel
        string xlsxPath = Path.Combine(_testDir, "test_1row.xlsx");
        ExcelExportService.ExportToXlsx(dt, xlsxPath);
        var importedXlsx = ExcelImportService.ImportFromXlsx(xlsxPath);

        Assert.AreEqual(1, importedXlsx.Rows.Count, "Excel must preserve exactly 1 row");
        Assert.AreEqual(4, importedXlsx.Columns.Count, "Excel must preserve 4 columns including repeated param");
        Assert.AreEqual("500001", importedXlsx.Rows[0]["ElementId"]);
        Assert.AreEqual("Primary Note", importedXlsx.Rows[0]["Comments"]);
        Assert.AreEqual(string.Empty, importedXlsx.Rows[0]["Comments_1"]);
        Assert.AreEqual("M-01", importedXlsx.Rows[0]["Mark"]);

        // Verify pipeline logger
        Assert.AreEqual("Excel", ImportPipelineLogger.LatestStats.SourceType);
        Assert.AreEqual(1, ImportPipelineLogger.LatestStats.ParsedRowCount);
        Assert.AreEqual(4, ImportPipelineLogger.LatestStats.ParsedColumnCount);

        // 2. CSV
        string csvPath = Path.Combine(_testDir, "test_1row.csv");
        ExcelExportService.ExportToCsv(dt, csvPath);
        var importedCsv = ExcelImportService.ImportFromCsv(csvPath);

        Assert.AreEqual(1, importedCsv.Rows.Count, "CSV must preserve exactly 1 row");
        Assert.AreEqual(4, importedCsv.Columns.Count, "CSV must preserve 4 columns including repeated param");
        Assert.AreEqual("500001", importedCsv.Rows[0]["ElementId"]);
        Assert.AreEqual("Primary Note", importedCsv.Rows[0]["Comments"]);
        Assert.AreEqual(string.Empty, importedCsv.Rows[0]["Comments_1"]);
        Assert.AreEqual("M-01", importedCsv.Rows[0]["Mark"]);

        Assert.AreEqual("CSV", ImportPipelineLogger.LatestStats.SourceType);
        Assert.AreEqual(1, ImportPipelineLogger.LatestStats.ParsedRowCount);
        Assert.AreEqual(4, ImportPipelineLogger.LatestStats.ParsedColumnCount);
    }

    [TestMethod]
    public void Regression_2Rows_SingleEditedParameterValue_Preserved()
    {
        // 2 rows where only a single parameter value on row 2 is edited
        var dt = new DataTable();
        dt.Columns.Add("ElementId", typeof(string));
        dt.Columns.Add("UniqueId", typeof(string));
        dt.Columns.Add("Comments", typeof(string));
        dt.Columns.Add("Status", typeof(string));

        var r1 = dt.NewRow();
        r1["ElementId"] = "600101";
        r1["UniqueId"] = "e101-guid";
        r1["Comments"] = "Initial Note";
        r1["Status"] = "Pending";
        dt.Rows.Add(r1);

        var r2 = dt.NewRow();
        r2["ElementId"] = "600102";
        r2["UniqueId"] = "e102-guid";
        r2["Comments"] = "Initial Note";
        r2["Status"] = "Approved"; // edited single parameter value
        dt.Rows.Add(r2);

        // Excel
        string xlsxPath = Path.Combine(_testDir, "test_2rows.xlsx");
        ExcelExportService.ExportToXlsx(dt, xlsxPath);
        var importedXlsx = ExcelImportService.ImportFromXlsx(xlsxPath);

        Assert.AreEqual(2, importedXlsx.Rows.Count, "Excel must preserve exactly 2 separate rows");
        Assert.AreEqual(4, importedXlsx.Columns.Count);
        Assert.AreEqual("600101", importedXlsx.Rows[0]["ElementId"]);
        Assert.AreEqual("Pending", importedXlsx.Rows[0]["Status"]);
        Assert.AreEqual("600102", importedXlsx.Rows[1]["ElementId"]);
        Assert.AreEqual("Approved", importedXlsx.Rows[1]["Status"]);
        Assert.AreEqual(2, ImportPipelineLogger.LatestStats.ParsedRowCount);

        // CSV
        string csvPath = Path.Combine(_testDir, "test_2rows.csv");
        ExcelExportService.ExportToCsv(dt, csvPath);
        var importedCsv = ExcelImportService.ImportFromCsv(csvPath);

        Assert.AreEqual(2, importedCsv.Rows.Count, "CSV must preserve exactly 2 separate rows");
        Assert.AreEqual("600101", importedCsv.Rows[0]["ElementId"]);
        Assert.AreEqual("Pending", importedCsv.Rows[0]["Status"]);
        Assert.AreEqual("600102", importedCsv.Rows[1]["ElementId"]);
        Assert.AreEqual("Approved", importedCsv.Rows[1]["Status"]);
        Assert.AreEqual(2, ImportPipelineLogger.LatestStats.ParsedRowCount);
    }

    [TestMethod]
    public void Regression_10Rows_PreservedWithMixedTypesAndBlanks()
    {
        var dt = new DataTable();
        dt.Columns.Add("ElementId", typeof(string));
        dt.Columns.Add("Category", typeof(string));
        dt.Columns.Add("Comments", typeof(string));
        dt.Columns.Add("Cost", typeof(string));

        for (int i = 1; i <= 10; i++)
        {
            var r = dt.NewRow();
            r["ElementId"] = (700000 + i).ToString();
            r["Category"] = "Doors";
            r["Comments"] = (i % 2 == 0) ? $"Comment {i}" : string.Empty; // alternating blanks
            r["Cost"] = (100.50 * i).ToString("F2");
            dt.Rows.Add(r);
        }

        string xlsxPath = Path.Combine(_testDir, "test_10rows.xlsx");
        ExcelExportService.ExportToXlsx(dt, xlsxPath);
        var importedXlsx = ExcelImportService.ImportFromXlsx(xlsxPath);

        Assert.AreEqual(10, importedXlsx.Rows.Count, "Excel must preserve all 10 rows");
        Assert.AreEqual(4, importedXlsx.Columns.Count);
        for (int i = 0; i < 10; i++)
        {
            Assert.AreEqual((700001 + i).ToString(), importedXlsx.Rows[i]["ElementId"]);
            if ((i + 1) % 2 == 0)
                Assert.AreEqual($"Comment {i + 1}", importedXlsx.Rows[i]["Comments"]);
            else
                Assert.AreEqual(string.Empty, importedXlsx.Rows[i]["Comments"]);
        }
        Assert.AreEqual(10, ImportPipelineLogger.LatestStats.ParsedRowCount);

        string csvPath = Path.Combine(_testDir, "test_10rows.csv");
        ExcelExportService.ExportToCsv(dt, csvPath);
        var importedCsv = ExcelImportService.ImportFromCsv(csvPath);

        Assert.AreEqual(10, importedCsv.Rows.Count, "CSV must preserve all 10 rows");
        Assert.AreEqual(4, importedCsv.Columns.Count);
        Assert.AreEqual(10, ImportPipelineLogger.LatestStats.ParsedRowCount);
    }

    [TestMethod]
    public void Regression_1000Rows_ScalablePreservation_ExcelAndCsv()
    {
        var dt = new DataTable();
        dt.Columns.Add("ElementId", typeof(string));
        dt.Columns.Add("UniqueId", typeof(string));
        dt.Columns.Add("Comments", typeof(string));
        dt.Columns.Add("System Type", typeof(string));
        dt.Columns.Add("Length", typeof(string));

        int totalCount = 1000;
        for (int i = 1; i <= totalCount; i++)
        {
            var r = dt.NewRow();
            r["ElementId"] = (1000000 + i).ToString();
            r["UniqueId"] = $"uid-{i:D6}";
            r["Comments"] = (i == 500) ? "Single edited value on row 500" : $"Row {i} Data";
            r["System Type"] = (i % 3 == 0) ? "Supply" : (i % 3 == 1) ? "Return" : "Exhaust";
            r["Length"] = (i * 2.5).ToString("F1");
            dt.Rows.Add(r);
        }

        // Excel
        string xlsxPath = Path.Combine(_testDir, "test_1000rows.xlsx");
        ExcelExportService.ExportToXlsx(dt, xlsxPath);
        var importedXlsx = ExcelImportService.ImportFromXlsx(xlsxPath);

        Assert.AreEqual(1000, importedXlsx.Rows.Count, "Excel must preserve all 1000 rows without truncation");
        Assert.AreEqual(5, importedXlsx.Columns.Count);
        Assert.AreEqual("Single edited value on row 500", importedXlsx.Rows[499]["Comments"]);
        Assert.AreEqual(1000, ImportPipelineLogger.LatestStats.ParsedRowCount);

        // CSV
        string csvPath = Path.Combine(_testDir, "test_1000rows.csv");
        ExcelExportService.ExportToCsv(dt, csvPath);
        var importedCsv = ExcelImportService.ImportFromCsv(csvPath);

        Assert.AreEqual(1000, importedCsv.Rows.Count, "CSV must preserve all 1000 rows without truncation");
        Assert.AreEqual(5, importedCsv.Columns.Count);
        Assert.AreEqual("Single edited value on row 500", importedCsv.Rows[499]["Comments"]);
        Assert.AreEqual(1000, ImportPipelineLogger.LatestStats.ParsedRowCount);
    }

    [TestMethod]
    public void Regression_ExcelTable_RowsAppendedBeneathTable_Preserved()
    {
        // Bug reproduction: Excel file contains an IXLTable covering only row 1-2.
        // The user then enters 10 rows below it (rows 3-12) without extending the Table.
        // The old code did: endRow = table.RangeAddress.LastAddress.RowNumber (cutting off data).
        // The fixed code must take Math.Max(totalLastRow, table.LastAddress.RowNumber).

        string xlsxPath = Path.Combine(_testDir, "table_with_appended_rows.xlsx");
        using (var wb = new XLWorkbook())
        {
            var ws = wb.Worksheets.Add("Data");
            // Headers
            ws.Cell(1, 1).Value = "ElementId";
            ws.Cell(1, 2).Value = "Comments";

            // Row 1 of table
            ws.Cell(2, 1).Value = "1001";
            ws.Cell(2, 2).Value = "First Table Row";

            // Create explicit table covering only rows 1-2
            var range = ws.Range(1, 1, 2, 2);
            range.CreateTable("TestTable");

            // User manually appends rows 3 to 12 beneath the table
            for (int r = 3; r <= 12; r++)
            {
                ws.Cell(r, 1).Value = (1000 + r - 1).ToString();
                ws.Cell(r, 2).Value = $"Appended Row {r - 2}";
            }

            wb.SaveAs(xlsxPath);
        }

        var imported = ExcelImportService.ImportFromXlsx(xlsxPath);

        Assert.AreEqual(11, imported.Rows.Count, "Must preserve the table row AND all appended rows (11 total)");
        Assert.AreEqual("First Table Row", imported.Rows[0]["Comments"]);
        Assert.AreEqual("Appended Row 10", imported.Rows[10]["Comments"]);
        Assert.AreEqual(11, ImportPipelineLogger.LatestStats.ParsedRowCount);
    }

    [TestMethod]
    public void Regression_PipelineLogger_TracksAllFiveStagesAccurately()
    {
        // Test Stage 1 to 5 tracking
        ImportPipelineLogger.RecordSourceRead("Excel", "test.xlsx", 101, 5);
        Assert.AreEqual("Excel", ImportPipelineLogger.LatestStats.SourceType);
        Assert.AreEqual(101, ImportPipelineLogger.LatestStats.PhysicalSourceRowCount);
        Assert.AreEqual(5, ImportPipelineLogger.LatestStats.PhysicalSourceColumnCount);

        ImportPipelineLogger.RecordParsing(1, 100, 5);
        Assert.AreEqual(1, ImportPipelineLogger.LatestStats.DetectedHeaderIndex);
        Assert.AreEqual(100, ImportPipelineLogger.LatestStats.ParsedRowCount);
        Assert.AreEqual(5, ImportPipelineLogger.LatestStats.ParsedColumnCount);

        ImportPipelineLogger.RecordUiBinding(100, 5);
        Assert.AreEqual(100, ImportPipelineLogger.LatestStats.UiBoundRowCount);
        Assert.AreEqual(5, ImportPipelineLogger.LatestStats.UiBoundColumnCount);

        ImportPipelineLogger.RecordMapping(3, 1, 1);
        Assert.AreEqual(3, ImportPipelineLogger.LatestStats.MappedColumnsCount);
        Assert.AreEqual(1, ImportPipelineLogger.LatestStats.UnmappedColumnsCount);
        Assert.AreEqual(1, ImportPipelineLogger.LatestStats.ReadOnlyColumnsCount);

        ImportPipelineLogger.RecordUpdate(100, 100, 300, 250, 0);
        Assert.AreEqual(100, ImportPipelineLogger.LatestStats.ProcessedRecordCount);
        Assert.AreEqual(100, ImportPipelineLogger.LatestStats.ElementsMatchedCount);
        Assert.AreEqual(300, ImportPipelineLogger.LatestStats.ParametersExaminedCount);
        Assert.AreEqual(250, ImportPipelineLogger.LatestStats.ParametersUpdatedCount);
        Assert.AreEqual(0, ImportPipelineLogger.LatestStats.ParametersFailedCount);

        string summary = ImportPipelineLogger.LatestStats.ToString();
        StringAssert.Contains(summary, "Source: 101R x 5C");
        StringAssert.Contains(summary, "Parsed: 100R x 5C");
        StringAssert.Contains(summary, "UI Bound: 100R x 5C");
        StringAssert.Contains(summary, "Mapped: 3 cols");
        StringAssert.Contains(summary, "Updated: 100 elements, 250 params");
    }
}
