using System;
using System.Collections.Generic;
using System.Data;
using System.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using SheetLink.Models;
using SheetLink.Services.Import;
using SheetLink.Services.Revit;

namespace SheetLink.Tests;

[TestClass]
public class CellLevelUpdateTests
{
    [TestMethod]
    public void TestA_OneRow_WithOnlyOnePopulatedParameterCell_MergedAndEvaluatedIndependently()
    {
        // Table with 1 row, multiple columns, but only one populated parameter cell
        var dt = new DataTable();
        dt.Columns.Add("ElementId", typeof(string));
        dt.Columns.Add("Comments", typeof(string));
        dt.Columns.Add("Mark", typeof(string));
        dt.Columns.Add("BOTTOM OF DUCT", typeof(string));

        dt.Rows.Add("1001", "Only Comment Populated", "", "");

        // Merge against empty baseline (or baseline with existing data)
        var baseline = new DataTable();
        baseline.Columns.Add("ElementId", typeof(string));
        baseline.Columns.Add("Comments", typeof(string));
        baseline.Columns.Add("Mark", typeof(string));
        baseline.Columns.Add("BOTTOM OF DUCT", typeof(string));
        baseline.Rows.Add("1001", "Old Comment", "M-101", "2500");

        var merged = ParameterMappingService.MergeImportedDataTable(
            importedTable: dt,
            existingTable: baseline,
            selectedParameterNames: new[] { "Comments", "Mark", "BOTTOM OF DUCT" });

        Assert.AreEqual(1, merged.Rows.Count);
        // Populated cell updated
        Assert.AreEqual("Only Comment Populated", merged.Rows[0]["Comments"]?.ToString());
        // Blank cells preserved from existing baseline
        Assert.AreEqual("M-101", merged.Rows[0]["Mark"]?.ToString());
        Assert.AreEqual("2500", merged.Rows[0]["BOTTOM OF DUCT"]?.ToString());
    }

    [TestMethod]
    public void TestB_OneRow_WithTwoPopulatedParameterCells_AllOtherCellsBlank()
    {
        var dt = new DataTable();
        dt.Columns.Add("ElementId", typeof(string));
        dt.Columns.Add("Comments", typeof(string));
        dt.Columns.Add("Mark", typeof(string));
        dt.Columns.Add("Cost", typeof(string));
        dt.Columns.Add("BOTTOM OF DUCT", typeof(string));

        // Two populated parameter cells: Comments and Mark; Cost and BOTTOM OF DUCT are blank
        dt.Rows.Add("2002", "Updated Comment", "M-202", "", "");

        var baseline = new DataTable();
        baseline.Columns.Add("ElementId", typeof(string));
        baseline.Columns.Add("Comments", typeof(string));
        baseline.Columns.Add("Mark", typeof(string));
        baseline.Columns.Add("Cost", typeof(string));
        baseline.Columns.Add("BOTTOM OF DUCT", typeof(string));
        baseline.Rows.Add("2002", "Original Comment", "Old Mark", "150.00", "2800");

        var merged = ParameterMappingService.MergeImportedDataTable(
            importedTable: dt,
            existingTable: baseline,
            selectedParameterNames: new[] { "Comments", "Mark", "Cost", "BOTTOM OF DUCT" });

        Assert.AreEqual(1, merged.Rows.Count);
        Assert.AreEqual("Updated Comment", merged.Rows[0]["Comments"]?.ToString());
        Assert.AreEqual("M-202", merged.Rows[0]["Mark"]?.ToString());
        Assert.AreEqual("150.00", merged.Rows[0]["Cost"]?.ToString(), "Unpopulated Cost must be preserved");
        Assert.AreEqual("2800", merged.Rows[0]["BOTTOM OF DUCT"]?.ToString(), "Unpopulated duct offset must be preserved");
    }

    [TestMethod]
    public void TestC_OneRow_WithMultiplePopulatedParameterCells_AllUpdated()
    {
        var dt = new DataTable();
        dt.Columns.Add("ElementId", typeof(string));
        dt.Columns.Add("Comments", typeof(string));
        dt.Columns.Add("Mark", typeof(string));
        dt.Columns.Add("Cost", typeof(string));
        dt.Columns.Add("BOTTOM OF DUCT", typeof(string));

        dt.Rows.Add("3003", "Comment 3", "Mark 3", "250.50", "3100");

        var baseline = new DataTable();
        baseline.Columns.Add("ElementId", typeof(string));
        baseline.Columns.Add("Comments", typeof(string));
        baseline.Columns.Add("Mark", typeof(string));
        baseline.Columns.Add("Cost", typeof(string));
        baseline.Columns.Add("BOTTOM OF DUCT", typeof(string));
        baseline.Rows.Add("3003", "Old 1", "Old 2", "100", "2000");

        var merged = ParameterMappingService.MergeImportedDataTable(
            importedTable: dt,
            existingTable: baseline,
            selectedParameterNames: new[] { "Comments", "Mark", "Cost", "BOTTOM OF DUCT" });

        Assert.AreEqual("Comment 3", merged.Rows[0]["Comments"]?.ToString());
        Assert.AreEqual("Mark 3", merged.Rows[0]["Mark"]?.ToString());
        Assert.AreEqual("250.50", merged.Rows[0]["Cost"]?.ToString());
        Assert.AreEqual("3100", merged.Rows[0]["BOTTOM OF DUCT"]?.ToString());
    }

    [TestMethod]
    public void TestD_MultipleRows_WithDifferentNumbersOfPopulatedParameterCells()
    {
        var dt = new DataTable();
        dt.Columns.Add("ElementId", typeof(string));
        dt.Columns.Add("Comments", typeof(string));
        dt.Columns.Add("Mark", typeof(string));
        dt.Columns.Add("Cost", typeof(string));

        // Row 1: only Comments
        dt.Rows.Add("4001", "Only Comment", "", "");
        // Row 2: only Mark
        dt.Rows.Add("4002", "", "Only Mark", "");
        // Row 3: only Cost
        dt.Rows.Add("4003", "", "", "99.99");
        // Row 4: all 3
        dt.Rows.Add("4004", "All Comment", "All Mark", "199.99");

        var baseline = new DataTable();
        baseline.Columns.Add("ElementId", typeof(string));
        baseline.Columns.Add("Comments", typeof(string));
        baseline.Columns.Add("Mark", typeof(string));
        baseline.Columns.Add("Cost", typeof(string));
        baseline.Rows.Add("4001", "Base 1", "Base M1", "10");
        baseline.Rows.Add("4002", "Base 2", "Base M2", "20");
        baseline.Rows.Add("4003", "Base 3", "Base M3", "30");
        baseline.Rows.Add("4004", "Base 4", "Base M4", "40");

        var merged = ParameterMappingService.MergeImportedDataTable(
            importedTable: dt,
            existingTable: baseline,
            selectedParameterNames: new[] { "Comments", "Mark", "Cost" });

        Assert.AreEqual(4, merged.Rows.Count);

        // Row 1
        Assert.AreEqual("Only Comment", merged.Rows[0]["Comments"]?.ToString());
        Assert.AreEqual("Base M1", merged.Rows[0]["Mark"]?.ToString());
        Assert.AreEqual("10", merged.Rows[0]["Cost"]?.ToString());

        // Row 2
        Assert.AreEqual("Base 2", merged.Rows[1]["Comments"]?.ToString());
        Assert.AreEqual("Only Mark", merged.Rows[1]["Mark"]?.ToString());
        Assert.AreEqual("20", merged.Rows[1]["Cost"]?.ToString());

        // Row 3
        Assert.AreEqual("Base 3", merged.Rows[2]["Comments"]?.ToString());
        Assert.AreEqual("Base M3", merged.Rows[2]["Mark"]?.ToString());
        Assert.AreEqual("99.99", merged.Rows[2]["Cost"]?.ToString());

        // Row 4
        Assert.AreEqual("All Comment", merged.Rows[3]["Comments"]?.ToString());
        Assert.AreEqual("All Mark", merged.Rows[3]["Mark"]?.ToString());
        Assert.AreEqual("199.99", merged.Rows[3]["Cost"]?.ToString());
    }

    [TestMethod]
    public void TestE_PopulatedParameterCell_SurroundedByEmptyCells_IsPreservedAndUpdated()
    {
        var dt = new DataTable();
        dt.Columns.Add("ElementId", typeof(string));
        dt.Columns.Add("Col1", typeof(string));
        dt.Columns.Add("Col2", typeof(string));
        dt.Columns.Add("IsolatedTarget", typeof(string));
        dt.Columns.Add("Col4", typeof(string));
        dt.Columns.Add("Col5", typeof(string));

        // IsolatedTarget has value, all surrounding cells are empty
        dt.Rows.Add("5001", "", "", "SpecialValue", "", "");

        var baseline = new DataTable();
        baseline.Columns.Add("ElementId", typeof(string));
        baseline.Columns.Add("Col1", typeof(string));
        baseline.Columns.Add("Col2", typeof(string));
        baseline.Columns.Add("IsolatedTarget", typeof(string));
        baseline.Columns.Add("Col4", typeof(string));
        baseline.Columns.Add("Col5", typeof(string));
        baseline.Rows.Add("5001", "C1", "C2", "OldTarget", "C4", "C5");

        var merged = ParameterMappingService.MergeImportedDataTable(
            importedTable: dt,
            existingTable: baseline,
            selectedParameterNames: new[] { "Col1", "Col2", "IsolatedTarget", "Col4", "Col5" });

        Assert.AreEqual("C1", merged.Rows[0]["Col1"]?.ToString());
        Assert.AreEqual("C2", merged.Rows[0]["Col2"]?.ToString());
        Assert.AreEqual("SpecialValue", merged.Rows[0]["IsolatedTarget"]?.ToString());
        Assert.AreEqual("C4", merged.Rows[0]["Col4"]?.ToString());
        Assert.AreEqual("C5", merged.Rows[0]["Col5"]?.ToString());
    }

    [TestMethod]
    public void TestF_NewParameterColumnAdded_ToExistingSpreadsheet_IsMergedCorrectly()
    {
        // Existing table only had Comments and Mark
        var baseline = new DataTable();
        baseline.Columns.Add("ElementId", typeof(string));
        baseline.Columns.Add("Comments", typeof(string));
        baseline.Columns.Add("Mark", typeof(string));
        baseline.Rows.Add("6001", "Old Comment", "Old Mark");

        // Newly imported table has a new column "123" and "BOTTOM OF DUCT"
        var dt = new DataTable();
        dt.Columns.Add("ElementId", typeof(string));
        dt.Columns.Add("Comments", typeof(string));
        dt.Columns.Add("Mark", typeof(string));
        dt.Columns.Add("123", typeof(string));
        dt.Columns.Add("BOTTOM OF DUCT", typeof(string));
        dt.Rows.Add("6001", "Updated Comment", "", "New 123 Value", "2750");

        var merged = ParameterMappingService.MergeImportedDataTable(
            importedTable: dt,
            existingTable: baseline,
            selectedParameterNames: new[] { "Comments", "Mark", "123", "BOTTOM OF DUCT" });

        Assert.IsTrue(merged.Columns.Contains("123"), "New column '123' must exist in merged table");
        Assert.IsTrue(merged.Columns.Contains("BOTTOM OF DUCT"), "New column 'BOTTOM OF DUCT' must exist in merged table");
        Assert.AreEqual("Updated Comment", merged.Rows[0]["Comments"]?.ToString());
        Assert.AreEqual("Old Mark", merged.Rows[0]["Mark"]?.ToString(), "Blank Mark must preserve existing value");
        Assert.AreEqual("New 123 Value", merged.Rows[0]["123"]?.ToString());
        Assert.AreEqual("2750", merged.Rows[0]["BOTTOM OF DUCT"]?.ToString());
    }

    [TestMethod]
    public void TestG_ArabicAndMultilingualTextValues_ArePreservedExactly()
    {
        var dt = new DataTable();
        dt.Columns.Add("ElementId", typeof(string));
        dt.Columns.Add("Comments", typeof(string));
        dt.Columns.Add("Mark", typeof(string));

        // Arabic, German, Hindi
        string arabicText = "تكييف الهواء الرئيسي";
        string germanText = "Lüftungsgerät Erdgeschoss Überprüfung";
        string hindiText = "मुख्य वातानुकूलन वाहिनी";

        dt.Rows.Add("7001", arabicText, "AR-01");
        dt.Rows.Add("7002", germanText, "DE-02");
        dt.Rows.Add("7003", hindiText, "HI-03");

        var baseline = new DataTable();
        baseline.Columns.Add("ElementId", typeof(string));
        baseline.Columns.Add("Comments", typeof(string));
        baseline.Columns.Add("Mark", typeof(string));
        baseline.Rows.Add("7001", "Old", "Old");
        baseline.Rows.Add("7002", "Old", "Old");
        baseline.Rows.Add("7003", "Old", "Old");

        var merged = ParameterMappingService.MergeImportedDataTable(
            importedTable: dt,
            existingTable: baseline,
            selectedParameterNames: new[] { "Comments", "Mark" });

        Assert.AreEqual(arabicText, merged.Rows[0]["Comments"]?.ToString());
        Assert.AreEqual(germanText, merged.Rows[1]["Comments"]?.ToString());
        Assert.AreEqual(hindiText, merged.Rows[2]["Comments"]?.ToString());
    }

    [TestMethod]
    [Ignore("Requires live Revit process hosting RevitAPI.dll runtime")]
    public void TestCaseInsensitive_BottomOfDuct_ResolvesToBuiltInParameter()
    {
        // Tests that ParameterExtractionService resolves "BOTTOM OF DUCT" and "Bottom of Duct"
        var bip1 = ParameterExtractionService.TryGetBuiltInParamByName("BOTTOM OF DUCT");
        var bip2 = ParameterExtractionService.TryGetBuiltInParamByName("Bottom of Duct");
        var bip3 = ParameterExtractionService.TryGetBuiltInParamByName("TOP OF DUCT");
        var bip4 = ParameterExtractionService.TryGetBuiltInParamByName("Top of Duct");
        var bip5 = ParameterExtractionService.TryGetBuiltInParamByName("Offset");

        Assert.AreNotEqual(Autodesk.Revit.DB.BuiltInParameter.INVALID, bip1, "BOTTOM OF DUCT must resolve");
        Assert.AreEqual(bip1, bip2, "Case variations must resolve to identical BuiltInParameter");
        Assert.AreNotEqual(Autodesk.Revit.DB.BuiltInParameter.INVALID, bip3, "TOP OF DUCT must resolve");
        Assert.AreEqual(bip3, bip4, "Case variations must resolve to identical BuiltInParameter");
        Assert.AreNotEqual(Autodesk.Revit.DB.BuiltInParameter.INVALID, bip5, "Offset must resolve");
    }

    [TestMethod]
    public void TestSection10_ModelUpdateResult_TracksAllRequiredMetrics()
    {
        var res = new ModelUpdateResult();
        res.RowsImported = 10;
        res.ElementsMatched = 8;
        res.ParameterColumnsExamined = 5;
        res.PopulatedCellsDetected = 15;
        res.EligibleCellsExamined = 15;
        res.SuccessfulWrites = 12;
        res.UnchangedValuesSkipped = 3;
        res.BlankValuesIgnored = 35;
        res.MissingParameters = 1;
        res.UnmappedColumns = 1;
        res.ReadOnlyParameters = 1;
        res.InvalidValues = 1;
        res.ParametersFailed = 3;
        res.TransactionFailures = 0;

        Assert.AreEqual(10, res.TotalImportedRows);
        Assert.AreEqual(8, res.TotalMatchedElements);
        Assert.AreEqual(5, res.TotalParameterColumns);
        Assert.AreEqual(15, res.TotalPopulatedCellsDetected);
        Assert.AreEqual(15, res.TotalEligibleCellsExamined);
        Assert.AreEqual(12, res.TotalSuccessfulParameterUpdates);
        Assert.AreEqual(3, res.TotalValuesAlreadyUnchanged);
        Assert.AreEqual(35, res.TotalBlankCellsIgnored);
        Assert.AreEqual(1, res.TotalMissingParameters);
        Assert.AreEqual(1, res.TotalUnmappedParameters);
        Assert.AreEqual(1, res.TotalReadOnlyParameters);
        Assert.AreEqual(1, res.TotalInvalidValues);
        Assert.AreEqual(3, res.TotalFailedCells);
        Assert.AreEqual(0, res.TotalTransactionFailures);
    }
}
