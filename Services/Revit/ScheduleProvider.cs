using System;
using System.Collections.Generic;
using System.Data;
using System.Linq;
using Autodesk.Revit.DB;
using SheetLink.Models;

namespace SheetLink.Services.Revit;

/// <summary>
///     Queries real Revit schedules and reads their data.
/// </summary>
public static class ScheduleProvider
{
    public static List<ScheduleModel> GetSchedules(Document? doc, string scope = "Whole Model", bool loadRowCounts = false)
    {
        var result = new List<ScheduleModel>();
        if (doc == null) return result;

        try
        {
            HashSet<ElementId>? allowedScheduleIds = null;
            if (string.Equals(scope, "Active View", StringComparison.OrdinalIgnoreCase))
            {
                allowedScheduleIds = new HashSet<ElementId>();
                if (doc.ActiveView != null)
                {
                    if (doc.ActiveView is ViewSchedule activeVs && !activeVs.IsTemplate && !activeVs.IsInternalKeynoteSchedule)
                    {
                        allowedScheduleIds.Add(activeVs.Id);
                    }
                    else
                    {
                        // Check for placed schedules on the active sheet/view
                        try
                        {
                            var instances = new FilteredElementCollector(doc, doc.ActiveView.Id)
                                .OfClass(typeof(ScheduleSheetInstance))
                                .Cast<ScheduleSheetInstance>();
                            foreach (var inst in instances)
                            {
                                if (inst.ScheduleId != ElementId.InvalidElementId)
                                {
                                    allowedScheduleIds.Add(inst.ScheduleId);
                                }
                            }
                        }
                        catch
                        {
                            // Some views do not support schedule sheet instances
                        }
                    }
                }
            }

            var collector = new FilteredElementCollector(doc)
                .OfClass(typeof(ViewSchedule))
                .Cast<ViewSchedule>()
                .Where(s => !s.IsTemplate && !s.IsInternalKeynoteSchedule);

            if (allowedScheduleIds != null)
            {
                collector = collector.Where(s => allowedScheduleIds.Contains(s.Id));
            }

            var schedules = collector.ToList();

            foreach (var sched in schedules)
            {
                int count = 0;
                if (loadRowCounts)
                {
                    try
                    {
                        var tableData = sched.GetTableData();
                        var sectionData = tableData?.GetSectionData(SectionType.Body);
                        if (sectionData != null)
                        {
                            count = Math.Max(0, sectionData.NumberOfRows);
                        }
                    }
                    catch
                    {
                        count = 0;
                    }
                }

                string catName = "Multi-Category";
                if (sched.Definition.CategoryId != ElementId.InvalidElementId)
                {
                    try
                    {
                        var cat = Category.GetCategory(doc, sched.Definition.CategoryId);
                        if (cat != null && !string.IsNullOrWhiteSpace(cat.Name))
                            catName = cat.Name;
                    }
                    catch
                    {
                        catName = "General";
                    }
                }
                else
                {
                    try
                    {
                        if (sched.Definition.IsMaterialTakeoff)
                            catName = "Material Takeoff";
                        else if (sched.IsTitleblockRevisionSchedule)
                            catName = "Revision Schedule";
                        else
                            catName = "Multi-Category";
                    }
                    catch
                    {
                        catName = "General";
                    }
                }

                result.Add(new ScheduleModel
                {
                    Id = sched.Id.ToString(),
                    Name = sched.Name,
                    Category = catName,
                    ElementCount = count,
                    IsSelected = false
                });
            }

            return result.OrderBy(s => s.Name).ToList();
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Error querying schedules: {ex.Message}");
            return result;
        }
    }

    public static DataTable GetScheduleDataTable(ViewSchedule schedule)
    {
        var dt = new DataTable(schedule.Name);
        if (schedule == null) return dt;

        try
        {
            var def = schedule.Definition;
            var visibleFields = new List<ScheduleField>();

            // Get fields in visual order
            try
            {
                var order = def.GetFieldOrder();
                if (order != null && order.Count > 0)
                {
                    foreach (var fId in order)
                    {
                        var f = def.GetField(fId);
                        if (!f.IsHidden) visibleFields.Add(f);
                    }
                }
            }
            catch
            {
            }

            if (!visibleFields.Any())
            {
                int count = def.GetFieldCount();
                for (int i = 0; i < count; i++)
                {
                    var f = def.GetField(i);
                    if (!f.IsHidden) visibleFields.Add(f);
                }
            }

            var tableData = schedule.GetTableData();
            var bodySection = tableData?.GetSectionData(SectionType.Body);
            if (bodySection == null) return dt;

            int numRows = bodySection.NumberOfRows;
            int numCols = bodySection.NumberOfColumns;
            if (numRows == 0 || numCols == 0) return dt;

            // Columns correspond to the visible fields in the visual order
            for (int col = 0; col < numCols; col++)
            {
                string header;
                if (col < visibleFields.Count)
                {
                    var vf = visibleFields[col];
                    header = !string.IsNullOrWhiteSpace(vf.ColumnHeading) ? vf.ColumnHeading : vf.GetName();
                }
                else
                {
                    header = $"Column_{col + 1}";
                }

                if (string.IsNullOrWhiteSpace(header))
                {
                    header = $"Column_{col + 1}";
                }

                string uniqueHeader = header;
                int suffix = 1;
                while (dt.Columns.Contains(uniqueHeader))
                {
                    uniqueHeader = $"{header}_{suffix++}";
                }
                dt.Columns.Add(uniqueHeader, typeof(string));
            }

            // Data rows: in Revit TableSectionData for SectionType.Body,
            // skip leading blank/preamble rows and embedded header rows
            int startRow = 0;
            while (startRow < numRows)
            {
                int matchCount = 0;
                int nonEmptyCount = 0;
                for (int col = 0; col < numCols; col++)
                {
                    try
                    {
                        string cellText = schedule.GetCellText(SectionType.Body, startRow, col)?.Trim() ?? string.Empty;
                        if (!string.IsNullOrEmpty(cellText))
                        {
                            nonEmptyCount++;
                            string colHeader = dt.Columns[col].ColumnName;
                            if (cellText.Equals(colHeader, StringComparison.OrdinalIgnoreCase))
                            {
                                matchCount++;
                            }
                        }
                    }
                    catch { }
                }

                if (nonEmptyCount == 0)
                {
                    // Blank preamble row before data
                    startRow++;
                    continue;
                }

                // Embedded header row: require at least 2 matches and >= 60% of non-empty cells
                if (matchCount >= 2 && nonEmptyCount > 0 && (double)matchCount / nonEmptyCount >= 0.60)
                {
                    startRow++;
                    continue;
                }

                break;
            }

            for (int row = startRow; row < numRows; row++)
            {
                var dr = dt.NewRow();
                bool rowHasData = false;
                for (int col = 0; col < numCols; col++)
                {
                    string val = schedule.GetCellText(SectionType.Body, row, col);
                    if (!string.IsNullOrWhiteSpace(val)) rowHasData = true;
                    dr[col] = val;
                }
                if (!rowHasData) continue;
                dt.Rows.Add(dr);
            }
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Error extracting schedule data: {ex.Message}");
        }

        return dt;
    }

    /// <summary>
    ///     Extracts actual visible ScheduleFields from a ViewSchedule.
    ///     Skips hidden fields, preserves heading names and visual order, and determines parameter source, data type, readonly/type flags.
    /// </summary>
    public static List<ParameterModel> GetScheduleFields(ViewSchedule schedule, Document? doc = null)
    {
        var result = new List<ParameterModel>();
        if (schedule == null) return result;

        try
        {
            var def = schedule.Definition;
            var orderedFields = new List<ScheduleField>();

            // 1. Visual order from GetFieldOrder()
            try
            {
                var order = def.GetFieldOrder();
                if (order != null && order.Count > 0)
                {
                    foreach (var fId in order)
                    {
                        orderedFields.Add(def.GetField(fId));
                    }
                }
            }
            catch
            {
            }

            // Fallback to definition index order if GetFieldOrder was empty
            if (!orderedFields.Any())
            {
                int count = def.GetFieldCount();
                for (int i = 0; i < count; i++)
                {
                    orderedFields.Add(def.GetField(i));
                }
            }

            for (int i = 0; i < orderedFields.Count; i++)
            {
                ScheduleField field = orderedFields[i];
                if (field.IsHidden) continue; // Only actual visible schedule fields/columns

                string heading = field.ColumnHeading;
                string definitionName = field.GetName();
                string name = !string.IsNullOrWhiteSpace(heading) ? heading : definitionName;
                if (string.IsNullOrWhiteSpace(name))
                {
                    name = $"Field_{i + 1}";
                }

                string uniqueName = name;
                int suffix = 1;
                while (result.Any(p => p.Name.Equals(uniqueName, StringComparison.OrdinalIgnoreCase)))
                {
                    uniqueName = $"{name}_{suffix++}";
                }

                // Treat Formulas and Percentages as calculated/read‑only. "Count" fields are now considered regular writable parameters.
                bool isCalculated = field.FieldType == ScheduleFieldType.Formula ||
                                    field.FieldType == ScheduleFieldType.Percentage;
                bool isReadOnly = isCalculated;

                string paramSource = ClassifyScheduleField(field, doc ?? schedule.Document);
                string paramType = DetermineFieldDataType(field, name);

                var pm = new ParameterModel
                {
                    Name = uniqueName,
                    RevitName = !string.IsNullOrWhiteSpace(definitionName) ? definitionName : uniqueName,
                    ParameterType = paramType,
                    ParameterSource = paramSource,
                    IsInstance = true,
                    IsType = false,
                    IsReadOnly = isReadOnly,
                    IsSelected = false
                };

                var paramId = field.ParameterId;
                if (paramId != null && paramId != ElementId.InvalidElementId)
                {
                    pm.ParameterElementId = paramId;
#if REVIT2024_OR_GREATER
                    long idVal = paramId.Value;
#else
                    int idVal = paramId.IntegerValue;
#endif
                    if (idVal < 0)
                    {
                        try { pm.BuiltInParam = (BuiltInParameter)idVal; } catch { }
                        pm.ParameterSource = string.IsNullOrWhiteSpace(pm.ParameterSource) ? "Built-in" : pm.ParameterSource;
                    }
                    else if (doc != null || schedule.Document != null)
                    {
                        var ownerDoc = doc ?? schedule.Document;
                        try
                        {
                            var paramElem = ownerDoc?.GetElement(paramId);
                            if (paramElem is SharedParameterElement spe)
                            {
                                pm.IsSharedParameter = true;
                                pm.SharedParameterGuid = spe.GuidValue;
                                pm.RevitName = spe.GetDefinition()?.Name ?? spe.Name ?? pm.RevitName;
                                pm.ParameterSource = "Shared";
                            }
                            else if (paramElem is ParameterElement pe)
                            {
                                pm.RevitName = pe.GetDefinition()?.Name ?? pm.RevitName;
                                if (string.IsNullOrWhiteSpace(pm.ParameterSource))
                                    pm.ParameterSource = "Project";
                            }
                        }
                        catch { }
                    }
                }

                // Determine if this field is a Type-level parameter by checking the document binding map
                if (!isCalculated && pm.ParameterElementId != null && pm.ParameterElementId != ElementId.InvalidElementId)
                {
                    try
                    {
                        var ownerDoc = doc ?? schedule.Document;
                        var paramDef = (ownerDoc?.GetElement(pm.ParameterElementId) as ParameterElement)?.GetDefinition();
                        if (paramDef != null)
                        {
                            var binding = ownerDoc?.ParameterBindings?.get_Item(paramDef);
                            if (binding is TypeBinding)
                            {
                                pm.IsType = true;
                                pm.IsInstance = false;
                            }
                        }
                    }
                    catch { }
                }

                result.Add(pm);
            }
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Error retrieving schedule fields: {ex.Message}");
        }

        return result;
    }

    private static string ClassifyScheduleField(ScheduleField field, Document? doc)
    {
        if (field == null) return string.Empty;

        if (field.FieldType == ScheduleFieldType.Formula) return "Formula";
        if (field.FieldType == ScheduleFieldType.Count) return "Count";
        if (field.FieldType == ScheduleFieldType.Percentage) return "Percentage";

        var paramId = field.ParameterId;
        if (paramId == null || paramId == ElementId.InvalidElementId)
        {
            return string.Empty;
        }

#if REVIT2024_OR_GREATER
        long idVal = paramId.Value;
#else
        int idVal = paramId.IntegerValue;
#endif

        if (idVal < 0)
        {
            return "Built-in";
        }

        if (doc != null)
        {
            try
            {
                var elem = doc.GetElement(paramId);
                if (elem is SharedParameterElement) return "Shared";
                if (elem is GlobalParameter) return "Global";
                if (elem is ParameterElement) return "Project";
            }
            catch
            {
            }
        }

        return "Project";
    }

    private static string DetermineFieldDataType(ScheduleField field, string fieldName)
    {
        if (field.FieldType == ScheduleFieldType.Formula) return "Formula";
        if (field.FieldType == ScheduleFieldType.Percentage) return "Percentage";
        if (field.FieldType == ScheduleFieldType.Count) return "Count";
        if (field.FieldType == ScheduleFieldType.ElementType) return "Family and Type";

        try
        {
#if REVIT2021_OR_GREATER || REVIT2022_OR_GREATER || REVIT2023_OR_GREATER || REVIT2024_OR_GREATER || REVIT2025_OR_GREATER
            var specId = field.GetSpecTypeId();
            if (specId != null && !string.IsNullOrWhiteSpace(specId.TypeId))
            {
                string tid = specId.TypeId.ToLowerInvariant();
                if (tid.Contains("length") || tid.Contains("distance")) return "Length";
                if (tid.Contains("area")) return "Area";
                if (tid.Contains("volume")) return "Volume";
                if (tid.Contains("currency") || tid.Contains("cost")) return "Currency";
                if (tid.Contains("boolean") || tid.Contains("yesno")) return "Yes/No";
                if (tid.Contains("integer") || tid.Contains("int")) return "Integer";
                if (tid.Contains("number") || tid.Contains("double")) return "Number";
                if (tid.Contains("text") || tid.Contains("string")) return "Text";
                if (tid.Contains("elementid")) return "ElementId";
            }
#endif
        }
        catch
        {
        }

        var fn = fieldName.ToLowerInvariant();
        if (fn.Contains("width") || fn.Contains("height") || fn.Contains("length") ||
            fn.Contains("thickness") || fn.Contains("perimeter") || fn.Contains("offset") ||
            fn.Contains("radius") || fn.Contains("diameter"))
            return "Length";

        if (fn.Contains("area")) return "Area";
        if (fn.Contains("volume")) return "Volume";
        if (fn.Contains("cost") || fn.Contains("price")) return "Currency";
        if (fn.Contains("family and type") || fn.Contains("family") || fn.Contains("type")) return "Family and Type";
        if (fn.Equals("id") || fn.Contains("elementid") || fn.Contains("element id")) return "ElementId";
        if (fn.Contains("count") || fn.Contains("quantity")) return "Count";

        return "Text";
    }
}
