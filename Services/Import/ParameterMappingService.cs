using System;
using System.Collections.Generic;
using System.Data;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using SheetLink.Models;

namespace SheetLink.Services.Import;

public enum ColumnMappingKind
{
    Metadata,
    Mapped,
    Unmapped,
    Calculated,
    ReadOnlyField,
    MissingParameter
}

public sealed class ParameterColumnMapping
{
    public string ColumnName { get; set; } = string.Empty;
    public string ParameterName { get; set; } = string.Empty;
    public string? SharedParameterGuid { get; set; }
    public bool IsType { get; set; }
}

public sealed class ColumnMappingInfo
{
    public string ColumnName { get; init; } = string.Empty;
    public ColumnMappingKind Kind { get; init; }
    public string TargetParameterName { get; init; } = string.Empty;
    public Guid? SharedParameterGuid { get; init; }
    public bool IsType { get; set; }
    public ParameterModel? Identity { get; set; }
    public string Diagnostic { get; init; } = string.Empty;
}

/// <summary>
///     Spreadsheet header normalization and configurable column-to-parameter mapping.
///     Mapping entries can target a Revit parameter by name and/or shared-parameter GUID.
/// </summary>
public static class ParameterMappingService
{
    private static readonly Regex UniqueIdPattern = new(
        @"^[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}-[0-9a-fA-F]{8,}$",
        RegexOptions.Compiled);

    public static string NormalizeHeader(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return string.Empty;

        string value = raw!.Trim().Trim('\uFEFF', '\u200B');
        value = value.Replace('\u00A0', ' ').Replace('\u2007', ' ').Replace('\u202F', ' ');
        value = value.Replace('\u2010', '-').Replace('\u2011', '-').Replace('\u2012', '-')
            .Replace('\u2013', '-').Replace('\u2014', '-').Replace('\u2212', '-');
        value = Regex.Replace(value, @"\s+", " ").Trim();
        return value;
    }

    public static string NormalizeKey(string? raw)
    {
        string value = NormalizeHeader(raw);
        if (value.Length == 0) return string.Empty;
        return value.Replace(" ", string.Empty).Replace("_", string.Empty).Replace("-", string.Empty)
            .ToLowerInvariant();
    }

    public static bool IsMetadataColumn(string? colName)
    {
        string key = NormalizeKey(colName);
        return key is "id" or "elementid" or "uniqueid" or "category" or "categoryname" or "schedule" or "family" or "familyname";
    }

    public static bool IsMandatoryNonBlankParameterName(string? paramName)
    {
        string norm = NormalizeKey(paramName);
        return norm is "typename" or "type" or "familyandtype" or "familyname" or "family" or
                       "sheetnumber" or "sheetname" or "viewname" or "view" or
                       "levelname" or "level" or "gridname" or "grid" or
                       "modeltext" or "textnotetext" or "id" or "elementid" or "uniqueid";
    }

    public static bool IsExplicitClearInstruction(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return false;
        string trimmed = raw!.Trim();
        return trimmed.Equals("<clear>", StringComparison.OrdinalIgnoreCase) ||
               trimmed.Equals("[clear]", StringComparison.OrdinalIgnoreCase) ||
               trimmed.Equals("{clear}", StringComparison.OrdinalIgnoreCase) ||
               trimmed.Equals("<null>", StringComparison.OrdinalIgnoreCase) ||
               trimmed.Equals("[null]", StringComparison.OrdinalIgnoreCase) ||
               trimmed.Equals("{null}", StringComparison.OrdinalIgnoreCase) ||
               trimmed.Equals("<delete>", StringComparison.OrdinalIgnoreCase) ||
               trimmed.Equals("[delete]", StringComparison.OrdinalIgnoreCase) ||
               trimmed.Equals("{delete}", StringComparison.OrdinalIgnoreCase) ||
               trimmed.Equals("<empty>", StringComparison.OrdinalIgnoreCase) ||
               trimmed.Equals("[empty]", StringComparison.OrdinalIgnoreCase) ||
               trimmed.Equals("{empty}", StringComparison.OrdinalIgnoreCase) ||
               trimmed.Equals("__clear__", StringComparison.OrdinalIgnoreCase) ||
               trimmed.Equals("__null__", StringComparison.OrdinalIgnoreCase) ||
               trimmed.Equals("__delete__", StringComparison.OrdinalIgnoreCase) ||
               trimmed.Equals("__empty__", StringComparison.OrdinalIgnoreCase) ||
               trimmed.Equals("#clear", StringComparison.OrdinalIgnoreCase) ||
               trimmed.Equals("#null", StringComparison.OrdinalIgnoreCase) ||
               trimmed.Equals("#delete", StringComparison.OrdinalIgnoreCase);
    }

    public static string StripPrefix(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return string.Empty;
        string trimmed = raw!.Trim();
        int sepIdx = trimmed.IndexOfAny(new[] { '-', '_', '.' });
        if (sepIdx > 0 && sepIdx < trimmed.Length - 1)
        {
            string prefix = trimmed.Substring(0, sepIdx).Trim();
            if (prefix.Length <= 8)
            {
                return trimmed.Substring(sepIdx + 1).Trim();
            }
        }
        return trimmed;
    }

    public static string StripUnitSuffix(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return string.Empty;
        string trimmed = raw!.Trim();
        // Remove trailing unit brackets like [mm], (mm), [ft], (in), [m], (m²), etc.
        int bracketOpen = trimmed.LastIndexOf('[');
        int bracketClose = trimmed.LastIndexOf(']');
        if (bracketOpen > 0 && bracketClose == trimmed.Length - 1 && bracketClose > bracketOpen)
        {
            return trimmed.Substring(0, bracketOpen).Trim();
        }
        int parenOpen = trimmed.LastIndexOf('(');
        int parenClose = trimmed.LastIndexOf(')');
        if (parenOpen > 0 && parenClose == trimmed.Length - 1 && parenClose > parenOpen)
        {
            return trimmed.Substring(0, parenOpen).Trim();
        }
        return trimmed;
    }

    public static string StripGroupPrefix(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return string.Empty;
        string trimmed = raw!.Trim();
        int colonIdx = trimmed.IndexOf(':');
        if (colonIdx > 0 && colonIdx < trimmed.Length - 1)
        {
            string remainder = trimmed.Substring(colonIdx + 1).Trim();
            if (remainder.Length > 0) return remainder;
        }
        return trimmed;
    }

    public static string StripCommonPrefix(string key)
    {
        if (string.IsNullOrEmpty(key)) return string.Empty;
        if (key.StartsWith("alm", StringComparison.OrdinalIgnoreCase))
            return key.Substring(3);
        if (key.StartsWith("cobie", StringComparison.OrdinalIgnoreCase))
            return key.Substring(5);
        return key;
    }

    public static bool IsRelaxedMatch(string a, string b)
    {
        if (string.IsNullOrWhiteSpace(a) || string.IsNullOrWhiteSpace(b)) return false;
        string normA = NormalizeKey(a);
        string normB = NormalizeKey(b);
        if (normA == normB) return true;

        string strippedA = NormalizeKey(StripPrefix(a));
        string strippedB = NormalizeKey(StripPrefix(b));
        if (strippedA.Length > 0 && strippedB.Length > 0 && strippedA == strippedB)
            return true;

        string noUnitA = NormalizeKey(StripUnitSuffix(a));
        string noUnitB = NormalizeKey(StripUnitSuffix(b));
        if (noUnitA.Length > 0 && noUnitB.Length > 0 && (noUnitA == normB || normA == noUnitB || noUnitA == noUnitB))
            return true;

        string noGroupA = NormalizeKey(StripGroupPrefix(a));
        string noGroupB = NormalizeKey(StripGroupPrefix(b));
        if (noGroupA.Length > 0 && noGroupB.Length > 0 && (noGroupA == normB || normA == noGroupB || noGroupA == noGroupB))
            return true;

        string cA = StripCommonPrefix(normA);
        string cB = StripCommonPrefix(normB);
        if (cA.Length > 0 && cB.Length > 0 && cA == cB)
            return true;

        return false;
    }

    public static bool LooksLikeUniqueId(string? value)
    {
        return !string.IsNullOrWhiteSpace(value) && UniqueIdPattern.IsMatch(value!.Trim());
    }

    public static bool TryParseElementIdNumber(string? raw, out long id)
    {
        id = 0;
        if (string.IsNullOrWhiteSpace(raw)) return false;

        string trimmed = NormalizeHeader(raw!);
        if (trimmed.StartsWith("L:", StringComparison.OrdinalIgnoreCase))
            return false;

        if (long.TryParse(trimmed, NumberStyles.Integer, CultureInfo.InvariantCulture, out id) && id > 0)
            return true;
        if (long.TryParse(trimmed, NumberStyles.Integer, CultureInfo.CurrentCulture, out id) && id > 0)
            return true;

        if (double.TryParse(trimmed, NumberStyles.Float, CultureInfo.InvariantCulture, out double invariant) ||
            double.TryParse(trimmed, NumberStyles.Float, CultureInfo.CurrentCulture, out invariant))
        {
            if (invariant > 0 && Math.Abs(invariant - Math.Round(invariant)) < 1e-6)
            {
                id = (long)Math.Round(invariant);
                return id > 0;
            }
        }

        return false;
    }

    public static void NormalizeImportedTable(DataTable table)
    {
        if (table == null) return;

        // Only normalize column header names (strip BOM characters, smart dashes, leading/trailing
        // Unicode whitespace). Do NOT remove any data rows here — the import service already
        // filtered repeated header rows and empty rows during parsing. Double-filtering with the
        // IsRepeatedHeaderOrMetadataRow heuristic at this stage causes false positives where
        // legitimate data rows that happen to share text with column headers get silently deleted.
        var rename = new List<(DataColumn Column, string NewName)>();
        foreach (DataColumn col in table.Columns)
        {
            string normalized = NormalizeHeader(col.ColumnName);
            if (string.IsNullOrWhiteSpace(normalized))
                normalized = $"Column_{col.Ordinal + 1}";

            if (!string.Equals(col.ColumnName, normalized, StringComparison.Ordinal))
                rename.Add((col, normalized));
        }

        foreach (var (column, newName) in rename)
        {
            string unique = newName;
            int suffix = 1;
            while (table.Columns.Contains(unique) && table.Columns[unique] != column)
                unique = $"{newName}_{suffix++}";
            column.ColumnName = unique;
        }

        // Remove only completely empty rows (all cells whitespace/null).
        // Do NOT remove rows based on value-to-header matching — that heuristic has too many
        // false positives for real model data (e.g. a Comments column with value "Comments",
        // or an ElementId column that contains a value equal to "ElementId").
        var rowsToRemove = new List<DataRow>();
        foreach (DataRow row in table.Rows)
        {
            bool allEmpty = true;
            for (int i = 0; i < table.Columns.Count; i++)
            {
                if (!string.IsNullOrWhiteSpace(row[i]?.ToString()))
                {
                    allEmpty = false;
                    break;
                }
            }
            if (allEmpty)
                rowsToRemove.Add(row);
        }

        foreach (var r in rowsToRemove)
            table.Rows.Remove(r);
    }

    public static string? FindColumn(DataTable table, params string[] candidates)
    {
        foreach (var candidate in candidates)
        {
            string key = NormalizeKey(candidate);
            foreach (DataColumn col in table.Columns)
            {
                if (NormalizeKey(col.ColumnName) == key)
                    return col.ColumnName;
            }
        }
        return null;
    }

    public static string? FindMatchingColumnName(DataTable table, string? targetName)
    {
        if (table == null || string.IsNullOrWhiteSpace(targetName)) return null;
        if (table.Columns.Contains(targetName)) return targetName;

        string targetKey = NormalizeKey(targetName);
        foreach (DataColumn col in table.Columns)
        {
            if (NormalizeKey(col.ColumnName) == targetKey)
                return col.ColumnName;
        }

        foreach (DataColumn col in table.Columns)
        {
            if (IsRelaxedMatch(col.ColumnName, targetName!))
                return col.ColumnName;
        }

        return null;
    }

    public static string? GetRowElementKey(DataRow row, string? uniqueIdCol = null, string? idCol = null)
    {
        if (row == null || row.Table == null) return null;

        string? uCol = uniqueIdCol ?? FindColumn(row.Table, "UniqueId");
        if (uCol != null && row.Table.Columns.Contains(uCol))
        {
            string uid = row[uCol]?.ToString()?.Trim() ?? string.Empty;
            if (LooksLikeUniqueId(uid)) return uid;
        }

        string? iCol = idCol ?? FindColumn(row.Table, "ElementId", "Id");
        if (iCol != null && row.Table.Columns.Contains(iCol))
        {
            string idStr = row[iCol]?.ToString()?.Trim() ?? string.Empty;
            if (TryParseElementIdNumber(idStr, out long id)) return id.ToString(CultureInfo.InvariantCulture);
            if (!string.IsNullOrEmpty(idStr)) return idStr;
        }

        return null;
    }

    /// <summary>
    ///     Additive non-destructive merge (Upsert) of imported spreadsheet data into the existing preview/model table.
    ///     1. Preserves all existing columns and rows.
    ///     2. Appends any new parameter columns from the imported file.
    ///     3. Matches existing elements by UniqueId or ElementId.
    ///     4. Empty/blank spreadsheet cells NEVER overwrite or clear existing values.
    ///     5. Explicit clear instructions (&lt;clear&gt;, [clear], etc.) clear the value intentionally.
    ///     6. Unmatched imported rows are appended as new element rows.
    /// </summary>
    public static DataTable MergeImportedDataTable(
        DataTable? existingTable,
        DataTable importedTable,
        IEnumerable<string>? selectedParameterNames = null)
    {
        if (importedTable == null)
            return existingTable ?? new DataTable();

        NormalizeImportedTable(importedTable);

        // If no existing table or existing table has no rows and no columns, create a clean clone of importedTable
        if (existingTable == null || (existingTable.Columns.Count == 0 && existingTable.Rows.Count == 0))
        {
            var standaloneTable = new DataTable();
            foreach (DataColumn col in importedTable.Columns)
            {
                standaloneTable.Columns.Add(col.ColumnName, typeof(string));
            }

            // Also add any selected parameters not yet present as columns
            if (selectedParameterNames != null)
            {
                foreach (var paramName in selectedParameterNames)
                {
                    if (string.IsNullOrWhiteSpace(paramName) || IsMetadataColumn(paramName)) continue;
                    if (FindMatchingColumnName(standaloneTable, paramName) == null)
                    {
                        standaloneTable.Columns.Add(paramName, typeof(string));
                    }
                }
            }

            standaloneTable.BeginLoadData();
            foreach (DataRow r in importedTable.Rows)
            {
                var newRow = standaloneTable.NewRow();
                foreach (DataColumn col in importedTable.Columns)
                {
                    string val = r[col.ColumnName]?.ToString() ?? string.Empty;
                    if (IsExplicitClearInstruction(val))
                        newRow[col.ColumnName] = string.Empty;
                    else
                        newRow[col.ColumnName] = val;
                }
                standaloneTable.Rows.Add(newRow);
            }
            standaloneTable.EndLoadData();
            return standaloneTable;
        }

        // Both existing and imported data are present: perform additive non-destructive merge!
        var mergedTable = new DataTable();

        // 1. Preserve ALL existing columns in their original order
        foreach (DataColumn col in existingTable.Columns)
        {
            mergedTable.Columns.Add(col.ColumnName, typeof(string));
        }

        // 2. Add any new parameter columns from importedTable
        foreach (DataColumn impCol in importedTable.Columns)
        {
            if (FindMatchingColumnName(mergedTable, impCol.ColumnName) == null)
            {
                mergedTable.Columns.Add(impCol.ColumnName, typeof(string));
            }
        }

        // 3. Add any selected parameters not already present
        if (selectedParameterNames != null)
        {
            foreach (var paramName in selectedParameterNames)
            {
                if (string.IsNullOrWhiteSpace(paramName) || IsMetadataColumn(paramName)) continue;
                if (FindMatchingColumnName(mergedTable, paramName) == null)
                {
                    mergedTable.Columns.Add(paramName, typeof(string));
                }
            }
        }

        // Identify element identification columns
        string? existUidCol = FindColumn(existingTable, "UniqueId");
        string? existIdCol = FindColumn(existingTable, "ElementId", "Id");
        string? impUidCol = FindColumn(importedTable, "UniqueId");
        string? impIdCol = FindColumn(importedTable, "ElementId", "Id");

        // Index existing rows by UniqueId and ElementId
        var existingByUid = new Dictionary<string, DataRow>(StringComparer.OrdinalIgnoreCase);
        var existingById = new Dictionary<string, DataRow>(StringComparer.OrdinalIgnoreCase);
        var existingToMerged = new Dictionary<DataRow, DataRow>();

        mergedTable.BeginLoadData();

        // Copy all existing rows into mergedTable
        foreach (DataRow existRow in existingTable.Rows)
        {
            var newRow = mergedTable.NewRow();
            foreach (DataColumn col in existingTable.Columns)
            {
                newRow[col.ColumnName] = existRow[col.ColumnName];
            }
            mergedTable.Rows.Add(newRow);
            existingToMerged[existRow] = newRow;

            if (existUidCol != null && existRow[existUidCol] != null)
            {
                string uid = existRow[existUidCol]?.ToString()?.Trim() ?? string.Empty;
                if (LooksLikeUniqueId(uid) && !existingByUid.ContainsKey(uid))
                    existingByUid[uid] = existRow;
            }

            if (existIdCol != null && existRow[existIdCol] != null)
            {
                string idStr = existRow[existIdCol]?.ToString()?.Trim() ?? string.Empty;
                if (TryParseElementIdNumber(idStr, out long id))
                {
                    string idKey = id.ToString(CultureInfo.InvariantCulture);
                    if (!existingById.ContainsKey(idKey))
                        existingById[idKey] = existRow;
                }
                else if (!string.IsNullOrEmpty(idStr) && !existingById.ContainsKey(idStr))
                {
                    existingById[idStr] = existRow;
                }
            }
        }

        // Merge imported rows
        foreach (DataRow impRow in importedTable.Rows)
        {
            DataRow? matchedExistRow = null;

            // Try match by UniqueId first
            if (impUidCol != null && impRow[impUidCol] != null)
            {
                string uid = impRow[impUidCol]?.ToString()?.Trim() ?? string.Empty;
                if (LooksLikeUniqueId(uid))
                    existingByUid.TryGetValue(uid, out matchedExistRow);
            }

            // Fallback to match by ElementId / Id
            if (matchedExistRow == null && impIdCol != null && impRow[impIdCol] != null)
            {
                string idStr = impRow[impIdCol]?.ToString()?.Trim() ?? string.Empty;
                if (TryParseElementIdNumber(idStr, out long id))
                {
                    existingById.TryGetValue(id.ToString(CultureInfo.InvariantCulture), out matchedExistRow);
                }
                else if (!string.IsNullOrEmpty(idStr))
                {
                    existingById.TryGetValue(idStr, out matchedExistRow);
                }
            }

            if (matchedExistRow != null && existingToMerged.TryGetValue(matchedExistRow, out var targetMergedRow))
            {
                // Matched existing element!
                // Update ONLY columns present in importedTable that have non-blank values (or explicit clear instruction)
                foreach (DataColumn impCol in importedTable.Columns)
                {
                    string? targetColName = FindMatchingColumnName(mergedTable, impCol.ColumnName);
                    if (targetColName == null) continue;

                    string? rawVal = impRow[impCol.ColumnName]?.ToString();

                    // Rule 4: Blank spreadsheet cells must not automatically clear existing Revit values.
                    // Empty imported cells must be treated as unchanged or not supplied by default.
                    if (string.IsNullOrWhiteSpace(rawVal))
                    {
                        // LEAVE TARGET VALUE UNTOUCHED!
                        continue;
                    }

                    if (IsExplicitClearInstruction(rawVal))
                    {
                        // Explicit instruction to clear the value
                        targetMergedRow[targetColName] = string.Empty;
                    }
                    else
                    {
                        // Non-blank value: update the parameter value
                        targetMergedRow[targetColName] = rawVal;
                    }
                }
            }
            else
            {
                // New element row from importedTable not previously in existingTable!
                var newRow = mergedTable.NewRow();
                foreach (DataColumn impCol in importedTable.Columns)
                {
                    string? targetColName = FindMatchingColumnName(mergedTable, impCol.ColumnName);
                    if (targetColName != null)
                    {
                        string? rawVal = impRow[impCol.ColumnName]?.ToString();
                        if (IsExplicitClearInstruction(rawVal))
                            newRow[targetColName] = string.Empty;
                        else if (!string.IsNullOrWhiteSpace(rawVal))
                            newRow[targetColName] = rawVal;
                    }
                }
                mergedTable.Rows.Add(newRow);
            }
        }

        mergedTable.EndLoadData();
        return mergedTable;
    }

    public static DataTable MergeImportedDataTable(
        DataTable? existingTable,
        DataTable importedTable,
        IEnumerable<ParameterModel>? selectedParameters)
    {
        return MergeImportedDataTable(existingTable, importedTable, selectedParameters?.Select(p => p.Name));
    }

    public static ParameterColumnMapping? FindConfiguredMapping(
        IEnumerable<ParameterColumnMapping>? mappings,
        string columnName)
    {
        if (mappings == null) return null;
        string key = NormalizeKey(columnName);
        return mappings.FirstOrDefault(m =>
            !string.IsNullOrWhiteSpace(m.ColumnName) &&
            NormalizeKey(m.ColumnName) == key);
    }

    public static string BuildMappingPreviewText(IReadOnlyList<ColumnMappingInfo> mappings)
    {
        var mapped = mappings.Where(m => m.Kind == ColumnMappingKind.Mapped).ToList();
        var unmapped = mappings.Where(m => m.Kind is ColumnMappingKind.Unmapped or ColumnMappingKind.MissingParameter).ToList();
        var calculated = mappings.Where(m => m.Kind is ColumnMappingKind.Calculated or ColumnMappingKind.ReadOnlyField).ToList();

        var parts = new List<string>
        {
            $"Mapping: {mapped.Count} writable"
        };
        if (unmapped.Count > 0)
            parts.Add($"{unmapped.Count} missing/unmapped (eligible for auto-creation)");
        if (calculated.Count > 0)
            parts.Add($"{calculated.Count} not writable");

        if (mapped.Count > 0)
        {
            parts.Add("Mapped " + string.Join("; ", mapped.Take(6).Select(FormatMapped)));
            if (mapped.Count > 6) parts.Add("…");
        }

        if (unmapped.Count > 0)
        {
            parts.Add("Missing/Unmapped: " + string.Join("; ", unmapped.Take(4).Select(m => m.ColumnName)));
            parts.Add("Missing parameters will be reviewed and resolved/created as Project or Family parameters before updating the model.");
        }

        return string.Join(" | ", parts);
    }

    public static string BuildMappingConfirmationMessage(IReadOnlyList<ColumnMappingInfo> mappings)
    {
        var sb = new System.Text.StringBuilder();
        sb.AppendLine("Column mapping preview (blank cells are not written):");
        sb.AppendLine();

        foreach (var mapping in mappings.Where(m => m.Kind != ColumnMappingKind.Metadata))
        {
            sb.AppendLine($"• {mapping.ColumnName}: {mapping.Diagnostic}");
        }

        sb.AppendLine();
        sb.Append("Continue and update mapped, writable parameters?");
        return sb.ToString();
    }

    private static string FormatMapped(ColumnMappingInfo mapping)
    {
        string target = string.IsNullOrWhiteSpace(mapping.TargetParameterName)
            ? mapping.ColumnName
            : mapping.TargetParameterName;
        if (mapping.SharedParameterGuid.HasValue && mapping.SharedParameterGuid.Value != Guid.Empty)
            return $"{mapping.ColumnName} → {target} [{mapping.SharedParameterGuid.Value:D}]";
        return string.Equals(mapping.ColumnName, target, StringComparison.OrdinalIgnoreCase)
            ? mapping.ColumnName
            : $"{mapping.ColumnName} → {target}";
    }
}
