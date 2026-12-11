using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using SheetLink.Models;

namespace SheetLink.Services.Revit;

/// <summary>
///     High-performance service for extracting parameter metadata from Revit categories, elements, and spatial items.
///     Features document-scoped caching, batched ElementMulticategoryFilter querying, and type-level parameter reuse.
/// </summary>
public static class ParameterExtractionService
{
    #region Document-Aware Parameter Metadata Cache

    public sealed class DocumentParameterCache
    {
        public string DocumentKey { get; }

        public bool BindingsCached { get; set; }

        /// <summary>
        ///     CategoryId -> Project & Shared parameter definitions bound to that category.
        /// </summary>
        public Dictionary<ElementId, List<ParameterModel>> ProjectSharedBindingsPerCategory { get; } = new();

        /// <summary>
        ///     TypeId -> All type parameter definitions for that ElementType.
        /// </summary>
        public Dictionary<ElementId, List<ParameterModel>> TypeParameterCache { get; } = new();

        /// <summary>
        ///     "{Scope}_{CategoryId}" -> Complete union of parameters for that Model Category.
        /// </summary>
        public Dictionary<string, List<ParameterModel>> ModelCategoryParameterCache { get; } = new();

        /// <summary>
        ///     "{Scope}_{CategoryId}" -> Complete union of parameters for that Annotation Category.
        /// </summary>
        public Dictionary<string, List<ParameterModel>> AnnotationCategoryParameterCache { get; } = new();

        /// <summary>
        ///     "{Scope}_{SpatialCategory}" -> Complete parameters for Rooms, Spaces, Areas, or Zones.
        /// </summary>
        public Dictionary<string, List<ParameterModel>> SpatialParameterCache { get; } = new();

        public DocumentParameterCache(string documentKey)
        {
            DocumentKey = documentKey;
        }

        public void Clear()
        {
            BindingsCached = false;
            ProjectSharedBindingsPerCategory.Clear();
            TypeParameterCache.Clear();
            ModelCategoryParameterCache.Clear();
            AnnotationCategoryParameterCache.Clear();
            SpatialParameterCache.Clear();
        }
    }

    private static DocumentParameterCache? _currentCache;

    /// <summary>
    ///     Invalidates the entire parameter metadata cache. Call when switching documents or reloading.
    /// </summary>
    public static void ClearCache()
    {
        _currentCache = null;
    }

    private static DocumentParameterCache GetCache(Document doc)
    {
        string key = !string.IsNullOrWhiteSpace(doc.PathName)
            ? doc.PathName
            : $"{doc.Title}_{doc.GetHashCode()}";

        if (_currentCache == null || _currentCache.DocumentKey != key)
        {
            _currentCache = new DocumentParameterCache(key);
        }
        return _currentCache;
    }

    /// <summary>
    ///     Inspects Document.ParameterBindings once and caches CategoryId -> List of bound parameters.
    /// </summary>
    private static void EnsureParameterBindingsCached(Document doc, DocumentParameterCache cache)
    {
        if (cache.BindingsCached) return;

        try
        {
            var bindingMap = doc.ParameterBindings;
            if (bindingMap != null)
            {
                var it = bindingMap.ForwardIterator();
                while (it.MoveNext())
                {
                    var def = it.Key;
                    if (def == null || string.IsNullOrWhiteSpace(def.Name)) continue;
                    if (def.Name.Equals("ElementId", StringComparison.OrdinalIgnoreCase) ||
                        def.Name.Equals("Id", StringComparison.OrdinalIgnoreCase)) continue;

                    if (it.Current is ElementBinding binding)
                    {
                        bool isInstance = binding is InstanceBinding;
                        string name = def.Name;
                        var paramModel = new ParameterModel
                        {
                            Name = name,
                            ParameterType = GetParameterTypeFromDefinition(def),
                            ParameterSource = (def is ExternalDefinition) ? "Shared" : "Project",
                            IsInstance = isInstance,
                            IsType = !isInstance,
                            IsReadOnly = false,
                            IsSelected = false
                        };
                        if (def is ExternalDefinition extDef)
                        {
                            paramModel.IsSharedParameter = true;
                            try { paramModel.SharedParameterGuid = extDef.GUID; } catch { }
                        }
                        else if (def is InternalDefinition intDef)
                        {
                            try { paramModel.BuiltInParam = intDef.BuiltInParameter; } catch { }
                        }

                        foreach (Category cat in binding.Categories)
                        {
                            if (cat == null) continue;
                            if (!cache.ProjectSharedBindingsPerCategory.TryGetValue(cat.Id, out var list))
                            {
                                list = new List<ParameterModel>();
                                cache.ProjectSharedBindingsPerCategory[cat.Id] = list;
                            }
                            list.Add(paramModel);
                        }
                    }
                }
            }
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Error caching ParameterBindings: {ex.Message}");
        }
        finally
        {
            cache.BindingsCached = true;
        }
    }

    #endregion

    #region Model Categories Extraction (Batched & Cached)

    /// <summary>
    ///     Extracts a complete union of parameters applicable to the selected category names.
    ///     Uses a batched Revit filtering strategy with ElementMulticategoryFilter when multiple categories
    ///     are uncached, and caches results per category for instant subsequent selections.
    /// </summary>
    public static List<ParameterModel> ExtractParametersFromCategories(
        Document? doc,
        IEnumerable<string> categoryNames,
        string scope = "Whole Model",
        Action<string, double>? progressCallback = null)
    {
        var result = new Dictionary<string, ParameterModel>(StringComparer.OrdinalIgnoreCase);
        if (doc == null || categoryNames == null || !categoryNames.Any()) return result.Values.ToList();

        var cache = GetCache(doc);
        EnsureParameterBindingsCached(doc, cache);

        // 1. Resolve Category objects
        var targetCategories = new List<Category>();
        var nameSet = new HashSet<string>(categoryNames, StringComparer.OrdinalIgnoreCase);

        try
        {
            foreach (Category cat in doc.Settings.Categories)
            {
                if (nameSet.Contains(cat.Name))
                {
                    targetCategories.Add(cat);
                }
            }

            foreach (var name in nameSet)
            {
                if (targetCategories.Any(c => c.Name.Equals(name, StringComparison.OrdinalIgnoreCase))) continue;
                var bic = CategoryProvider.GetKnownBic(name);
                if (bic != BuiltInCategory.INVALID)
                {
                    try
                    {
                        var c = Category.GetCategory(doc, bic);
                        if (c != null && !targetCategories.Any(x => x.Id == c.Id))
                        {
                            targetCategories.Add(c);
                        }
                    }
                    catch { }
                }
            }
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Error resolving categories: {ex.Message}");
        }

        if (!targetCategories.Any())
        {
            foreach (var tp in ParameterService.GetParametersForModelCategories(categoryNames))
            {
                if (!result.ContainsKey(tp.Name))
                {
                    var pm = new ParameterModel
                    {
                        Name = tp.Name,
                        ParameterType = tp.ParameterType,
                        ParameterSource = "Template",
                        IsInstance = tp.IsInstance,
                        IsType = tp.IsType,
                        IsReadOnly = tp.IsReadOnly,
                        BuiltInParam = TryGetBuiltInParamByName(tp.Name),
                        IsSelected = false
                    };
                    result[tp.Name] = pm;
                }
            }
            return result.Values.OrderBy(p => p.Name).ToList();
        }

        // 2. Partition into cached vs. uncached categories
        var uncachedCategories = new List<Category>();
        foreach (var cat in targetCategories)
        {
            string cacheKey = $"{scope}_{cat.Id}";
            if (cache.ModelCategoryParameterCache.TryGetValue(cacheKey, out var cachedList))
            {
                foreach (var p in cachedList)
                {
                    if (!result.ContainsKey(p.Name))
                        result[p.Name] = p;
                }
            }
            else
            {
                uncachedCategories.Add(cat);
            }
        }

        // If all selected categories were already in cache, return immediately!
        if (!uncachedCategories.Any())
        {
            return result.Values.OrderBy(p => p.Name).ToList();
        }

        progressCallback?.Invoke($"Discovering parameters for {uncachedCategories.Count} categories...", 20);

        var uncachedCatIds = uncachedCategories.Select(c => c.Id).ToList();
        var uncachedCatIdSet = new HashSet<ElementId>(uncachedCatIds);

        // 3. Batched ElementType Collection across all uncached categories
        var typesByCategoryId = new Dictionary<ElementId, List<ElementType>>();
        try
        {
            var typeCollector = new FilteredElementCollector(doc);
            if (uncachedCatIds.Count == 1)
            {
                typeCollector.OfCategoryId(uncachedCatIds[0]);
            }
            else
            {
                typeCollector.WherePasses(new ElementMulticategoryFilter(uncachedCatIds));
            }

            var allTypes = typeCollector.WhereElementIsElementType().ToElements();
            foreach (ElementType elemType in allTypes)
            {
                var catId = elemType.Category?.Id;
                if (catId != null && uncachedCatIdSet.Contains(catId))
                {
                    if (!typesByCategoryId.TryGetValue(catId, out var list))
                    {
                        list = new List<ElementType>();
                        typesByCategoryId[catId] = list;
                    }
                    list.Add(elemType);
                }
            }
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Error in batched ElementType collection: {ex.Message}");
        }

        progressCallback?.Invoke("Collecting instances...", 50);

        // 4. Batched Instance Collection across all uncached categories
        var instancesByCategoryId = new Dictionary<ElementId, List<Element>>();
        try
        {
            FilteredElementCollector instanceCollector;
            if (scope == "Active View" && doc.ActiveView != null)
            {
                instanceCollector = new FilteredElementCollector(doc, doc.ActiveView.Id);
            }
            else
            {
                instanceCollector = new FilteredElementCollector(doc);
            }

            if (uncachedCatIds.Count == 1)
            {
                instanceCollector.OfCategoryId(uncachedCatIds[0]);
            }
            else
            {
                instanceCollector.WherePasses(new ElementMulticategoryFilter(uncachedCatIds));
            }

            const int maxSamplesPerCat = 50;
            var samplesCount = new Dictionary<ElementId, int>();
            foreach (var cid in uncachedCatIds)
            {
                instancesByCategoryId[cid] = new List<Element>();
                samplesCount[cid] = 0;
            }

            foreach (var inst in instanceCollector.WhereElementIsNotElementType())
            {
                var catId = inst.Category?.Id;
                if (catId != null && samplesCount.TryGetValue(catId, out int cnt))
                {
                    if (cnt < maxSamplesPerCat)
                    {
                        instancesByCategoryId[catId].Add(inst);
                        samplesCount[catId] = cnt + 1;
                        if (samplesCount.Values.All(c => c >= maxSamplesPerCat))
                            break;
                    }
                }
            }
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Error in batched instance collection: {ex.Message}");
        }

        progressCallback?.Invoke("Analyzing parameter metadata...", 75);

        // 5. Build and cache parameters for each uncached category
        int catIndex = 0;
        foreach (var cat in uncachedCategories)
        {
            catIndex++;
            var catParams = new Dictionary<string, ParameterModel>(StringComparer.OrdinalIgnoreCase);

            // A. Bound Project & Shared parameters
            if (cache.ProjectSharedBindingsPerCategory.TryGetValue(cat.Id, out var boundParams))
            {
                foreach (var bp in boundParams)
                {
                    if (!catParams.ContainsKey(bp.Name))
                        catParams[bp.Name] = bp;
                }
            }

            // B. Type parameters from ElementTypes (leveraging TypeParameterCache)
            if (typesByCategoryId.TryGetValue(cat.Id, out var catTypes))
            {
                foreach (var elemType in catTypes)
                {
                    if (cache.TypeParameterCache.TryGetValue(elemType.Id, out var cachedTypeParams))
                    {
                        foreach (var tp in cachedTypeParams)
                        {
                            if (!catParams.ContainsKey(tp.Name))
                                catParams[tp.Name] = tp;
                        }
                    }
                    else
                    {
                        var newTypeParams = new List<ParameterModel>();
                        foreach (Parameter param in elemType.Parameters)
                        {
                            if (param == null) continue;
                            string pName = param.Definition?.Name ?? string.Empty;
                            if (string.IsNullOrWhiteSpace(pName)) continue;
                            if (pName.Equals("ElementId", StringComparison.OrdinalIgnoreCase) ||
                                pName.Equals("Id", StringComparison.OrdinalIgnoreCase)) continue;

                            var pm = CreateParameterModel(param, doc, isInstance: false);
                            newTypeParams.Add(pm);
                            if (!catParams.ContainsKey(pName))
                                catParams[pName] = pm;
                        }
                        cache.TypeParameterCache[elemType.Id] = newTypeParams;
                    }
                }
            }

            // C. Instance parameters from representative elements
            if (instancesByCategoryId.TryGetValue(cat.Id, out var catInstances))
            {
                var sampledTypes = new HashSet<ElementId>();
                int sampleCount = 0;

                foreach (var inst in catInstances)
                {
                    var typeId = inst.GetTypeId();
                    bool isNewType = sampledTypes.Add(typeId);
                    if (!isNewType && sampleCount >= 200) continue;
                    sampleCount++;

                    foreach (Parameter param in inst.Parameters)
                    {
                        if (param == null) continue;
                        string pName = param.Definition?.Name ?? string.Empty;
                        if (string.IsNullOrWhiteSpace(pName)) continue;
                        if (pName.Equals("ElementId", StringComparison.OrdinalIgnoreCase) ||
                            pName.Equals("Id", StringComparison.OrdinalIgnoreCase)) continue;

                        if (!catParams.ContainsKey(pName))
                        {
                            catParams[pName] = CreateParameterModel(param, doc, isInstance: true);
                        }
                    }
                }
            }

            // D. Fallback � direct single-category type collector.
            //    Some model categories (Abutments, Air Systems, Bridge Cables, Bridge Decks,
            //    Bridge Framing, Structural Tendons, Temporary Structures, Plumbing Equipment,
            //    MEP Fabrication Ductwork Stiffeners, Vibration Management, Zone Equipment, etc.)
            //    have ElementTypes whose .Category is null or points to a parent/different category,
            //    so the batched multicategory collector above groups them under the wrong key and
            //    they never appear in typesByCategoryId[cat.Id].
            //    This direct pass queries only that one category and is cached per-type thereafter.
            if (!catParams.Values.Any(p => p.IsType))
            {
                try
                {
                    var directTypes = new FilteredElementCollector(doc)
                        .OfCategoryId(cat.Id)
                        .WhereElementIsElementType()
                        .ToElements();

                    foreach (var et in directTypes)
                    {
                        if (cache.TypeParameterCache.TryGetValue(et.Id, out var cachedTps))
                        {
                            foreach (var tp in cachedTps)
                            {
                                if (!catParams.ContainsKey(tp.Name))
                                    catParams[tp.Name] = tp;
                            }
                        }
                        else
                        {
                            var newTps = new List<ParameterModel>();
                            foreach (Parameter param in et.Parameters)
                            {
                                if (param == null) continue;
                                string pName = param.Definition?.Name ?? string.Empty;
                                if (string.IsNullOrWhiteSpace(pName)) continue;
                                if (pName.Equals("ElementId", StringComparison.OrdinalIgnoreCase) ||
                                    pName.Equals("Id", StringComparison.OrdinalIgnoreCase)) continue;

                                var pm = CreateParameterModel(param, doc, isInstance: false);
                                newTps.Add(pm);
                                if (!catParams.ContainsKey(pName))
                                    catParams[pName] = pm;
                            }
                            cache.TypeParameterCache[et.Id] = newTps;
                        }
                    }

                    // Also pull instance params from direct instance collector if still empty
                    if (!catParams.Values.Any(p => p.IsInstance))
                    {
                        FilteredElementCollector instColl;
                        if (scope == "Active View" && doc.ActiveView != null)
                            instColl = new FilteredElementCollector(doc, doc.ActiveView.Id);
                        else
                            instColl = new FilteredElementCollector(doc);

                        var directInsts = instColl.OfCategoryId(cat.Id)
                            .WhereElementIsNotElementType()
                            .ToElements();

                        var sampledTypes2 = new HashSet<ElementId>();
                        int sampleCount2 = 0;
                        foreach (var inst in directInsts)
                        {
                            var tid = inst.GetTypeId();
                            bool isNew = sampledTypes2.Add(tid);
                            if (!isNew && sampleCount2 >= 200) continue;
                            sampleCount2++;

                            foreach (Parameter param in inst.Parameters)
                            {
                                if (param == null) continue;
                                string pName = param.Definition?.Name ?? string.Empty;
                                if (string.IsNullOrWhiteSpace(pName)) continue;
                                if (pName.Equals("ElementId", StringComparison.OrdinalIgnoreCase) ||
                                    pName.Equals("Id", StringComparison.OrdinalIgnoreCase)) continue;
                                if (catParams.ContainsKey(pName)) continue;
                                catParams[pName] = CreateParameterModel(param, doc, isInstance: true);
                            }
                        }
                    }
                }
                catch (Exception ex)
                {
                    System.Diagnostics.Debug.WriteLine($"Direct type/instance fallback failed for {cat.Name}: {ex.Message}");
                }
            }

            // E. Last-resort fallback � category has no types, no instances, and no bindings
            //    in this model (family not loaded / category not used). Return the static template
            //    parameter set so the Available Parameters list is never blank.
            if (catParams.Count == 0)
            {
                foreach (var tp in ParameterService.GetParametersForModelCategories(new[] { cat.Name }))
                {
                    if (catParams.ContainsKey(tp.Name)) continue;
                    catParams[tp.Name] = new ParameterModel
                    {
                        Name = tp.Name,
                        ParameterType = tp.ParameterType,
                        ParameterSource = "Template",
                        IsInstance = tp.IsInstance,
                        IsType = tp.IsType,
                        IsReadOnly = tp.IsReadOnly,
                        BuiltInParam = TryGetBuiltInParamByName(tp.Name),
                        IsSelected = false
                    };
                }
            }

            // Store in cache for this category + scope
            var catList = catParams.Values.ToList();
            string cacheKey = $"{scope}_{cat.Id}";
            cache.ModelCategoryParameterCache[cacheKey] = catList;

            // Merge into final result
            foreach (var p in catList)
            {
                if (!result.ContainsKey(p.Name))
                    result[p.Name] = p;
            }
        }

        progressCallback?.Invoke("Ready", 100);
        return result.Values.OrderBy(p => p.Name).ToList();
    }

    #endregion

    #region Annotation Categories Extraction (Batched & Cached)

    /// <summary>
    ///     Extracts complete parameters for Annotation categories.
    ///     Batches view-specific queries across non-template printable views using ElementMulticategoryFilter.
    /// </summary>
    public static List<ParameterModel> ExtractParametersFromAnnotationCategories(
        Document? doc,
        IEnumerable<string> categoryNames,
        string scope = "Whole Model",
        UIDocument? uidoc = null,
        Action<string, double>? progressCallback = null)
    {
        var result = new Dictionary<string, ParameterModel>(StringComparer.OrdinalIgnoreCase);
        if (doc == null || categoryNames == null || !categoryNames.Any()) return result.Values.ToList();

        var cache = GetCache(doc);
        EnsureParameterBindingsCached(doc, cache);

        var nameSet = new HashSet<string>(categoryNames, StringComparer.OrdinalIgnoreCase);
        var targetCategories = new List<Category>();

        try
        {
            foreach (Category cat in doc.Settings.Categories)
            {
                if (nameSet.Contains(cat.Name))
                {
                    targetCategories.Add(cat);
                }
            }
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Error resolving annotation categories: {ex.Message}");
        }

        if (!targetCategories.Any())
        {
            foreach (var tp in ParameterService.GetParametersForAnnotationCategories(categoryNames))
            {
                if (!result.ContainsKey(tp.Name))
                {
                    result[tp.Name] = new ParameterModel
                    {
                        Name = tp.Name,
                        ParameterType = tp.ParameterType,
                        ParameterSource = "Template",
                        IsInstance = tp.IsInstance,
                        IsType = tp.IsType,
                        IsReadOnly = tp.IsReadOnly,
                        BuiltInParam = TryGetBuiltInParamByName(tp.Name),
                        IsSelected = false
                    };
                }
            }
            return result.Values.OrderBy(p => p.Name).ToList();
        }

        // Check cache for each category
        var uncachedCategories = new List<Category>();
        foreach (var cat in targetCategories)
        {
            string cacheKey = $"{scope}_{cat.Id}";
            if (cache.AnnotationCategoryParameterCache.TryGetValue(cacheKey, out var cachedList))
            {
                foreach (var p in cachedList)
                {
                    if (!result.ContainsKey(p.Name))
                        result[p.Name] = p;
                }
            }
            else
            {
                uncachedCategories.Add(cat);
            }
        }

        if (!uncachedCategories.Any())
        {
            return result.Values.OrderBy(p => p.Name).ToList();
        }

        progressCallback?.Invoke($"Discovering parameters for {uncachedCategories.Count} annotation categories...", 25);

        var uncachedCatIds = uncachedCategories.Select(c => c.Id).ToList();
        var uncachedCatIdSet = new HashSet<ElementId>(uncachedCatIds);

        // 1. Batched ElementType Collection
        var typesByCategoryId = new Dictionary<ElementId, List<ElementType>>();
        try
        {
            var typeCollector = new FilteredElementCollector(doc);
            if (uncachedCatIds.Count == 1)
                typeCollector.OfCategoryId(uncachedCatIds[0]);
            else
                typeCollector.WherePasses(new ElementMulticategoryFilter(uncachedCatIds));

            var allTypes = typeCollector.WhereElementIsElementType().ToElements();
            foreach (ElementType elemType in allTypes)
            {
                var catId = elemType.Category?.Id;
                if (catId != null && uncachedCatIdSet.Contains(catId))
                {
                    if (!typesByCategoryId.TryGetValue(catId, out var list))
                    {
                        list = new List<ElementType>();
                        typesByCategoryId[catId] = list;
                    }
                    list.Add(elemType);
                }
            }
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Error collecting annotation types: {ex.Message}");
        }

        progressCallback?.Invoke("Collecting annotation elements...", 50);

        // 2. Batched Instance Collection based on scope
        var instancesByCategoryId = new Dictionary<ElementId, List<Element>>();
        var seenIds = new HashSet<ElementId>();

        try
        {
            if (scope == "Active View" && doc.ActiveView != null)
            {
                var viewColl = new FilteredElementCollector(doc, doc.ActiveView.Id);
                if (uncachedCatIds.Count == 1)
                    viewColl.OfCategoryId(uncachedCatIds[0]);
                else
                    viewColl.WherePasses(new ElementMulticategoryFilter(uncachedCatIds));

                var viewElems = viewColl.WhereElementIsNotElementType().ToElements();
                foreach (var el in viewElems)
                {
                    var cid = el.Category?.Id;
                    if (cid != null && uncachedCatIdSet.Contains(cid) && seenIds.Add(el.Id))
                    {
                        if (!instancesByCategoryId.TryGetValue(cid, out var list))
                        {
                            list = new List<Element>();
                            instancesByCategoryId[cid] = list;
                        }
                        list.Add(el);
                    }
                }
            }
            else if (scope == "Current Selection" && uidoc != null)
            {
                var selIds = uidoc.Selection.GetElementIds();
                foreach (var id in selIds)
                {
                    var elem = doc.GetElement(id);
                    var cid = elem?.Category?.Id;
                    if (elem != null && cid != null && uncachedCatIdSet.Contains(cid) && seenIds.Add(elem.Id))
                    {
                        if (!instancesByCategoryId.TryGetValue(cid, out var list))
                        {
                            list = new List<Element>();
                            instancesByCategoryId[cid] = list;
                        }
                        list.Add(elem);
                    }
                }
            }
            else
            {
            // Whole Model: iterate representative non-template views once using batched multicategory filter
                var views = new FilteredElementCollector(doc)
                    .OfClass(typeof(View))
                    .Cast<View>()
                    .Where(v => !v.IsTemplate && v.ViewType != ViewType.Internal && v.ViewType != ViewType.Schedule && v.ViewType != ViewType.ProjectBrowser)
                    .Take(5)
                    .ToList();

                foreach (var v in views)
                {
                    try
                    {
                        var viewColl = new FilteredElementCollector(doc, v.Id);
                        if (uncachedCatIds.Count == 1)
                            viewColl.OfCategoryId(uncachedCatIds[0]);
                        else
                            viewColl.WherePasses(new ElementMulticategoryFilter(uncachedCatIds));

                        var vElems = viewColl.WhereElementIsNotElementType().ToElements();
                        foreach (var el in vElems)
                        {
                            var cid = el.Category?.Id;
                            if (cid != null && uncachedCatIdSet.Contains(cid) && seenIds.Add(el.Id))
                            {
                                if (!instancesByCategoryId.TryGetValue(cid, out var list))
                                {
                                    list = new List<Element>();
                                    instancesByCategoryId[cid] = list;
                                }
                                list.Add(el);
                            }
                        }

                        if (uncachedCatIds.All(cid => instancesByCategoryId.TryGetValue(cid, out var l) && l.Count >= 100))
                            break;
                    }
                    catch { }
                }

                // Check doc-level for non-view-specific annotations (e.g., Grids, Levels)
                try
                {
                    var docColl = new FilteredElementCollector(doc);
                    if (uncachedCatIds.Count == 1)
                        docColl.OfCategoryId(uncachedCatIds[0]);
                    else
                        docColl.WherePasses(new ElementMulticategoryFilter(uncachedCatIds));

                    var docElems = docColl.WhereElementIsNotElementType().ToElements();
                    foreach (var el in docElems)
                    {
                        var cid = el.Category?.Id;
                        if (cid != null && uncachedCatIdSet.Contains(cid) && seenIds.Add(el.Id))
                        {
                            if (!instancesByCategoryId.TryGetValue(cid, out var list))
                            {
                                list = new List<Element>();
                                instancesByCategoryId[cid] = list;
                            }
                            list.Add(el);
                        }
                    }
                }
                catch { }
            }
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Error collecting annotation instances: {ex.Message}");
        }

        // 3. Build and cache parameters for each uncached category
        foreach (var cat in uncachedCategories)
        {
            var catParams = new Dictionary<string, ParameterModel>(StringComparer.OrdinalIgnoreCase);

            // A. Bound Project & Shared parameters
            if (cache.ProjectSharedBindingsPerCategory.TryGetValue(cat.Id, out var boundParams))
            {
                foreach (var bp in boundParams)
                {
                    if (!catParams.ContainsKey(bp.Name))
                        catParams[bp.Name] = bp;
                }
            }

            // B. Type parameters
            if (typesByCategoryId.TryGetValue(cat.Id, out var catTypes))
            {
                foreach (var elemType in catTypes)
                {
                    if (cache.TypeParameterCache.TryGetValue(elemType.Id, out var cachedTypeParams))
                    {
                        foreach (var tp in cachedTypeParams)
                        {
                            if (!catParams.ContainsKey(tp.Name))
                                catParams[tp.Name] = tp;
                        }
                    }
                    else
                    {
                        var newTypeParams = new List<ParameterModel>();
                        foreach (Parameter param in elemType.Parameters)
                        {
                            if (param == null) continue;
                            string pName = param.Definition?.Name ?? string.Empty;
                            if (string.IsNullOrWhiteSpace(pName)) continue;
                            if (pName.Equals("ElementId", StringComparison.OrdinalIgnoreCase) ||
                                pName.Equals("Id", StringComparison.OrdinalIgnoreCase)) continue;

                            var pm = CreateParameterModel(param, doc, isInstance: false);
                            newTypeParams.Add(pm);
                            if (!catParams.ContainsKey(pName))
                                catParams[pName] = pm;
                        }
                        cache.TypeParameterCache[elemType.Id] = newTypeParams;
                    }
                }
            }

            // C. Instance parameters
            if (instancesByCategoryId.TryGetValue(cat.Id, out var catInstances))
            {
                var sampledTypes = new HashSet<ElementId>();
                int sampleCount = 0;

                foreach (var inst in catInstances)
                {
                    var typeId = inst.GetTypeId();
                    bool isNewType = sampledTypes.Add(typeId);
                    if (!isNewType && sampleCount >= 200) continue;
                    sampleCount++;

                    foreach (Parameter param in inst.Parameters)
                    {
                        if (param == null) continue;
                        string pName = param.Definition?.Name ?? string.Empty;
                        if (string.IsNullOrWhiteSpace(pName)) continue;
                        if (pName.Equals("ElementId", StringComparison.OrdinalIgnoreCase) ||
                            pName.Equals("Id", StringComparison.OrdinalIgnoreCase)) continue;

                        if (!catParams.ContainsKey(pName))
                        {
                            catParams[pName] = CreateParameterModel(param, doc, isInstance: true);
                        }
                    }
                }
            }

            // D. Fallback 1 - direct type lookup for THIS category.
            //    Some annotation types (spot dimensions, view references, multi-leader tags...) report a
            //    null/different ElementType.Category, so the grouped lookup above never matches them.
            if (!catParams.Values.Any(p => p.IsType))
            {
                try
                {
                    var directTypes = new FilteredElementCollector(doc)
                        .OfCategoryId(cat.Id)
                        .WhereElementIsElementType()
                        .ToElements();

                    foreach (var et in directTypes)
                    {
                        foreach (Parameter param in et.Parameters)
                        {
                            if (param == null) continue;
                            string pName = param.Definition?.Name ?? string.Empty;
                            if (string.IsNullOrWhiteSpace(pName)) continue;
                            if (pName.Equals("ElementId", StringComparison.OrdinalIgnoreCase) ||
                                pName.Equals("Id", StringComparison.OrdinalIgnoreCase)) continue;
                            if (catParams.ContainsKey(pName)) continue;
                            catParams[pName] = CreateParameterModel(param, doc, isInstance: false);
                        }
                    }
                }
                catch (Exception ex)
                {
                    System.Diagnostics.Debug.WriteLine($"Direct type lookup failed for {cat.Name}: {ex.Message}");
                }
            }

            // E. Fallback 2 - category has NO types, NO placed elements and NO bindings in this model
            //    (e.g. a tag category whose family is not loaded). Show the standard annotation parameter
            //    set so the list is never blank, marked "Template" so the user knows they are not model-derived.
            if (catParams.Count == 0)
            {
                foreach (var tp in ParameterService.GetParametersForAnnotationCategories(new[] { cat.Name }))
                {
                    if (catParams.ContainsKey(tp.Name)) continue;
                    catParams[tp.Name] = new ParameterModel
                    {
                        Name = tp.Name,
                        ParameterType = tp.ParameterType,
                        ParameterSource = "Template",
                        IsInstance = tp.IsInstance,
                        IsType = tp.IsType,
                        IsReadOnly = tp.IsReadOnly,
                        BuiltInParam = TryGetBuiltInParamByName(tp.Name),
                        IsSelected = false
                    };
                }
            }

            var catList = catParams.Values.ToList();
            string cacheKey = $"{scope}_{cat.Id}";
            cache.AnnotationCategoryParameterCache[cacheKey] = catList;

            foreach (var p in catList)
            {
                if (!result.ContainsKey(p.Name))
                    result[p.Name] = p;
            }
        }

        progressCallback?.Invoke("Ready", 100);
        return result.Values.OrderBy(p => p.Name).ToList();
    }

    #endregion

    #region Spatial Parameter Extraction (Cached)

    /// <summary>
    ///     Extracts complete parameter definitions for Spatial elements (Rooms, Spaces, Areas, Zones).
    ///     Caches results per document and scope.
    /// </summary>
    public static List<ParameterModel> ExtractParametersForSpatial(Document? doc, string spatialCategory, string scope = "Whole Model")
    {
        var result = new Dictionary<string, ParameterModel>(StringComparer.OrdinalIgnoreCase);
        if (doc == null) return result.Values.ToList();

        var cache = GetCache(doc);
        string cacheKey = $"{scope}_{spatialCategory}";
        if (cache.SpatialParameterCache.TryGetValue(cacheKey, out var cachedList))
        {
            return cachedList;
        }

        BuiltInCategory bic = BuiltInCategory.OST_Rooms;
        if (string.Equals(spatialCategory, "Spaces", StringComparison.OrdinalIgnoreCase))
            bic = BuiltInCategory.OST_MEPSpaces;
        else if (string.Equals(spatialCategory, "Areas", StringComparison.OrdinalIgnoreCase))
            bic = BuiltInCategory.OST_Areas;
        else if (string.Equals(spatialCategory, "Zones", StringComparison.OrdinalIgnoreCase))
            bic = BuiltInCategory.OST_HVAC_Zones;

        Category? cat = null;
        try
        {
            cat = doc.Settings.Categories.get_Item(bic);
        }
        catch { }

        EnsureParameterBindingsCached(doc, cache);

        // 1. Parameter bindings (Project & Shared)
        if (cat != null && cache.ProjectSharedBindingsPerCategory.TryGetValue(cat.Id, out var boundParams))
        {
            foreach (var bp in boundParams)
            {
                if (!result.ContainsKey(bp.Name))
                    result[bp.Name] = bp;
            }
        }

        // 2. Instance parameters from spatial elements
        try
        {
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

            int sampleCount = 0;
            foreach (var elem in elements)
            {
                if (sampleCount >= 200) break;
                sampleCount++;

                foreach (Parameter param in elem.Parameters)
                {
                    if (param == null) continue;
                    string name = param.Definition?.Name ?? string.Empty;
                    if (string.IsNullOrWhiteSpace(name)) continue;
                    if (name.Equals("ElementId", StringComparison.OrdinalIgnoreCase) ||
                        name.Equals("Id", StringComparison.OrdinalIgnoreCase)) continue;

                    if (!result.ContainsKey(name))
                    {
                        result[name] = CreateParameterModel(param, doc, isInstance: true);
                    }
                }
            }
        }
        catch { }

        foreach (var tp in ParameterService.GetParametersForSpatial(spatialCategory))
        {
            if (!result.ContainsKey(tp.Name))
            {
                result[tp.Name] = new ParameterModel
                {
                    Name = tp.Name,
                    ParameterType = tp.ParameterType,
                    ParameterSource = "Template",
                    IsInstance = tp.IsInstance,
                    IsType = tp.IsType,
                    IsReadOnly = tp.IsReadOnly,
                    BuiltInParam = TryGetBuiltInParamByName(tp.Name),
                    IsSelected = false
                };
            }
        }

        var listResult = result.Values.OrderBy(p => p.Name).ToList();
        cache.SpatialParameterCache[cacheKey] = listResult;
        return listResult;
    }

    #endregion

    #region Element Parameter Extraction (With Type Cache)

    public static List<ParameterModel> ExtractParametersFromElements(Document? doc, IEnumerable<Element> elements)
    {
        var result = new Dictionary<string, ParameterModel>(StringComparer.OrdinalIgnoreCase);
        if (doc == null || elements == null) return result.Values.ToList();

        var cache = GetCache(doc);

        foreach (var elem in elements)
        {
            if (elem == null) continue;

            // Instance parameters
            foreach (Parameter param in elem.Parameters)
            {
                if (param == null) continue;
                string name = param.Definition?.Name ?? string.Empty;
                if (string.IsNullOrWhiteSpace(name)) continue;
                if (name.Equals("ElementId", StringComparison.OrdinalIgnoreCase) ||
                    name.Equals("Id", StringComparison.OrdinalIgnoreCase)) continue;

                if (!result.ContainsKey(name))
                {
                    result[name] = CreateParameterModel(param, doc, isInstance: true);
                }
            }

            // Type parameters with cache reuse
            var typeId = elem.GetTypeId();
            if (typeId != ElementId.InvalidElementId)
            {
                if (cache.TypeParameterCache.TryGetValue(typeId, out var cachedTypeParams))
                {
                    foreach (var tp in cachedTypeParams)
                    {
                        if (!result.ContainsKey(tp.Name))
                            result[tp.Name] = tp;
                    }
                }
                else
                {
                    var elemType = doc.GetElement(typeId) as ElementType;
                    if (elemType != null)
                    {
                        var newTypeParams = new List<ParameterModel>();
                        foreach (Parameter param in elemType.Parameters)
                        {
                            if (param == null) continue;
                            string name = param.Definition?.Name ?? string.Empty;
                            if (string.IsNullOrWhiteSpace(name)) continue;
                            if (name.Equals("ElementId", StringComparison.OrdinalIgnoreCase) ||
                                name.Equals("Id", StringComparison.OrdinalIgnoreCase)) continue;

                            var pm = CreateParameterModel(param, doc, isInstance: false);
                            newTypeParams.Add(pm);
                            if (!result.ContainsKey(name))
                                result[name] = pm;
                        }
                        cache.TypeParameterCache[typeId] = newTypeParams;
                    }
                }
            }
        }

        return result.Values.OrderBy(p => p.Name).ToList();
    }

    #endregion

    #region Classification & Type Resolution Helpers

    public static void PopulateIdentity(ParameterModel pm, Parameter param, Document? doc)
    {
        if (param == null) return;
        pm.ParameterElementId = param.Id;
        pm.StorageType = param.StorageType;
        pm.IsReadOnly = param.IsReadOnly;

        try
        {
            var dt = param.Definition?.GetDataType();
            if (dt != null) pm.SpecTypeId = dt.TypeId;
        }
        catch { }

        if (param.IsShared)
        {
            pm.IsSharedParameter = true;
            try { pm.SharedParameterGuid = param.GUID; } catch { }
        }

        if (param.Definition is InternalDefinition internalDef)
        {
            try { pm.BuiltInParam = internalDef.BuiltInParameter; } catch { }
        }

        if (pm.BuiltInParam == BuiltInParameter.INVALID && param.Id != null)
        {
#if REVIT2024_OR_GREATER
            long idVal = param.Id.Value;
#else
            int idVal = param.Id.IntegerValue;
#endif
            if (idVal < 0)
            {
                try { pm.BuiltInParam = (BuiltInParameter)idVal; } catch { }
            }
        }

        if (pm.BuiltInParam == BuiltInParameter.INVALID && !string.IsNullOrWhiteSpace(pm.Name))
        {
            pm.BuiltInParam = TryGetBuiltInParamByName(pm.Name);
        }
    }

    public static ParameterModel CreateParameterModel(Parameter param, Document? doc, bool isInstance)
    {
        string pName = param.Definition?.Name ?? string.Empty;
        var pm = new ParameterModel
        {
            Name = pName,
            ParameterType = GetParameterTypeString(param),
            ParameterSource = ClassifyParameter(param, doc),
            IsInstance = isInstance,
            IsType = !isInstance,
            IsReadOnly = param.IsReadOnly,
            IsSelected = false
        };
        PopulateIdentity(pm, param, doc);
        return pm;
    }

    private static string ClassifyParameter(Parameter param, Document? doc)
    {
        if (param == null) return string.Empty;
        if (param.IsShared) return "Shared";

        ElementId paramId = param.Id;
        if (paramId == null || paramId == ElementId.InvalidElementId) return string.Empty;

#if REVIT2024_OR_GREATER
        long idVal = paramId.Value;
#else
        int idVal = paramId.IntegerValue;
#endif

        if (idVal < 0) return "Built-in";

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

    private static string GetParameterTypeString(Parameter param)
    {
        switch (param.StorageType)
        {
            case StorageType.String:
                return "Text";
            case StorageType.Integer:
                return "Integer";
            case StorageType.Double:
                return "Double";
            case StorageType.ElementId:
                return "ElementId";
            default:
                return "Text";
        }
    }

    private static string GetParameterTypeFromDefinition(Definition def)
    {
        try
        {
            var dataType = def.GetDataType();
            if (dataType == SpecTypeId.Int.Integer) return "Integer";
            if (dataType == SpecTypeId.Boolean.YesNo) return "Yes/No";
            if (dataType == SpecTypeId.String.Text) return "Text";
            return "ElementId";
        }
        catch
        {
            return "Text";
        }
    }

    private static readonly Dictionary<string, BuiltInParameter> CommonNameToBip = new(StringComparer.OrdinalIgnoreCase)
    {
        { "Comments", BuiltInParameter.ALL_MODEL_INSTANCE_COMMENTS },
        { "Mark", BuiltInParameter.ALL_MODEL_MARK },
        { "Type Comments", BuiltInParameter.ALL_MODEL_TYPE_COMMENTS },
        { "Type Mark", BuiltInParameter.ALL_MODEL_TYPE_MARK },
        { "Description", BuiltInParameter.ALL_MODEL_DESCRIPTION },
        { "Manufacturer", BuiltInParameter.ALL_MODEL_MANUFACTURER },
        { "Model", BuiltInParameter.ALL_MODEL_MODEL },
        { "Cost", BuiltInParameter.ALL_MODEL_COST },
        { "URL", BuiltInParameter.ALL_MODEL_URL },
        { "Type Name", BuiltInParameter.SYMBOL_NAME_PARAM },
        { "Family Name", BuiltInParameter.ALL_MODEL_FAMILY_NAME },
        { "Family and Type", BuiltInParameter.ELEM_FAMILY_AND_TYPE_PARAM },
        { "Level", BuiltInParameter.INSTANCE_REFERENCE_LEVEL_PARAM },
        { "Reference Level", BuiltInParameter.INSTANCE_REFERENCE_LEVEL_PARAM },
        { "Schedule Level", BuiltInParameter.SCHEDULE_LEVEL_PARAM },
        { "Base Level", BuiltInParameter.WALL_BASE_CONSTRAINT },
        { "Top Level", BuiltInParameter.WALL_HEIGHT_TYPE },
        { "Area", BuiltInParameter.ROOM_AREA },
        { "Perimeter", BuiltInParameter.ROOM_PERIMETER },
        { "Volume", BuiltInParameter.ROOM_VOLUME },
        { "Length", BuiltInParameter.CURVE_ELEM_LENGTH },
        { "Width", BuiltInParameter.FAMILY_WIDTH_PARAM },
        { "Height", BuiltInParameter.FAMILY_HEIGHT_PARAM },
        { "Number", BuiltInParameter.ROOM_NUMBER },
        { "Room Number", BuiltInParameter.ROOM_NUMBER },
        { "Room Name", BuiltInParameter.ROOM_NAME },
        { "Department", BuiltInParameter.ROOM_DEPARTMENT },
        { "Occupancy", BuiltInParameter.ROOM_OCCUPANCY },
        { "Base Finish", BuiltInParameter.ROOM_FINISH_BASE },
        { "Ceiling Finish", BuiltInParameter.ROOM_FINISH_CEILING },
        { "Wall Finish", BuiltInParameter.ROOM_FINISH_WALL },
        { "Floor Finish", BuiltInParameter.ROOM_FINISH_FLOOR },
        { "Phase Created", BuiltInParameter.PHASE_CREATED },
        { "Phase Demolished", BuiltInParameter.PHASE_DEMOLISHED },
        { "Keynote", BuiltInParameter.KEYNOTE_PARAM },
        { "Offset", BuiltInParameter.RBS_OFFSET_PARAM },
        { "Bottom of Duct", BuiltInParameter.RBS_DUCT_BOTTOM_ELEVATION },
        { "Top of Duct", BuiltInParameter.RBS_DUCT_TOP_ELEVATION },
        { "Bottom Elevation", BuiltInParameter.RBS_DUCT_BOTTOM_ELEVATION },
        { "Top Elevation", BuiltInParameter.RBS_DUCT_TOP_ELEVATION },
        { "System Type", BuiltInParameter.RBS_DUCT_SYSTEM_TYPE_PARAM },
        { "System Name", BuiltInParameter.RBS_SYSTEM_NAME_PARAM },
        { "System Classification", BuiltInParameter.RBS_SYSTEM_CLASSIFICATION_PARAM },
        { "Duct Size", BuiltInParameter.RBS_CALCULATED_SIZE },
        { "Size", BuiltInParameter.RBS_CALCULATED_SIZE },
    };




    public static BuiltInParameter TryGetBuiltInParamByName(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return BuiltInParameter.INVALID;
        if (CommonNameToBip.TryGetValue(name.Trim(), out var bip)) return bip;
        if (Enum.TryParse<BuiltInParameter>(name.Trim(), true, out var parsed)) return parsed;
        return BuiltInParameter.INVALID;
    }

    #endregion
}
