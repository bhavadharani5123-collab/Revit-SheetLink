using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using SheetLink.Models;

namespace SheetLink.Services.Revit;

/// <summary>
///     Queries Revit sheets (instances of <see cref="ViewSheet"/>) from the
///     active document and exposes them as <see cref="SheetModel"/> objects
///     for use in export workflows.
/// </summary>
public static class SheetService
{
    /// <summary>
    ///     Returns all sheets in the document, sorted by sheet number.
    /// </summary>
    /// <param name="doc">The active Revit document.</param>
    public static List<SheetModel> GetAllSheets(Document? doc)
    {
        var result = new List<SheetModel>();
        if (doc == null) return result;

        try
        {
            var sheets = new FilteredElementCollector(doc)
                .OfClass(typeof(ViewSheet))
                .Cast<ViewSheet>()
                .Where(s => !s.IsPlaceholder)
                .OrderBy(s => s.SheetNumber)
                .ToList();

            foreach (var sheet in sheets)
            {
                result.Add(new SheetModel
                {
                    SheetNumber = sheet.SheetNumber,
                    SheetName   = sheet.Name,
                    IsSelected  = false
                });
            }
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"[SheetService] Error querying sheets: {ex.Message}");
        }

        return result;
    }

    /// <summary>
    ///     Returns sheets whose number or name contains <paramref name="filter"/>
    ///     (case-insensitive). Returns all sheets when <paramref name="filter"/> is empty.
    /// </summary>
    public static List<SheetModel> FilterSheets(Document? doc, string? filter)
    {
        var all = GetAllSheets(doc);
        if (string.IsNullOrWhiteSpace(filter)) return all;

        return all
            .Where(s => s.SheetNumber.Contains(filter, StringComparison.OrdinalIgnoreCase) ||
                        s.SheetName.Contains(filter, StringComparison.OrdinalIgnoreCase))
            .ToList();
    }

    /// <summary>
    ///     Returns the Revit <see cref="ViewSheet"/> with the given sheet number,
    ///     or <c>null</c> if not found.
    /// </summary>
    public static ViewSheet? FindSheetByNumber(Document doc, string sheetNumber)
    {
        try
        {
            return new FilteredElementCollector(doc)
                .OfClass(typeof(ViewSheet))
                .Cast<ViewSheet>()
                .FirstOrDefault(s => string.Equals(s.SheetNumber, sheetNumber,
                    StringComparison.OrdinalIgnoreCase));
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"[SheetService] Error finding sheet '{sheetNumber}': {ex.Message}");
            return null;
        }
    }

    /// <summary>
    ///     Returns parameter values for a given sheet as a key-value dictionary.
    ///     Useful for populating export rows with sheet-level data.
    /// </summary>
    public static Dictionary<string, string> GetSheetParameters(Document doc, ViewSheet sheet)
    {
        var data = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["Sheet Number"] = sheet.SheetNumber,
            ["Sheet Name"]   = sheet.Name
        };

        foreach (Parameter param in sheet.Parameters)
        {
            try
            {
                if (param == null || !param.HasValue) continue;
                string name = param.Definition?.Name ?? string.Empty;
                if (string.IsNullOrWhiteSpace(name)) continue;
                if (data.ContainsKey(name)) continue;

                data[name] = ParameterUpdateService.GetParamValueString(param, doc);
            }
            catch
            {
                // Skip unreadable parameters
            }
        }

        return data;
    }
}
