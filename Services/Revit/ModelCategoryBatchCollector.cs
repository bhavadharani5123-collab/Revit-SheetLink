using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using SheetLink.Models;

namespace SheetLink.Services.Revit;

/// <summary>
///     Batch data collector for Model Categories.
///     Collects elements and reads parameter values into the common SheetLinkDataSet
///     used as the single source of truth across Preview/Edit, Excel, CSV, and Google Sheets.
/// </summary>
public static class ModelCategoryBatchCollector
{
    /// <summary>
    ///     Collects all relevant model elements for the selected categories and scope.
    ///     Results can be cached in memory to avoid repeated queries to cloud/large models.
    /// </summary>
    public static List<Element> CollectModelElements(
        Document? doc,
        IEnumerable<CategoryModel> selectedCategories,
        string scope = "Whole Model",
        UIDocument? uidoc = null,
        bool includeLinkedFiles = false)
    {
        var result = new List<Element>();
        if (doc == null || !doc.IsValidObject) return result;

        var checkedCats = selectedCategories.Where(c => c.IsSelected).ToList();
        if (checkedCats.Count == 0) return result;

        var seenIds = new HashSet<ElementId>();

        foreach (var cat in checkedCats)
        {
            ElementId? catId = cat.CategoryId;
            if (catId == null && cat.BuiltInCategory != BuiltInCategory.INVALID)
                catId = new ElementId(cat.BuiltInCategory);

            if (catId == null)
            {
                foreach (Category c in doc.Settings.Categories)
                {
                    if (c.Name.Equals(cat.Name, StringComparison.OrdinalIgnoreCase))
                    {
                        catId = c.Id;
                        break;
                    }
                }
            }

            if (catId == null)
            {
                var bic = CategoryProvider.GetKnownBic(cat.Name);
                if (bic != BuiltInCategory.INVALID)
                {
                    try
                    {
                        var c = Category.GetCategory(doc, bic);
                        if (c != null) catId = c.Id;
                        else catId = new ElementId(bic);
                    }
                    catch
                    {
                        catId = new ElementId(bic);
                    }
                }
            }

            if (catId == null) continue;

            List<Element> catElements = new();

            try
            {
                if (scope == "Active View" && doc.ActiveView != null)
                {
                    var collector = new FilteredElementCollector(doc, doc.ActiveView.Id);
                    catElements = collector.OfCategoryId(catId).WhereElementIsNotElementType().ToElements().ToList();
                }
                else if (scope == "Current Selection" && uidoc != null)
                {
                    var selIds = uidoc.Selection.GetElementIds();
                    catElements = new List<Element>();
                    foreach (var sid in selIds)
                    {
                        var e = doc.GetElement(sid);
                        if (e != null && e.Category?.Id == catId)
                        {
                            catElements.Add(e);
                        }
                    }
                }
                else // "Whole Model"
                {
                    var collector = new FilteredElementCollector(doc);
                    catElements = collector.OfCategoryId(catId).WhereElementIsNotElementType().ToElements().ToList();
                }

                // If no instances found with OfCategoryId, fallback to BuiltInCategory
                BuiltInCategory effectiveBic = cat.BuiltInCategory != BuiltInCategory.INVALID
                    ? cat.BuiltInCategory
                    : CategoryProvider.GetKnownBic(cat.Name);

                if (catElements.Count == 0 && effectiveBic != BuiltInCategory.INVALID)
                {
                    try
                    {
                        var bicColl = (scope == "Active View" && doc.ActiveView != null)
                            ? new FilteredElementCollector(doc, doc.ActiveView.Id)
                            : new FilteredElementCollector(doc);
                        catElements = bicColl.OfCategory(effectiveBic).WhereElementIsNotElementType().ToElements().ToList();
                    }
                    catch { }
                }

                // Fallback to ElementTypes if instances are 0 so preview/export is not empty
                if (catElements.Count == 0)
                {
                    try
                    {
                        var typeCollector = (scope == "Active View" && doc.ActiveView != null)
                            ? new FilteredElementCollector(doc, doc.ActiveView.Id)
                            : new FilteredElementCollector(doc);
                        catElements = typeCollector.OfCategoryId(catId).WhereElementIsElementType().ToElements().ToList();
                        if (catElements.Count == 0 && effectiveBic != BuiltInCategory.INVALID)
                        {
                            catElements = typeCollector.OfCategory(effectiveBic).WhereElementIsElementType().ToElements().ToList();
                        }
                    }
                    catch { }
                }

                foreach (var elem in catElements)
                {
                    if (elem != null && elem.IsValidObject && seenIds.Add(elem.Id))
                    {
                        result.Add(elem);
                    }
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[ModelBatchCollector] Error collecting elements for {cat.Name}: {ex.Message}");
            }
        }

        return result;
    }

    /// <summary>
    ///     Builds a complete SheetLinkDataSet from the provided elements and selected parameters.
    /// </summary>
    public static SheetLinkDataSet BuildDataSet(
        Document? doc,
        IReadOnlyList<Element> elements,
        IReadOnlyList<CategoryModel> selectedCategories,
        IReadOnlyList<ParameterModel> selectedParameters,
        Action<string, double>? progressCallback = null)
    {
        var dataSet = new SheetLinkDataSet
        {
            SelectedCategories = selectedCategories.Where(c => c.IsSelected).Select(c => c.Name).ToList(),
            SelectedParameters = selectedParameters.Select(p => p.Name).ToList(),
            Columns = new List<string> { "ElementId", "Category" }
        };

        foreach (var p in selectedParameters)
        {
            if (!dataSet.Columns.Contains(p.Name))
                dataSet.Columns.Add(p.Name);
        }

        if (doc == null || elements == null || elements.Count == 0)
        {
            return dataSet;
        }

        int total = elements.Count;
        for (int i = 0; i < total; i++)
        {
            var elem = elements[i];
            if (elem == null || !elem.IsValidObject) continue;

            string catName = elem.Category?.Name ?? string.Empty;
            if (string.IsNullOrWhiteSpace(catName))
            {
                // Fallback from element type or selected categories
                catName = selectedCategories.FirstOrDefault()?.Name ?? "Model";
            }

            var row = new SheetLinkDataRow
            {
                ElementId = elem.Id.ToString(),
                Category = catName
            };

            foreach (var paramModel in selectedParameters)
            {
                string val = ParameterResolutionService.ReadValue(elem, paramModel, doc);
                row.SetValue(paramModel.Name, val);
            }

            dataSet.Rows.Add(row);

            if (total > 500 && (i % 250 == 0 || i == total - 1))
            {
                double pct = (i + 1) * 100.0 / total;
                progressCallback?.Invoke($"Collecting parameter values {i + 1} / {total}...", pct);
            }
        }

        return dataSet;
    }

    /// <summary>
    ///     Appends parameter values for newly added parameters to an existing SheetLinkDataSet
    ///     without re-collecting elements from the document.
    /// </summary>
    public static void AppendParameterValues(
        Document? doc,
        SheetLinkDataSet dataSet,
        IReadOnlyList<Element> elements,
        IReadOnlyList<ParameterModel> newParameters)
    {
        if (dataSet == null || newParameters == null || newParameters.Count == 0) return;

        foreach (var p in newParameters)
        {
            if (!dataSet.SelectedParameters.Contains(p.Name))
                dataSet.SelectedParameters.Add(p.Name);

            if (!dataSet.Columns.Contains(p.Name))
                dataSet.Columns.Add(p.Name);
        }

        if (doc == null || elements == null || elements.Count == 0) return;

        // Map elements by string Id for fast lookup
        var elementMap = new Dictionary<string, Element>(StringComparer.OrdinalIgnoreCase);
        foreach (var e in elements)
        {
            if (e != null && e.IsValidObject)
            {
                elementMap[e.Id.ToString()] = e;
            }
        }

        foreach (var row in dataSet.Rows)
        {
            if (elementMap.TryGetValue(row.ElementId, out var elem))
            {
                foreach (var p in newParameters)
                {
                    string val = ParameterResolutionService.ReadValue(elem, p, doc);
                    row.SetValue(p.Name, val);
                }
            }
            else
            {
                foreach (var p in newParameters)
                {
                    row.SetValue(p.Name, string.Empty);
                }
            }
        }
    }

    /// <summary>
    ///     Removes parameter columns from the dataset.
    /// </summary>
    public static void RemoveParameterColumns(
        SheetLinkDataSet dataSet,
        IReadOnlyList<string> parameterNames)
    {
        if (dataSet == null || parameterNames == null || parameterNames.Count == 0) return;

        var set = new HashSet<string>(parameterNames, StringComparer.OrdinalIgnoreCase);

        dataSet.SelectedParameters.RemoveAll(p => set.Contains(p));
        dataSet.Columns.RemoveAll(c => set.Contains(c));

        foreach (var row in dataSet.Rows)
        {
            foreach (var name in parameterNames)
            {
                row.ParameterValues.Remove(name);
            }
        }
    }
}
