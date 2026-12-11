using System;
using System.Collections.Generic;
using System.Data;
using System.Globalization;
using System.IO;
using System.Linq;
using Autodesk.Revit.DB;
using CommunityToolkit.Mvvm.ComponentModel;
using SheetLink.Models;
using SheetLink.Services.Import;

namespace SheetLink.Services.Revit;

public enum ParameterClassification
{
    ExistingWritable,
    ExistingReadOnly,
    MissingOnElement,
    MissingOnType,
    Unmapped,
    IncompatibleDataType,
    CalculatedOrUnsupported,
    SuccessfullyResolved
}

public enum ParameterCreationStrategy
{
    ProjectParameter,
    FamilyParameter,
    Skip
}

public partial class MissingParameterReportItem : ObservableObject
{
    [ObservableProperty]
    private string _parameterName = string.Empty;

    [ObservableProperty]
    private string _targetCategory = string.Empty;

    public ElementId? CategoryId { get; set; }

    [ObservableProperty]
    private string _familyName = string.Empty;

    public ElementId? FamilyId { get; set; }

    [ObservableProperty]
    private string _elementId = string.Empty;

    public List<string> ElementIds { get; set; } = new();

    [ObservableProperty]
    private bool _isType;

    public string Kind => IsType ? "Type" : "Instance";

    [ObservableProperty]
    private string _currentAvailability = string.Empty;

    [ObservableProperty]
    private ParameterClassification _classification = ParameterClassification.MissingOnElement;

    [ObservableProperty]
    private ParameterCreationStrategy _proposedCreationMethod = ParameterCreationStrategy.ProjectParameter;

    [ObservableProperty]
    private string _dataType = "Text"; // Text, Integer, Double, Yes/No, ElementId

    [ObservableProperty]
    private string _expectedAction = string.Empty;

    [ObservableProperty]
    private bool _isResolved;

    [ObservableProperty]
    private string _diagnostic = string.Empty;

    partial void OnDataTypeChanged(string value) => UpdateExpectedAction();

    partial void OnIsTypeChanged(bool value)
    {
        OnPropertyChanged(nameof(Kind));
        UpdateExpectedAction();
    }

    public bool CanEditFamily => !string.IsNullOrWhiteSpace(FamilyName) &&
                                 !FamilyName.Equals("System Family", StringComparison.OrdinalIgnoreCase) &&
                                 !FamilyName.Equals("Room", StringComparison.OrdinalIgnoreCase) &&
                                 !FamilyName.Equals("Space", StringComparison.OrdinalIgnoreCase) &&
                                 !FamilyName.Equals("Area", StringComparison.OrdinalIgnoreCase);

    public List<string> AvailableStrategies => CanEditFamily
        ? new List<string> { "Project Parameter", "Family Parameter", "Skip" }
        : new List<string> { "Project Parameter", "Skip" };

    public string StrategySelection
    {
        get => ProposedCreationMethod switch
        {
            ParameterCreationStrategy.FamilyParameter => "Family Parameter",
            ParameterCreationStrategy.Skip => "Skip",
            _ => "Project Parameter"
        };
        set
        {
            ProposedCreationMethod = value switch
            {
                "Family Parameter" => ParameterCreationStrategy.FamilyParameter,
                "Skip" => ParameterCreationStrategy.Skip,
                _ => ParameterCreationStrategy.ProjectParameter
            };
            UpdateExpectedAction();
            OnPropertyChanged(nameof(StrategySelection));
        }
    }

    public List<string> AvailableDataTypes => new() { "Text", "Integer", "Double", "Yes/No", "ElementId" };

    public void UpdateExpectedAction()
    {
        if (ProposedCreationMethod == ParameterCreationStrategy.Skip)
        {
            ExpectedAction = "Skip parameter during model update.";
        }
        else if (ProposedCreationMethod == ParameterCreationStrategy.FamilyParameter)
        {
            ExpectedAction = $"Add {Kind} parameter '{ParameterName}' ({DataType}) to family '{FamilyName}' and reload.";
        }
        else
        {
            ExpectedAction = $"Bind {Kind} project parameter '{ParameterName}' ({DataType}) to category '{TargetCategory}'.";
        }
    }
}

public class ParameterResolutionResult
{
    public int ParametersCreatedOrBound { get; set; }
    public int FamiliesModified { get; set; }
    public List<MissingParameterReportItem> ResolvedItems { get; set; } = new();
    public List<MissingParameterReportItem> SkippedItems { get; set; } = new();
    public List<string> Errors { get; set; } = new();
    public List<string> Warnings { get; set; } = new();
}

/// <summary>
///     Comprehensive service to detect every missing parameter, classify parameters across
///     all SheetExport tabs (Model, Annotation, Elements, Schedules, Spatial), and
///     automatically create/bind missing project or family parameters.
/// </summary>
public static class MissingParameterResolutionService
{
    public static List<MissingParameterReportItem> DetectMissingParameters(
        Document? doc,
        DataTable dataTable,
        RevitParameterCatalog? catalog = null,
        IEnumerable<ParameterModel>? selectedParameters = null)
    {
        var items = new List<MissingParameterReportItem>();
        if (dataTable == null || dataTable.Rows.Count == 0) return items;

        var selectedList = selectedParameters?.ToList() ?? new List<ParameterModel>();
        var selectedByName = selectedList
            .GroupBy(p => ParameterMappingService.NormalizeKey(p.Name))
            .Where(g => g.Key.Length > 0)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

        // Identify candidate parameter columns (exclude metadata like ElementId, Category, Schedule, UniqueId)
        var paramColumns = new List<DataColumn>();
        foreach (DataColumn col in dataTable.Columns)
        {
            if (ParameterMappingService.IsMetadataColumn(col.ColumnName))
                continue;

            string normKey = ParameterMappingService.NormalizeKey(col.ColumnName);
            if (normKey is "count")
                continue;

            // If the column has only blank/empty values across all rows, skip it
            bool hasData = false;
            foreach (DataRow row in dataTable.Rows)
            {
                string val = row[col.ColumnName]?.ToString()?.Trim() ?? string.Empty;
                if (!string.IsNullOrEmpty(val))
                {
                    hasData = true;
                    break;
                }
            }
            if (!hasData) continue;

            paramColumns.Add(col);
        }

        if (paramColumns.Count == 0) return items;

        if (doc == null)
        {
            // Design/Offline mode: analyze table structure and infer types
            foreach (var col in paramColumns)
            {
                string inferredType = InferDataTypeFromColumn(dataTable, col.ColumnName);
                items.Add(new MissingParameterReportItem
                {
                    ParameterName = col.ColumnName,
                    TargetCategory = "Model",
                    FamilyName = "Generic",
                    ElementId = "N/A",
                    IsType = false,
                    CurrentAvailability = "Offline preview",
                    Classification = ParameterClassification.Unmapped,
                    ProposedCreationMethod = ParameterCreationStrategy.ProjectParameter,
                    DataType = inferredType,
                    ExpectedAction = $"Bind Instance project parameter '{col.ColumnName}' ({inferredType}) to Model categories."
                });
            }
            return items;
        }

        // Cache elements from the table
        string? uniqueIdCol = ParameterMappingService.FindColumn(dataTable, "UniqueId");
        string? idColName = ParameterMappingService.FindColumn(dataTable, "ElementId", "Id");

        var rowElements = new List<(DataRow Row, Element Element, ElementType? ElementType, string IdStr, string CategoryName, string FamilyName)>();
        var elementCache = new Dictionary<string, Element?>();
        var typeCache = new Dictionary<ElementId, ElementType?>();

        foreach (DataRow row in dataTable.Rows)
        {
            string uid = uniqueIdCol != null ? row[uniqueIdCol]?.ToString()?.Trim() ?? string.Empty : string.Empty;
            string idStr = idColName != null ? row[idColName]?.ToString()?.Trim() ?? string.Empty : string.Empty;

            string normUnique = ParameterMappingService.NormalizeKey(uid);
            string normId = ParameterMappingService.NormalizeKey(idStr);
            if (normUnique is "elementid" or "uniqueid" or "id" or "schedule" or "category" ||
                normId is "elementid" or "uniqueid" or "id" or "schedule" or "category")
            {
                continue;
            }

            string key = !string.IsNullOrEmpty(uid) ? uid : idStr;
            if (string.IsNullOrWhiteSpace(key)) continue;

            if (!elementCache.TryGetValue(key, out var elem))
            {
                elem = ResolveImportedElement(doc, uid, idStr);
                elementCache[key] = elem;
            }

            if (elem == null || !elem.IsValidObject) continue;

            ElementType? elemType = null;
            var typeId = elem.GetTypeId();
            if (typeId != ElementId.InvalidElementId)
            {
                if (!typeCache.TryGetValue(typeId, out elemType))
                {
                    try { elemType = doc.GetElement(typeId) as ElementType; } catch { }
                    typeCache[typeId] = elemType;
                }
            }

            string catName = elem.Category?.Name ?? "Model";
            var (famName, _, _) = ElementProvider.GetFamilyAndTypeInfo(elem, doc);
            if (string.IsNullOrWhiteSpace(famName))
            {
                famName = elem is Autodesk.Revit.DB.Architecture.Room ? "Room" :
                          elem is Autodesk.Revit.DB.Mechanical.Space ? "Space" :
                          elem is Autodesk.Revit.DB.Area ? "Area" : "System Family";
            }

            rowElements.Add((row, elem, elemType, elem.Id.ToString(), catName, famName));
        }

        // Check each parameter column across the actual target elements
        foreach (var col in paramColumns)
        {
            string colName = col.ColumnName;
            string normCol = ParameterMappingService.NormalizeKey(colName);
            selectedByName.TryGetValue(normCol, out var selectedPm);

            bool markedAsType = selectedPm?.IsType ?? false;
            string inferredType = selectedPm?.ParameterType ?? InferDataTypeFromColumn(dataTable, colName);

            // Group elements by Category and Scope cleanly so each category has a unified review row
            var missingByCategory = new Dictionary<string, (List<string> Families, List<string> ElementIds, ElementId? FamilyId, Category? Cat)>(StringComparer.OrdinalIgnoreCase);
            var existingWritableCount = 0;
            var existingReadOnlyCount = 0;

            foreach (var (row, elem, elemType, idStr, catName, famName) in rowElements)
            {
                // Check if parameter exists on instance or type
                var (param, owner) = ResolveElementParameterDirect(elem, elemType, colName, selectedPm, doc);
                if (param != null)
                {
                    if (param.IsReadOnly)
                        existingReadOnlyCount++;
                    else
                        existingWritableCount++;
                }
                else
                {
                    if (!missingByCategory.TryGetValue(catName, out var entry))
                    {
                        Category? c = elem.Category;
                        ElementId? fId = null;
                        if (elem is FamilyInstance fi) fId = fi.Symbol?.Family?.Id;
                        entry = (new List<string>(), new List<string>(), fId, c);
                        missingByCategory[catName] = entry;
                    }
                    if (!string.IsNullOrWhiteSpace(famName) && !entry.Families.Contains(famName))
                        entry.Families.Add(famName);
                    if (entry.ElementIds.Count < 20)
                        entry.ElementIds.Add(idStr);
                }
            }

            // Create report item for each category where parameter is missing
            foreach (var kvp in missingByCategory)
            {
                string catName = kvp.Key;
                var (families, sampleIds, famId, revitCat) = kvp.Value;

                if (revitCat == null)
                {
                    revitCat = FindCategoryByName(doc, catName);
                }

                string displayFam = families.Count switch
                {
                    0 => "Generic",
                    1 => families[0],
                    _ => $"All ({families.Count} families)"
                };

                // Check if family is loadable and editable if single family
                Family? targetFamily = null;
                if (families.Count == 1 &&
                    !displayFam.Equals("System Family", StringComparison.OrdinalIgnoreCase) &&
                    !displayFam.Equals("Room", StringComparison.OrdinalIgnoreCase) &&
                    !displayFam.Equals("Space", StringComparison.OrdinalIgnoreCase) &&
                    !displayFam.Equals("Area", StringComparison.OrdinalIgnoreCase))
                {
                    try
                    {
                        targetFamily = new FilteredElementCollector(doc)
                            .OfClass(typeof(Family))
                            .Cast<Family>()
                            .FirstOrDefault(f => f.Name.Equals(displayFam, StringComparison.OrdinalIgnoreCase));
                    }
                    catch { }
                }

                var strategy = ParameterCreationStrategy.ProjectParameter;
                string availability = markedAsType ? "Missing on target type" : "Missing on target element";

                var reportItem = new MissingParameterReportItem
                {
                    ParameterName = colName,
                    TargetCategory = catName,
                    CategoryId = revitCat?.Id,
                    FamilyName = displayFam,
                    FamilyId = targetFamily?.Id ?? famId,
                    ElementId = sampleIds.Count > 0 ? sampleIds[0] : "N/A",
                    ElementIds = sampleIds,
                    IsType = markedAsType,
                    CurrentAvailability = availability,
                    Classification = markedAsType ? ParameterClassification.MissingOnType : ParameterClassification.MissingOnElement,
                    ProposedCreationMethod = strategy,
                    DataType = inferredType,
                    Diagnostic = $"{sampleIds.Count} element(s) in category '{catName}' lack parameter '{colName}'."
                };

                reportItem.UpdateExpectedAction();
                items.Add(reportItem);
            }
        }

        return items;
    }

    public static ParameterResolutionResult ResolveAndCreateParameters(
        Document? doc,
        IEnumerable<MissingParameterReportItem> itemsToResolve,
        Action<int, int, string>? onProgress = null)
    {
        var result = new ParameterResolutionResult();
        if (itemsToResolve == null) return result;

        var items = itemsToResolve.ToList();
        if (items.Count == 0) return result;

        if (doc == null)
        {
            // Offline / preview mock mode
            foreach (var item in items)
            {
                if (item.ProposedCreationMethod != ParameterCreationStrategy.Skip)
                {
                    result.ParametersCreatedOrBound++;
                    item.IsResolved = true;
                    item.Classification = ParameterClassification.SuccessfullyResolved;
                    result.ResolvedItems.Add(item);
                }
                else
                {
                    result.SkippedItems.Add(item);
                }
            }
            return result;
        }

        var projectParamItems = items.Where(i => i.ProposedCreationMethod == ParameterCreationStrategy.ProjectParameter).ToList();
        var familyParamItems = items.Where(i => i.ProposedCreationMethod == ParameterCreationStrategy.FamilyParameter).ToList();
        var skippedItems = items.Where(i => i.ProposedCreationMethod == ParameterCreationStrategy.Skip).ToList();

        result.SkippedItems.AddRange(skippedItems);

        int totalOperations = projectParamItems.Count + familyParamItems.Count;
        int currentOp = 0;

        // ── Phase 1: Project Parameter Creation & Category Binding ──────────
        if (projectParamItems.Count > 0)
        {
            onProgress?.Invoke(currentOp, totalOperations, "Binding missing project parameters to categories...");

            var projectGroups = projectParamItems
                .GroupBy(i => (Name: i.ParameterName.Trim(), i.IsType, DataType: i.DataType.ToLowerInvariant()),
                         new ProjectParamGroupComparer());

            var app = doc.Application;
            string originalSpFile = string.Empty;
            try { originalSpFile = app.SharedParametersFilename; } catch { }

            DefinitionFile? defFile = GetOrCreateSharedParameterFile(app, out string spError);
            if (defFile == null)
            {
                result.Errors.Add($"Could not open or initialize shared parameter file: {spError}");
            }
            else
            {
                DefinitionGroup group = defFile.Groups.get_Item("SheetExport") ?? defFile.Groups.Create("SheetExport");

                using (var trans = new Transaction(doc, "SheetLink - Create & Bind Project Parameters"))
                {
                    trans.Start();
                    try
                    {
                        foreach (var pg in projectGroups)
                        {
                            currentOp++;
                            // Preserve exact casing from user column header
                            string pName = pg.First().ParameterName.Trim();
                            bool isType = pg.Key.IsType;
                            string dataType = pg.Key.DataType;
                            ForgeTypeId specTypeId = MapDataTypeToSpecTypeId(dataType);

                            // Find existing Definition or create a new ExternalDefinition
                            Definition? def = group.Definitions.get_Item(pName);
                            if (def == null)
                            {
                                foreach (Definition d in group.Definitions)
                                {
                                    if (string.Equals(d.Name, pName, StringComparison.OrdinalIgnoreCase))
                                    {
                                        def = d;
                                        break;
                                    }
                                }
                            }

                            if (def == null)
                            {
                                try
                                {
                                    var opt = new ExternalDefinitionCreationOptions(pName, specTypeId);
                                    def = group.Definitions.Create(opt);
                                }
                                catch (Exception ex)
                                {
                                    result.Errors.Add($"Failed to create shared parameter definition for '{pName}': {ex.Message}");
                                    continue;
                                }
                            }

                            if (def == null) continue;

                            // Collect categories for all items in this group
                            CategorySet catSet = app.Create.NewCategorySet();
                            var boundCats = new List<string>();

                            foreach (var item in pg)
                            {
                                Category? cat = null;
                                if (item.CategoryId != null)
                                {
                                    try { cat = Category.GetCategory(doc, item.CategoryId); } catch { }
                                }
                                if (cat == null)
                                {
                                    cat = FindCategoryByName(doc, item.TargetCategory);
                                }

                                if (cat != null && cat.AllowsBoundParameters)
                                {
                                    catSet.Insert(cat);
                                    boundCats.Add(cat.Name);
                                }
                            }

                            if (catSet.Size == 0)
                            {
                                result.Warnings.Add($"No valid bindable categories found for parameter '{pName}'.");
                                continue;
                            }

                            // Bind or re-insert into doc.ParameterBindings
                            try
                            {
                                bool boundSuccessfully = false;

                                // Check if parameter with this name is already bound in the document
                                Definition? existingDocDef = null;
                                ElementBinding? existingDocBinding = null;
                                var it = doc.ParameterBindings.ForwardIterator();
                                while (it.MoveNext())
                                {
                                    if (string.Equals(it.Key?.Name, pName, StringComparison.OrdinalIgnoreCase))
                                    {
                                        existingDocDef = it.Key;
                                        existingDocBinding = it.Current as ElementBinding;
                                        break;
                                    }
                                }

                                if (existingDocBinding != null && existingDocDef != null)
                                {
                                    bool updated = false;
                                    foreach (Category c in catSet)
                                    {
                                        if (!existingDocBinding.Categories.Contains(c))
                                        {
                                            existingDocBinding.Categories.Insert(c);
                                            updated = true;
                                        }
                                    }

                                    if (updated)
                                    {
#if REVIT2024_OR_GREATER
                                        boundSuccessfully = doc.ParameterBindings.ReInsert(existingDocDef, existingDocBinding, GroupTypeId.Data);
#else
                                        boundSuccessfully = doc.ParameterBindings.ReInsert(existingDocDef, existingDocBinding, BuiltInParameterGroup.PG_DATA);
#endif
                                    }
                                    else
                                    {
                                        boundSuccessfully = true;
                                    }
                                }
                                else
                                {
                                    Binding newBinding = isType
                                        ? (Binding)app.Create.NewTypeBinding(catSet)
                                        : (Binding)app.Create.NewInstanceBinding(catSet);

#if REVIT2024_OR_GREATER
                                    boundSuccessfully = doc.ParameterBindings.Insert(def, newBinding, GroupTypeId.Data);
#else
                                    boundSuccessfully = doc.ParameterBindings.Insert(def, newBinding, BuiltInParameterGroup.PG_DATA);
#endif
                                }

                                if (boundSuccessfully)
                                {
                                    result.ParametersCreatedOrBound++;
                                    foreach (var item in pg)
                                    {
                                        item.IsResolved = true;
                                        item.Classification = ParameterClassification.SuccessfullyResolved;
                                        result.ResolvedItems.Add(item);
                                    }
                                }
                                else
                                {
                                    result.Errors.Add($"Revit rejected binding for parameter '{pName}'.");
                                }
                            }
                            catch (Exception ex)
                            {
                                result.Errors.Add($"Exception binding parameter '{pName}': {ex.Message}");
                            }
                        }

                        trans.Commit();
                    }
                    catch (Exception ex)
                    {
                        if (trans.HasStarted() && !trans.HasEnded())
                            trans.RollBack();
                        result.Errors.Add($"Transaction error binding project parameters: {ex.Message}");
                    }
                }
            }

            // Restore user's original shared parameters filename if it was modified
            if (!string.IsNullOrWhiteSpace(originalSpFile))
            {
                try { app.SharedParametersFilename = originalSpFile; } catch { }
            }
        }

        // ── Phase 2: Family Parameter Creation & Family Document Reload ─────
        if (familyParamItems.Count > 0)
        {
            onProgress?.Invoke(currentOp, totalOperations, "Adding missing family parameters to families...");

            var familyGroups = familyParamItems.GroupBy(i => i.FamilyName, StringComparer.OrdinalIgnoreCase);

            foreach (var fg in familyGroups)
            {
                string famName = fg.Key;
                Family? targetFamily = null;
                try
                {
                    targetFamily = new FilteredElementCollector(doc)
                        .OfClass(typeof(Family))
                        .Cast<Family>()
                        .FirstOrDefault(f => f.Name.Equals(famName, StringComparison.OrdinalIgnoreCase));
                }
                catch { }

                if (targetFamily == null || !targetFamily.IsValidObject || !targetFamily.IsEditable)
                {
                    result.Warnings.Add($"Family '{famName}' is not editable. Falling back to Project Parameter.");
                    continue;
                }

                Document? familyDoc = null;
                try
                {
                    familyDoc = doc.EditFamily(targetFamily);
                    if (familyDoc == null)
                    {
                        result.Errors.Add($"Could not open family document for '{famName}'.");
                        continue;
                    }

                    var famMgr = familyDoc.FamilyManager;
                    int addedInFamily = 0;

                    using (var famTrans = new Transaction(familyDoc, $"SheetLink - Add Parameters to {famName}"))
                    {
                        var famOpts = famTrans.GetFailureHandlingOptions();
                        famOpts.SetFailuresPreprocessor(new SafeUpdateFailurePreprocessor());
                        famOpts.SetForcedModalHandling(false);
                        famOpts.SetClearAfterRollback(true);
                        famTrans.SetFailureHandlingOptions(famOpts);
                        famTrans.Start();

                        foreach (var item in fg)
                        {
                            currentOp++;
                            string pName = item.ParameterName.Trim();
                            bool isType = item.IsType;
                            string dataType = item.DataType;
                            ForgeTypeId specTypeId = MapDataTypeToSpecTypeId(dataType);

                            // Check if family parameter already exists
                            var existingFamParam = famMgr.Parameters.Cast<FamilyParameter>()
                                .FirstOrDefault(p => string.Equals(p.Definition.Name, pName, StringComparison.OrdinalIgnoreCase));

                            if (existingFamParam == null)
                            {
                                try
                                {
                                    famMgr.AddParameter(pName, GroupTypeId.Data, specTypeId, isInstance: !isType);
                                    addedInFamily++;
                                    result.ParametersCreatedOrBound++;
                                    item.IsResolved = true;
                                    item.Classification = ParameterClassification.SuccessfullyResolved;
                                    result.ResolvedItems.Add(item);
                                }
                                catch (Exception ex)
                                {
                                    result.Errors.Add($"Failed to add parameter '{pName}' inside family '{famName}': {ex.Message}");
                                }
                            }
                            else
                            {
                                item.IsResolved = true;
                                item.Classification = ParameterClassification.SuccessfullyResolved;
                                result.ResolvedItems.Add(item);
                            }
                        }

                        famTrans.Commit();
                    }

                    if (addedInFamily > 0)
                    {
                        // Reload family into project document
                        familyDoc.LoadFamily(doc, new FamilyLoadOptions());
                        result.FamiliesModified++;
                    }
                }
                catch (Exception ex)
                {
                    result.Errors.Add($"Error modifying family '{famName}': {ex.Message}");
                }
                finally
                {
                    try { familyDoc?.Close(false); } catch { }
                }
            }
        }

        return result;
    }

    public static string InferDataTypeFromValues(IEnumerable<string> values)
    {
        var nonBlankValues = values.Where(v => !string.IsNullOrWhiteSpace(v)).Select(v => v.Trim()).ToList();
        if (nonBlankValues.Count == 0) return "Text";

        // Check if all values are Boolean (multilingual: en, hi, de, ar, ur, 0/1)
        bool allBool = nonBlankValues.All(v =>
            ParameterUpdateService.IsTruthy(v) ||
            ParameterUpdateService.IsFalsy(v) ||
            v == "0" || v == "1");
        if (allBool) return "Yes/No";

        // Check if all values are Integer
        bool allInt = nonBlankValues.All(v => int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out _));
        if (allInt) return "Integer";

        // Check if all values are Double / Number (supports dot and regional comma)
        bool allDouble = nonBlankValues.All(v => ParameterUpdateService.TryParseFlexibleDouble(v, out _));
        if (allDouble) return "Double";

        return "Text";
    }

    public static string InferDataTypeFromColumn(DataTable table, string columnName)
    {
        if (table == null || !table.Columns.Contains(columnName)) return "Text";

        var nonBlankValues = new List<string>();
        foreach (DataRow row in table.Rows)
        {
            string val = row[columnName]?.ToString()?.Trim() ?? string.Empty;
            if (!string.IsNullOrEmpty(val))
                nonBlankValues.Add(val);
        }

        return InferDataTypeFromValues(nonBlankValues);
    }

    public static ForgeTypeId MapDataTypeToSpecTypeId(string dataType)
    {
        return dataType.ToLowerInvariant() switch
        {
            "integer" or "int" => SpecTypeId.Int.Integer,
            "yes/no" or "yesno" or "bool" or "boolean" => SpecTypeId.Boolean.YesNo,
            "double" or "number" => SpecTypeId.Number,
            "length" => SpecTypeId.Length,
            "area" => SpecTypeId.Area,
            "volume" => SpecTypeId.Volume,
            _ => SpecTypeId.String.Text
        };
    }

    public static Category? FindCategoryByName(Document? doc, string? categoryName)
    {
        if (doc == null || string.IsNullOrWhiteSpace(categoryName)) return null;

        try
        {
            foreach (Category c in doc.Settings.Categories)
            {
                if (string.Equals(c.Name, categoryName, StringComparison.OrdinalIgnoreCase))
                    return c;
            }
        }
        catch { }

        // Fallback: check common BuiltInCategories
        var bics = new[]
        {
            BuiltInCategory.OST_Rooms,
            BuiltInCategory.OST_MEPSpaces,
            BuiltInCategory.OST_Areas,
            BuiltInCategory.OST_Doors,
            BuiltInCategory.OST_Windows,
            BuiltInCategory.OST_Walls,
            BuiltInCategory.OST_Floors,
            BuiltInCategory.OST_Roofs,
            BuiltInCategory.OST_Ceilings,
            BuiltInCategory.OST_Columns,
            BuiltInCategory.OST_StructuralColumns,
            BuiltInCategory.OST_StructuralFraming,
            BuiltInCategory.OST_Furniture,
            BuiltInCategory.OST_FurnitureSystems,
            BuiltInCategory.OST_GenericModel,
            BuiltInCategory.OST_ElectricalFixtures,
            BuiltInCategory.OST_LightingFixtures,
            BuiltInCategory.OST_MechanicalEquipment,
            BuiltInCategory.OST_PlumbingFixtures,
            BuiltInCategory.OST_SpecialityEquipment
        };

        foreach (BuiltInCategory bic in bics)
        {
            try
            {
                var c = Category.GetCategory(doc, bic);
                if (c != null && string.Equals(c.Name, categoryName, StringComparison.OrdinalIgnoreCase))
                    return c;
            }
            catch { }
        }

        return null;
    }

    private class ProjectParamGroupComparer : IEqualityComparer<(string Name, bool IsType, string DataType)>
    {
        public bool Equals((string Name, bool IsType, string DataType) x, (string Name, bool IsType, string DataType) y) =>
            string.Equals(x.Name, y.Name, StringComparison.OrdinalIgnoreCase) &&
            x.IsType == y.IsType &&
            string.Equals(x.DataType, y.DataType, StringComparison.OrdinalIgnoreCase);

        public int GetHashCode((string Name, bool IsType, string DataType) obj)
        {
            unchecked
            {
                int hash = 17;
                hash = hash * 31 + StringComparer.OrdinalIgnoreCase.GetHashCode(obj.Name ?? string.Empty);
                hash = hash * 31 + obj.IsType.GetHashCode();
                hash = hash * 31 + StringComparer.OrdinalIgnoreCase.GetHashCode(obj.DataType ?? string.Empty);
                return hash;
            }
        }
    }

    private static DefinitionFile? GetOrCreateSharedParameterFile(Autodesk.Revit.ApplicationServices.Application app, out string errorMessage)
    {
        errorMessage = string.Empty;

        // Try existing user shared parameters file if configured and valid
        try
        {
            string spFile = app.SharedParametersFilename;
            if (!string.IsNullOrWhiteSpace(spFile) && File.Exists(spFile))
            {
                var defFile = app.OpenSharedParameterFile();
                if (defFile != null) return defFile;
            }
        }
        catch { }

        // Fallback: dedicated SheetLink shared parameter file
        try
        {
            string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            string dir = Path.Combine(appData, "SheetLink");
            Directory.CreateDirectory(dir);
            string spFile = Path.Combine(dir, "SheetLink_SharedParameters.txt");

            if (!File.Exists(spFile))
            {
                // Create minimal valid Revit shared parameter header
                File.WriteAllText(spFile,
                    "# This is a Revit shared parameter file.\r\n" +
                    "# Do not edit manually.\r\n" +
                    "*META\tVERSION\tMINVERSION\r\n" +
                    "META\t2\t1\r\n" +
                    "*GROUP\tID\tNAME\r\n" +
                    "GROUP\t1\tSheetExport\r\n" +
                    "*PARAM\tGUID\tNAME\tDATATYPE\tDATACATEGORY\tGROUP\tVISIBLE\tDESCRIPTION\tUSERMODIFIABLE\tHIDEWHENNOVALUE\r\n");
            }

            app.SharedParametersFilename = spFile;
            var defFile = app.OpenSharedParameterFile();
            if (defFile != null) return defFile;

            errorMessage = "OpenSharedParameterFile returned null.";
            return null;
        }
        catch (Exception ex)
        {
            errorMessage = ex.Message;
            return null;
        }
    }

    private static (Parameter? Parameter, Element? Owner) ResolveElementParameterDirect(
        Element elem,
        ElementType? elemType,
        string paramName,
        ParameterModel? model,
        Document doc)
    {
        if (model != null)
        {
            var res = ParameterResolutionService.ResolveParameterForElement(elem, model, doc);
            if (res.Parameter != null) return res;
        }

        // Direct search on instance
        try
        {
            var p = elem.LookupParameter(paramName);
            if (p != null) return (p, elem);
        }
        catch { }

        // Direct search on type
        if (elemType != null)
        {
            try
            {
                var p = elemType.LookupParameter(paramName);
                if (p != null) return (p, elemType);
            }
            catch { }
        }

        // Relaxed search over instance and type
        string norm = ParameterMappingService.NormalizeKey(paramName);
        foreach (Parameter p in elem.Parameters)
        {
            if (p.Definition != null && ParameterMappingService.NormalizeKey(p.Definition.Name) == norm)
                return (p, elem);
        }

        if (elemType != null)
        {
            foreach (Parameter p in elemType.Parameters)
            {
                if (p.Definition != null && ParameterMappingService.NormalizeKey(p.Definition.Name) == norm)
                    return (p, elemType);
            }
        }

        return (null, null);
    }

    private static Element? ResolveImportedElement(Document doc, string uniqueId, string elementIdText)
    {
        if (ParameterMappingService.LooksLikeUniqueId(uniqueId))
        {
            try { var e = doc.GetElement(uniqueId.Trim()); if (e != null) return e; } catch { }
        }
        if (ParameterMappingService.LooksLikeUniqueId(elementIdText))
        {
            try { var e = doc.GetElement(elementIdText.Trim()); if (e != null) return e; } catch { }
        }
        if (ParameterMappingService.TryParseElementIdNumber(elementIdText, out long id))
        {
            try
            {
#if REVIT2024_OR_GREATER
                var e = doc.GetElement(new ElementId(id));
                if (e != null) return e;
#else
                if (id <= int.MaxValue && id >= int.MinValue)
                {
                    var e = doc.GetElement(new ElementId((int)id));
                    if (e != null) return e;
                }
#endif
            }
            catch { }
        }
        if (ParameterMappingService.TryParseElementIdNumber(uniqueId, out long id2))
        {
            try
            {
#if REVIT2024_OR_GREATER
                var e = doc.GetElement(new ElementId(id2));
                if (e != null) return e;
#else
                if (id2 <= int.MaxValue && id2 >= int.MinValue)
                {
                    var e = doc.GetElement(new ElementId((int)id2));
                    if (e != null) return e;
                }
#endif
            }
            catch { }
        }
        return null;
    }
}
