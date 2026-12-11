using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using SheetLink.Models;

namespace SheetLink.Services.Revit;

/// <summary>
///     Queries real Revit elements from a Revit document based on category and scope.
/// </summary>
public static class ElementProvider
{
    private static readonly Dictionary<string, List<ElementItemModel>> _elementCache = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    ///     Clears the element cache. Call when switching documents or reloading.
    /// </summary>
    public static void ClearCache()
    {
        _elementCache.Clear();
    }

    private static string GetDocKey(Document doc)
    {
        return !string.IsNullOrWhiteSpace(doc.PathName)
            ? doc.PathName
            : $"{doc.Title}_{doc.GetHashCode()}";
    }

    public static List<ElementItemModel> GetElements(Document? doc, UIDocument? uidoc, string categoryName, string scope = "Whole Model")
    {
        var result = new List<ElementItemModel>();
        if (doc == null || string.IsNullOrWhiteSpace(categoryName)) return result;

        string cacheKey = $"{GetDocKey(doc)}_{categoryName}_{scope}";

        // Current Selection is dynamic, so do not cache it
        if (!string.Equals(scope, "Current Selection", StringComparison.OrdinalIgnoreCase))
        {
            if (_elementCache.TryGetValue(cacheKey, out var cached))
            {
                // Return fresh model instances so selections do not conflict
                return cached.Select(e => new ElementItemModel
                {
                    Id = e.Id,
                    Name = e.Name,
                    Category = e.Category,
                    FamilyAndType = e.FamilyAndType,
                    IsSelected = false
                }).ToList();
            }
        }

        try
        {
            Category? targetCat = null;
            foreach (Category cat in doc.Settings.Categories)
            {
                if (cat.Name.Equals(categoryName, StringComparison.OrdinalIgnoreCase))
                {
                    targetCat = cat;
                    break;
                }
            }

            if (targetCat == null)
            {
                foreach (BuiltInCategory bic in Enum.GetValues(typeof(BuiltInCategory)))
                {
                    try
                    {
                        var c = Category.GetCategory(doc, bic);
                        if (c != null && c.Name.Equals(categoryName, StringComparison.OrdinalIgnoreCase))
                        {
                            targetCat = c;
                            break;
                        }
                    }
                    catch { }
                }
            }

            if (targetCat == null) return result;

            FilteredElementCollector collector;
            if (scope == "Active View" && doc.ActiveView != null)
            {
                collector = new FilteredElementCollector(doc, doc.ActiveView.Id);
            }
            else if (scope == "Current Selection" && uidoc != null)
            {
                var selectionIds = uidoc.Selection.GetElementIds();
                if (!selectionIds.Any()) return result;
                collector = new FilteredElementCollector(doc, selectionIds);
            }
            else
            {
                collector = new FilteredElementCollector(doc);
            }

            var elements = collector
                .OfCategoryId(targetCat.Id)
                .WhereElementIsNotElementType()
                .ToElements();

            foreach (var elem in elements)
            {
                var (_, _, familyAndType) = GetFamilyAndTypeInfo(elem, doc);

                result.Add(new ElementItemModel
                {
                    Id = elem.Id.ToString(),
                    Name = string.IsNullOrWhiteSpace(elem.Name) ? targetCat.Name : elem.Name,
                    Category = targetCat.Name,
                    FamilyAndType = familyAndType,
                    IsSelected = false
                });
            }

            var sorted = result.OrderBy(e => e.Name).ToList();
            if (!string.Equals(scope, "Current Selection", StringComparison.OrdinalIgnoreCase))
            {
                _elementCache[cacheKey] = sorted;
            }
            return sorted;
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Error retrieving elements: {ex.Message}");
            return result;
        }
    }

    /// <summary>
    ///     Extracts real Family, Type, and combined "Family and Type" strings from a Revit element.
    ///     Handles FamilyInstance (loadable families), FamilySymbol, ElementType, and system families.
    /// </summary>
    public static (string FamilyName, string TypeName, string FamilyAndType) GetFamilyAndTypeInfo(Element? elem, Document? doc)
    {
        if (elem == null) return (string.Empty, string.Empty, string.Empty);

        string familyName = string.Empty;
        string typeName = string.Empty;

        try
        {
            // 1. FamilyInstance (Loadable families: Doors, Windows, Lighting Devices, Furniture, Equipment, etc.)
            if (elem is FamilyInstance fi)
            {
                var symbol = fi.Symbol;
                if (symbol != null)
                {
                    familyName = symbol.Family?.Name ?? string.Empty;
                    typeName = symbol.Name ?? string.Empty;
                }
            }

            // 2. FamilySymbol
            if (string.IsNullOrWhiteSpace(familyName) && elem is FamilySymbol fs)
            {
                familyName = fs.Family?.Name ?? string.Empty;
                typeName = fs.Name ?? string.Empty;
            }

            // 3. System families & general types (Walls, Floors, Ceilings, Roofs, Ducts, Pipes, etc.)
            if (doc != null && (string.IsNullOrWhiteSpace(familyName) || string.IsNullOrWhiteSpace(typeName)))
            {
                var typeId = elem.GetTypeId();
                if (typeId != ElementId.InvalidElementId)
                {
                    var elemType = doc.GetElement(typeId) as ElementType;
                    if (elemType != null)
                    {
                        if (string.IsNullOrWhiteSpace(familyName))
                            familyName = elemType.FamilyName ?? string.Empty;
                        if (string.IsNullOrWhiteSpace(typeName))
                            typeName = elemType.Name ?? string.Empty;
                    }
                }
            }

            // 4. ElementType direct object
            if (string.IsNullOrWhiteSpace(familyName) && elem is ElementType et)
            {
                familyName = et.FamilyName ?? string.Empty;
                if (string.IsNullOrWhiteSpace(typeName))
                    typeName = et.Name ?? string.Empty;
            }

            // 5. Fallback using element's name
            if (string.IsNullOrWhiteSpace(typeName))
            {
                typeName = elem.Name ?? string.Empty;
            }
            if (string.IsNullOrWhiteSpace(familyName))
            {
                familyName = typeName;
            }
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Error extracting family/type info: {ex.Message}");
        }

        string familyAndType;
        if (!string.IsNullOrWhiteSpace(familyName) && !string.IsNullOrWhiteSpace(typeName) &&
            !familyName.Equals(typeName, StringComparison.OrdinalIgnoreCase))
        {
            familyAndType = $"{familyName} : {typeName}";
        }
        else
        {
            familyAndType = !string.IsNullOrWhiteSpace(familyName) ? familyName : typeName;
        }

        return (familyName, typeName, familyAndType);
    }
}
