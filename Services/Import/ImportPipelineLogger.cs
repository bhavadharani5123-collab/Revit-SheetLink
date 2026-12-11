using System;
using System.Collections.Generic;
using System.Diagnostics;

using System.Threading;

namespace SheetLink.Services.Import;

/// <summary>
///     Holds detailed diagnostic metrics for an import-to-update cycle,
///     tracking row count and column count across every stage of the pipeline.
/// </summary>
public sealed class PipelineStageStats
{
    public string SourcePathOrId { get; set; } = string.Empty;
    public string SourceType { get; set; } = string.Empty; // "Excel", "CSV", "GoogleSheets"

    // Stage 1: File reading / raw source range
    public int PhysicalSourceRowCount { get; set; }
    public int PhysicalSourceColumnCount { get; set; }

    // Stage 2: Parsing & Header Detection
    public int DetectedHeaderIndex { get; set; } = -1;
    public int ParsedRowCount { get; set; }
    public int ParsedColumnCount { get; set; }

    // Stage 3: UI Collection & Binding
    public int UiBoundRowCount { get; set; }
    public int UiBoundColumnCount { get; set; }

    // Stage 4: Parameter & Column Mapping
    public int MappedColumnsCount { get; set; }
    public int UnmappedColumnsCount { get; set; }
    public int ReadOnlyColumnsCount { get; set; }

    // Stage 5: Revit Model Update
    public int ProcessedRecordCount { get; set; }
    public int ElementsMatchedCount { get; set; }
    public int ParametersExaminedCount { get; set; }
    public int ParametersUpdatedCount { get; set; }
    public int ParametersFailedCount { get; set; }

    public override string ToString()
    {
        return $"[{SourceType}] Source: {PhysicalSourceRowCount}R x {PhysicalSourceColumnCount}C | " +
               $"Parsed: {ParsedRowCount}R x {ParsedColumnCount}C (HeaderRow={DetectedHeaderIndex}) | " +
               $"UI Bound: {UiBoundRowCount}R x {UiBoundColumnCount}C | " +
               $"Mapped: {MappedColumnsCount} cols | " +
               $"Updated: {ElementsMatchedCount} elements, {ParametersUpdatedCount} params";
    }
}

/// <summary>
///     Central logger and tracker for verifying row and column preservation
///     at every stage of the SheetLink import pipeline.
///     Thread-isolated via AsyncLocal to support concurrent imports and parallel test execution.
/// </summary>
public static class ImportPipelineLogger
{
    [ThreadStatic]
    private static PipelineStageStats? _threadStats;

    public static PipelineStageStats LatestStats
    {
        get => _threadStats ??= new PipelineStageStats();
        set => _threadStats = value;
    }

    public static void LogStage(string stageName, string message)
    {
        string formatted = $"[SheetLink Pipeline] [{stageName}] {message}";
        Debug.WriteLine(formatted);
        Trace.WriteLine(formatted);
        Console.WriteLine(formatted);
    }

    public static void RecordSourceRead(string sourceType, string pathOrId, int physicalRows, int physicalCols)
    {
        var stats = new PipelineStageStats
        {
            SourceType = sourceType,
            SourcePathOrId = pathOrId,
            PhysicalSourceRowCount = physicalRows,
            PhysicalSourceColumnCount = physicalCols
        };
        LatestStats = stats;
        LogStage("Stage 1: Source Read", $"{sourceType} '{pathOrId}': Physical range contains {physicalRows} rows, {physicalCols} columns.");
    }

    public static void RecordParsing(int headerIndex, int parsedRows, int parsedCols)
    {
        var stats = LatestStats;
        stats.DetectedHeaderIndex = headerIndex;
        stats.ParsedRowCount = parsedRows;
        stats.ParsedColumnCount = parsedCols;
        LogStage("Stage 2: Parsing", $"Header row index: {headerIndex}. Parsed table contains {parsedRows} data rows, {parsedCols} columns.");
    }

    public static void RecordUiBinding(int uiRows, int uiCols)
    {
        var stats = LatestStats;
        stats.UiBoundRowCount = uiRows;
        stats.UiBoundColumnCount = uiCols;
        LogStage("Stage 3: UI Binding", $"PreviewDataTable bound with {uiRows} rows and {uiCols} columns.");
    }

    public static void RecordMapping(int mapped, int unmapped, int readOnly)
    {
        var stats = LatestStats;
        stats.MappedColumnsCount = mapped;
        stats.UnmappedColumnsCount = unmapped;
        stats.ReadOnlyColumnsCount = readOnly;
        LogStage("Stage 4: Mapping", $"Columns mapped: {mapped} writable, {unmapped} unmapped, {readOnly} read-only.");
    }

    public static void RecordUpdate(int processed, int matched, int examined, int updated, int failed)
    {
        var stats = LatestStats;
        stats.ProcessedRecordCount = processed;
        stats.ElementsMatchedCount = matched;
        stats.ParametersExaminedCount = examined;
        stats.ParametersUpdatedCount = updated;
        stats.ParametersFailedCount = failed;
        LogStage("Stage 5: Model Update", $"Processed: {processed} rows | Elements matched: {matched} | Params examined: {examined} | Updated: {updated} | Failed: {failed}.");
    }

    public static void LogError(string message, Exception? ex = null)
    {
        string fullMessage = ex != null ? $"{message}\n{ex}" : message;
        string formatted = $"[SheetLink Pipeline] [ERROR] {fullMessage}";
        Debug.WriteLine(formatted);
        Trace.WriteLine(formatted);

        try
        {
            string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            string dir = System.IO.Path.Combine(appData, "SheetLink");
            System.IO.Directory.CreateDirectory(dir);
            string logPath = System.IO.Path.Combine(dir, "sheetlink_debug.log");
            System.IO.File.AppendAllText(logPath, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}] [ERROR] {fullMessage}\n\n");
        }
        catch { }
    }
}
