using System;
using System.Collections.Generic;
using System.Data;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using SheetLink.Models;
using SheetLink.Services.Revit;

namespace SheetLink.Tests;

[TestClass]
public class MissingParameterResolutionTests
{
    [TestMethod]
    [Ignore("Requires live Revit process hosting RevitAPI.dll runtime")]
    public void DetectMissingParameters_OfflineMode_DetectsNewParametersAndInfersTypes()
    {
        var table = new DataTable("TestTable");
        table.Columns.Add("ElementId", typeof(string));
        table.Columns.Add("Category", typeof(string));
        table.Columns.Add("Schedule", typeof(string));
        table.Columns.Add("Count", typeof(string));
        table.Columns.Add("StatusNotes", typeof(string));
        table.Columns.Add("QualityRating", typeof(string));
        table.Columns.Add("Thickness_mm", typeof(string));
        table.Columns.Add("IsInspected", typeof(string));

        table.Rows.Add("1001", "Doors", "Door Schedule", "1", "Approved for install", "5", "44.5", "Yes");
        table.Rows.Add("1002", "Doors", "Door Schedule", "1", "Pending review", "4", "50.0", "No");

        var missing = MissingParameterResolutionService.DetectMissingParameters(null, table);

        Assert.AreEqual(4, missing.Count, "Must detect exactly 4 parameter columns (excluding ElementId, Category, Schedule, Count).");

        var notes = missing.Find(m => m.ParameterName == "StatusNotes");
        Assert.IsNotNull(notes);
        Assert.AreEqual("Text", notes.DataType);
        Assert.AreEqual(ParameterCreationStrategy.ProjectParameter, notes.ProposedCreationMethod);

        var rating = missing.Find(m => m.ParameterName == "QualityRating");
        Assert.IsNotNull(rating);
        Assert.AreEqual("Integer", rating.DataType);

        var thickness = missing.Find(m => m.ParameterName == "Thickness_mm");
        Assert.IsNotNull(thickness);
        Assert.AreEqual("Double", thickness.DataType);

        var inspected = missing.Find(m => m.ParameterName == "IsInspected");
        Assert.IsNotNull(inspected);
        Assert.AreEqual("Yes/No", inspected.DataType);
    }

    [TestMethod]
    [Ignore("Requires live Revit process hosting RevitAPI.dll runtime")]
    public void DetectMissingParameters_EmptyTable_ReturnsEmpty()
    {
        var table = new DataTable("EmptyTable");
        var missing = MissingParameterResolutionService.DetectMissingParameters(null, table);
        Assert.AreEqual(0, missing.Count);
    }

    [TestMethod]
    public void MissingParameterReportItem_StrategyAndDataTypeChanges_UpdateExpectedAction()
    {
        var item = new MissingParameterReportItem
        {
            ParameterName = "AcousticRating",
            TargetCategory = "Doors",
            FamilyName = "Single-Flush",
            IsType = false,
            DataType = "Text",
            ProposedCreationMethod = ParameterCreationStrategy.ProjectParameter
        };
        item.UpdateExpectedAction();

        Assert.IsTrue(item.ExpectedAction.Contains("Bind Instance project parameter 'AcousticRating' (Text) to category 'Doors'."));

        // Changing DataType triggers ExpectedAction update
        item.DataType = "Integer";
        Assert.IsTrue(item.ExpectedAction.Contains("(Integer)"));

        // Changing StrategySelection triggers ExpectedAction update
        item.StrategySelection = "Skip";
        Assert.AreEqual(ParameterCreationStrategy.Skip, item.ProposedCreationMethod);
        Assert.IsTrue(item.ExpectedAction.Contains("Skip parameter during model update."));

        // Changing to Family Parameter
        item.StrategySelection = "Family Parameter";
        Assert.AreEqual(ParameterCreationStrategy.FamilyParameter, item.ProposedCreationMethod);
        Assert.IsTrue(item.ExpectedAction.Contains("Add Instance parameter 'AcousticRating' (Integer) to family 'Single-Flush' and reload."));

        // Changing IsType to true updates Kind and ExpectedAction
        item.IsType = true;
        Assert.AreEqual("Type", item.Kind);
        Assert.IsTrue(item.ExpectedAction.Contains("Add Type parameter"));
    }

    [TestMethod]
    [Ignore("Requires live Revit process hosting RevitAPI.dll runtime")]
    public void ResolveAndCreateParameters_OfflineMode_MarksEligibleItemsResolved()
    {
        var items = new List<MissingParameterReportItem>
        {
            new()
            {
                ParameterName = "Param1",
                TargetCategory = "Doors",
                ProposedCreationMethod = ParameterCreationStrategy.ProjectParameter
            },
            new()
            {
                ParameterName = "Param2",
                TargetCategory = "Windows",
                ProposedCreationMethod = ParameterCreationStrategy.Skip
            }
        };

        var result = MissingParameterResolutionService.ResolveAndCreateParameters(null, items);

        Assert.AreEqual(1, result.ParametersCreatedOrBound);
        Assert.AreEqual(1, result.ResolvedItems.Count);
        Assert.AreEqual("Param1", result.ResolvedItems[0].ParameterName);
        Assert.IsTrue(result.ResolvedItems[0].IsResolved);

        Assert.AreEqual(1, result.SkippedItems.Count);
        Assert.AreEqual("Param2", result.SkippedItems[0].ParameterName);
    }

    [TestMethod]
    public void InferDataTypeFromColumn_AccuratelyDistinguishesTypes()
    {
        var table = new DataTable();
        table.Columns.Add("IntCol");
        table.Columns.Add("DblCol");
        table.Columns.Add("BoolCol");
        table.Columns.Add("TextCol");

        table.Rows.Add("10", "12.5", "True", "ABC");
        table.Rows.Add("20", "44.0", "False", "DEF");
        table.Rows.Add("30", "100", "Yes", "123-ABC");

        Assert.AreEqual("Integer", MissingParameterResolutionService.InferDataTypeFromColumn(table, "IntCol"));
        Assert.AreEqual("Double", MissingParameterResolutionService.InferDataTypeFromColumn(table, "DblCol"));
        Assert.AreEqual("Yes/No", MissingParameterResolutionService.InferDataTypeFromColumn(table, "BoolCol"));
        Assert.AreEqual("Text", MissingParameterResolutionService.InferDataTypeFromColumn(table, "TextCol"));
    }
}
