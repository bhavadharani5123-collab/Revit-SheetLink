using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using SheetLink.Models;

namespace SheetLink.Services.Revit;

/// <summary>
///     Queries Revit schedules and exposes them as <see cref="ScheduleModel"/> objects
///     for display in the Schedules tab. Data extraction is delegated to
///     <see cref="ScheduleProvider"/>.
/// </summary>
public static class ScheduleService
{
    /// <summary>
    ///     Returns all non-template view schedules in the document,
    ///     sorted alphabetically by name.
    /// </summary>
    /// <param name="doc">The active Revit document.</param>
    public static List<ScheduleModel> GetAllSchedules(Document? doc, string scope = "Whole Model")
    {
        return ScheduleProvider.GetSchedules(doc, scope);
    }

    /// <summary>
    ///     Returns schedules whose names contain <paramref name="filter"/> (case-insensitive).
    ///     Returns all schedules when <paramref name="filter"/> is null or empty.
    /// </summary>
    public static List<ScheduleModel> FilterSchedules(Document? doc, string? filter, string scope = "Whole Model")
    {
        var all = GetAllSchedules(doc, scope);
        if (string.IsNullOrWhiteSpace(filter)) return all;

        return all
            .Where(s => s.Name.Contains(filter, StringComparison.OrdinalIgnoreCase) ||
                        s.Category.Contains(filter, StringComparison.OrdinalIgnoreCase))
            .ToList();
    }

    /// <summary>
    ///     Retrieves the data table of a specific schedule by its element ID string.
    /// </summary>
    /// <param name="doc">The active Revit document.</param>
    /// <param name="scheduleIdStr">The string representation of the schedule's <see cref="ElementId"/>.</param>
    /// <returns>A populated <see cref="System.Data.DataTable"/> or an empty one on failure.</returns>
    public static System.Data.DataTable GetScheduleData(Document? doc, string? scheduleIdStr)
    {
        var empty = new System.Data.DataTable();
        if (doc == null || string.IsNullOrWhiteSpace(scheduleIdStr)) return empty;

        try
        {
#if REVIT2024_OR_GREATER
            if (!long.TryParse(scheduleIdStr, out long idLong)) return empty;
            var elemId = new ElementId(idLong);
#else
            if (!int.TryParse(scheduleIdStr, out int idInt)) return empty;
            var elemId = new ElementId(idInt);
#endif
            if (doc.GetElement(elemId) is not ViewSchedule schedule) return empty;
            return ScheduleProvider.GetScheduleDataTable(schedule);
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"[ScheduleService] Error reading schedule data: {ex.Message}");
            return empty;
        }
    }
}
