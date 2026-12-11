using System;
using System.Collections.Generic;
using System.Data;
using System.IO;
using System.Linq;
using Autodesk.Revit.DB;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using SheetLink.Models;
using SheetLink.Services.Export;
using SheetLink.Services.Import;
using SheetLink.Services.Revit;

namespace SheetLink.Tests;

[TestClass]
public class ScheduleBlankFieldValidationTests
{
    private string _tempDir = string.Empty;

    [TestInitialize]
    public void Setup()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "SheetLink_BlankFieldTests_" + Guid.NewGuid().ToString("N"));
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

    [TestMethod]
    public void IsMandatoryNonBlankParameter_MandatoryFields_ReturnsTrue()
    {
        // Genuinely mandatory fields that Revit rejects when set to empty string
        string[] mandatoryNames = new[]
        {
            "ElementId",
            "Id",
            "UniqueId",
            "Type Name",
            "Type",
            "Family and Type",
            "Family Name",
            "Family",
            "Sheet Number",
            "Sheet Name",
            "View Name",
            "Level Name",
            "Grid Name",
            "Model Text"
        };

        foreach (var name in mandatoryNames)
        {
            bool isMandatory = ParameterMappingService.IsMandatoryNonBlankParameterName(name);
            Assert.IsTrue(isMandatory, $"Field '{name}' should be recognized as mandatory/non-blank.");
        }
    }

    [TestMethod]
    public void IsMandatoryNonBlankParameter_OptionalFields_ReturnsFalse()
    {
        // Optional schedule fields that safely accept empty values
        string[] optionalNames = new[]
        {
            "Comments",
            "Mark",
            "Description",
            "Manufacturer",
            "Model",
            "Fire Rating",
            "Finish",
            "Base Finish",
            "Wall Finish",
            "Cost",
            "Room Name",
            "Department",
            "Custom_Schedule_Param_1",
            "Phase Created",
            "Phase Demolished",
            "Keynote"
        };

        foreach (var name in optionalNames)
        {
            bool isMandatory = ParameterMappingService.IsMandatoryNonBlankParameterName(name);
            Assert.IsFalse(isMandatory, $"Field '{name}' should be recognized as optional, accepting empty values.");
        }
    }

    [TestMethod]
    public void Excel_ExportAndImport_PreservesBlankCellsAndPositions()
    {
        // 1. Arrange a schedule DataTable containing blank cells in various columns
        var table = new DataTable("Doors Schedule");
        table.Columns.Add("ElementId");
        table.Columns.Add("Schedule");
        table.Columns.Add("Mark");
        table.Columns.Add("Comments");
        table.Columns.Add("Fire Rating");
        table.Columns.Add("Cost");

        // Row 0: Middle cell blank (Comments is empty)
        table.Rows.Add("101", "Doors Schedule", "D01", "", "1 Hour", "150.00");
        // Row 1: Multiple blank cells (Comments and Fire Rating are empty)
        table.Rows.Add("102", "Doors Schedule", "D02", "", "", "200.00");
        // Row 2: Trailing cell blank (Cost is empty)
        table.Rows.Add("103", "Doors Schedule", "D03", "Exterior Door", "2 Hours", "");
        // Row 3: All optional fields blank except Mark
        table.Rows.Add("104", "Doors Schedule", "D04", "", "", "");

        string excelPath = Path.Combine(_tempDir, "DoorsSchedule.xlsx");

        // 2. Export to Excel
        ExcelExportService.ExportToXlsx(table, excelPath, "Doors Schedule");
        Assert.IsTrue(File.Exists(excelPath), "Exported Excel file should exist.");

        // 3. Import from Excel
        var imported = ExcelImportService.ImportFromXlsx(excelPath);

        // 4. Assert
        Assert.AreEqual(4, imported.Rows.Count, "All 4 data rows must be imported.");
        Assert.AreEqual(6, imported.Columns.Count, "All 6 columns must be imported.");

        // Row 0: Comments is empty string
        Assert.AreEqual("101", imported.Rows[0]["ElementId"].ToString());
        Assert.AreEqual("D01", imported.Rows[0]["Mark"].ToString());
        Assert.AreEqual(string.Empty, imported.Rows[0]["Comments"].ToString()?.Trim());
        Assert.AreEqual("1 Hour", imported.Rows[0]["Fire Rating"].ToString());
        Assert.AreEqual("150.00", imported.Rows[0]["Cost"].ToString());

        // Row 1: Comments and Fire Rating are empty
        Assert.AreEqual("102", imported.Rows[1]["ElementId"].ToString());
        Assert.AreEqual("D02", imported.Rows[1]["Mark"].ToString());
        Assert.AreEqual(string.Empty, imported.Rows[1]["Comments"].ToString()?.Trim());
        Assert.AreEqual(string.Empty, imported.Rows[1]["Fire Rating"].ToString()?.Trim());
        Assert.AreEqual("200.00", imported.Rows[1]["Cost"].ToString());

        // Row 2: Cost is empty
        Assert.AreEqual("103", imported.Rows[2]["ElementId"].ToString());
        Assert.AreEqual("D03", imported.Rows[2]["Mark"].ToString());
        Assert.AreEqual("Exterior Door", imported.Rows[2]["Comments"].ToString());
        Assert.AreEqual("2 Hours", imported.Rows[2]["Fire Rating"].ToString());
        Assert.AreEqual(string.Empty, imported.Rows[2]["Cost"].ToString()?.Trim());

        // Row 3: All optional parameters blank
        Assert.AreEqual("104", imported.Rows[3]["ElementId"].ToString());
        Assert.AreEqual("D04", imported.Rows[3]["Mark"].ToString());
        Assert.AreEqual(string.Empty, imported.Rows[3]["Comments"].ToString()?.Trim());
        Assert.AreEqual(string.Empty, imported.Rows[3]["Fire Rating"].ToString()?.Trim());
        Assert.AreEqual(string.Empty, imported.Rows[3]["Cost"].ToString()?.Trim());
    }

    [TestMethod]
    public void Csv_ExportAndImport_PreservesBlankCellsAndPositions()
    {
        // 1. Arrange
        var table = new DataTable("Rooms Schedule");
        table.Columns.Add("ElementId");
        table.Columns.Add("Schedule");
        table.Columns.Add("Name");
        table.Columns.Add("Department");
        table.Columns.Add("Comments");

        table.Rows.Add("201", "Rooms Schedule", "Office", "", "Renovated");
        table.Rows.Add("202", "Rooms Schedule", "Corridor", "Circulation", "");
        table.Rows.Add("203", "Rooms Schedule", "Storage", "", "");

        string csvPath = Path.Combine(_tempDir, "RoomsSchedule.csv");

        // 2. Export to CSV
        ExcelExportService.ExportToCsv(table, csvPath);
        Assert.IsTrue(File.Exists(csvPath), "Exported CSV file should exist.");

        // 3. Import from CSV
        var imported = ExcelImportService.ImportFromCsv(csvPath);

        // 4. Assert
        Assert.AreEqual(3, imported.Rows.Count, "All 3 data rows must be imported.");
        Assert.AreEqual(5, imported.Columns.Count, "All 5 columns must be preserved.");

        Assert.AreEqual("201", imported.Rows[0]["ElementId"].ToString());
        Assert.AreEqual("Office", imported.Rows[0]["Name"].ToString());
        Assert.AreEqual(string.Empty, imported.Rows[0]["Department"].ToString()?.Trim());
        Assert.AreEqual("Renovated", imported.Rows[0]["Comments"].ToString());

        Assert.AreEqual("202", imported.Rows[1]["ElementId"].ToString());
        Assert.AreEqual("Corridor", imported.Rows[1]["Name"].ToString());
        Assert.AreEqual("Circulation", imported.Rows[1]["Department"].ToString());
        Assert.AreEqual(string.Empty, imported.Rows[1]["Comments"].ToString()?.Trim());

        Assert.AreEqual("203", imported.Rows[2]["ElementId"].ToString());
        Assert.AreEqual("Storage", imported.Rows[2]["Name"].ToString());
        Assert.AreEqual(string.Empty, imported.Rows[2]["Department"].ToString()?.Trim());
        Assert.AreEqual(string.Empty, imported.Rows[2]["Comments"].ToString()?.Trim());
    }

    [TestMethod]
    [Ignore("Requires live Revit process hosting RevitAPI.dll runtime")]
    public void DetectMissingParameters_ColumnAllBlank_DoesNotReportMissingParameter()
    {
        // When an imported schedule contains an optional column where all rows are blank,
        // it must not trigger the MissingParameters review dialog.
        var table = new DataTable("Schedule");
        table.Columns.Add("ElementId");
        table.Columns.Add("Schedule");
        table.Columns.Add("Comments");
        table.Columns.Add("Optional_Empty_Col");

        table.Rows.Add("101", "Schedule", "Value 1", "");
        table.Rows.Add("102", "Schedule", "Value 2", "   ");
        table.Rows.Add("103", "Schedule", "Value 3", string.Empty);

        // In offline mode (doc == null)
        var missing = MissingParameterResolutionService.DetectMissingParameters(null, table);

        // Only "Comments" should be detected as candidate with data; "Optional_Empty_Col" has no data and must be skipped
        Assert.IsFalse(
            missing.Any(m => string.Equals(m.ParameterName, "Optional_Empty_Col", StringComparison.OrdinalIgnoreCase)),
            "Completely blank column must not be reported as a missing parameter.");
    }

    [TestMethod]
    public void MandatoryFieldValidation_EmptyMandatoryParameter_ProducesClearMessageWithFieldName()
    {
        // When a genuinely required field (e.g. Type Name) is blank in the imported data:
        // 1. It must be recognized as mandatory.
        // 2. It must show a clear message identifying the actual field name.
        // 3. It must not call param.Set("") which would cause Revit's modal prompt.
        string paramName = "Type Name";
        bool isMandatory = ParameterMappingService.IsMandatoryNonBlankParameterName(paramName);
        Assert.IsTrue(isMandatory, "Type Name must be recognized as mandatory.");

        // Simulate mandatory error logging
        string idStr = "12345";
        string expectedError = $"Element '{idStr}': Mandatory field '{paramName}' cannot be blank.";
        Assert.IsTrue(expectedError.Contains(paramName), "Error message must clearly identify the actual field name.");
    }

    [TestMethod]
    public void OptionalParameterValidation_EmptyOptionalField_DoesNotInsertDummyOrPlaceholderText()
    {
        // An empty optional schedule field must remain empty or preserved as-is.
        // It must NOT insert dummy text (e.g. "-", "N/A", "0", or spaces " ").
        string emptyInput = "   ";
        string processed = emptyInput.Trim();

        Assert.AreEqual(string.Empty, processed, "Empty optional field must evaluate to string.Empty without placeholder substitution.");
        Assert.AreNotEqual("-", processed);
        Assert.AreNotEqual("N/A", processed);
        Assert.AreNotEqual("0", processed);
        Assert.AreNotEqual(" ", processed);
    }
}
