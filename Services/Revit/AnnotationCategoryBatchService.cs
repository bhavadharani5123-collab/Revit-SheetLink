using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Threading;
using Autodesk.Revit.DB;
using SheetLink.Models;

namespace SheetLink.Services.Revit;

/// <summary>
///     Service for collecting Annotation Categories in configurable batches,
///     avoiding UI thread hangs, and reporting live progress without getting stuck in Loading state.
/// </summary>
public static class AnnotationCategoryBatchService
{
    public const int DefaultBatchSize = 50;

    private static readonly Dictionary<string, List<CategoryModel>> _cache = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    ///     Clears cached batch collection results.
    /// </summary>
    public static void ClearCache()
    {
        _cache.Clear();
    }

    private static string GetDocKey(Document doc)
    {
        return !string.IsNullOrWhiteSpace(doc.PathName)
            ? doc.PathName
            : $"{doc.Title}_{doc.GetHashCode()}";
    }

    /// <summary>
    ///     Collects annotation categories and their element counts in batches.
    ///     Dispatches UI message pump yields between batches so progress is smoothly reported.
    /// </summary>
    public static async Task<List<CategoryModel>> CollectAnnotationCategoriesBatchedAsync(
        Document? doc,
        string scope = "Whole Model",
        int batchSize = DefaultBatchSize,
        IProgress<(int currentBatch, int totalBatches, List<CategoryModel> batchItems, string message)>? progress = null,
        CancellationToken cancellationToken = default)
    {
        var allResults = new List<CategoryModel>();
        if (doc == null || !doc.IsValidObject) return allResults;

        string cacheKey = $"BatchAnno_{GetDocKey(doc)}_{scope}";
        if (_cache.TryGetValue(cacheKey, out var cached) && cached.Count > 0)
        {
            var cloned = cached.Select(c => new CategoryModel
            {
                Name = c.Name,
                Discipline = c.Discipline,
                ElementCount = c.ElementCount,
                CategoryId = c.CategoryId,
                BuiltInCategory = c.BuiltInCategory,
                IsSelected = false
            }).ToList();

            progress?.Report((1, 1, cloned, "Completed"));
            return cloned;
        }

        // 1. Gather all Annotation categories from document settings
        var annoCategories = new List<Category>();
        try
        {
            foreach (Category cat in doc.Settings.Categories)
            {
                if (cat.CategoryType == CategoryType.Annotation && !string.IsNullOrWhiteSpace(cat.Name))
                {
                    annoCategories.Add(cat);
                }
            }
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"[AnnotationBatch] Error reading Settings.Categories: {ex.Message}");
        }

        if (annoCategories.Count == 0)
        {
            progress?.Report((0, 0, allResults, "No annotation categories found."));
            return allResults;
        }

        // Sort alphabetically
        annoCategories = annoCategories.OrderBy(c => c.Name).ToList();

        // 2. Divide into batches
        if (batchSize <= 0) batchSize = DefaultBatchSize;
        var batches = new List<List<Category>>();
        for (int i = 0; i < annoCategories.Count; i += batchSize)
        {
            batches.Add(annoCategories.Skip(i).Take(batchSize).ToList());
        }

        int totalBatches = batches.Count;

        // Pre-count elements once across the document / views so we do not run heavy Revit queries inside every batch
        var countsByCat = new Dictionary<ElementId, int>();
        try
        {
            if (scope == "Active View" && doc.ActiveView != null)
            {
                var collector = new FilteredElementCollector(doc, doc.ActiveView.Id)
                    .WhereElementIsNotElementType()
                    .ToElements();
                foreach (var el in collector)
                {
                    var cid = el.Category?.Id;
                    if (cid != null)
                    {
                        countsByCat[cid] = (countsByCat.TryGetValue(cid, out int cv) ? cv : 0) + 1;
                    }
                }
            }
            else
            {
                // Whole Model or default:
                // 1. Direct model-level elements
                try
                {
                    var directElements = new FilteredElementCollector(doc)
                        .WhereElementIsNotElementType()
                        .ToElements();
                    foreach (var el in directElements)
                    {
                        var cid = el.Category?.Id;
                        if (cid != null)
                        {
                            countsByCat[cid] = (countsByCat.TryGetValue(cid, out int cv) ? cv : 0) + 1;
                        }
                    }
                }
                catch { }

                // 2. Sample up to 5 printable views ONCE to capture view-specific annotations (tags, notes, etc.)
                try
                {
                    var sampleViews = new FilteredElementCollector(doc)
                        .OfClass(typeof(View))
                        .Cast<View>()
                        .Where(v => !v.IsTemplate && v.CanBePrinted && v.ViewType != ViewType.Internal && v.ViewType != ViewType.Schedule && v.ViewType != ViewType.ProjectBrowser)
                        .Take(3)
                        .ToList();

                    if (sampleViews.Count > 0)
                    {
                        var seenIds = new HashSet<ElementId>();
                        foreach (var v in sampleViews)
                        {
                            try
                            {
                                var vElems = new FilteredElementCollector(doc, v.Id)
                                    .WhereElementIsNotElementType()
                                    .ToElements();
                                foreach (var el in vElems)
                                {
                                    var cid = el.Category?.Id;
                                    if (cid != null && seenIds.Add(el.Id))
                                    {
                                        countsByCat[cid] = (countsByCat.TryGetValue(cid, out int cv) ? cv : 0) + 1;
                                    }
                                }
                            }
                            catch { }
                        }
                    }
                }
                catch { }
            }
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"[AnnotationBatch] Pre-counting error: {ex.Message}");
        }

        // 3. Process batches sequentially, yielding to WPF Dispatcher between batches
        for (int b = 0; b < totalBatches; b++)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var currentBatchCats = batches[b];
            int currentBatchIndex = b + 1;

            string statusMsg = $"Loading Annotation Categories... Batch {currentBatchIndex} / {totalBatches}";
            progress?.Report((currentBatchIndex, totalBatches, new List<CategoryModel>(), statusMsg));

            var batchModels = ProcessBatch(currentBatchCats, countsByCat);
            allResults.AddRange(batchModels);

            progress?.Report((currentBatchIndex, totalBatches, batchModels, statusMsg));

            // Yield control back to WPF Dispatcher so UI updates and stays completely responsive
            await YieldToDispatcherAsync();
        }

        _cache[cacheKey] = allResults.Select(c => new CategoryModel
        {
            Name = c.Name,
            Discipline = c.Discipline,
            ElementCount = c.ElementCount,
            CategoryId = c.CategoryId,
            BuiltInCategory = c.BuiltInCategory,
            IsSelected = false
        }).ToList();

        progress?.Report((totalBatches, totalBatches, new List<CategoryModel>(), "Completed"));
        return allResults;
    }

    private static List<CategoryModel> ProcessBatch(
        List<Category> batch,
        Dictionary<ElementId, int> countsByCat)
    {
        var result = new List<CategoryModel>();
        foreach (var cat in batch)
        {
            int count = countsByCat.TryGetValue(cat.Id, out int c) ? c : 0;
            result.Add(new CategoryModel
            {
                Name = cat.Name,
                Discipline = CategoryProvider.GetCategoryDiscipline(cat),
                ElementCount = count,
                CategoryId = cat.Id,
                BuiltInCategory = CategoryProvider.GetCategoryBic(cat),
                IsSelected = false
            });
        }
        return result;
    }

    private static async Task YieldToDispatcherAsync()
    {
        // Yield to the WPF message pump so UI updates are processed between batches.
        // Task.Delay(0) releases the current execution context and lets the dispatcher
        // process pending messages before resuming.
        await Task.Delay(1).ConfigureAwait(true);
    }
}
