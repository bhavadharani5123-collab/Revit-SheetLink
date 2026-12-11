using System;
using System.Collections.Generic;
using System.Data;
using System.IO;
using System.Linq;
using System.Text;
using ClosedXML.Excel;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using SheetLink.Services.Export;
using SheetLink.Services.Import;

namespace SheetLink.Tests;

/// <summary>
///     Regression tests for the import correctness fixes.
///     Verifies that legitimate data rows are never silently dropped,
///     column order is preserved, blank cells are preserved, and
///     edited cells map to exactly the correct row and column after import.
/// </summary>
[TestClass]
public class ImportMappingCorrectnessTests
{
    private string _tempDir = null!;

    [TestInitialize]
    public void Setup()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"SheetLinkMappingTests_{Guid.NewGuid()}");
        Directory.CreateDirectory(_tempDir);
    }

    [TestCleanup]
    public void Cleanup()
    {
        try { if (Directory.Exists(_tempDir)) Directory.Delete(_tempDir, true); } catch { }
    }

    // ── IsRepeatedHeaderOrMetadataRow correctness ──────────────────────

    [TestMethod]
    public void IsRepeatedHeaderRow_TrueRepeatedHeaderRow_IsDetected()
    {
        var headers = new List<string> { "ElementId", "Schedule", "Family and Type", "Comments" };
        var repeatedRow = new List<string> { "ElementId", "Schedule", "Family and Type", "Comments" };
        Assert.IsTrue(ExcelImportService.IsRepeatedHeaderOrMetadataRow(repeatedRow, headers),
            "A row that contains its own header names must be detected as a repeated header row.");
    }

    [TestMethod]
    public void IsRepeatedHeaderRow_DataRowWithNumericId_IsNotDropped()
    {
        var headers = new List<string> { "ElementId", "Schedule", "Family and Type", "Length" };
        var dataRow = new List<string> { "12648708", "Duct Schedule", "Rectangular Duct", "1500 mm" };
        Assert.IsFalse(ExcelImportService.IsRepeatedHeaderOrMetadataRow(dataRow, headers),
            "A data row with a numeric ElementId must not be identified as a repeated header row.");
    }

    [TestMethod]
    public void IsRepeatedHeaderRow_DataRowWith2of5MatchingHeaders_IsNotDropped()
    {
        // Old bug: 2/5 = 40% >= old 40% threshold triggered deletion. Fixed: threshold is now 80%.
        var headers = new List<string> { "ElementId", "Schedule", "Family and Type", "Comments", "Zone" };
        var dataRow = new List<string> { "12345", "Schedule", "Supply Air Rectangular Duct", "Comments", "Zone A" };
        Assert.IsFalse(ExcelImportService.IsRepeatedHeaderOrMetadataRow(dataRow, headers),
            "A data row where 2/5 cells match their column header names (40%) must NOT be dropped.");
    }

    [TestMethod]
    public void IsRepeatedHeaderRow_AllTypeKeywordsNoNumeric_IsDropped()
    {
        var headers = new List<string> { "ElementId", "Param1", "Param2", "Param3" };
        var typeRow = new List<string> { "Text", "Integer", "Double", "Length" };
        Assert.IsTrue(ExcelImportService.IsRepeatedHeaderOrMetadataRow(typeRow, headers),
            "A row where all cells are Revit type-keyword names (Text, Integer, Double, Length) should be dropped.");
    }

    [TestMethod]
    public void IsRepeatedHeaderRow_TypeKeywordsButWithNumericCell_IsNotDropped()
    {
        var headers = new List<string> { "ElementId", "Param1", "Param2", "Param3" };
        var mixedRow = new List<string> { "12345", "Integer", "Double", "Length" };
        Assert.IsFalse(ExcelImportService.IsRepeatedHeaderOrMetadataRow(mixedRow, headers),
            "A row containing a numeric value in ElementId must not be dropped even if other cells are type keywords.");
    }

    // ── Full round-trip: rows and columns stay in original positions ───

    [TestMethod]
    public void ExcelRoundTrip_AllRowsPreserved_NoFalsePositiveDrops()
    {
        var original = new DataTable();
        original.Columns.Add("ElementId");
        original.Columns.Add("Schedule");
        original.Columns.Add("Family and Type");
        original.Columns.Add("Comments");
        original.Columns.Add("ADC_QTO_LEVEL");

        original.Rows.Add("12648708", "Duct Schedule",  "Rectangular Duct", "Review needed", "Level 1");
        original.Rows.Add("12655085", "Duct Schedule",  "Round Duct",       "Comments",      "Level 2");  // Comments==header: OLD BUG dropped this
        original.Rows.Add("12655090", "Duct Schedule",  "Oval Duct",        "Approved",      "Level 1");
        original.Rows.Add("12655091", "Pipe Schedule",  "Supply Air",       "",              "Level 3");  // blank cell
        original.Rows.Add("12655092", "Schedule",       "Oval Duct",        "Comments",      "Level 2");  // 2/5 match: OLD BUG dropped this

        string xlsxPath = Path.Combine(_tempDir, "fullroundtrip.xlsx");
        ExcelExportService.ExportToXlsx(original, xlsxPath, "TestSheet");
        var imported = ExcelImportService.ImportFromXlsx(xlsxPath, "TestSheet");

        Assert.AreEqual(original.Rows.Count, imported.Rows.Count,
            $"All {original.Rows.Count} rows must be preserved. Got {imported.Rows.Count}.");

        for (int r = 0; r < original.Rows.Count; r++)
        {
            for (int c = 0; c < original.Columns.Count; c++)
            {
                string expected = original.Rows[r][c]?.ToString() ?? string.Empty;
                string actual   = imported.Rows[r][c]?.ToString() ?? string.Empty;
                Assert.AreEqual(expected, actual,
                    $"Value mismatch at row {r}, col {c} ('{original.Columns[c].ColumnName}'): expected '{expected}', got '{actual}'.");
            }
        }
    }

    [TestMethod]
    public void CsvRoundTrip_AllRowsPreserved_CorrectPositions()
    {
        var original = new DataTable();
        original.Columns.Add("ElementId");
        original.Columns.Add("Schedule");
        original.Columns.Add("Comments");

        original.Rows.Add("101", "Duct Schedule", "Comments");
        original.Rows.Add("102", "Pipe Schedule", "OK");
        original.Rows.Add("103", "HVAC Schedule", "Pending");

        string csvPath = Path.Combine(_tempDir, "roundtrip.csv");
        ExcelExportService.ExportToCsv(original, csvPath);
        var imported = ExcelImportService.ImportFromCsv(csvPath);

        Assert.AreEqual(original.Rows.Count, imported.Rows.Count, "All rows must survive CSV round-trip.");
        for (int r = 0; r < original.Rows.Count; r++)
        {
            for (int c = 0; c < original.Columns.Count; c++)
            {
                Assert.AreEqual(original.Rows[r][c]?.ToString(), imported.Rows[r][c]?.ToString(),
                    $"CSV mismatch at [{r},{c}].");
            }
        }
    }

    [TestMethod]
    public void Import_BlankCellsPreserved_NotShiftedOrDropped()
    {
        var original = new DataTable();
        original.Columns.Add("ElementId");
        original.Columns.Add("Param1");
        original.Columns.Add("Param2");
        original.Columns.Add("Param3");

        original.Rows.Add("1001", "Value A", "",        "Value C");
        original.Rows.Add("1002", "",        "Value B",  "");
        original.Rows.Add("1003", "Value A", "Value B",  "Value C");

        string xlsxPath = Path.Combine(_tempDir, "blankcells.xlsx");
        ExcelExportService.ExportToXlsx(original, xlsxPath);
        var imported = ExcelImportService.ImportFromXlsx(xlsxPath);

        Assert.AreEqual(3, imported.Rows.Count, "All 3 rows must be present.");
        Assert.AreEqual("Value A", imported.Rows[0]["Param1"]);
        Assert.AreEqual(string.Empty, imported.Rows[0]["Param2"]?.ToString() ?? string.Empty, "Blank Param2 must be preserved as empty.");
        Assert.AreEqual("Value C",  imported.Rows[0]["Param3"]);
        Assert.AreEqual(string.Empty, imported.Rows[1]["Param1"]?.ToString() ?? string.Empty);
        Assert.AreEqual("Value B",  imported.Rows[1]["Param2"]);
        Assert.AreEqual(string.Empty, imported.Rows[1]["Param3"]?.ToString() ?? string.Empty);
    }

    [TestMethod]
    public void Import_ColumnOrderIsPreserved()
    {
        var original = new DataTable();
        original.Columns.Add("ElementId");
        original.Columns.Add("UniqueId");
        original.Columns.Add("Category");
        original.Columns.Add("Param_Alpha");
        original.Columns.Add("Param_Beta");
        original.Columns.Add("Param_Gamma");

        original.Rows.Add("5001", "uid-abc", "Walls", "Alpha1", "Beta1", "Gamma1");
        original.Rows.Add("5002", "uid-ghi", "Doors", "Alpha2", "Beta2", "Gamma2");

        string xlsxPath = Path.Combine(_tempDir, "colorder.xlsx");
        ExcelExportService.ExportToXlsx(original, xlsxPath);
        var imported = ExcelImportService.ImportFromXlsx(xlsxPath);

        Assert.AreEqual(6, imported.Columns.Count);
        string[] expected = { "ElementId", "UniqueId", "Category", "Param_Alpha", "Param_Beta", "Param_Gamma" };
        for (int c = 0; c < expected.Length; c++)
        {
            Assert.AreEqual(expected[c], imported.Columns[c].ColumnName,
                $"Column at position {c} must be '{expected[c]}', not '{imported.Columns[c].ColumnName}'.");
        }

        Assert.AreEqual("Alpha1", imported.Rows[0]["Param_Alpha"]);
        Assert.AreEqual("Gamma2", imported.Rows[1]["Param_Gamma"]);
    }

    [TestMethod]
    public void Import_EditedCells_MappedToCorrectRowsAndColumns()
    {
        // Simulates user editing specific cells in Excel and verifies they land
        // in exactly the correct row and column after import.
        var original = new DataTable();
        original.Columns.Add("ElementId");
        original.Columns.Add("Schedule");
        original.Columns.Add("Insulation Thickness");
        original.Columns.Add("Comments");
        original.Columns.Add("ADC_QTO_ZONE");

        original.Rows.Add("10001", "Duct Schedule", "25 mm",  "OK",           "Zone A");
        original.Rows.Add("10002", "Duct Schedule", "50 mm",  "Needs review", "Zone B");
        original.Rows.Add("10003", "Pipe Schedule", "0 mm",   "Approved",     "Zone A");
        original.Rows.Add("10004", "Duct Schedule", "100 mm", "Hold",         "Zone C");
        original.Rows.Add("10005", "Duct Schedule", "75 mm",  "Pending",      "Zone B");

        string xlsxPath = Path.Combine(_tempDir, "user_edits.xlsx");
        ExcelExportService.ExportToXlsx(original, xlsxPath, "Duct Schedule");

        // Simulate user editing: row 1 Comments, row 3 Insulation, row 4 Zone
        using (var wb = new XLWorkbook(xlsxPath))
        {
            var ws = wb.Worksheet("Duct Schedule");
            ws.Cell(3, 4).Value = "EDITED_COMMENT";     // Row 1 (Excel row 3), Comments (col 4)
            ws.Cell(5, 3).Value = "EDITED_THICKNESS";   // Row 3 (Excel row 5), Insulation (col 3)
            ws.Cell(6, 5).Value = "EDITED_ZONE";        // Row 4 (Excel row 6), Zone (col 5)
            wb.Save();
        }

        var imported = ExcelImportService.ImportFromXlsx(xlsxPath, "Duct Schedule");

        Assert.AreEqual(5, imported.Rows.Count, "All 5 data rows must be present after import.");

        // Verify unedited row is unchanged
        Assert.AreEqual("10001", imported.Rows[0]["ElementId"]);
        Assert.AreEqual("OK",    imported.Rows[0]["Comments"]);

        // Verify row 1 edits
        Assert.AreEqual("10002",          imported.Rows[1]["ElementId"], "Row 1 must map to element 10002.");
        Assert.AreEqual("EDITED_COMMENT", imported.Rows[1]["Comments"],  "Edited Comments must be in row 1, not shifted.");
        Assert.AreEqual("Zone B",         imported.Rows[1]["ADC_QTO_ZONE"], "Zone B must be unchanged in row 1.");

        // Verify row 3 edits
        Assert.AreEqual("10004",            imported.Rows[3]["ElementId"]);
        Assert.AreEqual("EDITED_THICKNESS", imported.Rows[3]["Insulation Thickness"], "Edited thickness must be in row 3.");
        Assert.AreEqual("Hold",             imported.Rows[3]["Comments"], "Comments must be unchanged in row 3.");

        // Verify row 4 edits
        Assert.AreEqual("10005",       imported.Rows[4]["ElementId"]);
        Assert.AreEqual("EDITED_ZONE", imported.Rows[4]["ADC_QTO_ZONE"], "Edited Zone must be in row 4, not row 3.");
        Assert.AreEqual("Pending",     imported.Rows[4]["Comments"], "Comments must be unchanged in row 4.");
    }

    [TestMethod]
    public void Import_CsvWithSpecialCharacters_NoColumnShift()
    {
        var original = new DataTable();
        original.Columns.Add("ElementId");
        original.Columns.Add("Schedule");
        original.Columns.Add("Comments");
        original.Columns.Add("Zone");

        original.Rows.Add("2001", "Duct Schedule", "Value with, comma", "Zone A");
        original.Rows.Add("2002", "Pipe Schedule", "Value with \"quotes\"", "Zone B");
        original.Rows.Add("2003", "HVAC Schedule", "Multiline\r\nValue", "Zone C");
        original.Rows.Add("2004", "Duct Schedule", "Normal value", "Zone D");

        string csvPath = Path.Combine(_tempDir, "quoted.csv");
        ExcelExportService.ExportToCsv(original, csvPath);
        var imported = ExcelImportService.ImportFromCsv(csvPath);

        Assert.AreEqual(4, imported.Rows.Count, "All 4 rows must survive.");
        Assert.AreEqual(4, imported.Columns.Count, "Column count must remain 4.");

        Assert.AreEqual("Value with, comma",     imported.Rows[0]["Comments"], "Comma in value must not shift columns.");
        Assert.AreEqual("Zone A",                imported.Rows[0]["Zone"]);
        Assert.AreEqual("Value with \"quotes\"", imported.Rows[1]["Comments"], "Escaped quotes must be read correctly.");
        Assert.AreEqual("Zone B",                imported.Rows[1]["Zone"]);
        Assert.AreEqual("Multiline\r\nValue",    imported.Rows[2]["Comments"], "Multiline value must be single field.");
        Assert.AreEqual("Zone C",                imported.Rows[2]["Zone"]);
    }

    [TestMethod]
    public void NormalizeImportedTable_DoesNotDropDataRows()
    {
        var table = new DataTable();
        table.Columns.Add("ElementId");
        table.Columns.Add("Comments");
        table.Columns.Add("Family and Type");

        table.Rows.Add("12345", "Comments",         "Rectangular Duct");  // Comments==header: should NOT be dropped
        table.Rows.Add("67890", "Normal comment",   "Round Duct");
        table.Rows.Add("11111", "Family and Type",  "Oval Duct");          // should NOT be dropped

        ParameterMappingService.NormalizeImportedTable(table);

        Assert.AreEqual(3, table.Rows.Count,
            "NormalizeImportedTable must NOT drop data rows. " +
            "Rows where a value happens to equal its column header name are valid data, not repeated headers.");
    }

    [TestMethod]
    public void NormalizeImportedTable_DropsOnlyCompletelyEmptyRows()
    {
        var table = new DataTable();
        table.Columns.Add("ElementId");
        table.Columns.Add("Param1");

        table.Rows.Add("10001", "Value");
        table.Rows.Add("", "");
        table.Rows.Add("10002", "Other value");
        table.Rows.Add(null, null);

        ParameterMappingService.NormalizeImportedTable(table);

        Assert.AreEqual(2, table.Rows.Count,
            "Only completely empty rows should be removed.");
        Assert.AreEqual("10001", table.Rows[0]["ElementId"]);
        Assert.AreEqual("10002", table.Rows[1]["ElementId"]);
    }

    [TestMethod]
    public void Import_DuplicateColumnNames_BothColumnsPreservedWithSuffix()
    {
        string xlsxPath = Path.Combine(_tempDir, "dup_cols.xlsx");
        using (var wb = new XLWorkbook())
        {
            var ws = wb.Worksheets.Add("Sheet1");
            ws.Cell(1, 1).Value = "ElementId";
            ws.Cell(1, 2).Value = "Comments";
            ws.Cell(1, 3).Value = "Comments";  // duplicate
            ws.Cell(2, 1).Value = "5001";
            ws.Cell(2, 2).Value = "First comment";
            ws.Cell(2, 3).Value = "Second comment";
            wb.SaveAs(xlsxPath);
        }

        var imported = ExcelImportService.ImportFromXlsx(xlsxPath);

        Assert.AreEqual(3, imported.Columns.Count, "Both Comments columns must be present.");
        Assert.IsTrue(imported.Columns.Contains("Comments"),   "Original Comments column must exist.");
        Assert.IsTrue(imported.Columns.Contains("Comments_1"), "Duplicate column must get _1 suffix.");
        Assert.AreEqual(1, imported.Rows.Count);
        Assert.AreEqual("First comment",  imported.Rows[0]["Comments"]);
        Assert.AreEqual("Second comment", imported.Rows[0]["Comments_1"]);
    }
}
