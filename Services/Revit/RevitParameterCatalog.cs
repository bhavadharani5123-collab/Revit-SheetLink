using System;
using System.Collections.Generic;
using Autodesk.Revit.DB;
using SheetLink.Models;
using SheetLink.Services.Import;

namespace SheetLink.Services.Revit;

/// <summary>
///     Indexes project/shared/built-in parameter identities so spreadsheet columns can be
///     resolved by name or GUID without requiring the user to rename every header.
/// </summary>
public sealed class RevitParameterCatalog
{
    private readonly Document _doc;
    private readonly Dictionary<string, ParameterModel> _byNormalizedName = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<Guid, ParameterModel> _byGuid = new();

    public RevitParameterCatalog(Document doc, IEnumerable<ParameterModel>? selectedParameters = null, IEnumerable<Element>? sampleElements = null)
    {
        _doc = doc;
        IndexBindings();
        IndexSharedParameterElements();
        IndexSchedules();
        IndexFamilySymbols();
        if (selectedParameters != null)
            IndexSelected(selectedParameters);
        if (sampleElements != null)
            IndexElements(sampleElements);
    }

    public void RegisterResolvedParameter(string name, string? revitName = null, bool isType = false, string dataType = "Text", Guid? guid = null)
    {
        var pm = new ParameterModel
        {
            Name = name,
            RevitName = revitName ?? name,
            IsType = isType,
            IsInstance = !isType,
            ParameterType = dataType,
            ParameterSource = "Resolved",
            IsReadOnly = false,
            SharedParameterGuid = guid,
            IsSharedParameter = guid.HasValue && guid.Value != Guid.Empty
        };
        Add(pm);
    }

    public ParameterModel? Find(string? columnName, ParameterColumnMapping? configured, ParameterModel? selected)
    {
        if (configured != null)
        {
            if (Guid.TryParse(configured.SharedParameterGuid, out var cfgGuid) &&
                cfgGuid != Guid.Empty &&
                _byGuid.TryGetValue(cfgGuid, out var byCfgGuid))
            {
                return CloneWithNames(byCfgGuid, columnName, configured.ParameterName, configured.IsType);
            }

            if (!string.IsNullOrWhiteSpace(configured.ParameterName))
            {
                var byCfgName = FindByName(configured.ParameterName);
                if (byCfgName != null)
                    return CloneWithNames(byCfgName, columnName, configured.ParameterName, configured.IsType);

                return new ParameterModel
                {
                    Name = columnName ?? configured.ParameterName,
                    RevitName = configured.ParameterName,
                    IsType = configured.IsType,
                    IsInstance = !configured.IsType,
                    SharedParameterGuid = Guid.TryParse(configured.SharedParameterGuid, out var g) ? g : null,
                    IsSharedParameter = Guid.TryParse(configured.SharedParameterGuid, out var g2) && g2 != Guid.Empty,
                    ParameterSource = "Mapped"
                };
            }
        }

        if (selected != null && HasIdentity(selected))
            return selected;

        var byName = FindByName(columnName);
        if (byName != null)
            return CloneWithNames(byName, columnName, byName.RevitName ?? byName.Name, byName.IsType);

        if (selected != null)
            return selected;

        return null;
    }

    public ParameterModel? FindByName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return null;
        string key = ParameterMappingService.NormalizeKey(name);
        if (key.Length == 0) return null;
        if (_byNormalizedName.TryGetValue(key, out var pm))
            return pm;

        var bip = ParameterExtractionService.TryGetBuiltInParamByName(name!);
        if (bip != BuiltInParameter.INVALID)
        {
            return new ParameterModel
            {
                Name = name!,
                RevitName = name!,
                BuiltInParam = bip,
                ParameterSource = "BuiltIn",
                IsInstance = true
            };
        }

        // Relaxed match across indexed parameters
        foreach (var kvp in _byNormalizedName)
        {
            if (ParameterMappingService.IsRelaxedMatch(kvp.Key, key))
                return kvp.Value;
        }

        return null;
    }

    public bool ExistsInProject(string? name)
    {
        return FindByName(name) != null;
    }

    private void IndexBindings()
    {
        try
        {
            var bindingMap = _doc.ParameterBindings;
            if (bindingMap == null) return;

            var it = bindingMap.ForwardIterator();
            while (it.MoveNext())
            {
                var def = it.Key;
                if (def == null || string.IsNullOrWhiteSpace(def.Name)) continue;
                if (it.Current is not ElementBinding binding) continue;

                var pm = new ParameterModel
                {
                    Name = def.Name,
                    RevitName = def.Name,
                    ParameterSource = def is ExternalDefinition ? "Shared" : "Project",
                    IsInstance = binding is InstanceBinding,
                    IsType = binding is not InstanceBinding,
                    IsReadOnly = false
                };

                if (def is ExternalDefinition extDef)
                {
                    pm.IsSharedParameter = true;
                    try { pm.SharedParameterGuid = extDef.GUID; } catch { }
                }
                else if (def is InternalDefinition intDef)
                {
                    try { pm.BuiltInParam = intDef.BuiltInParameter; } catch { }
                    try { pm.ParameterElementId = intDef.Id; } catch { }
                }

                Add(pm);
            }
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Error indexing parameter bindings: {ex.Message}");
        }
    }

    private void IndexSharedParameterElements()
    {
        try
        {
            var elements = new FilteredElementCollector(_doc)
                .OfClass(typeof(SharedParameterElement))
                .Cast<SharedParameterElement>();

            foreach (var spe in elements)
            {
                var def = spe.GetDefinition();
                string name = def?.Name ?? spe.Name;
                if (string.IsNullOrWhiteSpace(name)) continue;

                bool isType = false;
                bool isInstance = true;
                if (_byGuid.TryGetValue(spe.GuidValue, out var existing))
                {
                    isType = existing.IsType;
                    isInstance = existing.IsInstance;
                }

                var pm = new ParameterModel
                {
                    Name = name,
                    RevitName = name,
                    ParameterSource = "Shared",
                    IsSharedParameter = true,
                    SharedParameterGuid = spe.GuidValue,
                    ParameterElementId = spe.Id,
                    IsInstance = isInstance,
                    IsType = isType
                };
                Add(pm);
            }
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Error indexing shared parameters: {ex.Message}");
        }
    }

    private void IndexSchedules()
    {
        try
        {
            var schedules = new FilteredElementCollector(_doc)
                .OfClass(typeof(ViewSchedule))
                .Cast<ViewSchedule>();

            foreach (var sched in schedules)
            {
                if (sched.IsTemplate) continue;
                try
                {
                    var fields = ScheduleProvider.GetScheduleFields(sched, _doc);
                    foreach (var f in fields)
                    {
                        Add(f);
                    }
                }
                catch { }
            }
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Error indexing schedules: {ex.Message}");
        }
    }

    private void IndexFamilySymbols()
    {
        try
        {
            var symbols = new FilteredElementCollector(_doc)
                .OfClass(typeof(FamilySymbol))
                .Cast<FamilySymbol>()
                .Take(250);

            foreach (var s in symbols)
            {
                IndexElementParameters(s, isType: true);
            }
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Error indexing family symbols: {ex.Message}");
        }
    }

    private void IndexSelected(IEnumerable<ParameterModel> selectedParameters)
    {
        foreach (var pm in selectedParameters)
        {
            if (pm == null || string.IsNullOrWhiteSpace(pm.Name)) continue;
            Add(pm);
        }
    }

    public void IndexElements(IEnumerable<Element> elements)
    {
        if (elements == null) return;
        try
        {
            var seenTypeIds = new HashSet<ElementId>();
            foreach (var elem in elements)
            {
                if (elem == null || !elem.IsValidObject) continue;
                IndexElementParameters(elem, isType: false);

                var typeId = elem.GetTypeId();
                if (typeId != ElementId.InvalidElementId && seenTypeIds.Add(typeId))
                {
                    try
                    {
                        var typeElem = _doc.GetElement(typeId);
                        if (typeElem != null && typeElem.IsValidObject)
                            IndexElementParameters(typeElem, isType: true);
                    }
                    catch { }
                }
            }
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Error indexing element parameters: {ex.Message}");
        }
    }

    private void IndexElementParameters(Element elem, bool isType)
    {
        if (elem == null || !elem.IsValidObject) return;
        try
        {
            foreach (Parameter p in elem.Parameters)
            {
                if (p.Definition == null || string.IsNullOrWhiteSpace(p.Definition.Name)) continue;
                string pName = p.Definition.Name;
                if (ParameterMappingService.IsMetadataColumn(pName)) continue;

                var pm = new ParameterModel
                {
                    Name = pName,
                    RevitName = pName,
                    ParameterType = p.StorageType.ToString(),
                    ParameterSource = p.IsShared ? "Shared" : (isType ? "Family Type" : "Family Instance"),
                    IsInstance = !isType,
                    IsType = isType,
                    IsReadOnly = p.IsReadOnly,
                    IsSelected = false
                };

                if (p.IsShared)
                {
                    try { pm.SharedParameterGuid = p.GUID; pm.IsSharedParameter = true; } catch { }
                }
                else if (p.Definition is InternalDefinition id)
                {
                    try { pm.BuiltInParam = id.BuiltInParameter; } catch { }
                    try { pm.ParameterElementId = id.Id; } catch { }
                }

                Add(pm);
            }
        }
        catch { }
    }

    private void Add(ParameterModel pm)
    {
        void IndexName(string? name)
        {
            string key = ParameterMappingService.NormalizeKey(name);
            if (key.Length == 0) return;
            if (!_byNormalizedName.TryGetValue(key, out var existing) || Prefer(pm, existing))
                _byNormalizedName[key] = pm;
        }

        IndexName(pm.Name);
        IndexName(pm.RevitName);

        if (pm.IsSharedParameter && pm.SharedParameterGuid.HasValue && pm.SharedParameterGuid.Value != Guid.Empty)
        {
            var guid = pm.SharedParameterGuid.Value;
            if (!_byGuid.TryGetValue(guid, out var existing) || Prefer(pm, existing))
                _byGuid[guid] = pm;
        }
    }

    private static bool Prefer(ParameterModel candidate, ParameterModel existing)
    {
        int Score(ParameterModel m)
        {
            int s = 0;
            if (m.IsSharedParameter && m.SharedParameterGuid.HasValue) s += 8;
            if (m.BuiltInParam != BuiltInParameter.INVALID) s += 4;
            if (m.ParameterElementId != null) s += 2;
            if (!m.IsReadOnly) s += 2;
            if (!string.IsNullOrWhiteSpace(m.RevitName)) s += 1;
            return s;
        }
        return Score(candidate) > Score(existing);
    }

    private static bool HasIdentity(ParameterModel pm)
    {
        return pm.IsSharedParameter && pm.SharedParameterGuid.HasValue && pm.SharedParameterGuid.Value != Guid.Empty
               || pm.BuiltInParam != BuiltInParameter.INVALID
               || pm.ParameterElementId != null && pm.ParameterElementId != ElementId.InvalidElementId
               || (!string.IsNullOrWhiteSpace(pm.RevitName) && !string.Equals(pm.ParameterSource, "Imported", StringComparison.OrdinalIgnoreCase));
    }

    private static ParameterModel CloneWithNames(ParameterModel source, string? columnName, string? revitName, bool isType)
    {
        var clone = source.Clone();
        if (!string.IsNullOrWhiteSpace(columnName))
            clone.Name = columnName!;
        if (!string.IsNullOrWhiteSpace(revitName))
            clone.RevitName = revitName!;
        clone.IsType = isType || source.IsType;
        clone.IsInstance = !clone.IsType;
        return clone;
    }
}
