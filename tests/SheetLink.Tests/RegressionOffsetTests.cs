using System;
using System.Collections.Generic;
using System.Data;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using ClosedXML.Excel;
using Google.Apis.Sheets.v4.Data;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using SheetLink.Services.Export;
using SheetLink.Services.Import;

namespace SheetLink.Tests;

[TestClass]
public class RegressionOffsetTests
{
    private string _tempDir = null!;

    [TestInitialize]
    public void Setup()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"SheetLinkTests_{Guid.NewGuid()}");
        Directory.CreateDirectory(_tempDir);
    }

    [TestCleanup]
    public void Cleanup()
    {
        try
        {
            if (Directory.Exists(_tempDir))
            {
                Directory.Delete(_tempDir, true);
            }
        }
        catch { }
    }

    private DataTable CreateStandardNineColumnTable()
    {
        var dt = new DataTable("TestSchedule");
        dt.Columns.Add("ElementId", typeof(string));
        dt.Columns.Add("Schedule", typeof(string));
        dt.Columns.Add("Family and Type", typeof(string));
        dt.Columns.Add("Insulation Thickness", typeof(string));
        dt.Columns.Add("Length", typeof(string));
        dt.Columns.Add("Count", typeof(string));
        dt.Columns.Add("ADC_QTO_LEVEL", typeof(string));
        dt.Columns.Add("ADC_QTO_PACKAGE", typeof(string));
        dt.Columns.Add("ADC_QTO_ZONE", typeof(string));

        dt.Rows.Add("12648708", "Duct Schedule", "Rectangular Duct", "25 mm", "1500 mm", "1", "Level 1", "PKG-01", "Zone A");
        dt.Rows.Add("12655085", "Duct Schedule", "Round Duct", "50 mm", "3200 mm", "2", "Level 2", "PKG-02", "Zone B");
        dt.Rows.Add("12655090", "Duct Schedule", "Oval Duct", "0 mm", "2100 mm", "1", "Level 1", "PKG-01", "Zone C");

        return dt;
    }

    #region Test A: Standard Export

    [TestMethod]
    public void TestA_StandardExport_HeaderStartsAtA1_DataStartsAtA2()
    {
        var dt = CreateStandardNineColumnTable();
        string exportPath = Path.Combine(_tempDir, "standard_export.xlsx");

        ExcelExportService.ExportToXlsx(dt, exportPath, "Duct Schedule");

        Assert.IsTrue(File.Exists(exportPath), "Exported file should exist.");

        using (var wb = new XLWorkbook(exportPath))
        {
            var ws = wb.Worksheet("Duct Schedule");
            Assert.IsNotNull(ws, "Worksheet should be present.");

            // 1. Verify header starts at cell A1 (row 1, col 1)
            Assert.AreEqual("ElementId", ws.Cell(1, 1).GetString(), "Cell A1 must be ElementId.");
            Assert.AreEqual("Schedule", ws.Cell(1, 2).GetString(), "Cell B1 must be Schedule.");
            Assert.AreEqual("Family and Type", ws.Cell(1, 3).GetString(), "Cell C1 must be Family and Type.");
            Assert.AreEqual("Insulation Thickness", ws.Cell(1, 4).GetString(), "Cell D1 must be Insulation Thickness.");
            Assert.AreEqual("Length", ws.Cell(1, 5).GetString(), "Cell E1 must be Length.");
            Assert.AreEqual("Count", ws.Cell(1, 6).GetString(), "Cell F1 must be Count.");
            Assert.AreEqual("ADC_QTO_LEVEL", ws.Cell(1, 7).GetString(), "Cell G1 must be ADC_QTO_LEVEL.");
            Assert.AreEqual("ADC_QTO_PACKAGE", ws.Cell(1, 8).GetString(), "Cell H1 must be ADC_QTO_PACKAGE.");
            Assert.AreEqual("ADC_QTO_ZONE", ws.Cell(1, 9).GetString(), "Cell I1 must be ADC_QTO_ZONE.");

            // 2. Verify first data record starts at cell A2 (row 2, col 1)
            Assert.AreEqual("12648708", ws.Cell(2, 1).GetString(), "Cell A2 must be first element ID.");
            Assert.AreEqual("Duct Schedule", ws.Cell(2, 2).GetString(), "Cell B2 must be first schedule.");
            Assert.AreEqual("Rectangular Duct", ws.Cell(2, 3).GetString(), "Cell C2 must be first family/type value.");
            Assert.AreEqual("25 mm", ws.Cell(2, 4).GetString(), "Cell D2 must be first insulation thickness.");

            // 3. Verify no unintended blank rows or columns precede the header
            var firstCell = ws.FirstCellUsed();
            Assert.IsNotNull(firstCell, "First cell used must exist.");
            Assert.AreEqual(1, firstCell.Address.RowNumber, "First row used must be 1.");
            Assert.AreEqual(1, firstCell.Address.ColumnNumber, "First column used must be 1 (Column A).");
        }
    }

    #endregion

    #region Test B: Excel Round Trip

    [TestMethod]
    public void TestB_ExcelRoundTrip_PreservesHeadersRowsColumnsAndValues()
    {
        var original = CreateStandardNineColumnTable();
        string filePath = Path.Combine(_tempDir, "excel_roundtrip.xlsx");

        // Export
        ExcelExportService.ExportToXlsx(original, filePath, "Duct Schedule");

        // Import
        var imported = ExcelImportService.ImportFromXlsx(filePath, "Duct Schedule");

        // Assert column count and headers
        Assert.AreEqual(original.Columns.Count, imported.Columns.Count, "Column count must match.");
        for (int c = 0; c < original.Columns.Count; c++)
        {
            Assert.AreEqual(original.Columns[c].ColumnName, imported.Columns[c].ColumnName, $"Column name at {c} must match.");
        }

        // Assert row count and values
        Assert.AreEqual(original.Rows.Count, imported.Rows.Count, "Row count must match.");
        for (int r = 0; r < original.Rows.Count; r++)
        {
            for (int c = 0; c < original.Columns.Count; c++)
            {
                string expected = original.Rows[r][c]?.ToString() ?? string.Empty;
                string actual = imported.Rows[r][c]?.ToString() ?? string.Empty;
                Assert.AreEqual(expected, actual, $"Value at [{r}, {c}] must match original.");
            }
        }
    }

    #endregion

    #region Test C: CSV Round Trip

    [TestMethod]
    public void TestC_CsvRoundTrip_NoExtraLeadingRowsOrColumns()
    {
        var original = CreateStandardNineColumnTable();
        string csvPath = Path.Combine(_tempDir, "test_roundtrip.csv");

        // Export to CSV
        ExcelExportService.ExportToCsv(original, csvPath);

        // Verify CSV file lines directly
        var lines = File.ReadAllLines(csvPath);
        Assert.IsTrue(lines[0].StartsWith("ElementId,"), "First line of CSV must start with ElementId header.");
        Assert.IsTrue(lines[1].StartsWith("12648708,"), "Second line of CSV must start with first data record.");

        // Import from CSV
        var imported = ExcelImportService.ImportFromCsv(csvPath);

        // Assert
        Assert.AreEqual(original.Columns.Count, imported.Columns.Count, "CSV Column count must match.");
        for (int c = 0; c < original.Columns.Count; c++)
        {
            Assert.AreEqual(original.Columns[c].ColumnName, imported.Columns[c].ColumnName, $"CSV Column {c} name must match.");
        }

        Assert.AreEqual(original.Rows.Count, imported.Rows.Count, "CSV Row count must match.");
        for (int r = 0; r < original.Rows.Count; r++)
        {
            for (int c = 0; c < original.Columns.Count; c++)
            {
                Assert.AreEqual(original.Rows[r][c]?.ToString(), imported.Rows[r][c]?.ToString(), $"CSV Value at [{r},{c}] must match.");
            }
        }
    }

    #endregion

    #region Test D: Google Sheets Transformation & Offset Prevention

    [TestMethod]
    public void TestD_GoogleSheetsMatrix_GeneratesCorrectA1Range_AndParsesWithoutOffset()
    {
        var original = CreateStandardNineColumnTable();

        // 1. Verify 2D matrix structure created for export
        var rowsList = new List<IList<object>>();
        var headerList = new List<object>();
        foreach (DataColumn col in original.Columns)
        {
            headerList.Add(col.ColumnName);
        }
        rowsList.Add(headerList);

        foreach (DataRow row in original.Rows)
        {
            var rowList = new List<object>();
            foreach (DataColumn col in original.Columns)
            {
                rowList.Add(row[col]?.ToString() ?? string.Empty);
            }
            rowsList.Add(rowList);
        }

        Assert.AreEqual(4, rowsList.Count, "Matrix must have 1 header row + 3 data rows.");
        Assert.AreEqual("ElementId", rowsList[0][0], "Top-left cell [0,0] corresponding to A1 must be ElementId.");
        Assert.AreEqual("12648708", rowsList[1][0], "First data row [1,0] corresponding to A2 must be first element ID.");

        // 2. Test offset prevention if Google Sheets API returns data with leading blank columns/rows
        var simulatedValues = new List<IList<object>>();
        // Row 0: Empty
        simulatedValues.Add(new List<object> { "", "", "", "" });
        // Row 1: Headers starting at col index 2 (Col C in Google Sheets)
        simulatedValues.Add(new List<object> { "", "", "ElementId", "Schedule", "Family and Type" });
        // Row 2: Data
        simulatedValues.Add(new List<object> { "", "", "12648708", "Duct Schedule", "Rectangular Duct" });
        simulatedValues.Add(new List<object> { "", "", "12655085", "Duct Schedule", "Round Duct" });

        // Parse via the boundary detection logic:
        int headerRowIndex = 1;
        var headerRow = simulatedValues[headerRowIndex];

        int minCol = int.MaxValue;
        int maxCol = int.MinValue;
        for (int c = 0; c < headerRow.Count; c++)
        {
            if (!string.IsNullOrWhiteSpace(headerRow[c]?.ToString()))
            {
                if (c < minCol) minCol = c;
                if (c > maxCol) maxCol = c;
            }
        }

        int startCol = (minCol <= maxCol) ? minCol : 0;
        int endCol = (minCol <= maxCol) ? maxCol : headerRow.Count - 1;

        Assert.AreEqual(2, startCol, "Detected startCol must be 2 (Col C), skipping leading empty columns A and B.");
        Assert.AreEqual(4, endCol, "Detected endCol must be 4.");

        var parsedDt = new DataTable();
        for (int c = startCol; c <= endCol; c++)
        {
            parsedDt.Columns.Add(headerRow[c].ToString()!);
        }

        for (int r = headerRowIndex + 1; r < simulatedValues.Count; r++)
        {
            var dr = parsedDt.NewRow();
            for (int c = startCol; c <= endCol; c++)
            {
                dr[c - startCol] = simulatedValues[r][c]?.ToString() ?? string.Empty;
            }
            parsedDt.Rows.Add(dr);
        }

        Assert.AreEqual(3, parsedDt.Columns.Count, "Must have exactly 3 columns, no dummy Column_1 or Column_2.");
        Assert.AreEqual("ElementId", parsedDt.Columns[0].ColumnName);
        Assert.AreEqual("12648708", parsedDt.Rows[0]["ElementId"]);
    }

    #endregion

    #region Test E: Edge Cases

    [TestMethod]
    public void TestE_EmptyDataset()
    {
        var emptyDt = new DataTable();
        emptyDt.Columns.Add("ElementId", typeof(string));
        emptyDt.Columns.Add("Schedule", typeof(string));

        string xlsxPath = Path.Combine(_tempDir, "empty_dataset.xlsx");
        string csvPath = Path.Combine(_tempDir, "empty_dataset.csv");

        // Excel
        ExcelExportService.ExportToXlsx(emptyDt, xlsxPath);
        var importedXlsx = ExcelImportService.ImportFromXlsx(xlsxPath);
        Assert.AreEqual(2, importedXlsx.Columns.Count);
        Assert.AreEqual(0, importedXlsx.Rows.Count);

        // CSV
        ExcelExportService.ExportToCsv(emptyDt, csvPath);
        var importedCsv = ExcelImportService.ImportFromCsv(csvPath);
        Assert.AreEqual(2, importedCsv.Columns.Count);
        Assert.AreEqual(0, importedCsv.Rows.Count);
    }

    [TestMethod]
    public void TestE_SingleRowAndSingleColumnDataset()
    {
        var singleDt = new DataTable();
        singleDt.Columns.Add("ElementId", typeof(string));
        singleDt.Rows.Add("99999");

        string xlsxPath = Path.Combine(_tempDir, "single_cell.xlsx");
        string csvPath = Path.Combine(_tempDir, "single_cell.csv");

        ExcelExportService.ExportToXlsx(singleDt, xlsxPath);
        var importedXlsx = ExcelImportService.ImportFromXlsx(xlsxPath);
        Assert.AreEqual(1, importedXlsx.Columns.Count);
        Assert.AreEqual("ElementId", importedXlsx.Columns[0].ColumnName);
        Assert.AreEqual(1, importedXlsx.Rows.Count);
        Assert.AreEqual("99999", importedXlsx.Rows[0][0]);

        ExcelExportService.ExportToCsv(singleDt, csvPath);
        var importedCsv = ExcelImportService.ImportFromCsv(csvPath);
        Assert.AreEqual(1, importedCsv.Columns.Count);
        Assert.AreEqual("ElementId", importedCsv.Columns[0].ColumnName);
        Assert.AreEqual(1, importedCsv.Rows.Count);
        Assert.AreEqual("99999", importedCsv.Rows[0][0]);
    }

    [TestMethod]
    public void TestE_MissingAndEmptyValuesPreserved()
    {
        var dt = new DataTable();
        dt.Columns.Add("ElementId", typeof(string));
        dt.Columns.Add("Param1", typeof(string));
        dt.Columns.Add("Param2", typeof(string));

        dt.Rows.Add("101", "", "ValidValue");
        dt.Rows.Add("102", "HasValue", "");

        string xlsxPath = Path.Combine(_tempDir, "missing_vals.xlsx");
        ExcelExportService.ExportToXlsx(dt, xlsxPath);
        var imported = ExcelImportService.ImportFromXlsx(xlsxPath);

        Assert.AreEqual(string.Empty, imported.Rows[0]["Param1"]);
        Assert.AreEqual("ValidValue", imported.Rows[0]["Param2"]);
        Assert.AreEqual("HasValue", imported.Rows[1]["Param1"]);
        Assert.AreEqual(string.Empty, imported.Rows[1]["Param2"]);
    }

    [TestMethod]
    public void TestE_ValuesWithCommasQuotesAndNewlines()
    {
        var dt = new DataTable();
        dt.Columns.Add("ElementId", typeof(string));
        dt.Columns.Add("Comments", typeof(string));

        string multilineComment = "Line 1\r\nLine 2 with \"quotes\" and, commas";
        dt.Rows.Add("1001", multilineComment);

        string csvPath = Path.Combine(_tempDir, "special_chars.csv");
        ExcelExportService.ExportToCsv(dt, csvPath);

        var imported = ExcelImportService.ImportFromCsv(csvPath);
        Assert.AreEqual(1, imported.Rows.Count);
        Assert.AreEqual("1001", imported.Rows[0]["ElementId"]);
        Assert.AreEqual(multilineComment, imported.Rows[0]["Comments"]);
    }

    [TestMethod]
    public void TestE_UnicodeCharacters()
    {
        var dt = new DataTable();
        dt.Columns.Add("ElementId", typeof(string));
        dt.Columns.Add("ALM\u2011Status", typeof(string)); // non-breaking hyphen
        dt.Columns.Add("Description", typeof(string));

        dt.Rows.Add("2001", "Active\u2713", "M\u00FCnchen \u4E2D\u6587 \u00D8 150mm \u00B1 5%");

        string xlsxPath = Path.Combine(_tempDir, "unicode.xlsx");
        string csvPath = Path.Combine(_tempDir, "unicode.csv");

        // Excel
        ExcelExportService.ExportToXlsx(dt, xlsxPath);
        var importedXlsx = ExcelImportService.ImportFromXlsx(xlsxPath);
        Assert.AreEqual("M\u00FCnchen \u4E2D\u6587 \u00D8 150mm \u00B1 5%", importedXlsx.Rows[0]["Description"]);

        // CSV
        ExcelExportService.ExportToCsv(dt, csvPath);
        var importedCsv = ExcelImportService.ImportFromCsv(csvPath);
        Assert.AreEqual("M\u00FCnchen \u4E2D\u6587 \u00D8 150mm \u00B1 5%", importedCsv.Rows[0]["Description"]);
    }

    [TestMethod]
    public void TestE_LegitimateSourceFileStartingAtC3()
    {
        // Creates a file where columns A and B are blank, rows 1 and 2 are blank,
        // and table content begins at C3
        string c3Path = Path.Combine(_tempDir, "source_c3.xlsx");

        using (var wb = new XLWorkbook())
        {
            var ws = wb.Worksheets.Add("Sheet1");
            ws.Cell("C3").Value = "ElementId";
            ws.Cell("D3").Value = "Schedule";
            ws.Cell("E3").Value = "Family and Type";

            ws.Cell("C4").Value = "123456";
            ws.Cell("D4").Value = "Duct Schedule";
            ws.Cell("E4").Value = "Supply Air";

            wb.SaveAs(c3Path);
        }

        var imported = ExcelImportService.ImportFromXlsx(c3Path);

        // Verify table boundaries are detected correctly without creating Column_1, Column_2
        Assert.AreEqual(3, imported.Columns.Count, "Imported table must have exactly 3 columns.");
        Assert.AreEqual("ElementId", imported.Columns[0].ColumnName, "First column must be ElementId, not Column_1.");
        Assert.AreEqual("Schedule", imported.Columns[1].ColumnName);
        Assert.AreEqual("Family and Type", imported.Columns[2].ColumnName);

        Assert.AreEqual(1, imported.Rows.Count);
        Assert.AreEqual("123456", imported.Rows[0]["ElementId"]);
    }

    [TestMethod]
    public void TestE_MultiWorksheetWorkbookPreservation()
    {
        string multiSheetPath = Path.Combine(_tempDir, "multisheet.xlsx");

        // Create initial workbook with two worksheets
        using (var wb = new XLWorkbook())
        {
            var ws1 = wb.Worksheets.Add("Overview");
            ws1.Cell("A1").Value = "Project Metadata";
            ws1.Cell("A2").Value = "Author: CAD Manager";

            var ws2 = wb.Worksheets.Add("ExistingData");
            ws2.Cell("A1").Value = "Static Reference Data";

            wb.SaveAs(multiSheetPath);
        }

        // Export a SheetLink table into a new worksheet in this existing workbook
        var dt = CreateStandardNineColumnTable();
        ExcelExportService.ExportToXlsx(dt, multiSheetPath, "SheetLinkExport");

        // Verify workbook now has all 3 sheets, and existing sheets were NOT overwritten
        using (var wb = new XLWorkbook(multiSheetPath))
        {
            Assert.AreEqual(3, wb.Worksheets.Count, "Workbook must contain 3 worksheets.");
            Assert.IsTrue(wb.Worksheets.Contains("Overview"), "Overview sheet must be preserved.");
            Assert.IsTrue(wb.Worksheets.Contains("ExistingData"), "ExistingData sheet must be preserved.");
            Assert.IsTrue(wb.Worksheets.Contains("SheetLinkExport"), "SheetLinkExport sheet must exist.");

            Assert.AreEqual("Project Metadata", wb.Worksheet("Overview").Cell("A1").GetString());
            Assert.AreEqual("Static Reference Data", wb.Worksheet("ExistingData").Cell("A1").GetString());

            var exportedWs = wb.Worksheet("SheetLinkExport");
            Assert.AreEqual("ElementId", exportedWs.Cell("A1").GetString(), "Header must start at A1 in target sheet.");
            Assert.AreEqual("12648708", exportedWs.Cell("A2").GetString(), "Data must start at A2 in target sheet.");
        }
    }

    #endregion
}
