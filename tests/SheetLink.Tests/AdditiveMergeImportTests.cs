using System;
using System.Collections.Generic;
using System.Data;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using SheetLink.Models;
using SheetLink.Services.Import;

namespace SheetLink.Tests;

[TestClass]
public class AdditiveMergeImportTests
{
    [TestMethod]
    public void MergeImportedDataTable_PreservesExistingParameters_WhenNewParametersAdded()
    {
        // Arrange
        // Existing Revit model / preview:
        // Element 101 | Parameter A: Value A1 | Parameter B: Value B1 | Parameter C: Value C1
        var existingTable = new DataTable();
        existingTable.Columns.Add("ElementId", typeof(string));
        existingTable.Columns.Add("Parameter A", typeof(string));
        existingTable.Columns.Add("Parameter B", typeof(string));
        existingTable.Columns.Add("Parameter C", typeof(string));

        var row = existingTable.NewRow();
        row["ElementId"] = "101";
        row["Parameter A"] = "Value A1";
        row["Parameter B"] = "Value B1";
        row["Parameter C"] = "Value C1";
        existingTable.Rows.Add(row);

        // New Excel import:
        // Element 101 | Parameter D: Value D1 | Parameter E: Value E1
        var importedTable = new DataTable();
        importedTable.Columns.Add("ElementId", typeof(string));
        importedTable.Columns.Add("Parameter D", typeof(string));
        importedTable.Columns.Add("Parameter E", typeof(string));

        var impRow = importedTable.NewRow();
        impRow["ElementId"] = "101";
        impRow["Parameter D"] = "Value D1";
        impRow["Parameter E"] = "Value E1";
        importedTable.Rows.Add(impRow);

        // Act
        var mergedTable = ParameterMappingService.MergeImportedDataTable(existingTable, importedTable);

        // Assert:
        // Expected Revit result:
        // Element 101 | Parameter A: Value A1 | Parameter B: Value B1 | Parameter C: Value C1 | Parameter D: Value D1 | Parameter E: Value E1
        Assert.AreEqual(1, mergedTable.Rows.Count);
        Assert.IsTrue(mergedTable.Columns.Contains("Parameter A"));
        Assert.IsTrue(mergedTable.Columns.Contains("Parameter B"));
        Assert.IsTrue(mergedTable.Columns.Contains("Parameter C"));
        Assert.IsTrue(mergedTable.Columns.Contains("Parameter D"));
        Assert.IsTrue(mergedTable.Columns.Contains("Parameter E"));

        var resultRow = mergedTable.Rows[0];
        Assert.AreEqual("101", resultRow["ElementId"]);
        Assert.AreEqual("Value A1", resultRow["Parameter A"]);
        Assert.AreEqual("Value B1", resultRow["Parameter B"]);
        Assert.AreEqual("Value C1", resultRow["Parameter C"]);
        Assert.AreEqual("Value D1", resultRow["Parameter D"]);
        Assert.AreEqual("Value E1", resultRow["Parameter E"]);
    }

    [TestMethod]
    public void MergeImportedDataTable_BlankSpreadsheetCells_DoNotOverwriteExistingValues()
    {
        // Requirement 1 & 4:
        // Blank spreadsheet cells must not automatically clear existing Revit values.
        // Empty imported cells must be treated as unchanged or not supplied by default.
        var existingTable = new DataTable();
        existingTable.Columns.Add("ElementId", typeof(string));
        existingTable.Columns.Add("Comments", typeof(string));
        existingTable.Columns.Add("Mark", typeof(string));

        var row = existingTable.NewRow();
        row["ElementId"] = "200";
        row["Comments"] = "Existing Important Comment";
        row["Mark"] = "M-01";
        existingTable.Rows.Add(row);

        var importedTable = new DataTable();
        importedTable.Columns.Add("ElementId", typeof(string));
        importedTable.Columns.Add("Comments", typeof(string)); // blank cell in import!
        importedTable.Columns.Add("Mark", typeof(string));

        var impRow = importedTable.NewRow();
        impRow["ElementId"] = "200";
        impRow["Comments"] = ""; // blank cell
        impRow["Mark"] = "M-02 Updated";
        importedTable.Rows.Add(impRow);

        var mergedTable = ParameterMappingService.MergeImportedDataTable(existingTable, importedTable);

        Assert.AreEqual(1, mergedTable.Rows.Count);
        // Comments must retain its existing value "Existing Important Comment"!
        Assert.AreEqual("Existing Important Comment", mergedTable.Rows[0]["Comments"]);
        // Mark was intentionally edited to "M-02 Updated"
        Assert.AreEqual("M-02 Updated", mergedTable.Rows[0]["Mark"]);
    }

    [TestMethod]
    public void MergeImportedDataTable_ExplicitClearInstruction_IntentionallyClearsParameter()
    {
        // Requirement 4:
        // A user must be able to intentionally clear a parameter only through an explicit clear-value action.
        var existingTable = new DataTable();
        existingTable.Columns.Add("ElementId", typeof(string));
        existingTable.Columns.Add("Comments", typeof(string));

        var row = existingTable.NewRow();
        row["ElementId"] = "300";
        row["Comments"] = "Old Comment";
        existingTable.Rows.Add(row);

        var importedTable = new DataTable();
        importedTable.Columns.Add("ElementId", typeof(string));
        importedTable.Columns.Add("Comments", typeof(string));

        var impRow = importedTable.NewRow();
        impRow["ElementId"] = "300";
        impRow["Comments"] = "<clear>"; // explicit clear instruction
        importedTable.Rows.Add(impRow);

        var mergedTable = ParameterMappingService.MergeImportedDataTable(existingTable, importedTable);

        Assert.AreEqual(1, mergedTable.Rows.Count);
        Assert.AreEqual(string.Empty, mergedTable.Rows[0]["Comments"]);
    }

    [TestMethod]
    public void MergeImportedDataTable_MatchesByUniqueId_WhenAvailable()
    {
        var existingTable = new DataTable();
        existingTable.Columns.Add("UniqueId", typeof(string));
        existingTable.Columns.Add("ElementId", typeof(string));
        existingTable.Columns.Add("Cost", typeof(string));

        var row = existingTable.NewRow();
        string guidKey = "11111111-2222-3333-4444-555555555555-00012345";
        row["UniqueId"] = guidKey;
        row["ElementId"] = "501";
        row["Cost"] = "100";
        existingTable.Rows.Add(row);

        var importedTable = new DataTable();
        importedTable.Columns.Add("UniqueId", typeof(string));
        importedTable.Columns.Add("Cost", typeof(string));
        importedTable.Columns.Add("LeadTime", typeof(string));

        var impRow = importedTable.NewRow();
        impRow["UniqueId"] = guidKey;
        impRow["Cost"] = "150";
        impRow["LeadTime"] = "3 weeks";
        importedTable.Rows.Add(impRow);

        var mergedTable = ParameterMappingService.MergeImportedDataTable(existingTable, importedTable);

        Assert.AreEqual(1, mergedTable.Rows.Count);
        Assert.AreEqual("501", mergedTable.Rows[0]["ElementId"]);
        Assert.AreEqual("150", mergedTable.Rows[0]["Cost"]);
        Assert.AreEqual("3 weeks", mergedTable.Rows[0]["LeadTime"]);
    }

    [TestMethod]
    public void MergeImportedDataTable_AppendsNewElements_WhilePreservingExistingUnchangedElements()
    {
        // Existing elements 101 and 102
        var existingTable = new DataTable();
        existingTable.Columns.Add("ElementId", typeof(string));
        existingTable.Columns.Add("ParamA", typeof(string));

        var r1 = existingTable.NewRow();
        r1["ElementId"] = "101";
        r1["ParamA"] = "A101";
        existingTable.Rows.Add(r1);

        var r2 = existingTable.NewRow();
        r2["ElementId"] = "102";
        r2["ParamA"] = "A102";
        existingTable.Rows.Add(r2);

        // Import only has element 102 (with new ParamB) and new element 103
        var importedTable = new DataTable();
        importedTable.Columns.Add("ElementId", typeof(string));
        importedTable.Columns.Add("ParamB", typeof(string));

        var ir1 = importedTable.NewRow();
        ir1["ElementId"] = "102";
        ir1["ParamB"] = "B102";
        importedTable.Rows.Add(ir1);

        var ir2 = importedTable.NewRow();
        ir2["ElementId"] = "103";
        ir2["ParamB"] = "B103";
        importedTable.Rows.Add(ir2);

        var merged = ParameterMappingService.MergeImportedDataTable(existingTable, importedTable);

        // All 3 elements must be present!
        Assert.AreEqual(3, merged.Rows.Count);

        // Row 1 (101): untouched
        Assert.AreEqual("101", merged.Rows[0]["ElementId"]);
        Assert.AreEqual("A101", merged.Rows[0]["ParamA"]);

        // Row 2 (102): ParamA preserved, ParamB added
        Assert.AreEqual("102", merged.Rows[1]["ElementId"]);
        Assert.AreEqual("A102", merged.Rows[1]["ParamA"]);
        Assert.AreEqual("B102", merged.Rows[1]["ParamB"]);

        // Row 3 (103): newly added element
        Assert.AreEqual("103", merged.Rows[2]["ElementId"]);
        Assert.AreEqual("B103", merged.Rows[2]["ParamB"]);
    }

    [TestMethod]
    public void MergeImportedDataTable_PreservesMultilingualUnicode_ArabicHindiGerman()
    {
        var existingTable = new DataTable();
        existingTable.Columns.Add("ElementId", typeof(string));
        existingTable.Columns.Add("الوصف_العربي", typeof(string)); // Arabic: Description
        existingTable.Columns.Add("विवरण_हिंदी", typeof(string));   // Hindi: Description

        var r1 = existingTable.NewRow();
        r1["ElementId"] = "401";
        r1["الوصف_العربي"] = "باب خشبي مقاوم للحريق"; // Arabic: Fire-rated wooden door
        r1["विवरण_हिंदी"] = "अग्निरोधी लकड़ी का दरवाजा"; // Hindi: Fire-rated wooden door
        existingTable.Rows.Add(r1);

        var importedTable = new DataTable();
        importedTable.Columns.Add("ElementId", typeof(string));
        importedTable.Columns.Add("Beschreibung_Deutsch", typeof(string)); // German

        var ir1 = importedTable.NewRow();
        ir1["ElementId"] = "401";
        ir1["Beschreibung_Deutsch"] = "Feuerhemmende Holztür mit Brandschutzklasse T30";
        importedTable.Rows.Add(ir1);

        var merged = ParameterMappingService.MergeImportedDataTable(existingTable, importedTable);

        Assert.AreEqual(1, merged.Rows.Count);
        Assert.AreEqual("باب خشبي مقاوم للحريق", merged.Rows[0]["الوصف_العربي"]);
        Assert.AreEqual("अग्निरोधी लकड़ी का दरवाजा", merged.Rows[0]["विवरण_हिंदी"]);
        Assert.AreEqual("Feuerhemmende Holztür mit Brandschutzklasse T30", merged.Rows[0]["Beschreibung_Deutsch"]);
    }

    [TestMethod]
    public void IsExplicitClearInstruction_RecognizesVariousClearTokens()
    {
        Assert.IsTrue(ParameterMappingService.IsExplicitClearInstruction("<clear>"));
        Assert.IsTrue(ParameterMappingService.IsExplicitClearInstruction("[clear]"));
        Assert.IsTrue(ParameterMappingService.IsExplicitClearInstruction("{clear}"));
        Assert.IsTrue(ParameterMappingService.IsExplicitClearInstruction("<null>"));
        Assert.IsTrue(ParameterMappingService.IsExplicitClearInstruction("[null]"));
        Assert.IsTrue(ParameterMappingService.IsExplicitClearInstruction("<delete>"));
        Assert.IsTrue(ParameterMappingService.IsExplicitClearInstruction("[delete]"));
        Assert.IsTrue(ParameterMappingService.IsExplicitClearInstruction("<empty>"));
        Assert.IsTrue(ParameterMappingService.IsExplicitClearInstruction("[empty]"));
        Assert.IsTrue(ParameterMappingService.IsExplicitClearInstruction("__clear__"));
        Assert.IsTrue(ParameterMappingService.IsExplicitClearInstruction("__null__"));

        // Regular strings and blank strings must NOT be treated as explicit clear instructions
        Assert.IsFalse(ParameterMappingService.IsExplicitClearInstruction(""));
        Assert.IsFalse(ParameterMappingService.IsExplicitClearInstruction("   "));
        Assert.IsFalse(ParameterMappingService.IsExplicitClearInstruction(null));
        Assert.IsFalse(ParameterMappingService.IsExplicitClearInstruction("clear glass"));
        Assert.IsFalse(ParameterMappingService.IsExplicitClearInstruction("delete comment later"));
    }
}
