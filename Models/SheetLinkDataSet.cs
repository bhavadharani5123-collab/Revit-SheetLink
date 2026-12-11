using System;
using System.Collections.Generic;
using System.Data;

namespace SheetLink.Models;

/// <summary>
///     Represents a single element row in the SheetLink common prepared data model.
/// </summary>
public class SheetLinkDataRow
{
    /// <summary>
    ///     Element Id as string (e.g. "12345" or "L:LinkDoc:12345").
    /// </summary>
    public string ElementId { get; set; } = string.Empty;

    /// <summary>
    ///     Revit Category name of the element (e.g. "Doors", "Windows").
    /// </summary>
    public string Category { get; set; } = string.Empty;

    /// <summary>
    ///     Mapped parameter values keyed by parameter name.
    /// </summary>
    public Dictionary<string, string> ParameterValues { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    ///     Safely gets a parameter value or empty string if not found.
    /// </summary>
    public string GetValue(string paramName)
    {
        if (string.IsNullOrWhiteSpace(paramName)) return string.Empty;
        return ParameterValues.TryGetValue(paramName, out var val) ? (val ?? string.Empty) : string.Empty;
    }

    /// <summary>
    ///     Sets or updates a parameter value.
    /// </summary>
    public void SetValue(string paramName, string? value)
    {
        if (string.IsNullOrWhiteSpace(paramName)) return;
        ParameterValues[paramName] = value ?? string.Empty;
    }
}

/// <summary>
///     Central prepared dataset used as the single source of truth across
///     Preview/Edit, Excel export, CSV export, and Google Sheets export.
/// </summary>
public class SheetLinkDataSet
{
    /// <summary>
    ///     Names of the categories selected by the user.
    /// </summary>
    public List<string> SelectedCategories { get; set; } = new();

    /// <summary>
    ///     Names of the parameters selected by the user in order.
    /// </summary>
    public List<string> SelectedParameters { get; set; } = new();

    /// <summary>
    ///     Ordered list of columns: ["ElementId", "Category", ...user selected parameters...].
    /// </summary>
    public List<string> Columns { get; set; } = new();

    /// <summary>
    ///     Data rows representing collected elements.
    /// </summary>
    public List<SheetLinkDataRow> Rows { get; set; } = new();

    /// <summary>
    ///     Converts this prepared dataset to a standard System.Data.DataTable
    ///     for WPF DataGrid binding and export serializers.
    /// </summary>
    public DataTable ToDataTable(ISet<string>? readOnlyParameters = null)
    {
        var dt = new DataTable();
        dt.BeginLoadData();

        try
        {
            // Ensure ElementId is always the first column
            var effectiveCols = new List<string>();
            if (!effectiveCols.Contains("ElementId"))
                effectiveCols.Add("ElementId");

            if (!effectiveCols.Contains("Category"))
                effectiveCols.Add("Category");

            foreach (var col in Columns)
            {
                if (col.Equals("ElementId", StringComparison.OrdinalIgnoreCase) ||
                    col.Equals("Category", StringComparison.OrdinalIgnoreCase))
                    continue;

                if (!effectiveCols.Contains(col))
                    effectiveCols.Add(col);
            }

            foreach (var col in SelectedParameters)
            {
                if (!effectiveCols.Contains(col))
                    effectiveCols.Add(col);
            }

            // Create DataTable columns
            foreach (var colName in effectiveCols)
            {
                if (!dt.Columns.Contains(colName))
                {
                    dt.Columns.Add(colName, typeof(string));
                }
            }

            // Add rows
            foreach (var row in Rows)
            {
                var dr = dt.NewRow();
                if (dt.Columns.Contains("ElementId"))
                    dr["ElementId"] = row.ElementId;
                if (dt.Columns.Contains("Category"))
                    dr["Category"] = row.Category;

                foreach (DataColumn dc in dt.Columns)
                {
                    if (dc.ColumnName is "ElementId" or "Category") continue;
                    dr[dc.ColumnName] = row.GetValue(dc.ColumnName);
                }

                dt.Rows.Add(dr);
            }
        }
        finally
        {
            dt.EndLoadData();
        }

        return dt;
    }
}
