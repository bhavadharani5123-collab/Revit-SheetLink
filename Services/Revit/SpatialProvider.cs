using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using SheetLink.Models;

namespace SheetLink.Services.Revit;

/// <summary>
///     Queries real Revit spatial elements (Rooms, Spaces, Areas, Zones).
/// </summary>
public static class SpatialProvider
{
    public static List<RoomItemModel> GetSpatialElements(Document? doc, string spatialCategory, string scope = "Whole Model")
    {
        var result = new List<RoomItemModel>();
        if (doc == null || string.IsNullOrWhiteSpace(spatialCategory)) return result;

        try
        {
            BuiltInCategory bic = BuiltInCategory.OST_Rooms;
            if (string.Equals(spatialCategory, "Spaces", StringComparison.OrdinalIgnoreCase))
                bic = BuiltInCategory.OST_MEPSpaces;
            else if (string.Equals(spatialCategory, "Areas", StringComparison.OrdinalIgnoreCase))
                bic = BuiltInCategory.OST_Areas;
            else if (string.Equals(spatialCategory, "Zones", StringComparison.OrdinalIgnoreCase))
                bic = BuiltInCategory.OST_HVAC_Zones;

            FilteredElementCollector collector;
            if (scope == "Active View" && doc.ActiveView != null)
            {
                collector = new FilteredElementCollector(doc, doc.ActiveView.Id);
            }
            else
            {
                collector = new FilteredElementCollector(doc);
            }

            var elements = collector
                .OfCategory(bic)
                .WhereElementIsNotElementType()
                .ToElements();

            foreach (var elem in elements)
            {
                string number = GetElementNumber(elem);
                string name = GetElementName(elem, spatialCategory);

                result.Add(new RoomItemModel
                {
                    Id = elem.Id.ToString(),
                    Number = number,
                    Name = name,
                    IsSelected = false
                });
            }

            return result.OrderBy(r => !string.IsNullOrEmpty(r.Number) ? r.Number : r.Name).ToList();
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Error retrieving spatial elements for {spatialCategory}: {ex.Message}");
            return result;
        }
    }

    public static List<RoomItemModel> GetRooms(Document? doc, string scope = "Whole Model")
    {
        return GetSpatialElements(doc, "Rooms", scope);
    }

    private static string GetElementNumber(Element elem)
    {
        try
        {
            var pNum = elem.get_Parameter(BuiltInParameter.ROOM_NUMBER)
                       ?? elem.LookupParameter("Number")
                       ?? elem.LookupParameter("Space Number");
            if (pNum != null && !string.IsNullOrWhiteSpace(pNum.AsString()))
                return pNum.AsString();
        }
        catch { }
        return string.Empty;
    }

    private static string GetElementName(Element elem, string defaultCategory)
    {
        try
        {
            var pName = elem.get_Parameter(BuiltInParameter.ROOM_NAME)
                        ?? elem.get_Parameter(BuiltInParameter.ZONE_NAME)
                        ?? elem.LookupParameter("Name")
                        ?? elem.LookupParameter("Space Name");
            if (pName != null && !string.IsNullOrWhiteSpace(pName.AsString()))
                return pName.AsString();

            if (!string.IsNullOrWhiteSpace(elem.Name))
                return elem.Name;
        }
        catch { }
        return defaultCategory;
    }
}

