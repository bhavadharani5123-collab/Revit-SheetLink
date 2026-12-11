using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using SheetLink.Models;

namespace SheetLink.Services.Revit;

/// <summary>
///     Queries Revit views from the active document and exposes them as
///     <see cref="RevitViewData"/> objects. Used to populate the scope
///     drop-downs (e.g. "Active View") and any view-based filters.
/// </summary>
public static class ViewService
{
    /// <summary>
    ///     Returns all non-template, non-schedule, non-legend views in the
    ///     document, sorted by name.
    /// </summary>
    /// <param name="doc">The active Revit document.</param>
    public static List<RevitViewData> GetAllViews(Document? doc)
    {
        var result = new List<RevitViewData>();
        if (doc == null) return result;

        try
        {
            var views = new FilteredElementCollector(doc)
                .OfClass(typeof(View))
                .Cast<View>()
                .Where(v => !v.IsTemplate
                         && v.ViewType != ViewType.Schedule
                         && v.ViewType != ViewType.Legend
                         && v.ViewType != ViewType.Undefined)
                .OrderBy(v => v.Name)
                .ToList();

            foreach (var view in views)
            {
                result.Add(new RevitViewData
                {
                    ViewName   = view.Name,
                    ViewType   = view.ViewType.ToString(),
                    IsSelected = false
                });
            }
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"[ViewService] Error querying views: {ex.Message}");
        }

        return result;
    }

    /// <summary>
    ///     Returns views whose name or type contains <paramref name="filter"/>
    ///     (case-insensitive). Returns all views when <paramref name="filter"/> is empty.
    /// </summary>
    public static List<RevitViewData> FilterViews(Document? doc, string? filter)
    {
        var all = GetAllViews(doc);
        if (string.IsNullOrWhiteSpace(filter)) return all;

        return all
            .Where(v => v.ViewName.Contains(filter, StringComparison.OrdinalIgnoreCase) ||
                        v.ViewType.Contains(filter, StringComparison.OrdinalIgnoreCase))
            .ToList();
    }

    /// <summary>
    ///     Finds the Revit <see cref="View"/> object whose name matches
    ///     <paramref name="viewName"/> (case-insensitive), or <c>null</c> if not found.
    /// </summary>
    public static View? FindViewByName(Document doc, string viewName)
    {
        try
        {
            return new FilteredElementCollector(doc)
                .OfClass(typeof(View))
                .Cast<View>()
                .FirstOrDefault(v => !v.IsTemplate &&
                    string.Equals(v.Name, viewName, StringComparison.OrdinalIgnoreCase));
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"[ViewService] Error finding view '{viewName}': {ex.Message}");
            return null;
        }
    }

    /// <summary>
    ///     Returns the currently active view in the UI document.
    /// </summary>
    public static View? GetActiveView(Autodesk.Revit.UI.UIDocument? uidoc)
    {
        try
        {
            return uidoc?.ActiveView;
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"[ViewService] Error getting active view: {ex.Message}");
            return null;
        }
    }

    /// <summary>
    ///     Collects all elements visible in the given <paramref name="view"/> that
    ///     belong to the specified built-in <paramref name="categoryId"/>.
    /// </summary>
    public static List<Element> GetElementsInView(Document doc, View view, ElementId categoryId)
    {
        try
        {
            return new FilteredElementCollector(doc, view.Id)
                .OfCategoryId(categoryId)
                .WhereElementIsNotElementType()
                .ToList();
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"[ViewService] Error collecting elements in view: {ex.Message}");
            return new List<Element>();
        }
    }
}
