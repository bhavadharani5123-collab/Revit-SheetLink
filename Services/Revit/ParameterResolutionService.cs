using System;
using System.Collections.Generic;
using Autodesk.Revit.DB;
using SheetLink.Models;

namespace SheetLink.Services.Revit;

/// <summary>
///     Centralized service for resolving Revit parameters and formatting values
///     across all SheetLink tabs (Model Categories, Annotation Categories, Elements, Spatial)
///     and Update Model transactions.
/// </summary>
public static class ParameterResolutionService
{
    /// <summary>
    ///     Resolves the actual Revit Parameter on the target element using preserved parameter identity:
    ///     1. BuiltInParameter (when valid)
    ///     2. SharedParameterGuid (when valid)
    ///     3. ParameterElementId (when valid)
    ///     4. Parameter definition matching
    ///     5. Name lookup as fallback
    /// </summary>
    public static Parameter? ResolveParameter(Element? target, ParameterModel pm, Document? doc = null)
    {
        if (target == null || !target.IsValidObject || pm == null) return null;

        Parameter? p = null;

        // 1. SharedParameterGuid when valid (preferred over name when duplicates exist)
        if (pm.IsSharedParameter && pm.SharedParameterGuid.HasValue && pm.SharedParameterGuid.Value != Guid.Empty)
        {
            try
            {
                var sp = target.get_Parameter(pm.SharedParameterGuid.Value);
                if (sp != null) return sp;
            }
            catch { }
        }

        // 2. BuiltInParameter when valid
        BuiltInParameter bip = pm.BuiltInParam;
        if (bip != BuiltInParameter.INVALID)
        {
            try
            {
                var bp = target.get_Parameter(bip);
                if (bp != null) return bp;
            }
            catch { }
        }

        // 3. Name lookup via heading and actual definition name
        foreach (string candidate in DistinctNames(pm))
        {
            try
            {
                var paramsByName = target.GetParameters(candidate);
                if (paramsByName != null && paramsByName.Count > 0)
                {
                    var writable = paramsByName.FirstOrDefault(x => !x.IsReadOnly);
                    var withVal = paramsByName.FirstOrDefault(x => x.HasValue);
                    p = writable ?? withVal ?? paramsByName[0];
                    if (p != null) return p;
                }
            }
            catch { }

            try
            {
                p = target.LookupParameter(candidate);
                if (p != null) return p;
            }
            catch { }
        }

        // 4. ParameterElementId when valid
        if (pm.ParameterElementId != null && pm.ParameterElementId != ElementId.InvalidElementId)
        {
            try
            {
                foreach (Parameter param in target.Parameters)
                {
                    if (param.Id == pm.ParameterElementId)
                        return param;
                }
            }
            catch { }
        }

        // 5. If we found a name-matched parameter earlier (even if HasValue was false), return it
        if (p != null) return p;

        // 5.5. Normalized name fallback over target.Parameters (handles hyphens, underscores, casing)
        string normName = Import.ParameterMappingService.NormalizeKey(pm.Name);
        string normRevitName = Import.ParameterMappingService.NormalizeKey(pm.RevitName);
        if (normName.Length > 0 || normRevitName.Length > 0)
        {
            try
            {
                Parameter? readOnlyMatch = null;
                Parameter? relaxedMatch = null;
                foreach (Parameter param in target.Parameters)
                {
                    if (param.Definition == null) continue;
                    string defNorm = Import.ParameterMappingService.NormalizeKey(param.Definition.Name);
                    if (defNorm == normName || (normRevitName.Length > 0 && defNorm == normRevitName))
                    {
                        if (!param.IsReadOnly) return param;
                        readOnlyMatch ??= param;
                    }
                    else if (Import.ParameterMappingService.IsRelaxedMatch(defNorm, normName) ||
                             (normRevitName.Length > 0 && Import.ParameterMappingService.IsRelaxedMatch(defNorm, normRevitName)))
                    {
                        if (!param.IsReadOnly && relaxedMatch == null)
                            relaxedMatch = param;
                    }
                }
                if (readOnlyMatch != null) return readOnlyMatch;
                if (relaxedMatch != null) return relaxedMatch;
            }
            catch { }
        }

        // 6. Name-to-BIP fallback if BuiltInParam was not resolved during extraction
        if (!string.IsNullOrWhiteSpace(pm.Name))
        {
            var fallbackBip = ParameterExtractionService.TryGetBuiltInParamByName(pm.Name);
            if (fallbackBip != BuiltInParameter.INVALID)
            {
                try
                {
                    var bp = target.get_Parameter(fallbackBip);
                    if (bp != null) return bp;
                }
                catch { }
            }
        }

        return null;
    }

    private static IEnumerable<string> DistinctNames(ParameterModel pm)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var name in new[] { pm.RevitName, pm.Name })
        {
            if (string.IsNullOrWhiteSpace(name)) continue;
            if (seen.Add(name!)) yield return name!;
        }
    }

    /// <summary>
    ///     Resolves the actual Parameter for an element considering instance vs. type:
    ///     - If marked as Type, checks ElementType first then Element instance.
    ///     - If marked as Instance, checks Element instance first then ElementType.
    ///     - An existing parameter is always returned even if currently empty (HasValue == false).
    /// </summary>
    public static (Parameter? Parameter, Element? OwnerElement) ResolveParameterForElement(Element elem, ParameterModel pm, Document doc)
    {
        if (elem == null || !elem.IsValidObject || pm == null || doc == null)
            return (null, null);

        ElementType? typeElem = null;
        if (elem is ElementType et)
        {
            typeElem = et;
        }
        else
        {
            var typeId = elem.GetTypeId();
            if (typeId != ElementId.InvalidElementId)
            {
                try { typeElem = doc.GetElement(typeId) as ElementType; } catch { }
            }
        }

        if (pm.IsType && typeElem != null)
        {
            var tp = ResolveParameter(typeElem, pm, doc);
            if (tp != null && !tp.IsReadOnly) return (tp, typeElem);

            var ip = ResolveParameter(elem, pm, doc);
            if (ip != null && !ip.IsReadOnly) return (ip, elem);

            if (tp != null) return (tp, typeElem);
            if (ip != null) return (ip, elem);
        }
        else
        {
            var ip = ResolveParameter(elem, pm, doc);
            if (ip != null && !ip.IsReadOnly) return (ip, elem);

            if (typeElem != null)
            {
                var tp = ResolveParameter(typeElem, pm, doc);
                if (tp != null && !tp.IsReadOnly) return (tp, typeElem);
            }

            if (ip != null) return (ip, elem);
            if (typeElem != null)
            {
                var tp = ResolveParameter(typeElem, pm, doc);
                if (tp != null) return (tp, typeElem);
            }
        }

        return (null, null);
    }

    /// <summary>
    ///     Converts a Revit Parameter value to a readable string based on StorageType and Revit formatting.
    /// </summary>
    public static string FormatParameterValue(Parameter? param, Document? doc = null)
    {
        if (param == null) return string.Empty;

        if (doc == null && param.Element != null && param.Element.IsValidObject)
        {
            doc = param.Element.Document;
        }

        try
        {
            switch (param.StorageType)
            {
                case StorageType.String:
                    var strVal = param.AsString();
                    if (!string.IsNullOrWhiteSpace(strVal)) return strVal;
                    var strVal2 = param.AsValueString();
                    if (!string.IsNullOrWhiteSpace(strVal2)) return strVal2;
                    return string.Empty;

                case StorageType.Integer:
                    // Yes/No boolean parameter formatting
                    try
                    {
                        var dt = param.Definition.GetDataType();
                        if (dt == SpecTypeId.Boolean.YesNo)
                            return param.AsInteger() == 1 ? "Yes" : "No";
                    }
                    catch { }

                    var intValStr = param.AsValueString();
                    if (!string.IsNullOrWhiteSpace(intValStr)) return intValStr;
                    if (param.HasValue) return param.AsInteger().ToString();
                    return string.Empty;

                case StorageType.Double:
                    var dblValStr = param.AsValueString();
                    if (!string.IsNullOrWhiteSpace(dblValStr)) return dblValStr;
                    if (param.HasValue) return param.AsDouble().ToString("G");
                    return string.Empty;

                case StorageType.ElementId:
                    var valStr = param.AsValueString();
                    if (!string.IsNullOrWhiteSpace(valStr))
                        return valStr;

                    var eid = param.AsElementId();
                    if (eid == null || eid == ElementId.InvalidElementId) return string.Empty;

                    if (doc != null)
                    {
                        var targetElem = doc.GetElement(eid);
                        if (targetElem != null)
                        {
                            if (targetElem is FamilySymbol fs)
                            {
                                string fname = fs.Family?.Name ?? string.Empty;
                                string tname = fs.Name ?? string.Empty;
                                if (!string.IsNullOrWhiteSpace(fname) && !string.IsNullOrWhiteSpace(tname) &&
                                    !fname.Equals(tname, StringComparison.OrdinalIgnoreCase))
                                    return $"{fname} : {tname}";
                                return !string.IsNullOrWhiteSpace(fname) ? fname : tname;
                            }
                            if (targetElem is Family fam && !string.IsNullOrWhiteSpace(fam.Name))
                                return fam.Name;
                            if (targetElem is ElementType elemType)
                            {
                                string fname = elemType.FamilyName ?? string.Empty;
                                string tname = elemType.Name ?? string.Empty;
                                if (!string.IsNullOrWhiteSpace(fname) && !string.IsNullOrWhiteSpace(tname) &&
                                    !fname.Equals(tname, StringComparison.OrdinalIgnoreCase))
                                    return $"{fname} : {tname}";
                                return !string.IsNullOrWhiteSpace(fname) ? fname : tname;
                            }
                            if (targetElem is Level lvl && !string.IsNullOrWhiteSpace(lvl.Name))
                                return lvl.Name;
                            if (targetElem is Phase ph && !string.IsNullOrWhiteSpace(ph.Name))
                                return ph.Name;
                            if (targetElem is Material mat && !string.IsNullOrWhiteSpace(mat.Name))
                                return mat.Name;
                            if (!string.IsNullOrWhiteSpace(targetElem.Name))
                                return targetElem.Name;
                        }
                    }
                    return string.Empty;

                default:
                    return param.AsValueString() ?? string.Empty;
            }
        }
        catch
        {
            return string.Empty;
        }
    }

    /// <summary>
    ///     Reads the formatted value of a ParameterModel on an Element.
    ///     Handles built-in properties (Family, Type, Category, Level, Room geometry) when appropriate,
    ///     then resolves the Parameter on the instance/type via preserved identity and formats it.
    /// </summary>
    public static string ReadValue(Element elem, ParameterModel pm, Document doc)
    {
        if (elem == null || !elem.IsValidObject || pm == null || doc == null)
            return string.Empty;

        string name = pm.Name;

        // 1. Direct standard Revit element properties lookup (Family, Type, Category, Level, Name)
        if (name.Equals("Family", StringComparison.OrdinalIgnoreCase) ||
            name.Equals("Family Name", StringComparison.OrdinalIgnoreCase))
        {
            var (fName, _, _) = ElementProvider.GetFamilyAndTypeInfo(elem, doc);
            if (!string.IsNullOrWhiteSpace(fName)) return fName;
        }
        else if (name.Equals("Type", StringComparison.OrdinalIgnoreCase) ||
                 name.Equals("Type Name", StringComparison.OrdinalIgnoreCase))
        {
            var (_, tName, _) = ElementProvider.GetFamilyAndTypeInfo(elem, doc);
            if (!string.IsNullOrWhiteSpace(tName)) return tName;
        }
        else if (name.Equals("Family and Type", StringComparison.OrdinalIgnoreCase))
        {
            var (_, _, fat) = ElementProvider.GetFamilyAndTypeInfo(elem, doc);
            if (!string.IsNullOrWhiteSpace(fat)) return fat;
        }
        else if (name.Equals("Category", StringComparison.OrdinalIgnoreCase) ||
                 name.Equals("Category Name", StringComparison.OrdinalIgnoreCase))
        {
            string? catName = elem.Category?.Name;
            if (!string.IsNullOrWhiteSpace(catName)) return catName!;
        }
        else if (name.Equals("Element Name", StringComparison.OrdinalIgnoreCase))
        {
            if (!string.IsNullOrWhiteSpace(elem.Name)) return elem.Name!;
        }

        // 2. Resolve via preserved parameter identity on element or type
        var (param, _) = ResolveParameterForElement(elem, pm, doc);
        if (param != null)
        {
            string formatted = FormatParameterValue(param, doc);
            if (!string.IsNullOrWhiteSpace(formatted)) return formatted;
        }

        // 3. Fallback for spatial and specialized elements where properties exist on the C# class
        if (elem.LevelId != null && elem.LevelId != ElementId.InvalidElementId &&
            (name.Equals("Level", StringComparison.OrdinalIgnoreCase) ||
             name.Equals("Reference Level", StringComparison.OrdinalIgnoreCase) ||
             name.Equals("Schedule Level", StringComparison.OrdinalIgnoreCase) ||
             name.Equals("Base Constraint", StringComparison.OrdinalIgnoreCase) ||
             name.Equals("Base Level", StringComparison.OrdinalIgnoreCase)))
        {
            var lvl = doc.GetElement(elem.LevelId);
            if (lvl != null && !string.IsNullOrWhiteSpace(lvl.Name))
                return lvl.Name;
        }

        if (elem is Autodesk.Revit.DB.Architecture.Room room)
        {
            if (name.Equals("Area", StringComparison.OrdinalIgnoreCase) && room.Area > 0)
                return room.Area.ToString("F2");
            if (name.Equals("Perimeter", StringComparison.OrdinalIgnoreCase) && room.Perimeter > 0)
                return room.Perimeter.ToString("F2");
            if (name.Equals("Volume", StringComparison.OrdinalIgnoreCase) && room.Volume > 0)
                return room.Volume.ToString("F2");
            if (name.Equals("Unbounded Height", StringComparison.OrdinalIgnoreCase) && room.UnboundedHeight > 0)
                return room.UnboundedHeight.ToString("F2");
            if (name.Equals("Number", StringComparison.OrdinalIgnoreCase) || name.Equals("Room Number", StringComparison.OrdinalIgnoreCase))
                return room.Number ?? string.Empty;
            if (name.Equals("Name", StringComparison.OrdinalIgnoreCase) || name.Equals("Room Name", StringComparison.OrdinalIgnoreCase))
                return room.Name ?? string.Empty;
        }
        else if (elem is Autodesk.Revit.DB.Mechanical.Space space)
        {
            if (name.Equals("Area", StringComparison.OrdinalIgnoreCase) && space.Area > 0)
                return space.Area.ToString("F2");
            if (name.Equals("Perimeter", StringComparison.OrdinalIgnoreCase) && space.Perimeter > 0)
                return space.Perimeter.ToString("F2");
            if (name.Equals("Volume", StringComparison.OrdinalIgnoreCase) && space.Volume > 0)
                return space.Volume.ToString("F2");
            if (name.Equals("Unbounded Height", StringComparison.OrdinalIgnoreCase) && space.UnboundedHeight > 0)
                return space.UnboundedHeight.ToString("F2");
            if (name.Equals("Number", StringComparison.OrdinalIgnoreCase) || name.Equals("Space Number", StringComparison.OrdinalIgnoreCase))
                return space.Number ?? string.Empty;
            if (name.Equals("Name", StringComparison.OrdinalIgnoreCase) || name.Equals("Space Name", StringComparison.OrdinalIgnoreCase))
                return space.Name ?? string.Empty;
        }
        else if (elem is Autodesk.Revit.DB.Area areaElem)
        {
            if (name.Equals("Area", StringComparison.OrdinalIgnoreCase) && areaElem.Area > 0)
                return areaElem.Area.ToString("F2");
            if (name.Equals("Perimeter", StringComparison.OrdinalIgnoreCase) && areaElem.Perimeter > 0)
                return areaElem.Perimeter.ToString("F2");
        }

        return string.Empty;
    }
}
