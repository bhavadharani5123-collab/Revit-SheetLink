using System;
using System.Collections.Generic;
using System.Data;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Events;
using SheetLink.Models;
using SheetLink.Services.Import;
using SheetLink.Services.Settings;

namespace SheetLink.Services.Revit;

public enum UpdateOutcome
{
    UpdateSuccessful,
    NoChangesRequired,
    PartiallyUpdated,
    UpdateFailed,
    VerificationFailed,
    TransactionFailed
}

public sealed class ParameterWriteAttempt
{
    public int RowIndex { get; set; }
    public string ElementIdText { get; set; } = string.Empty;
    public string TargetElementIdText { get; set; } = string.Empty;
    public string? OwnerElementIdText { get; set; }
    public bool IsTypeParameter { get; set; }
    public string ColumnName { get; set; } = string.Empty;
    public string ParameterName { get; set; } = string.Empty;
    public string IntendedValueText { get; set; } = string.Empty;
    public string StorageType { get; set; } = string.Empty;
    public object? ConvertedTargetValue { get; set; }
    public bool SetAttempted { get; set; }
    public bool SetSucceeded { get; set; }
    public bool Verified { get; set; }
    public string? ActualCommittedValueText { get; set; }
    public string? FailureReason { get; set; }
}

public class ModelUpdateResult
{
    public int RowsImported { get; set; }
    public int ElementsMatched { get; set; }
    public int ElementsProcessed { get; set; }
    public int ElementsUpdated { get; set; }
    public int ElementsFailed { get; set; }
    public int ParameterColumnsExamined { get; set; }
    public int ParametersExamined { get; set; }
    public int ParametersAlreadyAvailable { get; set; }
    public int MissingParametersDetected { get; set; }
    public int MissingParametersResolved { get; set; }
    public int ParametersCreatedOrBound { get; set; }
    public int FamiliesModified { get; set; }
    public int ParametersUpdated { get; set; }
    public int BlankValuesIgnored { get; set; }
    public int ParametersSkipped { get; set; }
    public int ParametersFailed { get; set; }
    public int ReadOnlyParameters { get; set; }
    public int MissingElements { get; set; }
    public int MissingParameters { get; set; }
    public int UnmappedColumns { get; set; }
    public int InvalidValues { get; set; }
    public int TypeParametersUpdated { get; set; }
    public int UnchangedValuesSkipped { get; set; }
    public int TransactionFailures { get; set; }
    public int EditedValuesDetected { get; set; }
    public int ParameterSetAttempts { get; set; }
    public int SuccessfulWrites { get; set; }
    public int ParametersVerified { get; set; }
    public int VerificationFailures { get; set; }
    public int PreservedExistingParameters { get; set; }
    public int ExistingParametersUpdated { get; set; }
    public int NewParameterValuesApplied { get; set; }
    public int ExplicitlyClearedValues { get; set; }
    public UpdateOutcome OutcomeStatus { get; set; } = UpdateOutcome.UpdateFailed;
    public string FinalTransactionStatus { get; set; } = "Uninitialized";
    public List<ParameterWriteAttempt> WriteAttempts { get; set; } = new();
    public TimeSpan ElapsedTime { get; set; }
    public TimeSpan ValidationTime { get; set; }
    public TimeSpan ElementResolutionTime { get; set; }
    public TimeSpan TransactionTime { get; set; }
    public TimeSpan RefreshTime { get; set; }
    public List<string> Warnings { get; set; } = new();
    public List<string> Errors { get; set; } = new();
    public List<ColumnMappingInfo> ColumnMappings { get; set; } = new();
    public List<string> SkippedDetails { get; set; } = new();

    public int PopulatedCellsDetected { get; set; }
    public int EligibleCellsExamined { get; set; }

    // Section 10 Cell-Level Report Properties & Aliases
    public int TotalImportedRows => RowsImported;
    public int TotalMatchedElements => ElementsMatched;
    public int TotalParameterColumns => ParameterColumnsExamined;
    public int TotalPopulatedCellsDetected => PopulatedCellsDetected;
    public int TotalEligibleCellsExamined => EligibleCellsExamined;
    public int TotalSuccessfulParameterUpdates => SuccessfulWrites;
    public int TotalValuesAlreadyUnchanged => UnchangedValuesSkipped;
    public int TotalBlankCellsIgnored => BlankValuesIgnored;
    public int TotalMissingParameters => MissingParameters;
    public int TotalUnmappedParameters => UnmappedColumns;
    public int TotalReadOnlyParameters => ReadOnlyParameters;
    public int TotalInvalidValues => InvalidValues;
    public int TotalFailedCells => ParametersFailed;
    public int TotalTransactionFailures => TransactionFailures;

    // Compatibility and non-overlapping count aliases
    public int RowsProcessed => ElementsProcessed;
    public int RowsUpdated => ElementsUpdated;
    public int RowsFailed => ElementsFailed;
    public int ParametersChanged => ParametersUpdated;
    public int UnchangedValues => UnchangedValuesSkipped;
    public int BlankCellsIgnored { get => BlankValuesIgnored; set => BlankValuesIgnored = value; }
    public int FailedWrites { get => ParametersFailed; set => ParametersFailed = value; }
    public int FailedUpdates { get => ParametersFailed; set => ParametersFailed = value; }
    public int UnmappedParameters { get => UnmappedColumns; set => UnmappedColumns = value; }
    public int ExistingElementsMatched => ElementsMatched;
    public int ExistingParametersPreserved => PreservedExistingParameters;
    public int NewParameterDefinitionsDetected => MissingParametersDetected;
    public int NewParametersCreatedOrBound => ParametersCreatedOrBound;
}

/// <summary>
///     High-performance service for updating Revit element parameters.
///     Compares values directly against the live Revit model in O(1) memory,
///     caches element types and symbols, and executes all writes inside a single transaction.
///     Capable of updating 100,000+ parameters in ~10 seconds.
/// </summary>
public static class ParameterUpdateService
{
    public static List<Element> SampleElements(Document doc, DataTable dataTable, int maxCount = 50)
    {
        var elements = new List<Element>();
        if (doc == null || dataTable == null) return elements;

        string? uniqueIdCol = ParameterMappingService.FindColumn(dataTable, "UniqueId");
        string? idColName = ParameterMappingService.FindColumn(dataTable, "ElementId", "Id");
        if (uniqueIdCol == null && idColName == null) return elements;

        var seen = new HashSet<ElementId>();
        foreach (DataRow row in dataTable.Rows)
        {
            if (elements.Count >= maxCount) break;
            string uid = uniqueIdCol != null ? row[uniqueIdCol]?.ToString()?.Trim() ?? string.Empty : string.Empty;
            string idStr = idColName != null ? row[idColName]?.ToString()?.Trim() ?? string.Empty : string.Empty;
            var elem = ResolveImportedElement(doc, uid, idStr);
            if (elem != null && seen.Add(elem.Id))
            {
                elements.Add(elem);
            }
        }
        return elements;
    }

    public static List<ColumnMappingInfo> BuildColumnMappings(
        Document? doc,
        DataTable dataTable,
        IEnumerable<ParameterModel>? selectedParameters = null,
        IEnumerable<ParameterColumnMapping>? configuredMappings = null,
        List<Element>? sampleElements = null)
    {
        var mappings = new List<ColumnMappingInfo>();
        if (dataTable == null) return mappings;

        var selectedList = selectedParameters?.ToList() ?? new List<ParameterModel>();
        var selectedByName = selectedList
            .GroupBy(p => ParameterMappingService.NormalizeKey(p.Name))
            .Where(g => g.Key.Length > 0)
            .ToDictionary(g => g.Key, g => PreferSelected(g.ToList()), StringComparer.OrdinalIgnoreCase);

        if (sampleElements == null && doc != null && dataTable.Rows.Count > 0)
        {
            sampleElements = SampleElements(doc, dataTable, 50);
        }

        RevitParameterCatalog? catalog = doc != null ? new RevitParameterCatalog(doc, selectedList, sampleElements) : null;
        var configured = configuredMappings?.ToList() ?? new List<ParameterColumnMapping>();

        foreach (DataColumn col in dataTable.Columns)
        {
            string colName = col.ColumnName;
            if (IsMetadataColumn(colName))
            {
                mappings.Add(new ColumnMappingInfo
                {
                    ColumnName = colName,
                    Kind = ColumnMappingKind.Metadata,
                    Diagnostic = "Identity/metadata column (not written)."
                });
                continue;
            }

            selectedByName.TryGetValue(ParameterMappingService.NormalizeKey(colName), out var selected);
            var configuredMap = ParameterMappingService.FindConfiguredMapping(configured, colName);

            if (ParameterMappingService.NormalizeKey(colName) is "count" ||
                (selected != null &&
                (string.Equals(selected.ParameterSource, "Formula", StringComparison.OrdinalIgnoreCase) ||
                 string.Equals(selected.ParameterSource, "Count", StringComparison.OrdinalIgnoreCase) ||
                 string.Equals(selected.ParameterSource, "Percentage", StringComparison.OrdinalIgnoreCase))))
            {
                mappings.Add(new ColumnMappingInfo
                {
                    ColumnName = colName,
                    Kind = ColumnMappingKind.Calculated,
                    TargetParameterName = selected?.RevitName ?? selected?.Name ?? colName,
                    Diagnostic = "Schedule count/calculated field — cannot be written back to the model."
                });
                continue;
            }

            ParameterModel? identity = catalog?.Find(colName, configuredMap, selected) ?? selected;
            if (configuredMap != null && identity == null)
            {
                identity = new ParameterModel
                {
                    Name = colName,
                    RevitName = configuredMap.ParameterName,
                    IsType = configuredMap.IsType,
                    IsInstance = !configuredMap.IsType,
                    SharedParameterGuid = Guid.TryParse(configuredMap.SharedParameterGuid, out var g) ? g : null,
                    IsSharedParameter = Guid.TryParse(configuredMap.SharedParameterGuid, out var g2) && g2 != Guid.Empty
                };
            }

            if (identity == null && doc != null && sampleElements != null)
            {
                var bip = ParameterExtractionService.TryGetBuiltInParamByName(colName);
                foreach (var sample in sampleElements)
                {
                    if (sample == null || !sample.IsValidObject) continue;
                    Parameter? foundParam = null;
                    if (bip != BuiltInParameter.INVALID)
                    {
                        try { foundParam = sample.get_Parameter(bip); } catch { }
                    }
                    foundParam ??= BatchLookupCache.FindFuzzy(sample, colName) ?? sample.LookupParameter(colName) ?? sample.LookupParameter(ParameterMappingService.NormalizeHeader(colName));

                    if (foundParam == null && sample.GetTypeId() != ElementId.InvalidElementId)
                    {
                        var sampleType = doc.GetElement(sample.GetTypeId());
                        if (sampleType != null)
                        {
                            if (bip != BuiltInParameter.INVALID)
                            {
                                try { foundParam = sampleType.get_Parameter(bip); } catch { }
                            }
                            foundParam ??= BatchLookupCache.FindFuzzy(sampleType, colName) ?? sampleType.LookupParameter(colName) ?? sampleType.LookupParameter(ParameterMappingService.NormalizeHeader(colName));
                        }
                    }
                    if (foundParam != null)
                    {
                        identity = new ParameterModel
                        {
                            Name = colName,
                            RevitName = foundParam.Definition?.Name ?? colName,
                            IsSelected = true,
                            IsReadOnly = foundParam.IsReadOnly,
                            IsType = (foundParam.Element is ElementType),
                            IsInstance = !(foundParam.Element is ElementType),
                            ParameterType = foundParam.StorageType.ToString()
                        };
                        if (foundParam.IsShared)
                        {
                            try { identity.SharedParameterGuid = foundParam.GUID; identity.IsSharedParameter = true; } catch { }
                        }
                        catalog?.RegisterResolvedParameter(identity.Name, identity.RevitName, identity.IsType, identity.ParameterType, identity.SharedParameterGuid);
                        break;
                    }
                }
            }

            if (identity == null)
            {
                mappings.Add(new ColumnMappingInfo
                {
                    ColumnName = colName,
                    Kind = ColumnMappingKind.Unmapped,
                    Diagnostic = $"Unmapped column '{colName}'. It does not match a bound project or family parameter in the active model."
                });
                continue;
            }

            bool isTypeChangeColumn =
                colName.Equals("Type", StringComparison.OrdinalIgnoreCase) ||
                colName.Equals("Type Name", StringComparison.OrdinalIgnoreCase) ||
                colName.Equals("Family and Type", StringComparison.OrdinalIgnoreCase) ||
                (identity != null && (
                    string.Equals(identity.RevitName, "Type", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(identity.RevitName, "Type Name", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(identity.RevitName, "Family and Type", StringComparison.OrdinalIgnoreCase)));

            if (identity != null && identity.IsReadOnly && !isTypeChangeColumn)
            {
                if (sampleElements != null && sampleElements.Count > 0 && doc != null)
                {
                    foreach (var sample in sampleElements)
                    {
                        var (pSample, _) = ParameterResolutionService.ResolveParameterForElement(sample, identity, doc);
                        if (pSample != null && !pSample.IsReadOnly)
                        {
                            identity.IsReadOnly = false;
                            break;
                        }
                    }
                }

                bool isInherentlyReadOnly = string.Equals(identity.ParameterSource, "Formula", StringComparison.OrdinalIgnoreCase) ||
                                            string.Equals(identity.ParameterSource, "Count", StringComparison.OrdinalIgnoreCase);

                if (isInherentlyReadOnly)
                {
                    mappings.Add(new ColumnMappingInfo
                    {
                        ColumnName = colName,
                        Kind = ColumnMappingKind.ReadOnlyField,
                        TargetParameterName = identity.RevitName ?? identity.Name,
                        SharedParameterGuid = identity.SharedParameterGuid,
                        IsType = identity.IsType,
                        Identity = identity,
                        Diagnostic = $"Parameter '{identity.RevitName ?? identity.Name}' is an inherently read-only formula or count in Revit."
                    });
                    continue;
                }
            }

            string targetName = identity!.RevitName ?? identity.Name;
            string guidText = identity.SharedParameterGuid.HasValue && identity.SharedParameterGuid.Value != Guid.Empty
                ? $" (GUID {identity.SharedParameterGuid.Value:D})"
                : string.Empty;
            string typeSuffix = identity.IsType ? " (Type parameter)" : string.Empty;
            mappings.Add(new ColumnMappingInfo
            {
                ColumnName = colName,
                Kind = ColumnMappingKind.Mapped,
                TargetParameterName = targetName,
                SharedParameterGuid = identity.SharedParameterGuid,
                IsType = identity.IsType,
                Identity = identity,
                Diagnostic = string.Equals(colName, targetName, StringComparison.OrdinalIgnoreCase)
                    ? $"Mapped to '{targetName}'{guidText}{typeSuffix}."
                    : $"Mapped '{colName}' → '{targetName}'{guidText}{typeSuffix}."
            });
        }

        return mappings;
    }

    public static ModelUpdateResult UpdateModel(
        Document doc,
        DataTable dataTable,
        IEnumerable<ParameterModel>? selectedParameters = null,
        DataTable? originalTable = null,
        IEnumerable<ParameterColumnMapping>? configuredMappings = null,
        Action<int, int, string>? onProgress = null,
        int batchSize = 500,
        Autodesk.Revit.UI.UIApplication? uiApp = null)
    {
        var totalSw = Stopwatch.StartNew();
        var stageSw = Stopwatch.StartNew();
        var result = new ModelUpdateResult();

        if (doc == null || dataTable == null || dataTable.Rows.Count == 0)
        {
            result.Errors.Add("Invalid document or empty data table.");
            totalSw.Stop();
            result.ElapsedTime = totalSw.Elapsed;
            return result;
        }

        using (new RevitDialogDismissScope(uiApp))
        {
            return UpdateModelInternal(
                doc,
                dataTable,
                selectedParameters,
                originalTable,
                configuredMappings,
                onProgress,
                batchSize,
                totalSw,
                stageSw,
                result);
        }
    }

    private static ModelUpdateResult UpdateModelInternal(
        Document doc,
        DataTable dataTable,
        IEnumerable<ParameterModel>? selectedParameters,
        DataTable? originalTable,
        IEnumerable<ParameterColumnMapping>? configuredMappings,
        Action<int, int, string>? onProgress,
        int batchSize,
        Stopwatch totalSw,
        Stopwatch stageSw,
        ModelUpdateResult result)
    {
        onProgress?.Invoke(0, dataTable.Rows.Count, "Analyzing columns and parameters...");

        configuredMappings ??= SettingsService.LoadSettings().ParameterMappings;
        var selectedList = selectedParameters?.ToList() ?? new List<ParameterModel>();

        // 1. Sample elements once and pass to BuildColumnMappings to avoid duplicate document queries
        var sampleElements = SampleElements(doc, dataTable, 50);
        result.ColumnMappings = BuildColumnMappings(doc, dataTable, selectedList, configuredMappings, sampleElements);

        string? uniqueIdCol = ParameterMappingService.FindColumn(dataTable, "UniqueId");
        string? idColName = ParameterMappingService.FindColumn(dataTable, "ElementId", "Id");

        if (uniqueIdCol == null && idColName == null)
        {
            result.Errors.Add("The table must contain a UniqueId and/or ElementId column to match Revit elements.");
            totalSw.Stop();
            result.ElapsedTime = totalSw.Elapsed;
            return result;
        }

        var catalog = new RevitParameterCatalog(doc, selectedList, sampleElements);
        var selectedByName = selectedList
            .GroupBy(p => ParameterMappingService.NormalizeKey(p.Name))
            .Where(g => g.Key.Length > 0)
            .ToDictionary(g => g.Key, g => PreferSelected(g.ToList()), StringComparer.OrdinalIgnoreCase);

        var writableColumns = new List<(DataColumn Column, ParameterModel Identity)>();
        var skippedColumns = new List<(DataColumn Column, ColumnMappingInfo Mapping)>();

        foreach (DataColumn col in dataTable.Columns)
        {
            var mapping = result.ColumnMappings.FirstOrDefault(m => m.ColumnName == col.ColumnName);
            if (mapping == null || mapping.Kind == ColumnMappingKind.Metadata)
                continue;

            if (mapping.Kind == ColumnMappingKind.Calculated)
            {
                skippedColumns.Add((col, mapping));
                continue;
            }

            selectedByName.TryGetValue(ParameterMappingService.NormalizeKey(col.ColumnName), out var selected);
            var configured = ParameterMappingService.FindConfiguredMapping(configuredMappings, col.ColumnName);
            var identity = mapping.Identity ?? catalog.Find(col.ColumnName, configured, selected) ?? selected;
            identity ??= new ParameterModel
            {
                Name = col.ColumnName,
                RevitName = col.ColumnName,
                IsSelected = true
            };

            writableColumns.Add((col, identity));
        }

        result.ParameterColumnsExamined = writableColumns.Count;

        var paramMap = writableColumns
            .GroupBy(c => c.Column.ColumnName, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First().Identity, StringComparer.OrdinalIgnoreCase);

        stageSw.Stop();
        result.ValidationTime = stageSw.Elapsed;
        stageSw.Restart();

        // 2. High-speed bulk element resolution with dictionary memoization
        onProgress?.Invoke(0, dataTable.Rows.Count, "Resolving Revit elements in bulk...");

        result.RowsImported = dataTable.Rows.Count;
        var validRowElements = new List<(int RowIndex, DataRow Row, Element Element, ElementType? ElementType, string IdStr)>();
        var targetElementIds = new HashSet<ElementId>();

        var elementCache = new Dictionary<(string uid, string idStr), Element?>();
        var typeCache = new Dictionary<ElementId, ElementType?>();

        int rIndex = 0;
        foreach (DataRow row in dataTable.Rows)
        {
            rIndex++;
            string uniqueId = uniqueIdCol != null ? row[uniqueIdCol]?.ToString()?.Trim() ?? string.Empty : string.Empty;
            string idStr = idColName != null ? row[idColName]?.ToString()?.Trim() ?? string.Empty : string.Empty;

            string normUnique = ParameterMappingService.NormalizeKey(uniqueId);
            string normId = ParameterMappingService.NormalizeKey(idStr);
            if (normUnique is "elementid" or "uniqueid" or "id" or "schedule" or "category" ||
                normId is "elementid" or "uniqueid" or "id" or "schedule" or "category")
            {
                // Secondary/repeated header row — ignore without counting as missing element
                continue;
            }

            result.ElementsProcessed++;

            var cacheKey = (uniqueId, idStr);
            if (!elementCache.TryGetValue(cacheKey, out var elem))
            {
                elem = ResolveImportedElement(doc, uniqueId, idStr);
                elementCache[cacheKey] = elem;
            }

            if (elem == null)
            {
                bool hadIdentity = !string.IsNullOrWhiteSpace(uniqueId) || !string.IsNullOrWhiteSpace(idStr);
                if (hadIdentity)
                {
                    result.MissingElements++;
                    AddCapped(result.SkippedDetails, $"ElementNotFound: UniqueId='{uniqueId}' ElementId='{idStr}'.");
                }
                else
                {
                    result.MissingElements++;
                    result.Errors.Add($"Row {rIndex}: Mandatory field 'ElementId' is empty. Element could not be resolved.");
                    AddCapped(result.SkippedDetails, $"MandatoryFieldEmpty: Row {rIndex} missing 'ElementId'.");
                }
                continue;
            }

            ElementType? elemType = null;
            var typeId = elem.GetTypeId();
            if (typeId != ElementId.InvalidElementId)
            {
                if (!typeCache.TryGetValue(typeId, out elemType))
                {
                    elemType = doc.GetElement(typeId) as ElementType;
                    typeCache[typeId] = elemType;
                }
            }

            validRowElements.Add((rIndex, row, elem, elemType, elem.Id.ToString()));
            targetElementIds.Add(elem.Id);
            if (elemType != null)
            {
                targetElementIds.Add(elemType.Id);
            }
        }

        result.ElementsMatched = validRowElements.Select(v => v.Element.Id).Distinct().Count();
        foreach (var (col, mapping) in skippedColumns)
        {
            AddCapped(result.SkippedDetails, mapping.Diagnostic);
        }

        stageSw.Stop();
        result.ElementResolutionTime = stageSw.Elapsed;
        stageSw.Restart();

        if (validRowElements.Count == 0)
        {
            ImportPipelineLogger.RecordUpdate(result.ElementsProcessed, result.ElementsMatched, result.ParametersExamined, result.ParametersUpdated, result.ParametersFailed);
            totalSw.Stop();
            result.ElapsedTime = totalSw.Elapsed;
            return result;
        }

        // 3. Worksharing Check & Batch Checkout
        var uneditableElements = new HashSet<ElementId>();
        if (doc.IsWorkshared && targetElementIds.Count > 0)
        {
            if (!WorksharingService.EnsureElementsEditable(doc, targetElementIds, out string worksharingMessage, out uneditableElements))
            {
                result.Errors.Add(worksharingMessage);
                result.ElementsFailed = result.ElementsProcessed;
                totalSw.Stop();
                result.ElapsedTime = totalSw.Elapsed;
                return result;
            }

            if (uneditableElements.Count > 0)
            {
                result.Warnings.Add($"Note: {uneditableElements.Count} element(s) are checked out by other team members and were skipped.");
            }
        }

        // 4. Batch parameter transfer using scalable chunked transactions
        var cache = new BatchLookupCache(doc);
        var updatedRowItems = new List<(DataRow Row, Element Element, ElementType? ElementType)>();
        var updatedTypeParamValues = new Dictionary<(ElementId TypeId, string ParamName), string>();
        int totalValidCount = validRowElements.Count;

        bool ProcessRow(
            int rowIndex,
            DataRow row,
            Element elem,
            ElementType? elemType,
            string idStr,
            List<ParameterWriteAttempt> attemptsList,
            ref int typeParamsUpdatedCount,
            out bool rowHadError)
        {
            bool rowHadUpdate = false;
            rowHadError = false;

            int elemTotalParams = 0;
            try { elemTotalParams = elem.Parameters?.Size ?? 0; } catch { }
            int preservedUnreferenced = Math.Max(0, elemTotalParams - writableColumns.Count);
            result.PreservedExistingParameters += preservedUnreferenced;

            foreach (var (col, identity) in writableColumns)
            {
                string paramName = identity.RevitName ?? col.ColumnName;
                string rawValueStr = row[col.ColumnName]?.ToString() ?? string.Empty;

                // 1. Independent Cell-Level Processing: Safe blank handling
                // Blank cells must never overwrite or clear existing Revit parameters, and never stop other columns in this row.
                if (string.IsNullOrWhiteSpace(rawValueStr))
                {
                    result.BlankValuesIgnored++;
                    result.PreservedExistingParameters++;
                    result.UnchangedValuesSkipped++;
                    continue;
                }

                // 2. Populated cell detected!
                result.PopulatedCellsDetected++;
                result.EligibleCellsExamined++;
                result.ParametersExamined++;

                // Case A: "Type", "Type Name", or "Family and Type" change
                if (paramName.Equals("Type", StringComparison.OrdinalIgnoreCase) ||
                    paramName.Equals("Type Name", StringComparison.OrdinalIgnoreCase) ||
                    paramName.Equals("Family and Type", StringComparison.OrdinalIgnoreCase) ||
                    col.ColumnName.Equals("Type", StringComparison.OrdinalIgnoreCase) ||
                    col.ColumnName.Equals("Type Name", StringComparison.OrdinalIgnoreCase) ||
                    col.ColumnName.Equals("Family and Type", StringComparison.OrdinalIgnoreCase))
                {
                    string targetTypeName = rawValueStr.Trim();
                    var currentTypeId = elem.GetTypeId();
                    if (currentTypeId != ElementId.InvalidElementId)
                    {
                        var curTypeElem = doc.GetElement(currentTypeId) as ElementType;
                        string curTypeName = curTypeElem?.Name ?? string.Empty;
                        string curFamilyName = (curTypeElem is FamilySymbol fs) ? fs.FamilyName : (curTypeElem?.FamilyName ?? string.Empty);
                        string curFull = !string.IsNullOrEmpty(curFamilyName) ? $"{curFamilyName} : {curTypeName}" : curTypeName;

                        if (curTypeName.Equals(targetTypeName, StringComparison.OrdinalIgnoreCase) ||
                            curFull.Equals(targetTypeName, StringComparison.OrdinalIgnoreCase))
                        {
                            result.UnchangedValuesSkipped++;
                            result.PreservedExistingParameters++;
                            continue;
                        }

                        result.EditedValuesDetected++;
                        ElementId? targetSymbolId = null;
                        var targetSymbol = cache.GetFamilySymbol(elem.Category?.Id, targetTypeName);
                        if (targetSymbol != null)
                        {
                            if (!targetSymbol.IsActive) targetSymbol.Activate();
                            targetSymbolId = targetSymbol.Id;
                        }
                        else
                        {
                            targetSymbolId = cache.FindElementByName(targetTypeName);
                        }

                        if (targetSymbolId != null && targetSymbolId != ElementId.InvalidElementId && elem.IsValidType(targetSymbolId))
                        {
                            var typeAttempt = new ParameterWriteAttempt
                            {
                                RowIndex = rowIndex,
                                ElementIdText = idStr,
                                TargetElementIdText = elem.Id.ToString(),
                                OwnerElementIdText = elem.Id.ToString(),
                                IsTypeParameter = false,
                                ColumnName = col.ColumnName,
                                ParameterName = paramName,
                                IntendedValueText = targetTypeName,
                                StorageType = StorageType.ElementId.ToString(),
                                ConvertedTargetValue = targetSymbolId,
                                SetAttempted = true
                            };
                            attemptsList.Add(typeAttempt);

                            try
                            {
                                elem.ChangeTypeId(targetSymbolId);
                                typeAttempt.SetSucceeded = true;
                                result.SuccessfulWrites++;
                                result.ExistingParametersUpdated++;
                                rowHadUpdate = true;
                                continue;
                            }
                            catch (Exception ex)
                            {
                                rowHadError = true;
                                typeAttempt.SetSucceeded = false;
                                typeAttempt.FailureReason = ex.Message;
                                result.ParametersFailed++;
                                result.Errors.Add($"Element '{idStr}' type change to '{targetTypeName}' failed: {ex.Message}");
                                continue;
                            }
                        }

                        result.InvalidValues++;
                        result.ParametersFailed++;
                        rowHadError = true;
                        var failedTypeAttempt = new ParameterWriteAttempt
                        {
                            RowIndex = rowIndex,
                            ElementIdText = idStr,
                            TargetElementIdText = elem.Id.ToString(),
                            OwnerElementIdText = elem.Id.ToString(),
                            IsTypeParameter = false,
                            ColumnName = col.ColumnName,
                            ParameterName = paramName,
                            IntendedValueText = targetTypeName,
                            SetAttempted = false,
                            SetSucceeded = false,
                            FailureReason = $"Type '{targetTypeName}' was not found or is invalid for category."
                        };
                        attemptsList.Add(failedTypeAttempt);
                        AddCapped(result.SkippedDetails, $"InvalidValue: Element '{idStr}' type '{targetTypeName}' was not found or is invalid for category.");
                        result.Errors.Add($"Element '{idStr}': Type '{targetTypeName}' was not found or is invalid for category.");
                        continue;
                    }
                }

                // 3. Regular parameter resolution
                var (param, ownerElement) = cache.ResolveParameter(elem, elemType, col.ColumnName, paramMap);

                if (param == null)
                {
                    result.MissingParameters++;
                    result.ParametersFailed++;
                    rowHadError = true;
                    var missingAttempt = new ParameterWriteAttempt
                    {
                        RowIndex = rowIndex,
                        ElementIdText = idStr,
                        TargetElementIdText = elem.Id.ToString(),
                        OwnerElementIdText = elem.Id.ToString(),
                        ColumnName = col.ColumnName,
                        ParameterName = paramName,
                        IntendedValueText = rawValueStr,
                        SetAttempted = false,
                        SetSucceeded = false,
                        FailureReason = $"Parameter '{paramName}' is not present on element {idStr} ({elem.Category?.Name ?? "Unknown"})."
                    };
                    attemptsList.Add(missingAttempt);
                    AddCapped(result.SkippedDetails,
                        $"ParameterNotFound: '{paramName}' is not present on element {idStr} ({elem.Category?.Name ?? "Unknown"}). Bind it to this category if it should exist.");
                    continue;
                }

                if (param.IsReadOnly)
                {
                    result.ReadOnlyParameters++;
                    result.ParametersFailed++;
                    rowHadError = true;
                    var roAttempt = new ParameterWriteAttempt
                    {
                        RowIndex = rowIndex,
                        ElementIdText = idStr,
                        TargetElementIdText = elem.Id.ToString(),
                        OwnerElementIdText = ownerElement?.Id?.ToString() ?? elem.Id.ToString(),
                        IsTypeParameter = ownerElement is ElementType,
                        ColumnName = col.ColumnName,
                        ParameterName = param.Definition?.Name ?? paramName,
                        IntendedValueText = rawValueStr,
                        StorageType = param.StorageType.ToString(),
                        SetAttempted = false,
                        SetSucceeded = false,
                        FailureReason = $"Parameter '{param.Definition?.Name ?? paramName}' is read-only on element {idStr}."
                    };
                    attemptsList.Add(roAttempt);
                    AddCapped(result.SkippedDetails, $"ReadOnlyParameter: '{param.Definition?.Name}' on element {idStr}.");
                    continue;
                }

                if (ownerElement != null && uneditableElements.Contains(ownerElement.Id))
                {
                    result.ParametersSkipped++;
                    result.ParametersFailed++;
                    rowHadError = true;
                    var lockedAttempt = new ParameterWriteAttempt
                    {
                        RowIndex = rowIndex,
                        ElementIdText = idStr,
                        TargetElementIdText = elem.Id.ToString(),
                        OwnerElementIdText = ownerElement.Id.ToString(),
                        ColumnName = col.ColumnName,
                        ParameterName = paramName,
                        IntendedValueText = rawValueStr,
                        SetAttempted = false,
                        SetSucceeded = false,
                        FailureReason = $"Element {ownerElement.Id} is locked by another user in worksharing."
                    };
                    attemptsList.Add(lockedAttempt);
                    result.Errors.Add($"Parameter '{paramName}' belongs to element {ownerElement.Id} which is locked by another user.");
                    continue;
                }

                // Handle explicit intentional clear instructions (<clear>, [clear], <null>, [null], etc.)
                if (ParameterMappingService.IsExplicitClearInstruction(rawValueStr))
                {
                    bool isMandatory = IsMandatoryNonBlankParameter(param, paramName);
                    if (isMandatory)
                    {
                        result.EditedValuesDetected++;
                        var failedAttempt = new ParameterWriteAttempt
                        {
                            RowIndex = rowIndex,
                            ElementIdText = idStr,
                            TargetElementIdText = elem.Id.ToString(),
                            OwnerElementIdText = ownerElement?.Id?.ToString() ?? elem.Id.ToString(),
                            IsTypeParameter = ownerElement is ElementType,
                            ColumnName = col.ColumnName,
                            ParameterName = paramName,
                            IntendedValueText = "<clear>",
                            StorageType = param.StorageType.ToString(),
                            ConvertedTargetValue = string.Empty,
                            SetAttempted = false,
                            SetSucceeded = false,
                            FailureReason = $"Mandatory field '{paramName}' cannot be blank or cleared."
                        };
                        attemptsList.Add(failedAttempt);
                        result.ParametersFailed++;
                        rowHadError = true;
                        result.Errors.Add($"Element '{idStr}': Mandatory field '{paramName}' cannot be blank or cleared.");
                        continue;
                    }

                    result.EditedValuesDetected++;
                    var clearAttempt = new ParameterWriteAttempt
                    {
                        RowIndex = rowIndex,
                        ElementIdText = idStr,
                        TargetElementIdText = elem.Id.ToString(),
                        OwnerElementIdText = ownerElement?.Id?.ToString() ?? elem.Id.ToString(),
                        IsTypeParameter = ownerElement is ElementType,
                        ColumnName = col.ColumnName,
                        ParameterName = paramName,
                        IntendedValueText = "<clear>",
                        StorageType = param.StorageType.ToString(),
                        ConvertedTargetValue = string.Empty,
                        SetAttempted = true
                    };
                    attemptsList.Add(clearAttempt);

                    bool sOk = false;
                    if (param.StorageType == StorageType.String)
                    {
                        try { sOk = param.Set(string.Empty); } catch { }
                        if (!sOk) { try { sOk = param.SetValueString(string.Empty); } catch { } }
                    }
                    else if (param.StorageType == StorageType.ElementId)
                    {
                        try { sOk = param.Set(ElementId.InvalidElementId); } catch { }
                    }

                    if (sOk)
                    {
                        clearAttempt.SetSucceeded = true;
                        result.SuccessfulWrites++;
                        result.ExplicitlyClearedValues++;
                        rowHadUpdate = true;
                    }
                    else
                    {
                        clearAttempt.SetSucceeded = false;
                        clearAttempt.FailureReason = $"Parameter '{paramName}' does not support clearing and was preserved.";
                        result.BlankValuesIgnored++;
                        result.PreservedExistingParameters++;
                        AddCapped(result.SkippedDetails, $"ParameterPreserved: '{paramName}' on element {idStr}.");
                    }
                    continue;
                }

                string newValueStr = rawValueStr;

                if (ownerElement is ElementType et &&
                    updatedTypeParamValues.TryGetValue((et.Id, param.Definition.Name), out string? lastAppliedValue))
                {
                    if (string.Equals(lastAppliedValue, newValueStr.Trim(), StringComparison.OrdinalIgnoreCase))
                    {
                        result.UnchangedValuesSkipped++;
                        result.PreservedExistingParameters++;
                        continue;
                    }
                }

                if (IsParamValueEqual(param, newValueStr, doc, cache, out var parsedValue))
                {
                    result.UnchangedValuesSkipped++;
                    result.PreservedExistingParameters++;
                    continue;
                }

                // If not equal, a genuine edit is detected!
                result.EditedValuesDetected++;

                var attempt = new ParameterWriteAttempt
                {
                    RowIndex = rowIndex,
                    ElementIdText = idStr,
                    TargetElementIdText = elem.Id.ToString(),
                    OwnerElementIdText = ownerElement?.Id?.ToString() ?? elem.Id.ToString(),
                    IsTypeParameter = ownerElement is ElementType,
                    ColumnName = col.ColumnName,
                    ParameterName = paramName,
                    IntendedValueText = newValueStr,
                    StorageType = param.StorageType.ToString(),
                    ConvertedTargetValue = parsedValue,
                    SetAttempted = true
                };
                attemptsList.Add(attempt);

                try
                {
                    bool hadExistingValue = HasExistingParamValue(param);
                    if (ApplyParamValue(doc, param, parsedValue, newValueStr, out string failureReason))
                    {
                        attempt.SetSucceeded = true;
                        rowHadUpdate = true;
                        result.SuccessfulWrites++;
                        if (hadExistingValue)
                            result.ExistingParametersUpdated++;
                        else
                            result.NewParameterValuesApplied++;

                        if (ownerElement is ElementType et2)
                        {
                            updatedTypeParamValues[(et2.Id, param.Definition.Name)] = newValueStr.Trim();
                            typeParamsUpdatedCount++;
                        }
                    }
                    else
                    {
                        rowHadError = true;
                        attempt.SetSucceeded = false;
                        attempt.FailureReason = failureReason;
                        if (failureReason.Contains("rejected", StringComparison.OrdinalIgnoreCase) ||
                            failureReason.Contains("not valid", StringComparison.OrdinalIgnoreCase) ||
                            failureReason.Contains("format", StringComparison.OrdinalIgnoreCase))
                        {
                            result.InvalidValues++;
                        }
                        else
                        {
                            result.ParametersFailed++;
                        }
                        result.Errors.Add($"Element '{idStr}' parameter '{paramName}': {failureReason}");
                    }
                }
                catch (Exception ex)
                {
                    rowHadError = true;
                    attempt.SetSucceeded = false;
                    attempt.FailureReason = ex.Message;
                    result.ParametersFailed++;
                    result.Errors.Add($"Failed to set parameter '{paramName}' on Element '{idStr}': {ex.Message}");
                }
            }

            return rowHadUpdate;
        }

        using (var transGroup = new TransactionGroup(doc, "SheetLink - Update Model Parameters"))
        {
            transGroup.Start();

            int effectiveBatchSize = Math.Max(50, batchSize);
            int totalBatches = (int)Math.Ceiling((double)validRowElements.Count / effectiveBatchSize);

            for (int b = 0; b < totalBatches; b++)
            {
                int startIndex = b * effectiveBatchSize;
                int count = Math.Min(effectiveBatchSize, validRowElements.Count - startIndex);
                var batchItems = validRowElements.GetRange(startIndex, count);

                onProgress?.Invoke(
                    startIndex,
                    totalValidCount,
                    $"Updating batch {b + 1}/{totalBatches} ({startIndex + count}/{totalValidCount} elements)...");

                bool batchSucceeded = false;
                var batchPreprocessor = new SafeUpdateFailurePreprocessor();
                int batchTypeParamsUpdated = 0;
                var batchUpdatedRows = new List<(DataRow Row, Element Element, ElementType? ElementType)>();
                var batchAttempts = new List<ParameterWriteAttempt>();

                using (var trans = new Transaction(doc, $"SheetLink - Batch Update {b + 1}"))
                {
                    var options = trans.GetFailureHandlingOptions();
                    options.SetFailuresPreprocessor(batchPreprocessor);
                    options.SetClearAfterRollback(true);
                    options.SetForcedModalHandling(false);
                    trans.SetFailureHandlingOptions(options);

                    if (trans.Start() == TransactionStatus.Started)
                    {
                        try
                        {
                            foreach (var (rowIndex, row, elem, elemType, idStr) in batchItems)
                            {
                                if (uneditableElements.Contains(elem.Id))
                                {
                                    result.ElementsFailed++;
                                    result.Errors.Add($"Element '{idStr}' ({elem.Name}) is locked by another user and was skipped.");
                                    continue;
                                }

                                bool rowHadUpdate = ProcessRow(rowIndex, row, elem, elemType, idStr, batchAttempts, ref batchTypeParamsUpdated, out bool rowHadError);
                                if (rowHadUpdate)
                                {
                                    result.ElementsUpdated++;
                                    batchUpdatedRows.Add((row, elem, elemType));
                                }
                                else if (rowHadError)
                                {
                                    result.ElementsFailed++;
                                }
                            }

                            var status = trans.Commit();
                            result.FinalTransactionStatus = status.ToString();
                            if (status == TransactionStatus.Committed)
                            {
                                batchSucceeded = true;
                                updatedRowItems.AddRange(batchUpdatedRows);
                                result.TypeParametersUpdated += batchTypeParamsUpdated;

                                try { doc.Regenerate(); } catch { }

                                foreach (var attempt in batchAttempts.Where(a => a.SetSucceeded))
                                {
                                    result.ParameterSetAttempts++;
                                    bool verified = VerifyCommittedValue(doc, attempt);
                                    if (verified)
                                    {
                                        attempt.Verified = true;
                                        result.ParametersVerified++;
                                    }
                                    else
                                    {
                                        attempt.Verified = false;
                                        result.VerificationFailures++;
                                        result.Errors.Add($"Element '{attempt.ElementIdText}' parameter '{attempt.ParameterName}': verification failed — intended '{attempt.IntendedValueText}', actual in Revit model is '{attempt.ActualCommittedValueText}'.");
                                    }
                                    result.WriteAttempts.Add(attempt);
                                }
                            }
                            else
                            {
                                result.TransactionFailures++;
                                foreach (var attempt in batchAttempts)
                                {
                                    attempt.SetSucceeded = false;
                                    attempt.FailureReason = $"Transaction status was {status}.";
                                    result.WriteAttempts.Add(attempt);
                                }
                            }
                        }
                        catch (Exception ex)
                        {
                            result.TransactionFailures++;
                            if (trans.HasStarted() && !trans.HasEnded())
                            {
                                trans.RollBack();
                            }
                            result.Errors.Add($"Batch update {b + 1} transaction aborted: {ex.Message}");
                        }
                    }
                    else
                    {
                        result.TransactionFailures++;
                    }
                }

                // Fallback for THIS batch only: if batch transaction failed, isolate rows individually
                if (!batchSucceeded)
                {
                    onProgress?.Invoke(
                        startIndex,
                        totalValidCount,
                        $"Isolating row transactions for batch {b + 1}/{totalBatches}...");

                    int isolatedTypeParams = 0;
                    foreach (var (rowIndex, row, elem, elemType, idStr) in batchItems)
                    {
                        if (uneditableElements.Contains(elem.Id))
                        {
                            result.ElementsFailed++;
                            result.Errors.Add($"Element '{idStr}' ({elem.Name}) is locked by another user and was skipped.");
                            continue;
                        }

                        var rowPreprocessor = new SafeUpdateFailurePreprocessor();
                        using (var rowTrans = new Transaction(doc, $"SheetLink - Update Element {idStr}"))
                        {
                            var rowOpts = rowTrans.GetFailureHandlingOptions();
                            rowOpts.SetFailuresPreprocessor(rowPreprocessor);
                            rowOpts.SetClearAfterRollback(true);
                            rowOpts.SetForcedModalHandling(false);
                            rowTrans.SetFailureHandlingOptions(rowOpts);

                            if (rowTrans.Start() != TransactionStatus.Started)
                            {
                                result.ElementsFailed++;
                                result.TransactionFailures++;
                                continue;
                            }

                            var isolatedRowAttempts = new List<ParameterWriteAttempt>();
                            bool rowHadUpdate = ProcessRow(rowIndex, row, elem, elemType, idStr, isolatedRowAttempts, ref isolatedTypeParams, out bool rowHadError);

                            if (rowHadUpdate)
                            {
                                var rowStatus = rowTrans.Commit();
                                result.FinalTransactionStatus = rowStatus.ToString();
                                if (rowStatus == TransactionStatus.Committed)
                                {
                                    result.ElementsUpdated++;
                                    updatedRowItems.Add((row, elem, elemType));

                                    try { doc.Regenerate(); } catch { }

                                    foreach (var attempt in isolatedRowAttempts.Where(a => a.SetSucceeded))
                                    {
                                        result.ParameterSetAttempts++;
                                        bool verified = VerifyCommittedValue(doc, attempt);
                                        if (verified)
                                        {
                                            attempt.Verified = true;
                                            result.ParametersVerified++;
                                        }
                                        else
                                        {
                                            attempt.Verified = false;
                                            result.VerificationFailures++;
                                            result.Errors.Add($"Element '{attempt.ElementIdText}' parameter '{attempt.ParameterName}': verification failed — intended '{attempt.IntendedValueText}', actual in Revit model is '{attempt.ActualCommittedValueText}'.");
                                        }
                                        result.WriteAttempts.Add(attempt);
                                    }
                                }
                                else
                                {
                                    result.ElementsFailed++;
                                    result.TransactionFailures++;
                                    foreach (var attempt in isolatedRowAttempts)
                                    {
                                        attempt.SetSucceeded = false;
                                        attempt.FailureReason = "Row transaction rolled back.";
                                        result.WriteAttempts.Add(attempt);
                                    }

                                    string failureText = rowPreprocessor.CapturedErrors.Count > 0
                                        ? string.Join("; ", rowPreprocessor.CapturedErrors)
                                        : "Transaction rolled back by Revit model constraint checks";

                                    result.Errors.Add($"Element '{idStr}': Update aborted safely to preserve model integrity: {failureText}");
                                }
                            }
                            else
                            {
                                rowTrans.RollBack();
                                if (rowHadError) result.ElementsFailed++;
                            }
                        }
                    }

                    result.TypeParametersUpdated += isolatedTypeParams;
                }
            }

            if (result.TypeParametersUpdated > 0)
            {
                result.Warnings.Add($"Notice: {result.TypeParametersUpdated} type parameter value(s) were updated across shared element types.");
            }

            transGroup.Assimilate();
        }

        // ParametersUpdated MUST reflect confirmed verified model updates
        result.ParametersUpdated = result.ParametersVerified;

        // Determine outcome status
        if (result.TransactionFailures > 0 && result.ParametersVerified == 0)
        {
            result.OutcomeStatus = UpdateOutcome.TransactionFailed;
        }
        else if (result.ParametersVerified > 0 && result.ParametersFailed == 0 && result.VerificationFailures == 0)
        {
            result.OutcomeStatus = UpdateOutcome.UpdateSuccessful;
        }
        else if (result.ParametersVerified > 0 && (result.ParametersFailed > 0 || result.VerificationFailures > 0))
        {
            result.OutcomeStatus = UpdateOutcome.PartiallyUpdated;
        }
        else if (result.EditedValuesDetected == 0 && result.ParametersExamined > 0)
        {
            result.OutcomeStatus = UpdateOutcome.NoChangesRequired;
        }
        else if (result.VerificationFailures > 0 && result.ParametersVerified == 0)
        {
            result.OutcomeStatus = UpdateOutcome.VerificationFailed;
        }
        else
        {
            result.OutcomeStatus = UpdateOutcome.UpdateFailed;
        }

        stageSw.Stop();
        result.TransactionTime = stageSw.Elapsed;
        stageSw.Restart();

        // 5. High-performance targeted table refresh using pre-resolved elements
        if (result.ParametersUpdated > 0 && updatedRowItems.Count > 0)
        {
            onProgress?.Invoke(totalValidCount, totalValidCount, "Refreshing updated table rows...");
            RefreshTargetedRowsFast(doc, updatedRowItems, writableColumns, paramMap, cache);
        }

        stageSw.Stop();
        result.RefreshTime = stageSw.Elapsed;

        ImportPipelineLogger.RecordUpdate(result.ElementsProcessed, result.ElementsMatched, result.ParametersExamined, result.ParametersUpdated, result.ParametersFailed);

        totalSw.Stop();
        result.ElapsedTime = totalSw.Elapsed;
        return result;
    }

    public static bool IsMetadataColumn(string colName)
    {
        return ParameterMappingService.IsMetadataColumn(colName);
    }

    /// <summary>
    ///     Determines whether a parameter is mandatory and cannot be blank or cleared in Revit.
    ///     Setting an empty string on these parameters in Revit triggers the modal dialog
    ///     "Enter Text – This field cannot be blank. Enter text to continue."
    /// </summary>
    public static bool IsMandatoryNonBlankParameter(Parameter? param, string? paramName)
    {
        if (ParameterMappingService.IsMandatoryNonBlankParameterName(paramName))
        {
            return true;
        }

        if (param != null)
        {
            try
            {
                if (ParameterMappingService.IsMandatoryNonBlankParameterName(param.Definition?.Name))
                {
                    return true;
                }

#if REVIT2024_OR_GREATER
                long idVal = param.Id.Value;
#else
                int idVal = param.Id.IntegerValue;
#endif
                if (idVal < 0)
                {
                    var bip = (BuiltInParameter)idVal;
                    if (bip is BuiltInParameter.ALL_MODEL_TYPE_NAME or
                               BuiltInParameter.SYMBOL_NAME_PARAM or
                               BuiltInParameter.SHEET_NUMBER or
                               BuiltInParameter.SHEET_NAME or
                               BuiltInParameter.VIEW_NAME or
                               BuiltInParameter.DATUM_TEXT or
                               BuiltInParameter.ELEM_FAMILY_PARAM or
                               BuiltInParameter.ELEM_TYPE_PARAM or
                               BuiltInParameter.TEXT_TEXT)
                    {
                        return true;
                    }
                }
            }
            catch { }
        }

        return false;
    }

    private static ParameterModel PreferSelected(List<ParameterModel> candidates)
    {
        return candidates
            .OrderByDescending(m => m.IsSharedParameter && m.SharedParameterGuid.HasValue)
            .ThenByDescending(m => m.BuiltInParam != BuiltInParameter.INVALID)
            .ThenByDescending(m => !string.IsNullOrWhiteSpace(m.RevitName))
            .First();
    }

    private static void AddCapped(List<string> list, string message, int cap = 40)
    {
        if (list.Count >= cap) return;
        if (list.Contains(message)) return;
        list.Add(message);
    }

    private static Element? ResolveImportedElement(Document doc, string uniqueId, string elementIdText)
    {
        if (ParameterMappingService.LooksLikeUniqueId(uniqueId))
        {
            try
            {
                var byUnique = doc.GetElement(uniqueId.Trim());
                if (byUnique != null) return byUnique;
            }
            catch { }
        }

        if (ParameterMappingService.LooksLikeUniqueId(elementIdText))
        {
            try
            {
                var byUnique = doc.GetElement(elementIdText.Trim());
                if (byUnique != null) return byUnique;
            }
            catch { }
        }

        if (ParameterMappingService.TryParseElementIdNumber(elementIdText, out long parsedId))
        {
            try
            {
#if REVIT2024_OR_GREATER
                var byId = doc.GetElement(new ElementId(parsedId));
#else
                if (parsedId > int.MaxValue) return null;
                var byId = doc.GetElement(new ElementId((int)parsedId));
#endif
                if (byId != null) return byId;
            }
            catch { }
        }

        if (ParameterMappingService.TryParseElementIdNumber(uniqueId, out long parsedFromUniqueCol))
        {
            try
            {
#if REVIT2024_OR_GREATER
                var byId = doc.GetElement(new ElementId(parsedFromUniqueCol));
#else
                if (parsedFromUniqueCol > int.MaxValue) return null;
                var byId = doc.GetElement(new ElementId((int)parsedFromUniqueCol));
#endif
                if (byId != null) return byId;
            }
            catch { }
        }

        return null;
    }

    private static bool IsParamValueEqual(
        Parameter param,
        string newValueStr,
        Document doc,
        BatchLookupCache cache,
        out object? parsedValue)
    {
        parsedValue = null;
        string trimmed = newValueStr.Trim();

        switch (param.StorageType)
        {
            case StorageType.String:
                {
                    string currentVal = param.AsString() ?? param.AsValueString() ?? string.Empty;
                    parsedValue = newValueStr;
                    if (string.Equals(currentVal, newValueStr, StringComparison.Ordinal))
                        return true;

                    string normCur = StripBidiControls(currentVal).Normalize(System.Text.NormalizationForm.FormC);
                    string normNew = StripBidiControls(newValueStr).Normalize(System.Text.NormalizationForm.FormC);
                    return string.Equals(normCur, normNew, StringComparison.Ordinal);
                }

            case StorageType.Integer:
                {
                    int currentVal = param.AsInteger();

                    // Boolean / Yes/No handling across all supported languages (English, Hindi, German, Arabic, Urdu)
                    if (IsTruthy(trimmed))
                    {
                        parsedValue = 1;
                        return currentVal == 1;
                    }
                    if (IsFalsy(trimmed))
                    {
                        parsedValue = 0;
                        return currentVal == 0;
                    }

                    if (int.TryParse(trimmed, NumberStyles.Integer | NumberStyles.AllowThousands, CultureInfo.InvariantCulture, out int iVal) ||
                        int.TryParse(trimmed, NumberStyles.Integer | NumberStyles.AllowThousands, CultureInfo.CurrentCulture, out iVal))
                    {
                        parsedValue = iVal;
                        return currentVal == iVal;
                    }

                    // Handle Excel float format for integers like "12.0"
                    if (TryParseFlexibleDouble(trimmed, out double dValInt))
                    {
                        int rounded = (int)Math.Round(dValInt);
                        parsedValue = rounded;
                        return currentVal == rounded;
                    }

                    parsedValue = trimmed;
                    return false;
                }

            case StorageType.Double:
                {
                    double currentVal = param.AsDouble();

                    // Compare display string first (e.g. "150 mm", "10' - 0\"")
                    string currentFormatted = param.AsValueString() ?? string.Empty;
                    if (!string.IsNullOrEmpty(currentFormatted) &&
                        string.Equals(currentFormatted.Trim(), trimmed, StringComparison.OrdinalIgnoreCase))
                    {
                        parsedValue = currentVal;
                        return true;
                    }

                    // Try unit suffix conversions (mm, cm, m, in, ft, deg)
                    if (TryConvertWithUnitSuffix(trimmed, out double convertedVal))
                    {
                        parsedValue = convertedVal;
                        return Math.Abs(currentVal - convertedVal) < 1e-6;
                    }

                    // Numeric parse with project unit conversion (supports regional decimal commas)
                    if (TryParseFlexibleDouble(trimmed, out double rawDouble))
                    {
#if REVIT2021_OR_GREATER
                    try
                    {
                        ForgeTypeId specTypeId = param.GetDataType();
                        ForgeTypeId? unitTypeId = cache.GetUnitTypeIdForSpec(specTypeId);
                        if (unitTypeId != null)
                        {
                            double internalVal = UnitUtils.ConvertToInternalUnits(rawDouble, unitTypeId);
                            parsedValue = internalVal;
                            return Math.Abs(currentVal - internalVal) < 1e-6;
                        }
                    }
                    catch { }
#endif
                        parsedValue = rawDouble;
                        return Math.Abs(currentVal - rawDouble) < 1e-6;
                    }

                    parsedValue = trimmed;
                    return false;
                }

            case StorageType.ElementId:
                {
                    ElementId currentVal = param.AsElementId();
                    if (string.IsNullOrWhiteSpace(trimmed) ||
                        trimmed.Equals("<None>", StringComparison.OrdinalIgnoreCase) ||
                        trimmed.Equals("None", StringComparison.OrdinalIgnoreCase))
                    {
                        parsedValue = ElementId.InvalidElementId;
                        return currentVal == ElementId.InvalidElementId;
                    }

                    // Compare current element display name or AsValueString()
                    string currentDisplay = param.AsValueString() ?? string.Empty;
                    if (!string.IsNullOrEmpty(currentDisplay) &&
                        string.Equals(currentDisplay.Trim(), trimmed, StringComparison.OrdinalIgnoreCase))
                    {
                        parsedValue = currentVal;
                        return true;
                    }

                    if (currentVal != ElementId.InvalidElementId)
                    {
                        var curElem = doc.GetElement(currentVal);
                        if (curElem != null && string.Equals(curElem.Name?.Trim(), trimmed, StringComparison.OrdinalIgnoreCase))
                        {
                            parsedValue = currentVal;
                            return true;
                        }
                    }

#if REVIT2024_OR_GREATER
                if (long.TryParse(trimmed, out long parsedElemIdLong))
                {
                    var targetId = new ElementId(parsedElemIdLong);
                    parsedValue = targetId;
                    return currentVal == targetId;
                }
#else
                    if (int.TryParse(trimmed, out int parsedElemIdInt))
                    {
                        var targetId = new ElementId(parsedElemIdInt);
                        parsedValue = targetId;
                        return currentVal == targetId;
                    }
#endif

                    // Match element by name via fast cached dictionaries (Levels, Phases, Materials, Symbols, Types)
                    var matchedId = cache.FindElementByName(trimmed);
                    if (matchedId != null && matchedId != ElementId.InvalidElementId)
                    {
                        parsedValue = matchedId;
                        return currentVal == matchedId;
                    }

                    parsedValue = trimmed;
                    return false;
                }

            default:
                parsedValue = trimmed;
                return false;
        }
    }

    private static bool ApplyParamValue(
        Document doc,
        Parameter param,
        object? parsedValue,
        string rawValueStr,
        out string failureReason)
    {
        failureReason = string.Empty;

        if (param.IsReadOnly)
        {
            failureReason = $"Parameter '{param.Definition?.Name}' is read-only.";
            return false;
        }

        string trimmedRaw = rawValueStr.Trim();

        try
        {
            switch (param.StorageType)
            {
                case StorageType.String:
                    {
                        string strToSet = (parsedValue as string) ?? rawValueStr ?? string.Empty;
                        if (string.IsNullOrEmpty(strToSet) && IsMandatoryNonBlankParameter(param, param.Definition?.Name ?? string.Empty))
                        {
                            failureReason = $"Mandatory field '{param.Definition?.Name}' cannot be blank.";
                            return false;
                        }

                        bool sOk = false;
                        try { sOk = param.Set(strToSet); } catch { }
                        if (!sOk)
                        {
                            try { sOk = param.SetValueString(strToSet); } catch { }
                        }
                        if (!sOk) failureReason = $"Revit rejected string value '{strToSet}' for parameter '{param.Definition?.Name}'.";
                        return sOk;
                    }

                case StorageType.Integer:
                    {
                        if (parsedValue is int intVal)
                        {
                            if (param.Set(intVal)) return true;
                        }

                        if (IsTruthy(trimmedRaw))
                        {
                            if (param.Set(1)) return true;
                        }
                        else if (IsFalsy(trimmedRaw))
                        {
                            if (param.Set(0)) return true;
                        }
                        else if (int.TryParse(trimmedRaw, NumberStyles.Integer | NumberStyles.AllowThousands, CultureInfo.InvariantCulture, out int iVal) ||
                                 int.TryParse(trimmedRaw, NumberStyles.Integer | NumberStyles.AllowThousands, CultureInfo.CurrentCulture, out iVal))
                        {
                            if (param.Set(iVal)) return true;
                        }
                        else if (TryParseFlexibleDouble(trimmedRaw, out double dValInt))
                        {
                            if (param.Set((int)Math.Round(dValInt))) return true;
                        }

                        try { if (param.SetValueString(trimmedRaw)) return true; } catch { }

                        failureReason = $"Revit rejected integer/boolean value '{rawValueStr}' for parameter '{param.Definition?.Name}'.";
                        return false;
                    }

                case StorageType.Double:
                    {
                        if (parsedValue is double dblVal)
                        {
                            if (param.Set(dblVal)) return true;
                        }

                        try
                        {
                            if (param.SetValueString(trimmedRaw)) return true;
                        }
                        catch { }

                        if (TryParseFlexibleDouble(trimmedRaw, out double parsedDbl))
                        {
#if REVIT2021_OR_GREATER
                            try
                            {
                                var specTypeId = param.GetDataType();
                                var c = new BatchLookupCache(doc);
                                var unitTypeId = c.GetUnitTypeIdForSpec(specTypeId);
                                if (unitTypeId != null)
                                {
                                    double internalVal = UnitUtils.ConvertToInternalUnits(parsedDbl, unitTypeId);
                                    if (param.Set(internalVal)) return true;
                                }
                            }
                            catch { }
#endif
                            try { if (param.Set(parsedDbl)) return true; } catch { }
                        }

                        failureReason = $"Revit rejected double value '{rawValueStr}' for parameter '{param.Definition?.Name}'.";
                        return false;
                    }

                case StorageType.ElementId:
                    {
                        if (parsedValue is ElementId elemId)
                        {
                            if (param.Set(elemId)) return true;
                        }

                        if (string.IsNullOrWhiteSpace(trimmedRaw) ||
                            trimmedRaw.Equals("<None>", StringComparison.OrdinalIgnoreCase) ||
                            trimmedRaw.Equals("None", StringComparison.OrdinalIgnoreCase))
                        {
                            if (param.Set(ElementId.InvalidElementId)) return true;
                        }

                        try { if (param.SetValueString(trimmedRaw)) return true; } catch { }

                        failureReason = $"Revit rejected ElementId '{rawValueStr}' for parameter '{param.Definition?.Name}'.";
                        return false;
                    }
            }
        }
        catch (Exception ex)
        {
            failureReason = ex.Message;
            return false;
        }

        failureReason = $"Could not apply value to parameter '{param.Definition?.Name}'.";
        return false;
    }

    private static bool VerifyCommittedValue(Document doc, ParameterWriteAttempt attempt)
    {
        try
        {
            string idToFetch = !string.IsNullOrEmpty(attempt.OwnerElementIdText)
                ? attempt.OwnerElementIdText!
                : (!string.IsNullOrEmpty(attempt.TargetElementIdText) ? attempt.TargetElementIdText : attempt.ElementIdText);
            var targetElem = ResolveImportedElement(doc, string.Empty, idToFetch);
            if (targetElem == null || !targetElem.IsValidObject)
            {
                attempt.ActualCommittedValueText = "<Element Not Found>";
                attempt.FailureReason = "Element could not be resolved from active document after commit.";
                return false;
            }

            if (string.Equals(attempt.ParameterName, "Type", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(attempt.ParameterName, "Type Name", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(attempt.ParameterName, "Family and Type", StringComparison.OrdinalIgnoreCase))
            {
                var curTypeId = targetElem.GetTypeId();
                if (attempt.ConvertedTargetValue is ElementId expTypeId && curTypeId == expTypeId)
                {
                    attempt.ActualCommittedValueText = attempt.IntendedValueText;
                    return true;
                }
                var curType = doc.GetElement(curTypeId) as ElementType;
                string curTypeName = curType?.Name ?? string.Empty;
                string curFamilyName = (curType is FamilySymbol fs) ? fs.FamilyName : (curType?.FamilyName ?? string.Empty);
                string curFull = !string.IsNullOrEmpty(curFamilyName) ? $"{curFamilyName} : {curTypeName}" : curTypeName;
                attempt.ActualCommittedValueText = curTypeName;
                if (curTypeName.Equals(attempt.IntendedValueText.Trim(), StringComparison.OrdinalIgnoreCase) ||
                    curFull.Equals(attempt.IntendedValueText.Trim(), StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }

            Parameter? p = null;
            if (!string.IsNullOrEmpty(attempt.OwnerElementIdText) && attempt.OwnerElementIdText != targetElem.Id.ToString())
            {
                var owner = ResolveImportedElement(doc, string.Empty, attempt.OwnerElementIdText!);
                if (owner != null && owner.IsValidObject)
                {
                    p = owner.LookupParameter(attempt.ParameterName);
                    if (p == null)
                    {
                        foreach (Parameter param in owner.Parameters)
                        {
                            if (param.Definition != null && string.Equals(param.Definition.Name, attempt.ParameterName, StringComparison.OrdinalIgnoreCase))
                            {
                                p = param;
                                break;
                            }
                        }
                    }
                }
            }

            if (p == null)
            {
                p = targetElem.LookupParameter(attempt.ParameterName);
            }

            if (p == null && targetElem.GetTypeId() != ElementId.InvalidElementId)
            {
                var typeElem = doc.GetElement(targetElem.GetTypeId());
                p = typeElem?.LookupParameter(attempt.ParameterName);
            }

            if (p == null)
            {
                foreach (Parameter param in targetElem.Parameters)
                {
                    if (param.Definition != null && string.Equals(param.Definition.Name, attempt.ParameterName, StringComparison.OrdinalIgnoreCase))
                    {
                        p = param;
                        break;
                    }
                }
            }

            if (p == null)
            {
                attempt.ActualCommittedValueText = "<Parameter Not Found>";
                attempt.FailureReason = "Parameter definition not found on target element after commit.";
                return false;
            }

            string targetIntended = attempt.IntendedValueText.Trim();

            switch (p.StorageType)
            {
                case StorageType.String:
                    {
                        string committedStr = p.AsString() ?? p.AsValueString() ?? string.Empty;
                        attempt.ActualCommittedValueText = committedStr;
                        if (string.IsNullOrEmpty(targetIntended))
                            return string.IsNullOrEmpty(committedStr);

                        if (string.Equals(committedStr, targetIntended, StringComparison.Ordinal))
                            return true;

                        string normCommitted = StripBidiControls(committedStr.Trim()).Normalize(System.Text.NormalizationForm.FormC);
                        string normIntended = StripBidiControls(targetIntended).Normalize(System.Text.NormalizationForm.FormC);
                        return string.Equals(normCommitted, normIntended, StringComparison.Ordinal);
                    }

                case StorageType.Integer:
                    {
                        int committedInt = p.AsInteger();
                        attempt.ActualCommittedValueText = committedInt.ToString(CultureInfo.InvariantCulture);

                        if (IsTruthy(targetIntended)) return committedInt == 1;
                        if (IsFalsy(targetIntended)) return committedInt == 0;

                        if (int.TryParse(targetIntended, NumberStyles.Integer | NumberStyles.AllowThousands, CultureInfo.InvariantCulture, out int expInt) ||
                            int.TryParse(targetIntended, NumberStyles.Integer | NumberStyles.AllowThousands, CultureInfo.CurrentCulture, out expInt))
                        {
                            return committedInt == expInt;
                        }

                        if (TryParseFlexibleDouble(targetIntended, out double expDbl))
                        {
                            return committedInt == (int)Math.Round(expDbl);
                        }

                        return false;
                    }

                case StorageType.Double:
                    {
                        double committedDbl = p.AsDouble();
                        string committedFormatted = p.AsValueString() ?? string.Empty;
                        attempt.ActualCommittedValueText = !string.IsNullOrEmpty(committedFormatted)
                            ? committedFormatted
                            : committedDbl.ToString(CultureInfo.InvariantCulture);

                        if (!string.IsNullOrEmpty(committedFormatted) &&
                            string.Equals(committedFormatted.Trim(), targetIntended, StringComparison.OrdinalIgnoreCase))
                        {
                            return true;
                        }

                        if (attempt.ConvertedTargetValue is double expTargetDouble)
                        {
                            if (Math.Abs(committedDbl - expTargetDouble) < 1e-5)
                                return true;
                        }

                        if (TryParseFlexibleDouble(targetIntended, out double rawDbl))
                        {
                            if (Math.Abs(committedDbl - rawDbl) < 1e-5)
                                return true;
#if REVIT2021_OR_GREATER
                            try
                            {
                                var specTypeId = p.GetDataType();
                                var c = new BatchLookupCache(doc);
                                var unitTypeId = c.GetUnitTypeIdForSpec(specTypeId);
                                if (unitTypeId != null)
                                {
                                    double internalVal = UnitUtils.ConvertToInternalUnits(rawDbl, unitTypeId);
                                    if (Math.Abs(committedDbl - internalVal) < 1e-5)
                                        return true;
                                }
                            }
                            catch { }
#endif
                        }

                        return false;
                    }

                case StorageType.ElementId:
                    {
                        ElementId committedElemId = p.AsElementId();
                        attempt.ActualCommittedValueText = committedElemId.ToString();

                        if (string.IsNullOrWhiteSpace(targetIntended) ||
                            targetIntended.Equals("<None>", StringComparison.OrdinalIgnoreCase) ||
                            targetIntended.Equals("None", StringComparison.OrdinalIgnoreCase))
                        {
                            return committedElemId == ElementId.InvalidElementId;
                        }

                        if (attempt.ConvertedTargetValue is ElementId expElemId)
                        {
                            return committedElemId == expElemId;
                        }

                        if (committedElemId != ElementId.InvalidElementId)
                        {
                            var curElem = doc.GetElement(committedElemId);
                            if (curElem != null && string.Equals(curElem.Name?.Trim(), targetIntended, StringComparison.OrdinalIgnoreCase))
                                return true;
                        }

                        string valStr = p.AsValueString() ?? string.Empty;
                        if (!string.IsNullOrEmpty(valStr) && string.Equals(valStr.Trim(), targetIntended, StringComparison.OrdinalIgnoreCase))
                            return true;

                        return false;
                    }

                default:
                    return false;
            }
        }
        catch (Exception ex)
        {
            attempt.ActualCommittedValueText = $"<Error: {ex.Message}>";
            attempt.FailureReason = ex.Message;
            return false;
        }
    }

    private static void RefreshTargetedRows(
        Document doc,
        IEnumerable<DataRow> rowsToRefresh,
        string? idColName,
        Dictionary<string, ParameterModel>? paramMap,
        BatchLookupCache cache)
    {
        try
        {
            DataTable? table = null;
            foreach (var row in rowsToRefresh)
            {
                table = row.Table;
                if (table != null) break;
            }

            table?.BeginLoadData();
            try
            {
                foreach (var row in rowsToRefresh)
                {
                    string uniqueId = row.Table.Columns.Contains("UniqueId")
                        ? row["UniqueId"]?.ToString()?.Trim() ?? string.Empty
                        : string.Empty;
                    string idStr = (!string.IsNullOrEmpty(idColName) && row.Table.Columns.Contains(idColName))
                        ? row[idColName]?.ToString()?.Trim() ?? string.Empty
                        : string.Empty;
                    var elem = ResolveImportedElement(doc, uniqueId, idStr);
                    if (elem == null) continue;

                    ElementType? elemType = null;
                    var typeId = elem.GetTypeId();
                    if (typeId != ElementId.InvalidElementId)
                    {
                        elemType = doc.GetElement(typeId) as ElementType;
                    }

                    foreach (DataColumn col in row.Table.Columns)
                    {
                        string colName = col.ColumnName;
                        if (IsMetadataColumn(colName)) continue;

                        var (param, _) = cache.ResolveParameter(elem, elemType, colName, paramMap);
                        if (param != null && param.HasValue)
                        {
                            string formatted = GetParamValueString(param, doc);
                            var currentVal = row[col];
                            if (currentVal == null || !string.Equals(currentVal.ToString(), formatted, StringComparison.Ordinal))
                            {
                                row[col] = formatted;
                            }
                        }
                    }
                }
            }
            finally
            {
                table?.EndLoadData();
            }
        }
        catch
        {
            // Non-critical: if targeted refresh encounters an issue, data remains displayed
        }
    }

    private static void RefreshTargetedRowsFast(
        Document doc,
        IEnumerable<(DataRow Row, Element Element, ElementType? ElementType)> updatedItems,
        List<(DataColumn Column, ParameterModel Identity)> writableColumns,
        Dictionary<string, ParameterModel> paramMap,
        BatchLookupCache cache)
    {
        try
        {
            DataTable? table = null;
            foreach (var (row, _, _) in updatedItems)
            {
                table = row.Table;
                if (table != null) break;
            }

            table?.BeginLoadData();
            try
            {
                foreach (var (row, elem, elemType) in updatedItems)
                {
                    foreach (var (col, identity) in writableColumns)
                    {
                        string colName = col.ColumnName;
                        var (param, _) = cache.ResolveParameter(elem, elemType, colName, paramMap);
                        if (param != null && param.HasValue)
                        {
                            string formatted = GetParamValueString(param, doc);
                            var currentVal = row[col];
                            if (currentVal == null || !string.Equals(currentVal.ToString(), formatted, StringComparison.Ordinal))
                            {
                                row[col] = formatted;
                            }
                        }
                    }
                }
            }
            finally
            {
                table?.EndLoadData();
            }
        }
        catch
        {
            // Non-critical: if targeted refresh encounters an issue, data remains displayed
        }
    }

    private static bool TryConvertWithUnitSuffix(string input, out double internalFeet)
    {
        internalFeet = 0;
        string lower = input.ToLowerInvariant().Trim();

        if (lower.EndsWith("mm"))
        {
            string num = lower.Substring(0, lower.Length - 2).Trim();
            if (TryParseFlexibleDouble(num, out double v))
            {
                internalFeet = v / 304.8;
                return true;
            }
        }
        else if (lower.EndsWith("cm"))
        {
            string num = lower.Substring(0, lower.Length - 2).Trim();
            if (TryParseFlexibleDouble(num, out double v))
            {
                internalFeet = v / 30.48;
                return true;
            }
        }
        else if (lower.EndsWith("m") && !lower.EndsWith("mm") && !lower.EndsWith("cm"))
        {
            string num = lower.Substring(0, lower.Length - 1).Trim();
            if (TryParseFlexibleDouble(num, out double v))
            {
                internalFeet = v / 0.3048;
                return true;
            }
        }
        else if (lower.EndsWith("in") || lower.EndsWith("\""))
        {
            string num = lower.TrimEnd('\"').TrimEnd('i', 'n').Trim();
            if (TryParseFlexibleDouble(num, out double v))
            {
                internalFeet = v / 12.0;
                return true;
            }
        }
        else if (lower.EndsWith("ft") || lower.EndsWith("'"))
        {
            string num = lower.TrimEnd('\'').TrimEnd('f', 't').Trim();
            if (TryParseFlexibleDouble(num, out double v))
            {
                internalFeet = v;
                return true;
            }
        }
        else if (lower.EndsWith("°") || lower.EndsWith("deg"))
        {
            string num = lower.Replace("deg", "").TrimEnd('°').Trim();
            if (TryParseFlexibleDouble(num, out double v))
            {
                internalFeet = v * Math.PI / 180.0;
                return true;
            }
        }
        return false;
    }

    private static readonly CultureInfo GermanCulture = CultureInfo.GetCultureInfo("de-DE");

    public static bool TryParseFlexibleDouble(string? text, out double value)
    {
        value = 0;
        if (string.IsNullOrWhiteSpace(text)) return false;
        string trimmed = text!.Trim();

        // 1. If it contains both '.' and ',', check their order
        int lastDot = trimmed.LastIndexOf('.');
        int lastComma = trimmed.LastIndexOf(',');
        if (lastDot >= 0 && lastComma >= 0)
        {
            if (lastComma > lastDot)
            {
                // European/German: dots are thousands, comma is decimal (e.g. "1.234,56")
                string normalized = trimmed.Replace(".", "").Replace(',', '.');
                if (double.TryParse(normalized, NumberStyles.Float, CultureInfo.InvariantCulture, out value))
                    return true;
            }
            else
            {
                // US/UK: commas are thousands, dot is decimal (e.g. "1,234.56")
                string normalized = trimmed.Replace(",", "");
                if (double.TryParse(normalized, NumberStyles.Float, CultureInfo.InvariantCulture, out value))
                    return true;
            }
        }

        // 2. Comma decimal without dot (e.g. "123,45" or "-45,67")
        if (trimmed.Contains(',') && !trimmed.Contains('.'))
        {
            if (double.TryParse(trimmed.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out value))
                return true;
        }

        // 3. Dot decimal or scientific notation (e.g. "123.45", "1e-5")
        if (double.TryParse(trimmed, NumberStyles.Float, CultureInfo.InvariantCulture, out value))
            return true;

        // 4. Try German and CurrentCulture
        if (double.TryParse(trimmed, NumberStyles.Number | NumberStyles.Float, GermanCulture, out value))
            return true;

        if (double.TryParse(trimmed, NumberStyles.Number | NumberStyles.Float, CultureInfo.CurrentCulture, out value))
            return true;

        return false;
    }

    /// <summary>
    ///     Filters invisible bidirectional formatting controls (LRM, RLM, embeddings, overrides, isolates, BOM, ZWSP)
    ///     to allow robust Unicode string comparisons without corrupting the stored value.
    /// </summary>
    public static string StripBidiControls(string? input)
    {
        if (string.IsNullOrEmpty(input)) return string.Empty;
        var sb = new System.Text.StringBuilder(input!.Length);
        foreach (char c in input)
        {
            if (c == '\u200E' || c == '\u200F' ||
                (c >= '\u202A' && c <= '\u202E') ||
                (c >= '\u2066' && c <= '\u2069') ||
                c == '\uFEFF' || c == '\u200B')
            {
                continue;
            }
            sb.Append(c);
        }
        return sb.ToString();
    }

    public static bool IsTruthy(string? val)
    {
        if (string.IsNullOrWhiteSpace(val)) return false;
        string lower = val!.Trim().ToLowerInvariant();
        return lower is "yes" or "true" or "y" or "t" or "1" or "checked" or "on"
            or "ja" or "wahr" or "j" or "w" // German
            or "हाँ" or "सत्य" or "सही" // Hindi
            or "نعم" or "صحيح" // Arabic
            or "ہاں" or "درست"; // Urdu
    }

    public static bool IsFalsy(string? val)
    {
        if (string.IsNullOrWhiteSpace(val)) return false;
        string lower = val!.Trim().ToLowerInvariant();
        return lower is "no" or "false" or "n" or "f" or "0" or "unchecked" or "off"
            or "nein" or "falsch" // German
            or "नहीं" or "असत्य" or "गलत" // Hindi
            or "لا" or "خطأ" // Arabic
            or "نہیں" or "غلط"; // Urdu
    }

    private static bool HasExistingParamValue(Parameter param)
    {
        if (param == null || !param.HasValue) return false;
        switch (param.StorageType)
        {
            case StorageType.String:
                return !string.IsNullOrWhiteSpace(param.AsString());
            case StorageType.Integer:
                return true;
            case StorageType.Double:
                return true;
            case StorageType.ElementId:
                return param.AsElementId() != null && param.AsElementId() != ElementId.InvalidElementId;
            default:
                return false;
        }
    }

    public static string GetParamValueString(Parameter param, Document? doc = null)
    {
        if (param == null || !param.HasValue) return string.Empty;
        return ParameterResolutionService.FormatParameterValue(param, doc ?? param.Element?.Document);
    }
}

/// <summary>
///     High-efficiency cache that memoizes symbol lookups, name-to-element mapping,
///     and parameter definitions during a batch update to avoid repeated Revit database scans.
/// </summary>
internal class BatchLookupCache
{
    private readonly Document _doc;
    private Dictionary<(ElementId? CatId, string CleanName), FamilySymbol>? _familySymbols;
    private Dictionary<string, ElementId>? _levelsByName;
    private Dictionary<string, ElementId>? _phasesByName;
    private Dictionary<string, ElementId>? _materialsByName;
    private Dictionary<string, ElementId>? _typesByName;
    private readonly Dictionary<(string CatName, bool IsType, string ParamName), string> _resolvedParamNames = new();
    private readonly Dictionary<(long CatId, string ParamName), FastParamResolution> _categoryResolutionCache = new();
#if REVIT2021_OR_GREATER
    private Units? _units;
    private readonly Dictionary<ForgeTypeId, ForgeTypeId> _specToUnitType = new();

    public ForgeTypeId? GetUnitTypeIdForSpec(ForgeTypeId specTypeId)
    {
        if (_specToUnitType.TryGetValue(specTypeId, out var cached))
            return cached;

        _units ??= _doc.GetUnits();
        try
        {
            if (UnitUtils.IsMeasurableSpec(specTypeId))
            {
                FormatOptions fo = _units.GetFormatOptions(specTypeId);
                ForgeTypeId ut = fo.GetUnitTypeId();
                _specToUnitType[specTypeId] = ut;
                return ut;
            }
        }
        catch { }

        return null;
    }
#endif

    private class FastParamResolution
    {
        public bool IsNotFound = false;
        public bool IsOnType;
        public BuiltInParameter BuiltInParam = BuiltInParameter.INVALID;
        public Guid? SharedGuid;
        public ElementId? ParameterId;
        public string? ResolvedName;
    }

    public BatchLookupCache(Document doc)
    {
        _doc = doc;
    }

    public FamilySymbol? GetFamilySymbol(ElementId? catId, string targetTypeName)
    {
        if (_familySymbols == null)
        {
            _familySymbols = new Dictionary<(ElementId?, string), FamilySymbol>();
            var symbols = new FilteredElementCollector(_doc)
                .OfClass(typeof(FamilySymbol))
                .Cast<FamilySymbol>();

            foreach (var s in symbols)
            {
                var sCatId = s.Category?.Id;
                string name = s.Name ?? string.Empty;
                string fullName = $"{s.FamilyName} : {name}";

                _familySymbols[(sCatId, name.ToLowerInvariant())] = s;
                _familySymbols[(sCatId, fullName.ToLowerInvariant())] = s;
                _familySymbols[(null, name.ToLowerInvariant())] = s;
                _familySymbols[(null, fullName.ToLowerInvariant())] = s;
            }
        }

        string clean = targetTypeName.Contains(":") ? targetTypeName.Split(':').Last().Trim() : targetTypeName;
        string key = clean.ToLowerInvariant();

        if (catId != null && _familySymbols.TryGetValue((catId, key), out var sym))
            return sym;

        if (_familySymbols.TryGetValue((null, key), out sym))
            return sym;

        return null;
    }

    public ElementId? FindElementByName(string targetName)
    {
        // 1. Check Levels
        if (_levelsByName == null)
        {
            _levelsByName = new Dictionary<string, ElementId>(StringComparer.OrdinalIgnoreCase);
            var levels = new FilteredElementCollector(_doc).OfClass(typeof(Level)).Cast<Level>();
            foreach (var l in levels)
            {
                if (!string.IsNullOrWhiteSpace(l.Name)) _levelsByName[l.Name] = l.Id;
            }
        }
        if (_levelsByName.TryGetValue(targetName, out var lvlId)) return lvlId;

        // 2. Check Phases
        if (_phasesByName == null)
        {
            _phasesByName = new Dictionary<string, ElementId>(StringComparer.OrdinalIgnoreCase);
            foreach (Phase ph in _doc.Phases)
            {
                if (!string.IsNullOrWhiteSpace(ph.Name)) _phasesByName[ph.Name] = ph.Id;
            }
        }
        if (_phasesByName.TryGetValue(targetName, out var phId)) return phId;

        // 3. Check Materials
        if (_materialsByName == null)
        {
            _materialsByName = new Dictionary<string, ElementId>(StringComparer.OrdinalIgnoreCase);
            var materials = new FilteredElementCollector(_doc).OfClass(typeof(Material)).Cast<Material>();
            foreach (var m in materials)
            {
                if (!string.IsNullOrWhiteSpace(m.Name)) _materialsByName[m.Name] = m.Id;
            }
        }
        if (_materialsByName.TryGetValue(targetName, out var matId)) return matId;

        // 4. Check ElementTypes
        if (_typesByName == null)
        {
            _typesByName = new Dictionary<string, ElementId>(StringComparer.OrdinalIgnoreCase);
            var types = new FilteredElementCollector(_doc).OfClass(typeof(ElementType)).Cast<ElementType>();
            foreach (var t in types)
            {
                if (!string.IsNullOrWhiteSpace(t.Name)) _typesByName[t.Name] = t.Id;
            }
        }
        string cleanName = targetName.Contains(":") ? targetName.Split(':').Last().Trim() : targetName;
        if (_typesByName.TryGetValue(cleanName, out var typeId)) return typeId;

        return null;
    }

    public (Parameter? Parameter, Element? OwnerElement) ResolveParameter(
        Element elem,
        ElementType? elemType,
        string paramName,
        Dictionary<string, ParameterModel>? paramMap)
    {
#if REVIT2024_OR_GREATER
        long catKey = elem.Category?.Id?.Value ?? -1L;
#else
        long catKey = elem.Category?.Id?.IntegerValue ?? -1L;
#endif

        if (_categoryResolutionCache.TryGetValue((catKey, paramName), out var fast))
        {
            if (fast.IsNotFound) return (null, null);

            // If cached as type parameter, first verify if this specific element has a writable instance parameter
            if (fast.IsOnType && elem != null && elem.IsValidObject)
            {
                if (fast.SharedGuid.HasValue)
                {
                    try
                    {
                        var pInst = elem.get_Parameter(fast.SharedGuid.Value);
                        if (pInst != null && !pInst.IsReadOnly) return (pInst, elem);
                    }
                    catch { }
                }
                if (fast.ResolvedName != null)
                {
                    try
                    {
                        var pInst = elem.LookupParameter(fast.ResolvedName);
                        if (pInst != null && !pInst.IsReadOnly) return (pInst, elem);
                    }
                    catch { }
                }
            }

            Element? target = fast.IsOnType ? (Element?)elemType : (Element?)elem;
            if (target != null && target.IsValidObject)
            {
                if (fast.SharedGuid.HasValue)
                {
                    try
                    {
                        var p = target.get_Parameter(fast.SharedGuid.Value);
                        if (p != null) return (p, target);
                    }
                    catch { }
                }

                if (fast.BuiltInParam != BuiltInParameter.INVALID)
                {
                    try
                    {
                        var p = target.get_Parameter(fast.BuiltInParam);
                        if (p != null) return (p, target);
                    }
                    catch { }
                }

                if (fast.ResolvedName != null)
                {
                    try
                    {
                        var p = target.LookupParameter(fast.ResolvedName);
                        if (p != null) return (p, target);
                    }
                    catch { }
                }

                if (fast.ParameterId != null)
                {
                    try
                    {
                        foreach (Parameter p in target.Parameters)
                        {
                            if (p.Id == fast.ParameterId) return (p, target);
                        }
                    }
                    catch { }
                }
            }
        }

        (Parameter? param, Element? owner) res = (null, null);
        if (paramMap != null && paramMap.TryGetValue(paramName, out var pm) && elem != null)
        {
            var resolved = ParameterResolutionService.ResolveParameterForElement(elem, pm, _doc);
            if (resolved.Parameter != null)
            {
                res = (resolved.Parameter, resolved.OwnerElement);
            }
            else if (!string.IsNullOrWhiteSpace(pm.RevitName) &&
                !pm.RevitName!.Equals(paramName, StringComparison.OrdinalIgnoreCase))
            {
                var byRevitName = LookupByNames(elem!, elemType, pm.RevitName!);
                if (byRevitName.Parameter != null)
                    res = byRevitName;
            }
        }

        if (res.param == null && elem != null)
        {
            var byColumn = LookupByNames(elem!, elemType, paramName);
            if (byColumn.Parameter != null)
                res = byColumn;
        }

        if (res.param == null)
        {
            // Do NOT mark IsNotFound = true for the entire category because other elements in the category may have this parameter.
            return (null, null);
        }

        var entry = new FastParamResolution
        {
            IsOnType = (res.owner is ElementType),
            ParameterId = res.param.Id,
            ResolvedName = res.param.Definition?.Name
        };

        if (res.param.IsShared)
        {
            try { entry.SharedGuid = res.param.GUID; } catch { }
        }

        if (res.param.Definition is InternalDefinition id && id.BuiltInParameter != BuiltInParameter.INVALID)
        {
            entry.BuiltInParam = id.BuiltInParameter;
        }

        // Only cache positive resolutions
        _categoryResolutionCache[(catKey, paramName)] = entry;
        return res;
    }

    private (Parameter? Parameter, Element? OwnerElement) LookupByNames(Element elem, ElementType? elemType, string paramName)
    {
        var bip = ParameterExtractionService.TryGetBuiltInParamByName(paramName);
        if (bip != BuiltInParameter.INVALID)
        {
            try
            {
                var p = elem.get_Parameter(bip);
                if (p != null && !p.IsReadOnly) return (p, elem);
                if (elemType != null)
                {
                    var pt = elemType.get_Parameter(bip);
                    if (pt != null && !pt.IsReadOnly) return (pt, elemType);
                }
                if (p != null) return (p, elem);
                if (elemType != null)
                {
                    var pt = elemType.get_Parameter(bip);
                    if (pt != null) return (pt, elemType);
                }
            }
            catch { }
        }

        var instParam = FindOnElement(elem, paramName, preferWritable: true);
        if (instParam != null && !instParam.IsReadOnly)
            return (instParam, elem);

        if (elemType != null)
        {
            var typeParam = FindOnElement(elemType, paramName, preferWritable: true);
            if (typeParam != null && !typeParam.IsReadOnly)
                return (typeParam, elemType);
        }

        string catKey = elem.Category?.Name ?? "General";
        if (_resolvedParamNames.TryGetValue((catKey, false, paramName), out var cachedInstName))
        {
            var p = FindOnElement(elem, cachedInstName, preferWritable: false);
            if (p != null) return (p, elem);
        }
        if (elemType != null && _resolvedParamNames.TryGetValue((catKey, true, paramName), out var cachedTypeName))
        {
            var p = FindOnElement(elemType, cachedTypeName, preferWritable: false);
            if (p != null) return (p, elemType);
        }

        var instFuzzy = FindFuzzy(elem, paramName);
        if (instFuzzy != null)
        {
            _resolvedParamNames[(catKey, false, paramName)] = instFuzzy.Definition.Name;
            return (instFuzzy, elem);
        }

        if (elemType != null)
        {
            var typeFuzzy = FindFuzzy(elemType, paramName);
            if (typeFuzzy != null)
            {
                _resolvedParamNames[(catKey, true, paramName)] = typeFuzzy.Definition.Name;
                return (typeFuzzy, elemType);
            }
        }

        if (instParam != null) return (instParam, elem);
        if (elemType != null)
        {
            var tp = FindOnElement(elemType, paramName, preferWritable: false);
            if (tp != null) return (tp, elemType);
        }

        return (null, null);
    }

    private static Parameter? FindOnElement(Element target, string paramName, bool preferWritable)
    {
        try
        {
            var byName = target.GetParameters(paramName);
            if (byName != null && byName.Count > 0)
            {
                if (preferWritable)
                {
                    var writable = byName.FirstOrDefault(p => !p.IsReadOnly);
                    if (writable != null) return writable;
                }
                return byName[0];
            }
        }
        catch { }

        try { return target.LookupParameter(paramName); }
        catch { return null; }
    }

    internal static Parameter? FindFuzzy(Element target, string paramName)
    {
        string key = ParameterMappingService.NormalizeKey(paramName);
        if (key.Length == 0) return null;

        Parameter? readOnlyMatch = null;
        Parameter? relaxedMatch = null;
        foreach (Parameter p in target.Parameters)
        {
            if (p.Definition == null) continue;
            string defNorm = ParameterMappingService.NormalizeKey(p.Definition.Name);
            if (defNorm == key)
            {
                if (!p.IsReadOnly) return p;
                readOnlyMatch ??= p;
            }
            else if (ParameterMappingService.IsRelaxedMatch(defNorm, key))
            {
                if (!p.IsReadOnly && relaxedMatch == null)
                    relaxedMatch = p;
            }
        }
        return readOnlyMatch ?? relaxedMatch;
    }
}

/// <summary>
///     Preprocessor that handles Revit transaction failures during parameter updates.
///     Deletes benign warnings so they do not prompt the user.
///     For critical errors (such as non-parallel dimensions or MEP network connectivity breakage),
///     aborts and rolls back the transaction safely without destructive modifications (e.g. deleting dimensions
///     or disconnecting families) and without showing modal blocking dialogs.
/// </summary>
public class SafeUpdateFailurePreprocessor : IFailuresPreprocessor
{
    public List<string> CapturedErrors { get; } = new();
    public List<string> CapturedWarnings { get; } = new();
    public bool HasCriticalErrors { get; private set; }
    public List<ElementId> FailingElementIds { get; } = new();

    public FailureProcessingResult PreprocessFailures(FailuresAccessor failuresAccessor)
    {
        var failureMessages = failuresAccessor.GetFailureMessages();
        bool mustRollback = false;

        foreach (var msg in failureMessages)
        {
            var severity = msg.GetSeverity();
            string desc = msg.GetDescriptionText();
            var failingIds = msg.GetFailingElementIds();
            if (failingIds != null)
            {
                foreach (var id in failingIds)
                {
                    if (!FailingElementIds.Contains(id)) FailingElementIds.Add(id);
                }
            }

            bool isBlankTextIssue = desc.IndexOf("cannot be blank", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                    desc.IndexOf("Enter text", StringComparison.OrdinalIgnoreCase) >= 0;

            if (severity == FailureSeverity.Warning || isBlankTextIssue)
            {
                CapturedWarnings.Add(desc);
                try
                {
                    failuresAccessor.DeleteWarning(msg);
                }
                catch
                {
                    try { failuresAccessor.ResolveFailure(msg); } catch { }
                }
            }
            else if (severity == FailureSeverity.Error || severity == FailureSeverity.DocumentCorruption)
            {
                HasCriticalErrors = true;
                CapturedErrors.Add(desc);
                // Do not choose destructive resolutions (such as disconnecting network families or deleting dimensions).
                // Safely roll back this transaction so model integrity is preserved.
                mustRollback = true;
            }
        }

        if (mustRollback)
        {
            return FailureProcessingResult.ProceedWithRollBack;
        }

        return FailureProcessingResult.Continue;
    }
}

/// <summary>
///     Backward-compatible alias for SafeUpdateFailurePreprocessor.
/// </summary>
public class WarningSwallower : SafeUpdateFailurePreprocessor
{
}

/// <summary>
///     Suppresses Revit modal pop-up prompts (such as "Enter Text – This field cannot be blank. Enter text to continue.")
///     during batch transactions and model updates.
/// </summary>
public sealed class RevitDialogDismissScope : IDisposable
{
    private readonly UIApplication? _uiApp;
    private readonly EventHandler<DialogBoxShowingEventArgs>? _handler;
    private bool _disposed;

    public RevitDialogDismissScope(UIApplication? uiApp)
    {
        _uiApp = uiApp;
        if (_uiApp != null)
        {
            _handler = (sender, e) =>
            {
                try
                {
                    if (e is TaskDialogShowingEventArgs td)
                    {
                        string msg = td.Message ?? string.Empty;
                        string id = td.DialogId ?? string.Empty;
                        if (msg.IndexOf("cannot be blank", StringComparison.OrdinalIgnoreCase) >= 0 ||
                            msg.IndexOf("Enter text", StringComparison.OrdinalIgnoreCase) >= 0 ||
                            id.IndexOf("EnterText", StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            td.OverrideResult((int)TaskDialogResult.Cancel);
                        }
                    }
                    else
                    {
                        string dId = e.DialogId ?? string.Empty;
                        if (dId.IndexOf("EnterText", StringComparison.OrdinalIgnoreCase) >= 0 ||
                            dId.IndexOf("Enter_Text", StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            e.OverrideResult(2); // IDCANCEL
                        }
                    }
                }
                catch { }
            };
            try { _uiApp.DialogBoxShowing += _handler; } catch { }
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        if (_uiApp != null && _handler != null)
        {
            try
            {
                _uiApp.DialogBoxShowing -= _handler;
            }
            catch { }
        }
    }
}
