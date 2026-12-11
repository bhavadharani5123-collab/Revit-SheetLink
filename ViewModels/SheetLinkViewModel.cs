using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Data;
using System.Linq;
using System.Windows.Data;
using System.Windows.Threading;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SheetLink.Collections;
using SheetLink.Models;

namespace SheetLink.ViewModels;

public partial class SheetLinkViewModel : ObservableObject
{
    public Document? RevitDoc { get; }
    public UIDocument? RevitUiDoc { get; }

    // -----------------------------------------------------------------------
    // Batch / debounce timer
    //
    // Rapid user interactions (checking categories, elements, rooms one by
    // one) all set dirty flags and restart this 250 ms timer instead of
    // immediately calling the expensive Revit scan methods.  When the timer
    // fires (on the UI thread, so Revit API is safe) we flush all pending
    // work in one shot.
    // -----------------------------------------------------------------------
    private readonly DispatcherTimer _batchTimer;
    private bool _paramsDirty;   // UpdateParametersForActiveTab() is pending
    private bool _previewDirty;  // BuildPreviewData() is pending
    private bool _countsDirty;   // UpdateAllCounts() is pending

    /// <summary>
    ///     Schedules UpdateParametersForActiveTab (and optionally
    ///     BuildPreviewData) to run after a 250 ms quiet period.
    ///     Multiple rapid calls coalesce into one execution.
    /// </summary>
    private void ScheduleParametersRefresh(bool andPreview = true)
    {
        if (IsClosing) return;
        _paramsDirty = true;
        if (andPreview && !_isImportedPreview) _previewDirty = true;
        _countsDirty = true;
        RestartBatchTimer();
    }

    /// <summary>Schedules only BuildPreviewData after a 250 ms quiet period.</summary>
    private void SchedulePreviewRefresh()
    {
        if (IsClosing || _isImportedPreview) return;
        _previewDirty = true;
        _countsDirty = true;
        RestartBatchTimer();
    }

    /// <summary>Schedules only UpdateAllCounts after a 250 ms quiet period.</summary>
    private void ScheduleCountsRefresh()
    {
        if (IsClosing) return;
        _countsDirty = true;
        RestartBatchTimer();
    }

    private void RestartBatchTimer()
    {
        // Show a lightweight "working" hint so the user knows the UI is busy.
        StatusStatisticsText = "Loading…";
        _batchTimer.Stop();
        _batchTimer.Start();
    }

    /// <summary>
    ///     Immediately cancels any pending debounce work.
    ///     Call this at the start of explicit intentional user actions
    ///     (tab switch, parameter transfer, reorder) so the deferred timer
    ///     cannot fire AFTER the action and overwrite the just-built state.
    /// </summary>
    private void CancelPendingBatch()
    {
        _batchTimer.Stop();
        _paramsDirty = false;
        _previewDirty = false;
        _countsDirty = false;
    }

    private void OnBatchTimerTick(object? sender, EventArgs e)
    {
        _batchTimer.Stop();
        if (IsClosing) return;

        try
        {
            if (_paramsDirty)
            {
                _paramsDirty = false;
                UpdateParametersForActiveTab();
            }

            if (_previewDirty && !_isImportedPreview)
            {
                _previewDirty = false;
                BuildPreviewData();
            }
        }
        finally
        {
            if (_countsDirty)
            {
                _countsDirty = false;
                UpdateAllCounts();
            }
        }
    }

    private static DispatcherTimer CreateBatchTimer()
    {
        var t = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromMilliseconds(150)
        };
        return t;
    }

    /// <summary>
    ///     Set to true when the window is closing.
    ///     Any pending ExternalEvent callbacks must check this flag and abort
    ///     to avoid mutating collections or building previews after close.
    /// </summary>
    public bool IsClosing { get; private set; }

    /// <summary>
    ///     Marks the ViewModel as closing. Call from Window.Closing handler.
    /// </summary>
    public void BeginClose() => IsClosing = true;

    public SheetLinkViewModel() : this(null, null)
    {
    }

    public SheetLinkViewModel(Document? doc, UIDocument? uidoc)
    {
        RevitDoc = doc;
        RevitUiDoc = uidoc;

        // Wire up the coalescing batch timer before any initialisation code
        // triggers dirty-flag scheduling.
        _batchTimer = CreateBatchTimer();
        _batchTimer.Tick += OnBatchTimerTick;

        // Invalidate parameter metadata cache when a new ViewModel/document is initialized
        Services.Revit.ParameterExtractionService.ClearCache();

        // Fixed English UI language
        Services.Localization.LocalizationService.SetLanguage("en");
        _selectedLanguageItem = SupportedLanguages[0];

        InitializeTabs();
        InitializeDisciplines();
        InitializeFilterModes();
        // Fast startup: load categories without element counts
        InitializeModelCategoriesLight();
        InitializeAnnotationCategoriesLight();
        // Initialize Element/Schedule/Spatial with lightweight empty state
        // Real data populated lazily on first tab access via LoadRevitData()
        InitializeElementCategoriesLight();
        InitializeSpatialDataLight();
        InitializeSchedulesLight();
        InitializeParametersPool();
        InitializePreviewTable();
        SetupFiltering();
        StatusStatisticsText = RevitDoc != null
            ? Services.Localization.LocalizationService.GetString("Msg_Ready", "Ready — select categories and parameters to begin.")
            : "Design mode — no Revit document connected.";
        UpdateAllCounts();
    }

    /// <summary>
    ///     Call this after the window is shown to load expensive Revit data asynchronously.
    ///     Must only be called from a Revit API thread context.
    /// </summary>
    public void LoadRevitData()
    {
        if (RevitDoc == null || IsClosing) return;

        try
        {
            StatusStatisticsText = "Loading schedules...";
            // FAST STARTUP: Only load schedules at startup (lightweight metadata only, no row counts).
            // Categories are already loaded lightweight in the constructor via GetModelCategoriesLight / GetAnnotationCategoriesLight.
            string scheduleScope = SchedulesScopeIsActiveView ? "Active View" : "Whole Model";
            LoadSchedulesFromRevit(scheduleScope);

            // Populate Elements list for the initially-selected category so the
            // Elements tab is ready as soon as the window opens.
            if (!string.IsNullOrWhiteSpace(SelectedElementCategory))
                PopulateElementsForCategory(SelectedElementCategory);

            UpdateAllCounts();
            StatusStatisticsText = "Ready — select categories and parameters to begin.";
        }
        catch (Exception ex)
        {
            if (!IsClosing)
                StatusStatisticsText = $"Warning: error loading Revit data — {ex.Message}";
        }
    }

    #region Header

    [ObservableProperty]
    private string _appVersion = "SheetExport";

    public IReadOnlyList<Services.Localization.LanguageItem> SupportedLanguages => Services.Localization.LocalizationService.SupportedLanguages;

    [ObservableProperty]
    private Services.Localization.LanguageItem _selectedLanguageItem;

    public System.Windows.FlowDirection CurrentFlowDirection => System.Windows.FlowDirection.LeftToRight;

    partial void OnSelectedLanguageItemChanged(Services.Localization.LanguageItem value)
    {
        // UI is fixed English
    }

    private void UpdateLocalizedProperties()
    {
        if (RevitDoc != null && (StatusStatisticsText.StartsWith("Ready") || StatusStatisticsText.StartsWith("तैयार") || StatusStatisticsText.StartsWith("Bereit") || StatusStatisticsText.StartsWith("جاهز") || StatusStatisticsText.StartsWith("تیار")))
        {
            StatusStatisticsText = Services.Localization.LocalizationService.GetString("Msg_Ready", "Ready — select categories and parameters to begin.");
        }
    }

    private string GetCurrentTabScopeString()
    {
        string tab = SelectedTab == "Preview/Edit" ? _lastActiveDataTab : SelectedTab;
        return tab switch
        {
            "Annotation Categories" => GetAnnotationScopeString(),
            "Elements" => GetElementsScopeString(),
            "Schedules" => SchedulesScopeIsActiveView ? "Active View" : "Whole Model",
            _ => GetModelScopeString()
        };
    }

    #endregion

    #region Navigation Tabs

    public ObservableCollection<string> Tabs { get; } = new();

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsModelCategoriesTab))]
    [NotifyPropertyChangedFor(nameof(IsAnnotationCategoriesTab))]
    [NotifyPropertyChangedFor(nameof(IsModelOrAnnotationTab))]
    [NotifyPropertyChangedFor(nameof(IsElementsTab))]
    [NotifyPropertyChangedFor(nameof(IsSchedulesTab))]
    [NotifyPropertyChangedFor(nameof(IsSpatialTab))]
    [NotifyPropertyChangedFor(nameof(IsPreviewTab))]
    [NotifyPropertyChangedFor(nameof(IsCategoriesWorkflowTab))]
    [NotifyPropertyChangedFor(nameof(ShowImportAndPreviewButtons))]
    [NotifyPropertyChangedFor(nameof(ExportButtonText))]
    [NotifyPropertyChangedFor(nameof(ImportButtonText))]
    private string _selectedTab = "Model Categories";

    public bool IsCategoriesWorkflowTab => IsModelCategoriesTab || IsAnnotationCategoriesTab || IsElementsTab;

    public bool IsModelCategoriesTab => SelectedTab == "Model Categories";
    public bool IsAnnotationCategoriesTab => SelectedTab == "Annotation Categories";
    public bool IsModelOrAnnotationTab => IsModelCategoriesTab || IsAnnotationCategoriesTab;
    public bool IsElementsTab => SelectedTab == "Elements";
    public bool IsSchedulesTab => SelectedTab == "Schedules";
    public bool IsSpatialTab => SelectedTab == "Spatial";
    public bool IsPreviewTab => SelectedTab == "Preview/Edit";
    public bool ShowImportAndPreviewButtons => !IsPreviewTab;

    public string ExportButtonText
    {
        get
        {
            if (IsPreviewTab) return "Update Model";
            if (IsSpatialTab) return "Export Template  ▼";
            return "Export  ▼";
        }
    }

    public string ImportButtonText => "Import  ▼";

    partial void OnSelectedTabChanged(string value)
    {
        // Cancel any pending debounce flush — tab switch does its own immediate work.
        _batchTimer.Stop();
        _paramsDirty = false;
        _countsDirty = false;

        if (value != "Preview/Edit")
        {
            if (_lastActiveDataTab == "Schedules" && value != "Schedules")
            {
                // When navigating away from Schedules, clear SelectedParameters
                // so schedule-specific fields do not leak into category workflows.
                SelectedParameters.Clear();
            }
            _lastActiveDataTab = value;

            if (value == "Annotation Categories")
            {
                if (AnnotationCategories.Count == 0 || AnnotationCategories.All(c => c.ElementCount == 0))
                {
                    _ = LoadAnnotationCategoriesInBatchesAsync();
                }
            }

            // When switching to the Elements tab, lazy load elements only if not already loaded for current category
            if (value == "Elements" && !string.IsNullOrWhiteSpace(SelectedElementCategory))
            {
                if (ElementsList.Count == 0 || !string.Equals(ElementsList.FirstOrDefault()?.Category, SelectedElementCategory, StringComparison.OrdinalIgnoreCase))
                {
                    PopulateElementsForCategory(SelectedElementCategory);
                }
            }

            UpdateParametersForActiveTab();
        }
        else
        {
            // When navigating to Preview/Edit, build fresh preview data matching
            // the active tab's selected categories and parameters unless showing an imported file.
            if (!_isImportedPreview)
            {
                _previewDirty = false;
                BuildPreviewData();
            }
        }
        UpdateAllCounts();
    }

    [RelayCommand]
    private void SwitchTab(string tabName)
    {
        SelectedTab = tabName;
    }

    #endregion

    #region Independent Scope Per Tab & Export Options

    // Model Categories Scope
    [ObservableProperty]
    private bool _modelScopeIsWholeModel = true;
    [ObservableProperty]
    private bool _modelScopeIsActiveView;
    [ObservableProperty]
    private bool _modelScopeIsCurrentSelection;

    // Annotation Categories Scope
    [ObservableProperty]
    private bool _annotationScopeIsWholeModel = true;
    [ObservableProperty]
    private bool _annotationScopeIsActiveView;
    [ObservableProperty]
    private bool _annotationScopeIsCurrentSelection;

    // Elements Scope
    [ObservableProperty]
    private bool _elementsScopeIsWholeModel = true;
    [ObservableProperty]
    private bool _elementsScopeIsActiveView;
    [ObservableProperty]
    private bool _elementsScopeIsCurrentSelection;

    // Schedules Scope & Export Options
    [ObservableProperty]
    private bool _schedulesScopeIsWholeModel = true;
    [ObservableProperty]
    private bool _schedulesScopeIsActiveView;

    [ObservableProperty]
    private bool _scheduleExportIsEditableTemplate = true;
    [ObservableProperty]
    private bool _scheduleExportIsKeepFormatting;

    [ObservableProperty]
    private string _previewRecordCountText = "0 records loaded";

    private string _lastActiveDataTab = "Model Categories";

    /// <summary>Selected categories that returned zero elements in the last preview build (for diagnostics).</summary>
    private readonly List<string> _emptySelections = new();

    /// <summary>
    ///     When true, the PreviewDataTable contains data imported from Excel/CSV/Sheets.
    ///     BuildPreviewData() must NOT run while this flag is set, so the imported
    ///     data is not overwritten before the user clicks "Update Model".
    /// </summary>
    private bool _isImportedPreview = false;

    /// <summary>
    ///     Immutable snapshot of the imported table immediately upon import, or
    ///     updated after a successful Update Model transaction.
    ///     Used by Reset Values to restore cell values without losing selections.
    /// </summary>
    private DataTable? _importOriginalTable;

    partial void OnModelScopeIsWholeModelChanged(bool value) { if (value) OnScopeChanged("Model Categories"); }
    partial void OnModelScopeIsActiveViewChanged(bool value) { if (value) OnScopeChanged("Model Categories"); }
    partial void OnModelScopeIsCurrentSelectionChanged(bool value) { if (value) OnScopeChanged("Model Categories"); }

    partial void OnAnnotationScopeIsWholeModelChanged(bool value) { if (value) OnScopeChanged("Annotation Categories"); }
    partial void OnAnnotationScopeIsActiveViewChanged(bool value) { if (value) OnScopeChanged("Annotation Categories"); }
    partial void OnAnnotationScopeIsCurrentSelectionChanged(bool value) { if (value) OnScopeChanged("Annotation Categories"); }

    partial void OnElementsScopeIsWholeModelChanged(bool value) { if (value) OnScopeChanged("Elements"); }
    partial void OnElementsScopeIsActiveViewChanged(bool value) { if (value) OnScopeChanged("Elements"); }
    partial void OnElementsScopeIsCurrentSelectionChanged(bool value) { if (value) OnScopeChanged("Elements"); }

    partial void OnSchedulesScopeIsWholeModelChanged(bool value) { if (value) OnScopeChanged("Schedules"); }
    partial void OnSchedulesScopeIsActiveViewChanged(bool value) { if (value) OnScopeChanged("Schedules"); }

    private void OnScopeChanged(string tab)
    {
        _previewDirty = true;
        if (tab == "Model Categories")
        {
            _cachedModelElements.Clear();
            int factor = ModelScopeIsWholeModel ? 1 : (ModelScopeIsActiveView ? 2 : 4);
            foreach (var cat in ModelCategories) cat.ElementCount = Math.Max(0, 120 / factor);
            UpdateParametersForActiveTab();
        }
        else if (tab == "Annotation Categories")
        {
            _ = LoadAnnotationCategoriesInBatchesAsync(forceRefresh: true);
        }
        else if (tab == "Elements")
        {
            PopulateElementsForCategory(SelectedElementCategory);
        }
        else if (tab == "Spatial")
        {
            PopulateSpatialItems(SelectedSpatialCategory);
        }
        else if (tab == "Schedules")
        {
            // Reload schedule list for new scope (Whole Model / Active View)
            string scope = SchedulesScopeIsActiveView ? "Active View" : "Whole Model";
            LoadSchedulesFromRevit(scope);
            UpdateScheduleSelectedParameters();
        }
        if (IsPreviewTab && !_isImportedPreview) SchedulePreviewRefresh();
        UpdateAllCounts();
    }

    [ObservableProperty]
    private double _progressPercentage;

    [ObservableProperty]
    private string _progressText = "Completed  0%";

    [ObservableProperty]
    private bool _includeLinkedFiles;

    partial void OnIncludeLinkedFilesChanged(bool value)
    {
        if (IsPreviewTab && !_isImportedPreview)
            BuildPreviewData();
    }

    // ExportByTypeID removed — the Elements tab always works on placed instances,
    // never on ElementTypes.

    partial void OnProgressPercentageChanged(double value)
    {
        ProgressText = $"Completed  {Math.Round(value)}%";
    }

    [RelayCommand]
    private async Task IsolateSelection()
    {
        if (RevitDoc == null || RevitUiDoc == null)
        {
            StatusStatisticsText = "Revit document is not available.";
            return;
        }

        var ids = GetElementIdsToIsolate();
        if (ids.Count == 0)
        {
            StatusStatisticsText = "No valid elements found to isolate.";
            return;
        }

        StatusStatisticsText = $"Isolating {ids.Count} elements in active view...";

        try
        {
            // Direct attempt if within valid Revit thread context
            var view = RevitUiDoc.ActiveView;
            if (view != null)
            {
                using var trans = new Transaction(RevitDoc, "Isolate Selection in View");
                trans.Start();
                view.IsolateElementsTemporary(ids);
                trans.Commit();

                RevitUiDoc.Selection.SetElementIds(ids);
                StatusStatisticsText = $"Isolated {ids.Count} elements in active view '{view.Name}'.";
                return;
            }
        }
        catch (Autodesk.Revit.Exceptions.InvalidOperationException)
        {
            // ExternalEvent fallback if outside API context
        }
        catch { }

        try
        {
            await ExternalEvents.ExternalEventService.RunAsync(uiapp =>
            {
                var doc = uiapp.ActiveUIDocument.Document;
                var view = uiapp.ActiveUIDocument.ActiveView;
                if (view == null) return false;

                using var trans = new Transaction(doc, "Isolate Selection in View");
                trans.Start();
                view.IsolateElementsTemporary(ids);
                trans.Commit();

                uiapp.ActiveUIDocument.Selection.SetElementIds(ids);
                return true;
            }, "Isolate Selection");

            StatusStatisticsText = $"Isolated {ids.Count} elements in active view.";
        }
        catch (Exception ex)
        {
            StatusStatisticsText = $"Error isolating elements: {ex.Message}";
        }
    }

    private List<ElementId> GetElementIdsToIsolate()
    {
        var ids = new List<ElementId>();

        // 1. If in Preview/Edit tab or PreviewDataTable has rows
        if (IsPreviewTab && PreviewDataTable != null && PreviewDataTable.Rows.Count > 0)
        {
            foreach (DataRow r in PreviewDataTable.Rows)
            {
                if (r.Table.Columns.Contains("ElementId") && r["ElementId"]?.ToString() is { Length: > 0 } idStr)
                {
                    if (idStr.Contains(':'))
                    {
                        var parts = idStr.Split(':');
                        idStr = parts[1];
                    }

#if REVIT2024_OR_GREATER
                    if (long.TryParse(idStr, out long parsedLong))
                        ids.Add(new ElementId(parsedLong));
#else
                    if (int.TryParse(idStr, out int parsedInt))
                        ids.Add(new ElementId(parsedInt));
#endif
                }
            }
        }
        else if (IsElementsTab)
        {
            var checkedElements = ElementsList.Where(e => e.IsSelected).ToList();
            foreach (var el in checkedElements)
            {
#if REVIT2024_OR_GREATER
                if (long.TryParse(el.Id, out long parsedLong))
                    ids.Add(new ElementId(parsedLong));
#else
                if (int.TryParse(el.Id, out int parsedInt))
                    ids.Add(new ElementId(parsedInt));
#endif
            }
        }
        else if (IsSpatialTab)
        {
            var checkedRooms = SpatialRoomsList.Where(r => r.IsSelected).ToList();
            foreach (var rm in checkedRooms)
            {
#if REVIT2024_OR_GREATER
                if (long.TryParse(rm.Id, out long parsedLong))
                    ids.Add(new ElementId(parsedLong));
#else
                if (int.TryParse(rm.Id, out int parsedInt))
                    ids.Add(new ElementId(parsedInt));
#endif
            }
        }
        else if (RevitDoc != null && (IsModelCategoriesTab || IsAnnotationCategoriesTab))
        {
            var checkedCats = (IsModelCategoriesTab ? ModelCategories : AnnotationCategories)
                .Where(c => c.IsSelected).ToList();

            foreach (var cat in checkedCats)
            {
                Category? revitCat = null;
                foreach (Category c in RevitDoc.Settings.Categories)
                {
                    if (c.Name.Equals(cat.Name, StringComparison.OrdinalIgnoreCase))
                    {
                        revitCat = c;
                        break;
                    }
                }
                if (revitCat == null) continue;

                var collector = new FilteredElementCollector(RevitDoc, RevitDoc.ActiveView.Id)
                    .OfCategoryId(revitCat.Id)
                    .WhereElementIsNotElementType();

                ids.AddRange(collector.ToElementIds());
            }
        }

        return ids.Distinct().ToList();
    }

    [RelayCommand]
    private void ExportProjectStandards() { }

    #endregion

    #region Model Categories Tab State

    public ObservableRangeCollection<CategoryModel> ModelCategories { get; } = new();
    public ICollectionView FilteredModelCategories { get; private set; } = null!;
    public ObservableCollection<string> ModelDisciplines { get; } = new();

    [ObservableProperty]
    private string _selectedModelDiscipline = "<All Disciplines>";

    partial void OnSelectedModelDisciplineChanged(string value)
    {
        FilteredModelCategories?.Refresh();
    }

    [ObservableProperty]
    private string _searchModelCategoryText = string.Empty;

    partial void OnSearchModelCategoryTextChanged(string value)
    {
        FilteredModelCategories?.Refresh();
    }

    [ObservableProperty]
    private bool _hideUncheckedModelCategories;

    partial void OnHideUncheckedModelCategoriesChanged(bool value)
    {
        FilteredModelCategories?.Refresh();
    }

    /// <summary>
    ///     True while a bulk checkbox operation (such as "Select All Categories") is running.
    ///     Suppresses individual per-item selection callbacks, repeated Revit parameter rescans,
    ///     and unneeded preview table rebuilds until the entire batch has finished.
    /// </summary>
    private bool _isBulkUpdatingSelection;

    private bool _isUpdatingSelectAllModelCats;

    [ObservableProperty]
    private bool? _isSelectAllModelCategories = false;

    partial void OnIsSelectAllModelCategoriesChanged(bool? value)
    {
        if (_isUpdatingSelectAllModelCats || value == null) return;
        _isUpdatingSelectAllModelCats = true;
        _isBulkUpdatingSelection = true;
        try
        {
            bool isChecking = value.Value;
            foreach (var item in FilteredModelCategories.Cast<CategoryModel>())
            {
                item.IsSelected = isChecking;
            }
        }
        finally
        {
            _isBulkUpdatingSelection = false;
            _isUpdatingSelectAllModelCats = false;
        }
        UpdateParametersForActiveTab();
        _previewDirty = true;
        if (IsPreviewTab && !_isImportedPreview) SchedulePreviewRefresh();
        UpdateAllCounts();
    }

    public SheetLinkDataSet CurrentDataSet { get; private set; } = new();
    private List<Element> _cachedModelElements = new();

    #endregion

    #region Annotation Categories Tab State

    public ObservableRangeCollection<CategoryModel> AnnotationCategories { get; } = new();
    public ICollectionView FilteredAnnotationCategories { get; private set; } = null!;
    public ObservableCollection<string> AnnotationDisciplines { get; } = new();

    [ObservableProperty]
    private bool _isLoadingAnnotationCategories;

    private readonly Dictionary<string, List<CategoryModel>> _annotationBatchCache = new(StringComparer.OrdinalIgnoreCase);

    [ObservableProperty]
    private string _selectedAnnotationDiscipline = "<All Disciplines>";

    partial void OnSelectedAnnotationDisciplineChanged(string value)
    {
        FilteredAnnotationCategories?.Refresh();
    }

    [ObservableProperty]
    private string _searchAnnotationCategoryText = string.Empty;

    partial void OnSearchAnnotationCategoryTextChanged(string value)
    {
        FilteredAnnotationCategories?.Refresh();
    }

    [ObservableProperty]
    private bool _hideUncheckedAnnotationCategories;

    partial void OnHideUncheckedAnnotationCategoriesChanged(bool value)
    {
        FilteredAnnotationCategories?.Refresh();
    }

    private bool _isUpdatingSelectAllAnnoCats;

    [ObservableProperty]
    private bool? _isSelectAllAnnotationCategories = false;

    partial void OnIsSelectAllAnnotationCategoriesChanged(bool? value)
    {
        if (_isUpdatingSelectAllAnnoCats || value == null) return;
        _isUpdatingSelectAllAnnoCats = true;
        _isBulkUpdatingSelection = true;
        try
        {
            bool isChecking = value.Value;
            foreach (var item in FilteredAnnotationCategories.Cast<CategoryModel>())
            {
                item.IsSelected = isChecking;
            }
        }
        finally
        {
            _isBulkUpdatingSelection = false;
            _isUpdatingSelectAllAnnoCats = false;
        }
        UpdateParametersForActiveTab();
        _previewDirty = true;
        if (IsPreviewTab && !_isImportedPreview) SchedulePreviewRefresh();
        UpdateAllCounts();
    }

    public async Task LoadAnnotationCategoriesInBatchesAsync(bool forceRefresh = false, CancellationToken cancellationToken = default)
    {
        if (IsLoadingAnnotationCategories) return;
        if (RevitDoc == null)
        {
            InitializeAnnotationCategories();
            return;
        }

        string scope = GetAnnotationScopeString();
        string cacheKey = $"{RevitDoc.GetHashCode()}_{scope}";

        if (!forceRefresh && _annotationBatchCache.TryGetValue(cacheKey, out var cachedCats) && cachedCats.Count > 0)
        {
            foreach (var c in cachedCats)
            {
                c.SelectionChanged = _ => OnAnnotationCategorySelectionChanged();
            }
            AnnotationCategories.ReplaceRange(cachedCats);
            FilteredAnnotationCategories?.Refresh();
            StatusStatisticsText = $"Completed — {cachedCats.Count} annotation categories loaded ({scope}).";
            ProgressText = "Completed";
            ProgressPercentage = 100;
            return;
        }

        IsLoadingAnnotationCategories = true;
        ProgressPercentage = 0;
        ProgressText = "Loading Annotation Categories... Batch 0 / 1";
        StatusStatisticsText = "Loading Annotation Categories...";

        try
        {
            var progress = new Progress<(int currentBatch, int totalBatches, List<CategoryModel> batchItems, string message)>(report =>
            {
                if (report.totalBatches > 0)
                {
                    ProgressPercentage = (report.currentBatch * 100.0) / report.totalBatches;
                    ProgressText = $"Loading Annotation Categories... Batch {report.currentBatch} / {report.totalBatches}";
                }
                StatusStatisticsText = report.message;

                if (report.batchItems != null && report.batchItems.Count > 0)
                {
                    foreach (var item in report.batchItems)
                    {
                        item.SelectionChanged = _ => OnAnnotationCategorySelectionChanged();
                    }
                    if (report.currentBatch == 1)
                        AnnotationCategories.ReplaceRange(report.batchItems);
                    else
                        AnnotationCategories.AddRange(report.batchItems);

                    FilteredAnnotationCategories?.Refresh();
                }
            });

            var results = await Services.Revit.AnnotationCategoryBatchService.CollectAnnotationCategoriesBatchedAsync(
                RevitDoc,
                scope,
                batchSize: Services.Revit.AnnotationCategoryBatchService.DefaultBatchSize,
                progress: progress,
                cancellationToken: cancellationToken);

            _annotationBatchCache[cacheKey] = results;

            foreach (var item in results)
            {
                item.SelectionChanged = _ => OnAnnotationCategorySelectionChanged();
            }
            AnnotationCategories.ReplaceRange(results);
            FilteredAnnotationCategories?.Refresh();

            ProgressPercentage = 100;
            ProgressText = "Completed";
            StatusStatisticsText = $"Completed — {results.Count} annotation categories loaded.";
        }
        catch (OperationCanceledException)
        {
            ProgressText = "Cancelled";
            StatusStatisticsText = "Annotation categories loading cancelled.";
        }
        catch (Exception ex)
        {
            ProgressText = "Error";
            StatusStatisticsText = $"Error loading Annotation Categories: {ex.Message}";
        }
        finally
        {
            IsLoadingAnnotationCategories = false;
            UpdateAllCounts();
        }
    }

    #endregion

    #region Elements Tab State (2-Tier Left Panel)

    public ObservableRangeCollection<CategoryModel> ElementCategories { get; } = new();
    public ICollectionView FilteredElementCategories { get; private set; } = null!;
    public ObservableCollection<string> ElementDisciplines { get; } = new();

    /// <summary>
    ///     Set to true while the discipline filter is being applied to suppress
    ///     spurious OnSelectedElementCategoryChanged callbacks caused by WPF
    ///     clearing SelectedItem when the selected item is filtered out.
    /// </summary>
    private bool _isFilteringElementCategories;

    /// <summary>
    ///     Remembers the last selected category for each discipline so that
    ///     switching back to a discipline restores the previous selection.
    /// </summary>
    private readonly Dictionary<string, string> _selectedCategoryPerDiscipline =
        new(StringComparer.OrdinalIgnoreCase);

    [ObservableProperty]
    private string _selectedElementDiscipline = "<All Disciplines>";

    partial void OnSelectedElementDisciplineChanged(string value)
    {
        _isFilteringElementCategories = true;
        try
        {
            FilteredElementCategories?.Refresh();

            // Determine which category to select after the discipline filter is applied.
            // Priority: 1) currently selected category is still visible → keep it.
            //           2) remembered category for this discipline → restore it.
            //           3) first visible category in the filtered list.
            string? targetCategory = null;

            bool currentStillVisible =
                !string.IsNullOrWhiteSpace(SelectedElementCategory) &&
                ElementCategories.Any(c =>
                    string.Equals(c.Name, SelectedElementCategory, StringComparison.OrdinalIgnoreCase) &&
                    FilterElementCategoryItem(c));

            if (currentStillVisible)
            {
                targetCategory = SelectedElementCategory;
            }
            else if (_selectedCategoryPerDiscipline.TryGetValue(value, out var remembered))
            {
                bool rememberedVisible = ElementCategories.Any(c =>
                    string.Equals(c.Name, remembered, StringComparison.OrdinalIgnoreCase) &&
                    FilterElementCategoryItem(c));
                if (rememberedVisible) targetCategory = remembered;
            }

            if (targetCategory == null)
            {
                // Fall back to first visible category
                foreach (var cat in FilteredElementCategories?.Cast<CategoryModel>() ?? Enumerable.Empty<CategoryModel>())
                {
                    targetCategory = cat.Name;
                    break;
                }
            }

            if (!string.IsNullOrWhiteSpace(targetCategory))
            {
                var catModel = ElementCategories.FirstOrDefault(c =>
                    string.Equals(c.Name, targetCategory, StringComparison.OrdinalIgnoreCase));
                _selectedElementCategoryModel = catModel;
                OnPropertyChanged(nameof(SelectedElementCategoryModel));
                _selectedElementCategory = targetCategory!;
                OnPropertyChanged(nameof(SelectedElementCategory));
            }
        }
        finally
        {
            _isFilteringElementCategories = false;
        }

        // Now trigger element/parameter update with the resolved (non-null) category
        if (!string.IsNullOrWhiteSpace(SelectedElementCategory))
        {
            SelectedParameters.Clear();
            PopulateElementsForCategory(SelectedElementCategory);
            UpdateParametersForActiveTab();
        }
        UpdateAllCounts();
    }

    [ObservableProperty]
    private CategoryModel? _selectedElementCategoryModel;

    partial void OnSelectedElementCategoryModelChanged(CategoryModel? value)
    {
        if (value != null && !string.Equals(SelectedElementCategory, value.Name, StringComparison.Ordinal))
        {
            SelectedElementCategory = value.Name;
        }
    }

    [ObservableProperty]
    private string _selectedElementCategory = "Ducts";

    partial void OnSelectedElementCategoryChanged(string value)
    {
        // Suppress callbacks fired by WPF clearing the selection during discipline filtering.
        if (_isFilteringElementCategories) return;
        if (string.IsNullOrWhiteSpace(value)) return;

        if (_selectedElementCategoryModel?.Name != value)
        {
            _selectedElementCategoryModel = ElementCategories.FirstOrDefault(c => c.Name == value);
            OnPropertyChanged(nameof(SelectedElementCategoryModel));
        }

        // Remember selection for the current discipline
        _selectedCategoryPerDiscipline[SelectedElementDiscipline ?? "<All Disciplines>"] = value;

        SelectedParameters.Clear();
        PopulateElementsForCategory(value);
        UpdateParametersForActiveTab();
        UpdateAllCounts();
    }

    [ObservableProperty]
    private string _searchElementCategoryText = string.Empty;

    partial void OnSearchElementCategoryTextChanged(string value)
    {
        FilteredElementCategories?.Refresh();
    }

    public ObservableRangeCollection<ElementItemModel> ElementsList { get; } = new();
    public ICollectionView FilteredElementsList { get; private set; } = null!;

    [ObservableProperty]
    private string _searchElementText = string.Empty;

    partial void OnSearchElementTextChanged(string value)
    {
        FilteredElementsList?.Refresh();
    }

    [ObservableProperty]
    private bool _hideUncheckedElements;

    partial void OnHideUncheckedElementsChanged(bool value)
    {
        FilteredElementsList?.Refresh();
    }

    private bool _isUpdatingSelectAllElements;

    [ObservableProperty]
    private bool? _isSelectAllElements = false;

    partial void OnIsSelectAllElementsChanged(bool? value)
    {
        if (_isUpdatingSelectAllElements || value == null) return;
        _isUpdatingSelectAllElements = true;
        _isBulkUpdatingSelection = true;
        try
        {
            bool isChecking = value.Value;
            foreach (var item in FilteredElementsList.Cast<ElementItemModel>())
            {
                item.IsSelected = isChecking;
            }
        }
        finally
        {
            _isBulkUpdatingSelection = false;
            _isUpdatingSelectAllElements = false;
        }
        UpdateParametersForActiveTab();
        _previewDirty = true;
        if (IsPreviewTab && !_isImportedPreview) SchedulePreviewRefresh();
        UpdateAllCounts();
    }

    #endregion

    #region Spatial Tab State

    public ObservableCollection<string> SpatialCategories { get; } = new();

    [ObservableProperty]
    private string _selectedSpatialCategory = "Rooms";

    partial void OnSelectedSpatialCategoryChanged(string value)
    {
        PopulateSpatialItems(value);
        UpdateParametersForActiveTab();
        UpdateAllCounts();
    }

    public ObservableRangeCollection<RoomItemModel> SpatialRoomsList { get; } = new();
    public ICollectionView FilteredSpatialRoomsList { get; private set; } = null!;

    [ObservableProperty]
    private string _searchSpatialRoomText = string.Empty;

    partial void OnSearchSpatialRoomTextChanged(string value)
    {
        FilteredSpatialRoomsList?.Refresh();
    }

    [ObservableProperty]
    private bool _hideUncheckedSpatialRooms;

    partial void OnHideUncheckedSpatialRoomsChanged(bool value)
    {
        FilteredSpatialRoomsList?.Refresh();
    }

    [ObservableProperty]
    private bool _includeLinkedFilesSpatial;

    private bool _isUpdatingSelectAllSpatial;

    [ObservableProperty]
    private bool? _isSelectAllSpatial = false;

    partial void OnIsSelectAllSpatialChanged(bool? value)
    {
        if (_isUpdatingSelectAllSpatial || value == null) return;
        _isUpdatingSelectAllSpatial = true;
        _isBulkUpdatingSelection = true;
        try
        {
            bool isChecking = value.Value;
            foreach (var item in FilteredSpatialRoomsList.Cast<RoomItemModel>())
            {
                item.IsSelected = isChecking;
            }
        }
        finally
        {
            _isBulkUpdatingSelection = false;
            _isUpdatingSelectAllSpatial = false;
        }
        UpdateParametersForActiveTab();
        _previewDirty = true;
        if (IsPreviewTab && !_isImportedPreview) SchedulePreviewRefresh();
        UpdateAllCounts();
    }

    [RelayCommand]
    private void RefreshSpatial()
    {
        PopulateSpatialItems(SelectedSpatialCategory);
        UpdateParametersForActiveTab();
        UpdateAllCounts();
    }

    #endregion

    #region Schedules Tab State

    public ObservableRangeCollection<ScheduleModel> AllSchedules { get; } = new();
    public ICollectionView FilteredSchedules { get; private set; } = null!;

    [ObservableProperty]
    private string _searchScheduleText = string.Empty;

    partial void OnSearchScheduleTextChanged(string value)
    {
        FilteredSchedules?.Refresh();
    }

    [ObservableProperty]
    private bool _hideUncheckedSchedules;

    partial void OnHideUncheckedSchedulesChanged(bool value)
    {
        FilteredSchedules?.Refresh();
    }

    private bool _isUpdatingSelectAllSchedules;

    [ObservableProperty]
    private bool? _isSelectAllSchedules = false;

    partial void OnIsSelectAllSchedulesChanged(bool? value)
    {
        if (_isUpdatingSelectAllSchedules || value == null) return;
        _isUpdatingSelectAllSchedules = true;
        try
        {
            bool isChecking = value.Value;
            foreach (var item in FilteredSchedules.Cast<ScheduleModel>())
            {
                item.IsSelected = isChecking;
            }
        }
        finally
        {
            _isUpdatingSelectAllSchedules = false;
        }
        // For Schedules tab, auto-populate SelectedParameters from schedule fields
        UpdateScheduleSelectedParameters();
        _previewDirty = true;
        if (IsPreviewTab && !_isImportedPreview) SchedulePreviewRefresh();
        UpdateAllCounts();
    }

    #endregion

    #region Preview/Edit Tab State

    [ObservableProperty]
    private DataTable _previewDataTable = new();

    private void InitializePreviewTable()
    {
        BuildPreviewData();
    }

    public void BuildPreviewData()
    {
        _previewDirty = false;
        _emptySelections.Clear();
        var newTable = new DataTable();
        newTable.BeginLoadData();

        string sourceTab = _lastActiveDataTab;

        try
        {

            if (sourceTab == "Spatial")
            {
                BuildSpatialPreview(newTable);
            }
            else if (sourceTab == "Schedules")
            {
                BuildSchedulesPreview(newTable);
            }
            else if (sourceTab == "Elements")
            {
                BuildElementsPreview(newTable);
            }
            else if (sourceTab == "Annotation Categories")
            {
                BuildAnnotationCategoriesPreview(newTable);
            }
            else
            {
                BuildModelCategoriesPreview(newTable);
            }

            // Section 3: If no columns were added, ensure ElementId, Category, and SelectedParameters columns exist
            if (newTable.Columns.Count == 0)
            {
                newTable.Columns.Add("ElementId");
                if (sourceTab != "Schedules")
                    newTable.Columns.Add("Category");
                foreach (var p in SelectedParameters)
                {
                    if (!newTable.Columns.Contains(p.Name))
                        newTable.Columns.Add(p.Name);
                }
            }
        }
        finally
        {
            newTable.EndLoadData();
        }

        // Section 9: Replace PreviewDataTable property reference to force WPF DataGrid column refresh
        PreviewDataTable = newTable;
        _importOriginalTable = newTable.Copy();

        // Synchronize CurrentDataSet so Excel/CSV/Google Sheets export matches PreviewDataTable
        try
        {
            var ds = new SheetLinkDataSet
            {
                SelectedParameters = SelectedParameters.Select(p => p.Name).ToList(),
                Columns = PreviewDataTable.Columns.Cast<DataColumn>().Select(c => c.ColumnName).ToList()
            };
            foreach (DataRow r in PreviewDataTable.Rows)
            {
                var dsRow = new SheetLinkDataRow
                {
                    ElementId = PreviewDataTable.Columns.Contains("ElementId") ? (r["ElementId"]?.ToString() ?? string.Empty) : string.Empty,
                    Category = PreviewDataTable.Columns.Contains("Category") ? (r["Category"]?.ToString() ?? string.Empty) : string.Empty
                };
                foreach (var colName in ds.Columns)
                {
                    if (colName is "ElementId" or "Category") continue;
                    dsRow.SetValue(colName, r[colName]?.ToString());
                }
                ds.Rows.Add(dsRow);
            }
            CurrentDataSet = ds;
        }
        catch { }

        bool hasSelection = sourceTab switch
        {
            "Spatial" => SpatialRoomsList.Any(r => r.IsSelected),
            "Schedules" => AllSchedules.Any(s => s.IsSelected),
            "Elements" => ElementsList.Any(e => e.IsSelected),
            "Annotation Categories" => AnnotationCategories.Any(c => c.IsSelected),
            _ => ModelCategories.Any(c => c.IsSelected)
        };

        if (PreviewDataTable.Rows.Count == 0)
        {
            if (hasSelection)
            {
                string scopeText = GetCurrentTabScopeString();
                string names = _emptySelections.Count == 0
                    ? "the selected items"
                    : string.Join(", ", _emptySelections.Take(6)) + (_emptySelections.Count > 6 ? $" (+{_emptySelections.Count - 6} more)" : "");
                PreviewRecordCountText = $"0 records found in current scope ({sourceTab})";
                StatusStatisticsText = $"0 records | No elements exist in scope '{scopeText}' for: {names}. " +
                                       "Tick categories that contain placed elements, or switch the scope to Whole Model.";
            }
            else
            {
                PreviewRecordCountText = $"0 records loaded from {sourceTab} — Please select at least one category or item.";
                StatusStatisticsText = $"0 records | Select at least one category or item from {sourceTab}.";
            }
        }
        else
        {
            PreviewRecordCountText = $"{PreviewDataTable.Rows.Count} records loaded from {sourceTab}";

            // Report columns where EVERY row is blank: the parameter is either not present on the
            // selected elements (e.g. picked from another family/category) or genuinely has no value.
            var blankCols = new List<string>();
            foreach (DataColumn col in PreviewDataTable.Columns)
            {
                if (col.ColumnName is "ElementId" or "Schedule") continue;
                bool any = false;
                foreach (DataRow r in PreviewDataTable.Rows)
                {
                    if (!string.IsNullOrWhiteSpace(r[col]?.ToString())) { any = true; break; }
                }
                if (!any) blankCols.Add(col.ColumnName);
            }

            StatusStatisticsText = $"Previewing {PreviewDataTable.Rows.Count} records | {PreviewDataTable.Columns.Count} columns | Source: {sourceTab}" +
                                   (blankCols.Count > 0
                                       ? $" | No value on the selected elements for: {string.Join(", ", blankCols.Take(6))}" + (blankCols.Count > 6 ? "…" : "")
                                       : string.Empty);
        }
    }

    // ── Preview Builder: Spatial ────────────────────────────────────────────

    private void BuildSpatialPreview(DataTable table)
    {
        // ElementId and Category are technical columns.
        table.Columns.Add("ElementId");
        table.Columns.Add("Category");

        foreach (var p in SelectedParameters)
        {
            if (!table.Columns.Contains(p.Name))
                table.Columns.Add(p.Name);
        }

        var checkedRooms = SpatialRoomsList.Where(r => r.IsSelected).ToList();
        if (!checkedRooms.Any()) return;

        if (RevitDoc != null)
        {
            // Real data path: resolve room by its stored Id
            foreach (var room in checkedRooms)
            {
                Element? elem = TryGetElement(RevitDoc, room.Id);
                if (elem == null || !elem.IsValidObject) continue;

                var row = table.NewRow();
                row["ElementId"] = elem.Id.ToString();
                row["Category"] = SelectedSpatialCategory;

                foreach (var p in SelectedParameters)
                {
                    if (!table.Columns.Contains(p.Name)) continue;
                    row[p.Name] = ReadParamValue(elem, RevitDoc, p);
                }
                table.Rows.Add(row);
            }
        }
        else
        {
            // Design-mode fallback (no Revit doc)
            int idCounter = 208501;
            foreach (var room in checkedRooms)
            {
                var row = table.NewRow();
                row["ElementId"] = string.IsNullOrWhiteSpace(room.Id) ? (idCounter++).ToString() : room.Id;
                row["Category"] = SelectedSpatialCategory;

                foreach (var p in SelectedParameters)
                {
                    if (table.Columns.Contains(p.Name))
                        row[p.Name] = GetSampleParamValue(p.Name, "Rooms", room.Name);
                }
                table.Rows.Add(row);
            }
        }
    }

    // ── Preview Builder: Schedules ──────────────────────────────────────────

    private void BuildSchedulesPreview(DataTable table)
    {
        var checkedSchedules = AllSchedules.Where(s => s.IsSelected).ToList();
        if (!checkedSchedules.Any()) return;

        // Schema: ElementId + Schedule + all fields from SelectedParameters (in order)
        table.Columns.Add("ElementId");
        table.Columns.Add("Schedule");
        foreach (var p in SelectedParameters)
        {
            if (!table.Columns.Contains(p.Name))
                table.Columns.Add(p.Name);
        }

        if (RevitDoc != null)
        {
            foreach (var sched in checkedSchedules)
            {
                Element? schedElem = TryGetElement(RevitDoc, sched.Id);
                if (schedElem is not Autodesk.Revit.DB.ViewSchedule viewSchedule) continue;

                // ── Step 1: Get visible fields in Revit's visual order ─────
                // This is the SAME list that UpdateScheduleSelectedParameters used to
                // populate SelectedParameters. We need field → column-index mapping.
                var def = viewSchedule.Definition;
                var visibleFields = new List<(string HeadingName, int BodyColIndex)>();

                try
                {
                    var order = def.GetFieldOrder();
                    int bodyCol = 0; // visible (non-hidden) fields map 1:1 to body columns
                    if (order != null && order.Count > 0)
                    {
                        foreach (var fId in order)
                        {
                            var f = def.GetField(fId);
                            if (f.IsHidden) continue;
                            string heading = !string.IsNullOrWhiteSpace(f.ColumnHeading)
                                ? f.ColumnHeading
                                : f.GetName();
                            if (string.IsNullOrWhiteSpace(heading)) heading = $"Field_{bodyCol + 1}";
                            visibleFields.Add((heading, bodyCol));
                            bodyCol++;
                        }
                    }
                    else
                    {
                        int count = def.GetFieldCount();
                        for (int i = 0; i < count; i++)
                        {
                            var f = def.GetField(i);
                            if (f.IsHidden) continue;
                            string heading = !string.IsNullOrWhiteSpace(f.ColumnHeading)
                                ? f.ColumnHeading
                                : f.GetName();
                            if (string.IsNullOrWhiteSpace(heading)) heading = $"Field_{visibleFields.Count + 1}";
                            visibleFields.Add((heading, visibleFields.Count));
                        }
                    }
                }
                catch
                {
                    // If field enumeration fails, skip this schedule
                    continue;
                }

                if (!visibleFields.Any()) continue;

                // ── Step 2: Get body section row count ────────────────────
                int numRows = 0;
                try
                {
                    var tableData = viewSchedule.GetTableData();
                    var bodySection = tableData?.GetSectionData(SectionType.Body);
                    if (bodySection != null) numRows = bodySection.NumberOfRows;
                }
                catch { }

                if (numRows == 0) continue;

                // ── Step 3: Try to get real ElementIds for scheduled elements ──
                // Use an index-ordered list of elements from the schedule view.
                // We do NOT require exact count match — rows beyond the element list get empty ElementId.
                IList<Autodesk.Revit.DB.Element>? scheduledElements = null;
                try
                {
                    var elements = new Autodesk.Revit.DB.FilteredElementCollector(RevitDoc, viewSchedule.Id)
                        .WhereElementIsNotElementType()
                        .ToElements();
                    if (elements != null && elements.Count > 0)
                        scheduledElements = elements;
                }
                catch { }

                // ── Step 4: Emit one DataTable row per body row ───────────
                // Skip leading blank/preamble rows and embedded header rows in Revit schedule body
                int startRowIndex = 0;
                while (startRowIndex < numRows)
                {
                    int headerMatches = 0;
                    int nonEmptyCount = 0;
                    foreach (var (headingName, bodyColIndex) in visibleFields)
                    {
                        try
                        {
                            string cellText = viewSchedule.GetCellText(SectionType.Body, startRowIndex, bodyColIndex)?.Trim() ?? string.Empty;
                            if (!string.IsNullOrEmpty(cellText))
                            {
                                nonEmptyCount++;
                                if (cellText.Equals(headingName.Trim(), StringComparison.OrdinalIgnoreCase))
                                    headerMatches++;
                            }
                        }
                        catch { }
                    }

                    if (nonEmptyCount == 0)
                    {
                        // Blank/preamble row before schedule data
                        startRowIndex++;
                        continue;
                    }

                    // Header row embedded in schedule body: require at least 2 matches and >= 60% of non-empty cells
                    if (headerMatches >= 2 && nonEmptyCount > 0 && (double)headerMatches / nonEmptyCount >= 0.60)
                    {
                        startRowIndex++;
                        continue;
                    }

                    // First genuine data row found
                    break;
                }

                int elemIdx = 0;
                for (int row = startRowIndex; row < numRows; row++)
                {
                    // Check if row has any visible field data
                    bool rowHasData = false;
                    var rowValues = new Dictionary<string, string>();
                    foreach (var (headingName, bodyColIndex) in visibleFields)
                    {
                        string text = string.Empty;
                        try
                        {
                            text = viewSchedule.GetCellText(SectionType.Body, row, bodyColIndex) ?? string.Empty;
                        }
                        catch { }
                        if (!string.IsNullOrWhiteSpace(text)) rowHasData = true;
                        rowValues[headingName] = text;
                    }

                    // Skip empty spacer rows so they do not misalign element IDs or produce empty parameter rows
                    if (!rowHasData) continue;

                    var dr = table.NewRow();

                    // ElementId: real Revit element if mappable, else empty
                    dr["ElementId"] = (scheduledElements != null && elemIdx < scheduledElements.Count)
                        ? scheduledElements[elemIdx].Id.ToString()
                        : string.Empty;
                    elemIdx++;

                    dr["Schedule"] = sched.Name;

                    // Map each visible field to its body column by exact index
                    foreach (var kvp in rowValues)
                    {
                        if (table.Columns.Contains(kvp.Key))
                        {
                            dr[kvp.Key] = kvp.Value;
                        }
                    }

                    table.Rows.Add(dr);
                }
            }

            return; // Real Revit path done
        }

        // ── Design-mode fallback (RevitDoc == null only) ───────────────────
        int idCounter = 301201;
        foreach (var sched in checkedSchedules)
        {
            for (int i = 1; i <= 4; i++)
            {
                var row = table.NewRow();
                row["ElementId"] = (idCounter++).ToString();
                row["Schedule"] = sched.Name;
                foreach (var p in SelectedParameters)
                {
                    if (table.Columns.Contains(p.Name))
                        row[p.Name] = GetSampleParamValue(p.Name, sched.Category, $"{sched.Category} item {i}");
                }
                table.Rows.Add(row);
            }
        }
    }


    // ── Preview Builder: Elements ───────────────────────────────────────────

    // ── Preview Builder: Elements ───────────────────────────────────────────

    private void BuildElementsPreview(DataTable table)
    {
        // Technical columns: ElementId and Category
        table.Columns.Add("ElementId");
        table.Columns.Add("Category");

        foreach (var p in SelectedParameters)
        {
            if (!table.Columns.Contains(p.Name))
                table.Columns.Add(p.Name);
        }

        var checkedElements = ElementsList.Where(e => e.IsSelected).ToList();
        if (!checkedElements.Any()) return;

        foreach (var el in checkedElements)
        {
            var row = table.NewRow();

            if (RevitDoc != null)
            {
                Element? elem = TryGetElement(RevitDoc, el.Id);
                if (elem == null || !elem.IsValidObject) continue;

                row["ElementId"] = elem.Id.ToString();
                row["Category"] = elem.Category?.Name ?? el.Category;

                foreach (var p in SelectedParameters)
                {
                    if (!table.Columns.Contains(p.Name)) continue;
                    row[p.Name] = ReadParamValue(elem, RevitDoc, p);
                }
            }
            else
            {
                row["ElementId"] = el.Id;
                row["Category"] = el.Category;
                foreach (var p in SelectedParameters)
                {
                    if (table.Columns.Contains(p.Name))
                        row[p.Name] = GetSampleParamValue(p.Name, el.Category, el.Name);
                }
            }
            table.Rows.Add(row);
        }
    }

    // ── Preview Builder: Annotation Categories ──────────────────────────────

    private void BuildAnnotationCategoriesPreview(DataTable table)
    {
        // Technical columns: ElementId and Category
        table.Columns.Add("ElementId");
        table.Columns.Add("Category");

        foreach (var p in SelectedParameters)
        {
            if (!table.Columns.Contains(p.Name))
                table.Columns.Add(p.Name);
        }

        var checkedCats = AnnotationCategories.Where(c => c.IsSelected).ToList();
        if (!checkedCats.Any()) return;

        if (RevitDoc != null)
        {
            string scope = GetAnnotationScopeString();

            foreach (var cat in checkedCats)
            {
                int rowsBefore = table.Rows.Count;
                ElementId? catId = cat.CategoryId;
                if (catId == null && cat.BuiltInCategory != BuiltInCategory.INVALID)
                    catId = new ElementId(cat.BuiltInCategory);
                if (catId == null)
                {
                    foreach (Category c in RevitDoc.Settings.Categories)
                    {
                        if (c.Name.Equals(cat.Name, StringComparison.OrdinalIgnoreCase))
                        {
                            catId = c.Id;
                            break;
                        }
                    }
                }
                if (catId == null)
                {
                    var bic = Services.Revit.CategoryProvider.GetKnownBic(cat.Name);
                    if (bic != BuiltInCategory.INVALID)
                    {
                        try
                        {
                            var c = Category.GetCategory(RevitDoc, bic);
                            if (c != null) catId = c.Id;
                            else catId = new ElementId(bic);
                        }
                        catch
                        {
                            catId = new ElementId(bic);
                        }
                    }
                }
                if (catId == null) continue;

                var collectedElements = new Dictionary<ElementId, Element>();

                if (scope == "Active View" && RevitDoc.ActiveView != null)
                {
                    try
                    {
                        var viewCollector = new FilteredElementCollector(RevitDoc, RevitDoc.ActiveView.Id)
                            .OfCategoryId(catId)
                            .WhereElementIsNotElementType()
                            .ToElements();
                        foreach (var e in viewCollector)
                            collectedElements[e.Id] = e;
                    }
                    catch { }
                }
                else if (scope == "Current Selection" && RevitUiDoc != null)
                {
                    try
                    {
                        var selIds = RevitUiDoc.Selection.GetElementIds();
                        foreach (var sid in selIds)
                        {
                            var e = RevitDoc.GetElement(sid);
                            if (e != null && e.Category?.Id == catId)
                                collectedElements[e.Id] = e;
                        }
                    }
                    catch { }
                }
                else // "Whole Model"
                {
                    // 1. Direct document collector (for non-view-specific annotation elements)
                    try
                    {
                        var directElems = new FilteredElementCollector(RevitDoc)
                            .OfCategoryId(catId)
                            .WhereElementIsNotElementType()
                            .ToElements();
                        foreach (var e in directElems)
                            collectedElements[e.Id] = e;
                    }
                    catch { }

                    // 2. Scan relevant non-template Revit views for view-specific annotation instances
                    try
                    {
                        var views = new FilteredElementCollector(RevitDoc)
                            .OfClass(typeof(View))
                            .Cast<View>()
                            .Where(v => !v.IsTemplate && v.ViewType != ViewType.Internal && v.ViewType != ViewType.Schedule && v.ViewType != ViewType.ProjectBrowser)
                            .Take(25)
                            .ToList();

                        foreach (var view in views)
                        {
                            try
                            {
                                var viewAnnos = new FilteredElementCollector(RevitDoc, view.Id)
                                    .OfCategoryId(catId)
                                    .WhereElementIsNotElementType()
                                    .ToElements();
                                foreach (var e in viewAnnos)
                                {
                                    if (!collectedElements.ContainsKey(e.Id))
                                        collectedElements[e.Id] = e;
                                }
                            }
                            catch { }
                        }
                    }
                    catch { }
                }

                // Fallback to ElementTypes if no annotation instances are placed in the model
                if (!collectedElements.Any())
                {
                    try
                    {
                        var typeCollector = new FilteredElementCollector(RevitDoc)
                            .OfCategoryId(catId)
                            .WhereElementIsElementType()
                            .ToElements();
                        foreach (var e in typeCollector)
                            collectedElements[e.Id] = e;

                        BuiltInCategory effectiveAnnoBic = cat.BuiltInCategory != BuiltInCategory.INVALID
                            ? cat.BuiltInCategory
                            : Services.Revit.CategoryProvider.GetKnownBic(cat.Name);
                        if (!collectedElements.Any() && effectiveAnnoBic != BuiltInCategory.INVALID)
                        {
                            var bicTypes = new FilteredElementCollector(RevitDoc)
                                .OfCategory(effectiveAnnoBic)
                                .WhereElementIsElementType()
                                .ToElements();
                            foreach (var e in bicTypes)
                                collectedElements[e.Id] = e;
                        }
                    }
                    catch { }
                }

                foreach (var kvp in collectedElements)
                {
                    var elem = kvp.Value;
                    if (elem == null || !elem.IsValidObject) continue;

                    var row = table.NewRow();
                    row["ElementId"] = elem.Id.ToString();
                    row["Category"] = elem.Category?.Name ?? cat.Name;

                    foreach (var p in SelectedParameters)
                    {
                        if (!table.Columns.Contains(p.Name)) continue;
                        row[p.Name] = ReadParamValue(elem, RevitDoc, p);
                    }
                    table.Rows.Add(row);
                }

                if (table.Rows.Count == rowsBefore) _emptySelections.Add(cat.Name);
            }
        }
        else
        {
            // Design-mode fallback
            int idCounter = 405101;
            foreach (var cat in checkedCats)
            {
                for (int i = 1; i <= 3; i++)
                {
                    var row = table.NewRow();
                    row["ElementId"] = (idCounter++).ToString();
                    row["Category"] = cat.Name;

                    foreach (var p in SelectedParameters)
                    {
                        if (table.Columns.Contains(p.Name))
                            row[p.Name] = GetSampleParamValue(p.Name, cat.Name, $"{cat.Name} {i}");
                    }
                    table.Rows.Add(row);
                }
            }
        }
    }

    // ── Preview Builder: Model Categories ──────────────────────────────────

    private void BuildModelCategoriesPreview(DataTable table)
    {
        // Technical columns: ElementId and Category
        table.Columns.Add("ElementId");
        table.Columns.Add("Category");

        foreach (var p in SelectedParameters)
        {
            if (!table.Columns.Contains(p.Name))
                table.Columns.Add(p.Name);
        }

        var checkedCats = ModelCategories.Where(c => c.IsSelected).ToList();
        if (!checkedCats.Any()) return;

        if (RevitDoc != null)
        {
            string scope = GetModelScopeString();

            foreach (var cat in checkedCats)
            {
                int rowsBefore = table.Rows.Count;
                ElementId? catId = cat.CategoryId;
                if (catId == null && cat.BuiltInCategory != BuiltInCategory.INVALID)
                    catId = new ElementId(cat.BuiltInCategory);
                if (catId == null)
                {
                    foreach (Category c in RevitDoc.Settings.Categories)
                    {
                        if (c.Name.Equals(cat.Name, StringComparison.OrdinalIgnoreCase))
                        {
                            catId = c.Id;
                            break;
                        }
                    }
                }
                if (catId == null)
                {
                    var bic = Services.Revit.CategoryProvider.GetKnownBic(cat.Name);
                    if (bic != BuiltInCategory.INVALID)
                    {
                        try
                        {
                            var c = Category.GetCategory(RevitDoc, bic);
                            if (c != null) catId = c.Id;
                            else catId = new ElementId(bic);
                        }
                        catch
                        {
                            catId = new ElementId(bic);
                        }
                    }
                }
                if (catId == null) continue;

                List<Element> elements;
                if (scope == "Active View" && RevitDoc.ActiveView != null)
                {
                    var collector = new FilteredElementCollector(RevitDoc, RevitDoc.ActiveView.Id);
                    elements = collector.OfCategoryId(catId).WhereElementIsNotElementType().ToElements().ToList();
                }
                else if (scope == "Current Selection" && RevitUiDoc != null)
                {
                    var selIds = RevitUiDoc.Selection.GetElementIds();
                    elements = new List<Element>();
                    foreach (var sid in selIds)
                    {
                        var e = RevitDoc.GetElement(sid);
                        if (e == null) continue;
                        if (e.Category?.Id == catId)
                            elements.Add(e);
                    }
                }
                else // "Whole Model"
                {
                    var collector = new FilteredElementCollector(RevitDoc);
                    elements = collector.OfCategoryId(catId).WhereElementIsNotElementType().ToElements().ToList();
                }

                // If no elements found with OfCategoryId, try by BuiltInCategory if available
                BuiltInCategory effectiveBic = cat.BuiltInCategory != BuiltInCategory.INVALID
                    ? cat.BuiltInCategory
                    : Services.Revit.CategoryProvider.GetKnownBic(cat.Name);

                if (!elements.Any() && effectiveBic != BuiltInCategory.INVALID)
                {
                    try
                    {
                        var bicColl = (scope == "Active View" && RevitDoc.ActiveView != null)
                            ? new FilteredElementCollector(RevitDoc, RevitDoc.ActiveView.Id)
                            : new FilteredElementCollector(RevitDoc);
                        elements = bicColl.OfCategory(effectiveBic).WhereElementIsNotElementType().ToElements().ToList();
                    }
                    catch { }
                }

                // If no instances found, fall back to loaded ElementTypes for this category so Preview/Edit is not blank.
                if (!elements.Any())
                {
                    try
                    {
                        var typeCollector = (scope == "Active View" && RevitDoc.ActiveView != null)
                            ? new FilteredElementCollector(RevitDoc, RevitDoc.ActiveView.Id)
                            : new FilteredElementCollector(RevitDoc);
                        elements = typeCollector.OfCategoryId(catId).WhereElementIsElementType().ToElements().ToList();
                        if (!elements.Any() && effectiveBic != BuiltInCategory.INVALID)
                        {
                            elements = typeCollector.OfCategory(effectiveBic).WhereElementIsElementType().ToElements().ToList();
                        }
                    }
                    catch { }
                }

                foreach (var elem in elements)
                {
                    if (elem == null || !elem.IsValidObject) continue;

                    var row = table.NewRow();
                    row["ElementId"] = elem.Id.ToString();
                    row["Category"] = elem.Category?.Name ?? cat.Name;

                    foreach (var p in SelectedParameters)
                    {
                        if (!table.Columns.Contains(p.Name)) continue;
                        row[p.Name] = ReadParamValue(elem, RevitDoc, p);
                    }
                    table.Rows.Add(row);
                }

                // Linked files support
                if (IncludeLinkedFiles)
                {
                    try
                    {
                        var links = new FilteredElementCollector(RevitDoc)
                            .OfClass(typeof(RevitLinkInstance))
                            .Cast<RevitLinkInstance>();

                        foreach (var link in links)
                        {
                            var linkDoc = link.GetLinkDocument();
                            if (linkDoc == null) continue;

                            ElementId? linkedCatId = null;
                            foreach (Category lc in linkDoc.Settings.Categories)
                            {
                                if (lc.Name.Equals(cat.Name, StringComparison.OrdinalIgnoreCase))
                                {
                                    linkedCatId = lc.Id;
                                    break;
                                }
                            }
                            if (linkedCatId == null) continue;

                            var linkedCollector = new FilteredElementCollector(linkDoc);
                            var linkedElems = linkedCollector.OfCategoryId(linkedCatId).WhereElementIsNotElementType().ToElements().ToList();

                            foreach (var elem in linkedElems)
                            {
                                if (elem == null || !elem.IsValidObject) continue;
                                ElementId id = elem.Id;
                                Element? resolved = linkDoc.GetElement(id);
                                if (resolved == null) continue;

                                var row = table.NewRow();
                                row["ElementId"] = $"L:{linkDoc.Title}:{id}";
                                row["Category"] = elem.Category?.Name ?? cat.Name;

                                foreach (var p in SelectedParameters)
                                {
                                    if (!table.Columns.Contains(p.Name)) continue;
                                    row[p.Name] = ReadParamValue(elem, linkDoc, p);
                                }
                                table.Rows.Add(row);
                            }
                        }
                    }
                    catch
                    {
                        // Ignore errors reading linked documents
                    }
                }

                if (table.Rows.Count == rowsBefore) _emptySelections.Add(cat.Name);
            }
        }
        else
        {
            // Design-mode fallback — no fake idCounters used when Revit available
            int idCounter = 104801;
            foreach (var cat in checkedCats)
            {
                for (int i = 1; i <= 3; i++)
                {
                    var row = table.NewRow();
                    row["ElementId"] = (idCounter++).ToString();
                    row["Category"] = cat.Name;

                    foreach (var p in SelectedParameters)
                    {
                        if (table.Columns.Contains(p.Name))
                            row[p.Name] = GetSampleParamValue(p.Name, cat.Name, $"{cat.Name} {i:D2}");
                    }
                    table.Rows.Add(row);
                }
            }
        }
    }

    // ── Real Parameter Value Reader ─────────────────────────────────────────

    public static string ReadParamValue(Element elem, Document doc, ParameterModel paramModel)
    {
        if (elem == null || !elem.IsValidObject || doc == null || paramModel == null)
            return string.Empty;

        return Services.Revit.ParameterResolutionService.ReadValue(elem, paramModel, doc);
    }

    public static string ReadParamValue(Element elem, Document doc, string paramName)
    {
        return ReadParamValue(elem, doc, new ParameterModel { Name = paramName });
    }

    private static Parameter? ResolveParameter(Element target, ParameterModel pm)
    {
        return Services.Revit.ParameterResolutionService.ResolveParameter(target, pm);
    }

    private static string GetParamValueString(Parameter param, Document? doc = null)
    {
        if (param == null) return string.Empty;
        return Services.Revit.ParameterResolutionService.FormatParameterValue(param, doc ?? param.Element?.Document);
    }

    /// <summary>
    ///     Safely retrieves a Revit element by its string ID. Returns null if not found or ID invalid.
    /// </summary>
    private static Element? TryGetElement(Document doc, string idStr)
    {
        if (string.IsNullOrWhiteSpace(idStr)) return null;
        try
        {
#if REVIT2024_OR_GREATER
            if (long.TryParse(idStr, out long parsedLong))
                return doc.GetElement(new ElementId(parsedLong));
#else
            if (int.TryParse(idStr, out int parsedInt))
                return doc.GetElement(new ElementId(parsedInt));
#endif
        }
        catch { }
        return null;
    }



    private static string GetSampleParamValue(string paramName, string category, string itemName)
    {
        return paramName switch
        {
            "Comments" => string.Empty,
            "Mark" => string.Empty,
            "Type Comments" => string.Empty,
            "Type Mark" => string.Empty,
            "Fire Rating" => string.Empty,
            "Width" => category.Contains("Door") ? "915 mm" : (category.Contains("Wall") ? "200 mm" : "300 mm"),
            "Height" => category.Contains("Door") ? "2134 mm" : "3000 mm",
            "Length" => "4200 mm",
            "Thickness" => "200 mm",
            "Head Height" => "2134 mm",
            "Sill Height" => "900 mm",
            "Level" => "Level 1",
            "Area" => "18.5 m²",
            "Volume" => "46.25 m³",
            "Perimeter" => "18.0 m",
            "Cost" => "$150.00",
            "Manufacturer" => "Standard BIM Lib",
            "Base Constraint" => "Level 1",
            "Top Constraint" => "Level 2",
            "Unconnected Height" => "3000 mm",
            "Finish" or "Wall Finish" => "Paint - Off White",
            "Floor Finish" => "Carpet Tile",
            "Ceiling Finish" => "Acoustic Tile",
            "Base Finish" => "Vinyl",
            "Department" => "Architecture",
            "Occupancy" => "Office",
            "Phase Created" or "Phase" => "New Construction",
            "Flow" => "250 L/s",
            "Velocity" => "3.2 m/s",
            "Size" => "300x200 mm",
            "Diameter" => "50 mm",
            "Text" => "Notes",
            "Sheet Number" => "A-101",
            "Sheet Name" => "Floor Plan Level 1",
            _ => string.Empty
        };
    }

    #endregion

    #region Parameter Transfer System (Available ↔ Selected)

    public ObservableRangeCollection<ParameterModel> MasterParametersPool { get; } = new();
    public ObservableRangeCollection<ParameterModel> AvailableParameters { get; } = new();
    public ICollectionView FilteredAvailableParameters { get; private set; } = null!;

    public ObservableRangeCollection<ParameterModel> SelectedParameters { get; } = new();
    public ICollectionView FilteredSelectedParameters { get; private set; } = null!;

    public ObservableCollection<string> ParameterFilterModes { get; } = new();

    [ObservableProperty]
    private string _availableParamFilterMode = "Instance,Type,Read-only";

    partial void OnAvailableParamFilterModeChanged(string value)
    {
        FilteredAvailableParameters?.Refresh();
    }

    [ObservableProperty]
    private string _availableParamSearchText = string.Empty;

    partial void OnAvailableParamSearchTextChanged(string value)
    {
        FilteredAvailableParameters?.Refresh();
    }

    [ObservableProperty]
    private string _selectedParamFilterMode = "Instance,Type,Read-only";

    partial void OnSelectedParamFilterModeChanged(string value)
    {
        FilteredSelectedParameters?.Refresh();
    }

    [ObservableProperty]
    private string _selectedParamSearchText = string.Empty;

    partial void OnSelectedParamSearchTextChanged(string value)
    {
        FilteredSelectedParameters?.Refresh();
    }

    [ObservableProperty]
    private ParameterModel? _selectedAvailableParameter;

    [ObservableProperty]
    private ParameterModel? _selectedTargetParameter;

    [RelayCommand]
    private void AddParameter(object? parameter)
    {
        // Cancel any pending batch so the timer cannot overwrite the
        // AvailableParameters list and "undo" the transfer.
        CancelPendingBatch();

        var itemsToAdd = GetParameterList(parameter, SelectedAvailableParameter);
        if (itemsToAdd.Count == 0) return;

        var toTransfer = itemsToAdd.Where(AvailableParameters.Contains).ToList();
        if (toTransfer.Count > 0)
        {
            AvailableParameters.RemoveRange(toTransfer);
            SelectedParameters.AddRange(toTransfer);
        }

        SelectedAvailableParameter = AvailableParameters.FirstOrDefault();
        _previewDirty = true;
        if (IsPreviewTab) SchedulePreviewRefresh();
        UpdateAllCounts();
    }

    [RelayCommand]
    private void RemoveParameter(object? parameter)
    {
        // Cancel any pending batch so the timer cannot overwrite the transfer.
        CancelPendingBatch();

        var itemsToRemove = GetParameterList(parameter, SelectedTargetParameter);
        if (itemsToRemove.Count == 0) return;

        var toTransfer = itemsToRemove.Where(SelectedParameters.Contains).ToList();
        if (toTransfer.Count > 0)
        {
            SelectedParameters.RemoveRange(toTransfer);
            AvailableParameters.AddRange(toTransfer);
        }

        SelectedTargetParameter = SelectedParameters.FirstOrDefault();
        _previewDirty = true;
        if (IsPreviewTab) SchedulePreviewRefresh();
        UpdateAllCounts();
    }

    [RelayCommand]
    private void MoveParameterTop(object? parameter)
    {
        CancelPendingBatch();
        var selected = GetParameterList(parameter, SelectedTargetParameter);
        if (selected.Count == 0) return;

        var selectedIndices = selected
            .Select(p => SelectedParameters.IndexOf(p))
            .Where(idx => idx >= 0)
            .OrderBy(idx => idx)
            .ToList();

        for (int i = 0; i < selectedIndices.Count; i++)
        {
            SelectedParameters.Move(selectedIndices[i], i);
        }
        _previewDirty = true;
        if (IsPreviewTab) SchedulePreviewRefresh();
    }

    [RelayCommand]
    private void MoveParameterUp(object? parameter)
    {
        CancelPendingBatch();
        var selected = GetParameterList(parameter, SelectedTargetParameter);
        if (selected.Count == 0) return;

        var selectedIndices = selected
            .Select(p => SelectedParameters.IndexOf(p))
            .Where(idx => idx >= 0)
            .OrderBy(idx => idx)
            .ToList();

        bool moved = false;
        for (int i = 0; i < selectedIndices.Count; i++)
        {
            int currentIndex = selectedIndices[i];
            int targetIndex = currentIndex - 1;

            if (targetIndex >= 0 && (i == 0 || targetIndex > selectedIndices[i - 1]))
            {
                SelectedParameters.Move(currentIndex, targetIndex);
                selectedIndices[i] = targetIndex;
                moved = true;
            }
        }

        if (moved)
        {
            _previewDirty = true;
            if (IsPreviewTab) SchedulePreviewRefresh();
        }
    }

    [RelayCommand]
    private void MoveParameterDown(object? parameter)
    {
        CancelPendingBatch();
        var selected = GetParameterList(parameter, SelectedTargetParameter);
        if (selected.Count == 0) return;

        var selectedIndices = selected
            .Select(p => SelectedParameters.IndexOf(p))
            .Where(idx => idx >= 0)
            .OrderByDescending(idx => idx)
            .ToList();

        bool moved = false;
        int maxIndex = SelectedParameters.Count - 1;

        for (int i = 0; i < selectedIndices.Count; i++)
        {
            int currentIndex = selectedIndices[i];
            int targetIndex = currentIndex + 1;

            if (targetIndex <= maxIndex && (i == 0 || targetIndex < selectedIndices[i - 1]))
            {
                SelectedParameters.Move(currentIndex, targetIndex);
                selectedIndices[i] = targetIndex;
                moved = true;
            }
        }

        if (moved)
        {
            _previewDirty = true;
            if (IsPreviewTab) SchedulePreviewRefresh();
        }
    }

    [RelayCommand]
    private void MoveParameterBottom(object? parameter)
    {
        CancelPendingBatch();
        var selected = GetParameterList(parameter, SelectedTargetParameter);
        if (selected.Count == 0) return;

        var selectedIndices = selected
            .Select(p => SelectedParameters.IndexOf(p))
            .Where(idx => idx >= 0)
            .OrderByDescending(idx => idx)
            .ToList();

        int maxIndex = SelectedParameters.Count - 1;
        for (int i = 0; i < selectedIndices.Count; i++)
        {
            SelectedParameters.Move(selectedIndices[i], maxIndex - i);
        }
        _previewDirty = true;
        if (IsPreviewTab) SchedulePreviewRefresh();
    }

    [RelayCommand]
    private void ResetParameterOrder()
    {
        CancelPendingBatch();
        var sorted = SelectedParameters.OrderBy(p => p.Name).ToList();
        SelectedParameters.ReplaceRange(sorted);
        _previewDirty = true;
        if (IsPreviewTab) SchedulePreviewRefresh();
    }

    private static List<ParameterModel> GetParameterList(object? parameter, ParameterModel? fallback)
    {
        var list = new List<ParameterModel>();
        if (parameter is System.Collections.IList ilist)
        {
            foreach (var item in ilist)
            {
                if (item is ParameterModel pm)
                    list.Add(pm);
            }
        }
        else if (parameter is IEnumerable<ParameterModel> enumPm)
        {
            list.AddRange(enumPm);
        }
        else if (parameter is ParameterModel singlePm)
        {
            list.Add(singlePm);
        }

        if (list.Count == 0 && fallback != null)
        {
            list.Add(fallback);
        }

        return list;
    }

    #endregion

    #region Bottom Statistics & Status

    [ObservableProperty]
    private string _statusStatisticsText = "Model categories selected 0 | parameters found 0 | parameters selected 0";

    #endregion

    #region Import Menu State & Commands

    [ObservableProperty]
    private bool _isImportMenuOpen;

    [RelayCommand]
    private void ToggleImportMenu()
    {
        IsImportMenuOpen = !IsImportMenuOpen;
    }

    private void LoadImportedDataTable(DataTable importedTable, string sourceDescription)
    {
        if (importedTable == null || importedTable.Rows.Count == 0)
            return;

        // Cancel any pending debounced batch refreshes immediately to prevent overwriting imported data
        CancelPendingBatch();
        _previewDirty = false;
        _isImportedPreview = true;

        // Normalize column headers to strip Unicode whitespace, BOM chars, and smart dashes.
        // This ensures headers like "ALM\u2011Condition Status" match Revit parameter names exactly.
        Services.Import.ParameterMappingService.NormalizeImportedTable(importedTable);

        // Section 10: Immediately make an immutable copy of the imported table
        _importOriginalTable = importedTable.Copy();

        // Non-destructive additive merge (Upsert): preserve all existing Revit columns, rows, and parameters!
        // Empty cells in imported spreadsheet do NOT overwrite existing parameter values.
        var mergedTable = Services.Import.ParameterMappingService.MergeImportedDataTable(
            PreviewDataTable,
            importedTable,
            SelectedParameters);

        // Setting a new DataTable instance forces WPF DataGrid to regenerate all auto-generated columns!
        PreviewDataTable = mergedTable;

        // Synchronize CurrentDataSet so Excel/CSV/Google Sheets export matches imported data
        try
        {
            var ds = new SheetLinkDataSet
            {
                SelectedParameters = SelectedParameters.Select(p => p.Name).ToList(),
                Columns = PreviewDataTable.Columns.Cast<DataColumn>().Select(c => c.ColumnName).ToList()
            };
            foreach (DataRow r in PreviewDataTable.Rows)
            {
                var dsRow = new SheetLinkDataRow
                {
                    ElementId = PreviewDataTable.Columns.Contains("ElementId") ? (r["ElementId"]?.ToString() ?? string.Empty) : string.Empty,
                    Category = PreviewDataTable.Columns.Contains("Category") ? (r["Category"]?.ToString() ?? string.Empty) : string.Empty
                };
                foreach (var colName in ds.Columns)
                {
                    if (colName is "ElementId" or "Category") continue;
                    dsRow.SetValue(colName, r[colName]?.ToString());
                }
                ds.Rows.Add(dsRow);
            }
            CurrentDataSet = ds;
        }
        catch { }

        // Record Stage 3 UI Binding
        Services.Import.ImportPipelineLogger.RecordUiBinding(PreviewDataTable.Rows.Count, PreviewDataTable.Columns.Count);

        // Build a live catalog from the Revit document so imported column names can be
        // resolved to their full Revit identity (GUID, BuiltInParam, RevitName, IsType).
        // Without this, parameters exported with names like "ALM-Condition Status" would be
        // treated as generic "Imported" placeholders with no resolution identity, causing
        // every row to be reported as Unmapped/Missing during UpdateModel.
        Services.Revit.RevitParameterCatalog? catalog = null;
        if (RevitDoc != null)
        {
            try { catalog = new Services.Revit.RevitParameterCatalog(RevitDoc, SelectedParameters); }
            catch { catalog = null; }
        }

        // Ensure imported parameter columns are registered in SelectedParameters
        var existingParamNames = new HashSet<string>(SelectedParameters.Select(p => p.Name), StringComparer.OrdinalIgnoreCase);
        foreach (DataColumn col in importedTable.Columns)
        {
            string colName = col.ColumnName;
            string clean = colName.Replace(" ", "").Replace("_", "").Replace("-", "");
            if (clean.Equals("Id", StringComparison.OrdinalIgnoreCase) ||
                clean.Equals("ElementId", StringComparison.OrdinalIgnoreCase) ||
                clean.Equals("UniqueId", StringComparison.OrdinalIgnoreCase) ||
                clean.Equals("Category", StringComparison.OrdinalIgnoreCase) ||
                clean.Equals("CategoryName", StringComparison.OrdinalIgnoreCase) ||
                clean.Equals("Schedule", StringComparison.OrdinalIgnoreCase) ||
                clean.Equals("Family", StringComparison.OrdinalIgnoreCase) ||
                clean.Equals("FamilyName", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (clean.Equals("Count", StringComparison.OrdinalIgnoreCase))
            {
                if (!existingParamNames.Contains(colName))
                {
                    SelectedParameters.Add(new ParameterModel
                    {
                        Name = colName,
                        RevitName = colName,
                        IsSelected = false,
                        IsReadOnly = true,
                        ParameterType = "Integer",
                        ParameterSource = "Count"
                    });
                    existingParamNames.Add(colName);
                }
                continue;
            }

            if (!existingParamNames.Contains(colName))
            {
                // Try to resolve full Revit identity from the live document catalog first
                ParameterModel? enriched = null;
                if (catalog != null)
                {
                    var found = catalog.FindByName(colName);
                    if (found != null)
                    {
                        enriched = found.Clone();
                        enriched.Name = colName;  // keep the spreadsheet column name as display name
                        enriched.IsSelected = true;
                        if (string.IsNullOrWhiteSpace(enriched.RevitName))
                            enriched.RevitName = found.RevitName ?? found.Name;
                    }
                }

                string inferredType = Services.Revit.MissingParameterResolutionService.InferDataTypeFromColumn(importedTable, colName);

                SelectedParameters.Add(enriched ?? new ParameterModel
                {
                    Name = colName,
                    RevitName = colName,  // always set RevitName so name-based resolution has a target
                    IsSelected = true,
                    ParameterType = inferredType,
                    ParameterSource = "Imported"
                });
                existingParamNames.Add(colName);
            }
            else
            {
                // Column already exists — enrich with catalog identity if it currently has none
                if (catalog != null)
                {
                    var existing = SelectedParameters.FirstOrDefault(p =>
                        string.Equals(p.Name, colName, StringComparison.OrdinalIgnoreCase));
                    if (existing != null && (!existing.IsSharedParameter || existing.BuiltInParam == Autodesk.Revit.DB.BuiltInParameter.INVALID))
                    {
                        var found = catalog.FindByName(colName);
                        if (found != null)
                        {
                            existing.RevitName = found.RevitName ?? found.Name;
                            if (found.SharedParameterGuid.HasValue)
                            {
                                existing.SharedParameterGuid = found.SharedParameterGuid;
                                existing.IsSharedParameter = true;
                            }
                            if (found.BuiltInParam != Autodesk.Revit.DB.BuiltInParameter.INVALID)
                                existing.BuiltInParam = found.BuiltInParam;
                            if (found.ParameterElementId != null)
                                existing.ParameterElementId = found.ParameterElementId;
                            existing.IsType = found.IsType;
                            existing.IsInstance = found.IsInstance;
                            if (!string.IsNullOrWhiteSpace(found.ParameterSource))
                                existing.ParameterSource = found.ParameterSource;
                            existing.IsReadOnly = found.IsReadOnly;
                        }
                    }
                }
            }
        }

        PreviewRecordCountText = $"{PreviewDataTable.Rows.Count} records loaded from {sourceDescription}";
        _isImportedPreview = true;
        SelectedTab = "Preview/Edit";
        ProgressPercentage = 100;

        // Requirement 7: Provide clear mapping status for imported columns before Update Model
        var mappings = Services.Revit.ParameterUpdateService.BuildColumnMappings(RevitDoc, PreviewDataTable, SelectedParameters);
        int mappedWritable = mappings.Count(m => m.Kind == Services.Import.ColumnMappingKind.Mapped);
        int unmapped = mappings.Count(m => m.Kind == Services.Import.ColumnMappingKind.Unmapped);
        int readOnlyCols = mappings.Count(m => m.Kind == Services.Import.ColumnMappingKind.ReadOnlyField);
        int calculatedCols = mappings.Count(m => m.Kind == Services.Import.ColumnMappingKind.Calculated);

        // Record Stage 4 Parameter Mapping
        Services.Import.ImportPipelineLogger.RecordMapping(mappedWritable, unmapped, readOnlyCols + calculatedCols);

        var statusSb = new System.Text.StringBuilder();
        statusSb.Append($"Imported {PreviewDataTable.Rows.Count} rows from {sourceDescription}. ");
        statusSb.Append($"Columns: {mappedWritable} writable mapped");
        if (unmapped > 0) statusSb.Append($", {unmapped} unmapped");
        if (readOnlyCols > 0) statusSb.Append($", {readOnlyCols} read-only");
        if (calculatedCols > 0) statusSb.Append($", {calculatedCols} calculated/schedule fields");
        statusSb.Append(". Click 'Update Model' to write changes to Revit.");

        StatusStatisticsText = statusSb.ToString();

        if (mappedWritable == 0)
        {
            System.Windows.MessageBox.Show(
                "Notice: No writable parameters are mapped in the imported file. Check column headers against Revit parameter names or configure mappings in Settings before updating.",
                "SheetLink — Column Mapping Warning",
                System.Windows.MessageBoxButton.OK,
                System.Windows.MessageBoxImage.Warning);
        }
    }

    [RelayCommand]
    private void ImportExcel()
    {
        IsImportMenuOpen = false;

        try
        {
            var ofd = new Microsoft.Win32.OpenFileDialog
            {
                Title = "Import Excel Workbook",
                Filter = "Excel Workbook (*.xlsx)|*.xlsx|All Files (*.*)|*.*"
            };

            if (ofd.ShowDialog() == true && System.IO.File.Exists(ofd.FileName))
            {
                var importedTable = Services.Import.ExcelImportService.ImportFromXlsx(ofd.FileName);
                if (importedTable.Rows.Count > 0)
                {
                    LoadImportedDataTable(importedTable, System.IO.Path.GetFileName(ofd.FileName));
                }
            }
        }
        catch (Exception ex)
        {
            StatusStatisticsText = $"Excel Import Error: {ex.Message}";
        }
    }

    [RelayCommand]
    private async Task ImportGoogleSheetsAsync()
    {
        IsImportMenuOpen = false;

        try
        {
            var settings = Services.Settings.SettingsService.LoadSettings();
            if (string.IsNullOrWhiteSpace(settings.GoogleSpreadsheetId) || string.IsNullOrWhiteSpace(settings.GoogleCredentialsPath))
            {
                var dialog = new Views.GoogleSettingsView();
                if (System.Windows.Application.Current?.MainWindow != null)
                {
                    dialog.Owner = System.Windows.Application.Current.MainWindow;
                }
                if (dialog.ShowDialog() != true) return;
                settings = Services.Settings.SettingsService.LoadSettings();
            }

            if (string.IsNullOrWhiteSpace(settings.GoogleSpreadsheetId))
            {
                StatusStatisticsText = Services.Localization.LocalizationService.GetString("Msg_GoogleConfigMissing", "Google Spreadsheet ID is not configured.");
                return;
            }

            var importedTable = await Services.Google.GoogleSheetsService.ImportFromGoogleSheetsAsync(
                settings.GoogleSpreadsheetId,
                settings.GoogleWorksheetName,
                settings.GoogleCredentialsPath);

            if (importedTable.Rows.Count > 0)
            {
                LoadImportedDataTable(importedTable, "Google Sheets");
            }
        }
        catch (Exception ex)
        {
            StatusStatisticsText = $"Google Sheets Import Error: {ex.Message}";
            System.Windows.MessageBox.Show($"Google Sheets import failed: {ex.Message}", "Google Sheets Error", System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Error);
        }
    }

    [RelayCommand]
    private void ImportCsv()
    {
        IsImportMenuOpen = false;

        try
        {
            var ofd = new Microsoft.Win32.OpenFileDialog
            {
                Title = "Import CSV File",
                Filter = "CSV Files (*.csv)|*.csv|All Files (*.*)|*.*"
            };

            if (ofd.ShowDialog() == true && System.IO.File.Exists(ofd.FileName))
            {
                var importedTable = Services.Import.ExcelImportService.ImportFromCsv(ofd.FileName);
                if (importedTable.Rows.Count > 0)
                {
                    LoadImportedDataTable(importedTable, System.IO.Path.GetFileName(ofd.FileName));
                }
            }
        }
        catch (Exception ex)
        {
            StatusStatisticsText = $"CSV Import Error: {ex.Message}";
        }
    }

    [RelayCommand]
    private void ImportSettings()
    {
        IsImportMenuOpen = false;
        var dialog = new Views.GoogleSettingsView();
        if (System.Windows.Application.Current?.MainWindow != null)
        {
            dialog.Owner = System.Windows.Application.Current.MainWindow;
        }
        if (dialog.ShowDialog() == true)
        {
            var settings = Services.Settings.SettingsService.LoadSettings();
            StatusStatisticsText = $"Google Sheets settings updated (ID: {settings.GoogleSpreadsheetId}).";
        }
    }

    [RelayCommand]
    private void ResetValues()
    {
        // Section 1, 3, 4, 5, 24:
        // Reset Values must ONLY reset editable cell values in Preview/Edit.
        // It must NOT reset categories, elements, spatial rooms, schedules, searches, or SelectedParameters!
        if (_isImportedPreview && _importOriginalTable != null)
        {
            ResetImportedPreviewValues();
        }
        else
        {
            // Section 5: When not imported, refresh the Preview/Edit values from the current Revit model
            // using the same selections and same SelectedParameters.
            BuildPreviewData();
            StatusStatisticsText = "Values reset to current Revit model values.";
        }
    }

    private void ResetImportedPreviewValues()
    {
        if (_importOriginalTable == null)
            return;

        var restoredTable = new DataTable();
        foreach (DataColumn column in _importOriginalTable.Columns)
            restoredTable.Columns.Add(column.ColumnName, typeof(string));

        foreach (DataRow sourceRow in _importOriginalTable.Rows)
        {
            var row = restoredTable.NewRow();
            for (int i = 0; i < _importOriginalTable.Columns.Count; i++)
                row[i] = sourceRow[i];

            restoredTable.Rows.Add(row);
        }

        PreviewDataTable = restoredTable;
        StatusStatisticsText = "Values reset to the original imported values.";
    }

    [RelayCommand]
    private void Preview()
    {
        // User explicitly requested a fresh preview — discard any imported state.
        _isImportedPreview = false;
        _importOriginalTable = null;
        BuildPreviewData();
        SelectedTab = "Preview/Edit";
    }

    #endregion

    #region Export Menu State & Commands

    [ObservableProperty]
    private bool _isExportMenuOpen;

    [RelayCommand]
    private void ToggleExportMenu()
    {
        IsExportMenuOpen = !IsExportMenuOpen;
    }

    [RelayCommand]
    private void ExportExcel()
    {
        IsExportMenuOpen = false;
        // Do NOT call BuildPreviewData() here — it would overwrite the current
        // preview (which may contain imported data the user intends to export).
        // The PreviewDataTable is already up-to-date as the single source of truth.
        if (!_isImportedPreview && (_previewDirty || PreviewDataTable == null || PreviewDataTable.Rows.Count == 0))
            BuildPreviewData();

        try
        {
            var sfd = new Microsoft.Win32.SaveFileDialog
            {
                Title = "Export to Excel Worksheet",
                Filter = "Excel Worksheet (*.xlsx)|*.xlsx|All Files (*.*)|*.*",
                FileName = $"SheetLink_{_lastActiveDataTab.Replace(" ", "_")}_{DateTime.Now:yyyyMMdd_HHmm}.xlsx"
            };

            if (sfd.ShowDialog() == true)
            {
                DataTable exportTable = (PreviewDataTable ?? new DataTable()).Copy();
                var readOnlyCols = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "ElementId", "Id", "Schedule" };
                foreach (var p in SelectedParameters)
                {
                    if (p.IsReadOnly) readOnlyCols.Add(p.Name);
                }
                Services.Export.ExcelExportService.ExportToXlsx(exportTable, sfd.FileName, _lastActiveDataTab, readOnlyCols);
                ProgressPercentage = 100;
                StatusStatisticsText = $"Successfully exported {exportTable.Rows.Count} records to {System.IO.Path.GetFileName(sfd.FileName)}.";
            }
        }
        catch (Exception ex)
        {
            StatusStatisticsText = $"Export error: {ex.Message}";
        }
    }

    [RelayCommand]
    private async Task ExportGoogleSheetsAsync()
    {
        IsExportMenuOpen = false;
        // Do NOT call BuildPreviewData() here — export from current PreviewDataTable as-is.
        if (!_isImportedPreview && (_previewDirty || PreviewDataTable == null || PreviewDataTable.Rows.Count == 0))
            BuildPreviewData();

        try
        {
            var settings = Services.Settings.SettingsService.LoadSettings();
            if (string.IsNullOrWhiteSpace(settings.GoogleSpreadsheetId) || string.IsNullOrWhiteSpace(settings.GoogleCredentialsPath))
            {
                var dialog = new Views.GoogleSettingsView();
                if (System.Windows.Application.Current?.MainWindow != null)
                {
                    dialog.Owner = System.Windows.Application.Current.MainWindow;
                }
                if (dialog.ShowDialog() != true) return;
                settings = Services.Settings.SettingsService.LoadSettings();
            }

            if (string.IsNullOrWhiteSpace(settings.GoogleSpreadsheetId))
            {
                StatusStatisticsText = Services.Localization.LocalizationService.GetString("Msg_GoogleConfigMissing", "Google Spreadsheet ID is not configured.");
                return;
            }

            DataTable exportTable = (PreviewDataTable ?? new DataTable()).Copy();
            await Services.Google.GoogleSheetsService.ExportToGoogleSheetsAsync(
                settings.GoogleSpreadsheetId,
                settings.GoogleWorksheetName,
                exportTable,
                settings.GoogleCredentialsPath);

            ProgressPercentage = 100;
            StatusStatisticsText = $"Successfully exported {exportTable.Rows.Count} records to Google Sheets.";
        }
        catch (Exception ex)
        {
            StatusStatisticsText = $"Google Sheets Export Error: {ex.Message}";
            System.Windows.MessageBox.Show($"Google Sheets export failed: {ex.Message}", "Google Sheets Error", System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Error);
        }
    }

    [RelayCommand]
    private void ExportCsv()
    {
        IsExportMenuOpen = false;
        // Do NOT call BuildPreviewData() here — export from current PreviewDataTable as-is.
        if (!_isImportedPreview && (_previewDirty || PreviewDataTable == null || PreviewDataTable.Rows.Count == 0))
            BuildPreviewData();

        try
        {
            var sfd = new Microsoft.Win32.SaveFileDialog
            {
                Title = "Export to CSV",
                Filter = "CSV File (*.csv)|*.csv|All Files (*.*)|*.*",
                FileName = $"SheetLink_{_lastActiveDataTab.Replace(" ", "_")}_{DateTime.Now:yyyyMMdd_HHmm}.csv"
            };

            if (sfd.ShowDialog() == true)
            {
                DataTable exportTable = (PreviewDataTable ?? new DataTable()).Copy();
                Services.Export.ExcelExportService.ExportToCsv(exportTable, sfd.FileName);
                ProgressPercentage = 100;
                StatusStatisticsText = $"Successfully exported {exportTable.Rows.Count} records to {System.IO.Path.GetFileName(sfd.FileName)}.";
            }
        }
        catch (Exception ex)
        {
            StatusStatisticsText = $"Export error: {ex.Message}";
        }
    }

    [RelayCommand]
    private void ExportSettings()
    {
        IsExportMenuOpen = false;
        var dialog = new Views.GoogleSettingsView();
        if (System.Windows.Application.Current?.MainWindow != null)
        {
            dialog.Owner = System.Windows.Application.Current.MainWindow;
        }
        if (dialog.ShowDialog() == true)
        {
            var settings = Services.Settings.SettingsService.LoadSettings();
            StatusStatisticsText = $"Google Sheets settings updated (ID: {settings.GoogleSpreadsheetId}).";
        }
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanUpdateModel))]
    private bool _isUpdatingModel;

    public bool CanUpdateModel => !IsUpdatingModel;

    [RelayCommand]
    private void UpdateModelAsync()
    {
        if (IsUpdatingModel) return;

        if (System.Windows.Application.Current?.Dispatcher != null && !System.Windows.Application.Current.Dispatcher.CheckAccess())
        {
            System.Windows.Application.Current.Dispatcher.Invoke(UpdateModelAsync);
            return;
        }

        if (PreviewDataTable == null || PreviewDataTable.Rows.Count == 0)
        {
            StatusStatisticsText = "Preview/Edit table is empty. Nothing to update.";
            return;
        }

        IsUpdatingModel = true;

        try
        {
            // 1. Commit any active edits in the DataTable DefaultView
            try
            {
                foreach (DataRowView drv in PreviewDataTable.DefaultView)
                {
                    if (drv.IsEdit) drv.EndEdit();
                }
            }
            catch { }

            var targetDoc = RevitUiDoc?.Document ?? RevitDoc;
            if (targetDoc == null || !targetDoc.IsValidObject)
            {
                ProgressPercentage = 100;
                StatusStatisticsText = $"Preview Mode: {PreviewDataTable.Rows.Count} mock elements synchronized.";
                _importOriginalTable = PreviewDataTable.Copy();
                return;
            }

            if (targetDoc.IsReadOnly)
            {
                StatusStatisticsText = "Update Model Error: Target Revit document is read-only. Changes cannot be applied.";
                return;
            }

            // 2. Identify missing parameters and prompt user or resolve before model update
            var catalog = new Services.Revit.RevitParameterCatalog(targetDoc, SelectedParameters);
            var missingItems = Services.Revit.MissingParameterResolutionService.DetectMissingParameters(
                targetDoc,
                PreviewDataTable,
                catalog,
                SelectedParameters);

            int parametersCreatedCount = 0;
            int missingResolvedCount = 0;
            int familiesModifiedCount = 0;
            if (missingItems.Count > 0)
            {
                bool shouldResolve = true;
                bool isInteractive = System.Windows.Application.Current != null &&
                    System.Threading.Thread.CurrentThread.GetApartmentState() == System.Threading.ApartmentState.STA;

                if (isInteractive)
                {
                    try
                    {
                        var dialog = new Views.MissingParametersView(missingItems);
                        if (System.Windows.Application.Current?.MainWindow != null)
                        {
                            dialog.Owner = System.Windows.Application.Current.MainWindow;
                        }

                        bool? dialogResult = dialog.ShowDialog();
                        if (dialogResult != true)
                        {
                            StatusStatisticsText = "Update Model cancelled: missing parameters review dismissed.";
                            IsUpdatingModel = false;
                            return;
                        }

                        shouldResolve = dialog.ShouldResolveMissing;
                    }
                    catch (Exception ex)
                    {
                        // Requirement 4: Log complete exception with inner exceptions and stack trace
                        Services.Import.ImportPipelineLogger.LogError($"MissingParametersView presentation error (fallback to auto-resolve): {ex}");
                        // Requirement 3: Ensure UI resource-loading error cannot prevent parameter update workflow
                        shouldResolve = true;
                    }
                }

                if (shouldResolve)
                {
                    var eligibleItems = missingItems
                        .Where(i => i.ProposedCreationMethod != Services.Revit.ParameterCreationStrategy.Skip)
                        .ToList();

                    if (eligibleItems.Count > 0)
                    {
                        StatusStatisticsText = "Creating and binding missing parameters in Revit model...";
                        var resolutionResult = Services.Revit.MissingParameterResolutionService.ResolveAndCreateParameters(
                            targetDoc,
                            eligibleItems,
                            (curr, tot, msg) =>
                            {
                                StatusStatisticsText = msg;
                            });

                        parametersCreatedCount = resolutionResult.ParametersCreatedOrBound;
                        missingResolvedCount = resolutionResult.ResolvedItems.Count;
                        familiesModifiedCount = resolutionResult.FamiliesModified;

                        // Regenerate document so newly created parameter definitions are active on all elements
                        try { targetDoc.Regenerate(); } catch { }

                        // Invalidate parameter cache so new parameters can be read
                        Services.Revit.ParameterExtractionService.ClearCache();

                        // Register resolved parameters in SelectedParameters so UpdateModel recognizes their Revit identity
                        foreach (var resolved in resolutionResult.ResolvedItems)
                        {
                            var existingPm = SelectedParameters.FirstOrDefault(p =>
                                string.Equals(p.Name, resolved.ParameterName, StringComparison.OrdinalIgnoreCase));
                            if (existingPm != null)
                            {
                                existingPm.RevitName = resolved.ParameterName;
                                existingPm.IsReadOnly = false;
                                existingPm.IsSelected = true;
                                existingPm.IsType = resolved.IsType;
                                existingPm.IsInstance = !resolved.IsType;
                            }
                            else
                            {
                                SelectedParameters.Add(new ParameterModel
                                {
                                    Name = resolved.ParameterName,
                                    RevitName = resolved.ParameterName,
                                    IsReadOnly = false,
                                    IsSelected = true,
                                    IsType = resolved.IsType,
                                    IsInstance = !resolved.IsType,
                                    ParameterType = resolved.DataType,
                                    ParameterSource = resolved.ProposedCreationMethod == Services.Revit.ParameterCreationStrategy.FamilyParameter ? "Family" : "Project"
                                });
                            }
                        }
                    }
                }
            }

            ProgressPercentage = 0;
            StatusStatisticsText = "Starting batch parameter update...";

            var throttler = new System.Diagnostics.Stopwatch();
            throttler.Start();

            // Execute updates directly in active Revit API context against live Revit parameter values
            var result = Services.Revit.ParameterUpdateService.UpdateModel(
                targetDoc,
                PreviewDataTable,
                SelectedParameters,
                onProgress: (processed, total, status) =>
                {
                    if (throttler.ElapsedMilliseconds >= 100 || processed == total)
                    {
                        throttler.Restart();
                        int pct = total > 0 ? (int)((double)processed / total * 100) : 0;
                        ProgressPercentage = pct;
                        StatusStatisticsText = status;
                    }
                },
                uiApp: RevitUiDoc?.Application);

            result.MissingParametersDetected = missingItems.Count;
            result.MissingParametersResolved = missingResolvedCount;
            result.ParametersCreatedOrBound = parametersCreatedCount;
            result.FamiliesModified = familiesModifiedCount;

            ProgressPercentage = 100;

            // Invalidate parameter cache so all tabs reflect current model state
            Services.Revit.ParameterExtractionService.ClearCache();

            // Refresh baseline with verified values
            _importOriginalTable = PreviewDataTable.Copy();
            _isImportedPreview = true;

            // Log detailed unapplied/skipped entries for complete traceability
            foreach (var skipped in result.SkippedDetails)
            {
                Services.Import.ImportPipelineLogger.LogStage("Skipped/Unapplied", skipped);
            }

            // Log all write attempts with Row, ElementId, Parameter and verification status
            foreach (var write in result.WriteAttempts)
            {
                if (write.Verified)
                {
                    Services.Import.ImportPipelineLogger.LogStage("WriteVerified",
                        $"Row {write.RowIndex}: Element {write.ElementIdText}, Param '{write.ParameterName}', Value='{write.ActualCommittedValueText}'");
                }
                else
                {
                    Services.Import.ImportPipelineLogger.LogError(
                        $"WriteFailure: Row {write.RowIndex}, Element {write.ElementIdText}, Param '{write.ParameterName}', Intended='{write.IntendedValueText}', Actual='{write.ActualCommittedValueText}', Reason: {write.FailureReason}");
                }
            }

            // Build accurate completion report containing all Section 9 metrics
            string outcomeTitle = result.OutcomeStatus switch
            {
                Services.Revit.UpdateOutcome.UpdateSuccessful => $"Update Successful: Transaction committed and intended values verified in {result.ElapsedTime.TotalSeconds:0.##}s.",
                Services.Revit.UpdateOutcome.NoChangesRequired => $"No Changes Required: All imported values already match the Revit model in {result.ElapsedTime.TotalSeconds:0.##}s.",
                Services.Revit.UpdateOutcome.PartiallyUpdated => $"Partially Updated: Some values verified, others failed in {result.ElapsedTime.TotalSeconds:0.##}s.",
                Services.Revit.UpdateOutcome.VerificationFailed => $"Verification Failed: Writes were attempted but final model values could not be confirmed in {result.ElapsedTime.TotalSeconds:0.##}s.",
                Services.Revit.UpdateOutcome.TransactionFailed => $"Transaction Failed: Revit transaction could not commit changes in {result.ElapsedTime.TotalSeconds:0.##}s.",
                _ => $"Update Failed: No intended changes were successfully verified in {result.ElapsedTime.TotalSeconds:0.##}s."
            };

            var sb = new System.Text.StringBuilder();
            sb.Append(outcomeTitle);
            sb.Append($" | Rows: {result.TotalImportedRows}");
            sb.Append($" | Elements: {result.TotalMatchedElements}");
            sb.Append($" | Columns: {result.TotalParameterColumns}");
            sb.Append($" | Populated Cells: {result.TotalPopulatedCellsDetected}");
            sb.Append($" | Eligible Cells: {result.TotalEligibleCellsExamined}");
            sb.Append($" | Updated: {result.TotalSuccessfulParameterUpdates}");
            if (result.ExistingParametersUpdated > 0)
                sb.Append($" (Existing: {result.ExistingParametersUpdated})");
            if (result.NewParameterValuesApplied > 0)
                sb.Append($" (New: {result.NewParameterValuesApplied})");
            if (result.TotalValuesAlreadyUnchanged > 0)
                sb.Append($" | Unchanged: {result.TotalValuesAlreadyUnchanged}");
            if (result.TotalBlankCellsIgnored > 0)
                sb.Append($" | Blank Cells: {result.TotalBlankCellsIgnored}");
            if (result.TotalMissingParameters > 0)
                sb.Append($" | Missing Params: {result.TotalMissingParameters}");
            if (result.TotalUnmappedParameters > 0)
                sb.Append($" | Unmapped: {result.TotalUnmappedParameters}");
            if (result.TotalReadOnlyParameters > 0)
                sb.Append($" | Read-only: {result.TotalReadOnlyParameters}");
            if (result.TotalInvalidValues > 0)
                sb.Append($" | Invalid Values: {result.TotalInvalidValues}");
            if (result.TotalFailedCells > 0)
                sb.Append($" | Failed Cells: {result.TotalFailedCells}");
            if (result.TotalTransactionFailures > 0)
                sb.Append($" | Tx Failures: {result.TotalTransactionFailures}");
            sb.Append($" | Tx: {result.FinalTransactionStatus}.");

            if (result.Warnings.Count > 0)
            {
                sb.Append(" " + string.Join(" ", result.Warnings));
            }
            if (result.Errors.Count > 0 && result.ParametersVerified > 0)
            {
                sb.Append(" First issue: " + result.Errors[0]);
            }

            StatusStatisticsText = sb.ToString().Trim();

            // Show a diagnostic dialog only when there are FATAL errors that prevented any element
            // from being resolved at all (e.g. missing ElementId/UniqueId column, locked document).
            // Partial failures (read-only params, missing params on a specific element, unchanged
            // values) are already reported in the status bar. Requirement 9: no redundant pop-ups.
            bool hasFatalError = result.Errors.Count > 0
                && result.ElementsMatched == 0    // no elements were found in the document
                && result.ElementsProcessed > 0;  // but we did have rows to process (not empty table)

            if (hasFatalError)
            {
                string details = string.Join("\n• ", result.Errors.Take(6));
                System.Windows.MessageBox.Show(
                    $"Update Model encountered issues:\n\n• {details}\n\nVerify that the imported file was exported from this Revit document and contains valid ElementId or UniqueId columns.",
                    "SheetLink — Diagnostics",
                    System.Windows.MessageBoxButton.OK,
                    System.Windows.MessageBoxImage.Warning);
            }
        }
        catch (Exception ex)
        {
            Services.Import.ImportPipelineLogger.LogError("UpdateModelAsync fatal error", ex);
            var innermost = ex;
            while (innermost.InnerException != null)
            {
                innermost = innermost.InnerException;
            }
            StatusStatisticsText = $"Update Model Error: {innermost.Message}";
        }
        finally
        {
            IsUpdatingModel = false;
        }
    }

    [RelayCommand]
    private void ExportAsync()
    {
        if (IsPreviewTab)
        {
            UpdateModelAsync();
        }
        else
        {
            ToggleExportMenu();
        }
    }

    // Feedback, Donate, and Custom Software buttons removed from UI and ViewModel.

    #endregion

    #region Initialization & Population

    private void InitializeTabs()
    {
        Tabs.Add("Model Categories ★");
        Tabs.Add("Annotation Categories ★");
        Tabs.Add("Elements ★");
        Tabs.Add("Schedules");
        Tabs.Add("Spatial ★");
        Tabs.Add("Preview/Edit");
    }

    private void InitializeDisciplines()
    {
        var list = new[] { "<All Disciplines>", "Architecture", "Structure", "Mechanical", "Electrical", "Plumbing" };
        foreach (var d in list)
        {
            ModelDisciplines.Add(d);
            AnnotationDisciplines.Add(d);
            ElementDisciplines.Add(d);
        }
    }

    private void InitializeFilterModes()
    {
        ParameterFilterModes.Add("Instance,Type,Read-only");
        ParameterFilterModes.Add("Instance,Read-only");
        ParameterFilterModes.Add("All Parameters");
        ParameterFilterModes.Add("Instance Only");
        ParameterFilterModes.Add("Type Only");
        ParameterFilterModes.Add("Editable Only");
    }

    private void InitializeModelCategories()
    {
        if (RevitDoc != null)
        {
            var realCats = Services.Revit.CategoryProvider.GetModelCategories(RevitDoc, GetModelScopeString());
            foreach (var cat in realCats)
            {
                cat.SelectionChanged = _ => OnCategorySelectionChanged();
                ModelCategories.Add(cat);
            }
            if (ModelCategories.Any()) return;
        }

        var modelCatNames = new[]
        {
            ("Assemblies", "Structure"),
            ("Detail Groups", "Architecture"),
            ("Detail Items", "Architecture"),
            ("Duct Fittings", "Mechanical"),
            ("Duct Systems", "Mechanical"),
            ("Ducts", "Mechanical"),
            ("Fire Alarm Devices", "Electrical"),
            ("Flex Pipes", "Plumbing"),
            ("Generic Models", "Architecture"),
            ("HVAC Zones", "Mechanical"),
            ("Lines", "Architecture"),
            ("Materials", "Architecture"),
            ("Mechanical Equipment", "Mechanical"),
            ("Pipe Accessories", "Plumbing"),
            ("Pipe Fittings", "Plumbing"),
            ("Pipe Insulations", "Plumbing"),
            ("Pipes", "Plumbing"),
            ("Piping Systems", "Plumbing"),
            ("Plumbing Fixtures", "Plumbing"),
            ("Air Terminals", "Mechanical"),
            ("Cable Trays", "Electrical"),
            ("Ceilings", "Architecture"),
            ("Columns", "Structure"),
            ("Conduits", "Electrical"),
            ("Curtain Panels", "Architecture"),
            ("Doors", "Architecture"),
            ("Electrical Equipment", "Electrical"),
            ("Electrical Fixtures", "Electrical"),
            ("Floors", "Architecture"),
            ("Lighting Fixtures", "Electrical"),
            ("Railings", "Architecture"),
            ("Roofs", "Architecture"),
            ("Rooms", "Architecture"),
            ("Stairs", "Architecture"),
            ("Structural Framing", "Structure"),
            ("Walls", "Architecture"),
            ("Windows", "Architecture")
        };

        foreach (var (name, disc) in modelCatNames)
        {
            ModelCategories.Add(new CategoryModel
            {
                Name = name,
                Discipline = disc,
                IsSelected = false,
                SelectionChanged = _ => OnCategorySelectionChanged()
            });
        }
    }

    private void InitializeAnnotationCategories()
    {
        if (RevitDoc != null)
        {
            var realAnnos = Services.Revit.CategoryProvider.GetAnnotationCategories(RevitDoc, GetAnnotationScopeString());
            foreach (var anno in realAnnos)
            {
                anno.SelectionChanged = _ => OnAnnotationCategorySelectionChanged();
                AnnotationCategories.Add(anno);
            }
            if (AnnotationCategories.Any()) return;
        }

        var annoCatNames = new[]
        {
            ("Dimensions", "Architecture"),
            ("Elevations", "Architecture"),
            ("Generic Annotations", "Architecture"),
            ("Grids", "Architecture"),
            ("Levels", "Architecture"),
            ("Mechanical Equipment Tags", "Mechanical"),
            ("Pipe Tags", "Plumbing"),
            ("Plumbing Fixture Tags", "Plumbing"),
            ("Revision Cloud Tags", "Architecture"),
            ("Revision Clouds", "Architecture"),
            ("Room Tags", "Architecture"),
            ("Schedule Graphics", "Architecture"),
            ("Scope Boxes", "Architecture"),
            ("Section Boxes", "Architecture"),
            ("Spot Slopes", "Architecture"),
            ("Text Notes", "Architecture"),
            ("Title Blocks", "Architecture"),
            ("Viewports", "Architecture"),
            ("Door Tags", "Architecture"),
            ("Window Tags", "Architecture"),
            ("Wall Tags", "Architecture")
        };

        foreach (var (name, disc) in annoCatNames)
        {
            AnnotationCategories.Add(new CategoryModel
            {
                Name = name,
                Discipline = disc,
                IsSelected = false,
                SelectionChanged = _ => OnAnnotationCategorySelectionChanged()
            });
        }
    }

    private void InitializeElementCategories()
    {
        ElementCategories.Clear();
        if (RevitDoc != null)
        {
            var realCats = Services.Revit.CategoryProvider.GetModelCategories(RevitDoc, "Whole Model");
            foreach (var c in realCats)
            {
                if (!ElementCategories.Any(x => x.Name == c.Name))
                    ElementCategories.Add(c);
            }
            if (ElementCategories.Any())
            {
                SelectedElementCategory = ElementCategories.FirstOrDefault()?.Name ?? "Walls";
                PopulateElementsForCategory(SelectedElementCategory);
                return;
            }
        }

        var sampleCats = new[]
        {
            ("Ducts", "Mechanical"),
            ("Duct Fittings", "Mechanical"),
            ("Duct Systems", "Mechanical"),
            ("Air Terminals", "Mechanical"),
            ("Mechanical Equipment", "Mechanical"),
            ("Pipes", "Plumbing"),
            ("Pipe Fittings", "Plumbing"),
            ("Pipe Accessories", "Plumbing"),
            ("Plumbing Fixtures", "Plumbing"),
            ("Electrical Equipment", "Electrical"),
            ("Electrical Fixtures", "Electrical"),
            ("Lighting Fixtures", "Electrical"),
            ("Cable Trays", "Electrical"),
            ("Conduits", "Electrical"),
            ("Columns", "Structure"),
            ("Structural Framing", "Structure"),
            ("Structural Foundations", "Structure"),
            ("Walls", "Architecture"),
            ("Doors", "Architecture"),
            ("Windows", "Architecture"),
            ("Floors", "Architecture"),
            ("Ceilings", "Architecture"),
            ("Roofs", "Architecture"),
            ("Rooms", "Architecture"),
            ("Furniture", "Architecture"),
            ("Generic Models", "Architecture")
        };
        foreach (var (name, disc) in sampleCats)
        {
            ElementCategories.Add(new CategoryModel
            {
                Name = name,
                Discipline = disc,
                IsSelected = false
            });
        }

        SelectedElementCategory = "Ducts";
        PopulateElementsForCategory("Ducts");
    }

    private void PopulateElementsForCategory(string category)
    {
        if (RevitDoc != null)
        {
            var realElements = Services.Revit.ElementProvider.GetElements(RevitDoc, RevitUiDoc, category, GetElementsScopeString());
            foreach (var elem in realElements)
            {
                elem.SelectionChanged = _ => OnElementSelectionChanged();
            }
            ElementsList.ReplaceRange(realElements);
            return;
        }

        var sampleElements = new List<ElementItemModel>();
        for (int i = 1; i <= 12; i++)
        {
            sampleElements.Add(new ElementItemModel
            {
                Id = (104800 + i).ToString(),
                Category = category,
                Name = $"{category} - Instance {i:D2}",
                FamilyAndType = $"{category} Standard Type",
                IsSelected = false,
                SelectionChanged = _ => OnElementSelectionChanged()
            });
        }
        ElementsList.ReplaceRange(sampleElements);
    }

    private void InitializeSpatialData()
    {
        SpatialCategories.Add("Rooms");
        SpatialCategories.Add("Spaces");
        SpatialCategories.Add("Areas");
        SpatialCategories.Add("Zones");

        PopulateSpatialItems("Rooms");
    }

    private void PopulateSpatialItems(string category)
    {
        if (RevitDoc != null)
        {
            var realSpatial = Services.Revit.SpatialProvider.GetSpatialElements(RevitDoc, category, "Whole Model");
            foreach (var r in realSpatial)
            {
                r.SelectionChanged = _ => OnSpatialSelectionChanged();
            }
            SpatialRoomsList.ReplaceRange(realSpatial);
            return;
        }

        var sampleRooms = new[]
        {
            ("101", "Living Room"),
            ("102", "Kitchen"),
            ("103", "Master Bedroom"),
            ("104", "Bathroom"),
            ("105", "Corridor"),
            ("106", "Office"),
            ("107", "Conference Room"),
            ("108", "Server Room"),
            ("109", "Storage"),
            ("110", "Balcony")
        };

        var samples = new List<RoomItemModel>();
        for (int i = 0; i < sampleRooms.Length; i++)
        {
            var (num, name) = sampleRooms[i];
            samples.Add(new RoomItemModel
            {
                Id = (50200 + i).ToString(),
                Number = num,
                Name = $"{category.TrimEnd('s')} - {name}",
                IsSelected = false,
                SelectionChanged = _ => OnSpatialSelectionChanged()
            });
        }
        SpatialRoomsList.ReplaceRange(samples);
    }

    private void InitializeSampleSchedules()
    {
        // Kept for compatibility — delegated to light version
        InitializeSchedulesLight();
    }

    private void InitializeSchedulesLight()
    {
        AllSchedules.Clear();

        if (RevitDoc != null)
        {
            // RevitDoc != null: Load schedules only from current Revit document
            string scope = SchedulesScopeIsActiveView ? "Active View" : "Whole Model";
            LoadSchedulesFromRevit(scope);
            return;
        }

        // RevitDoc == null: Sample schedules are allowed only for design mode
        var sampleList = new List<(string Name, string Category)>
        {
            ("CEILING FINISH SCHEDULE - FIRST FLOOR", "Ceilings"),
            ("CEILING FINISH SCHEDULE - GROUND FLOOR", "Ceilings"),
            ("Ceiling Schedule", "Ceilings"),
            ("DOOR SCHEDULE - FIRST FLOOR", "Doors"),
            ("DOOR SCHEDULE - FIRST FLOOR_BOQ", "Doors"),
            ("DOOR SCHEDULE - FIRST FLOOR_PERMIT", "Doors"),
            ("DOOR SCHEDULE - GROUND FLOOR", "Doors"),
            ("FLOOR FINISH SCHEDULE - FIRST FLOOR", "Floors"),
            ("Floor Schedule", "Floors"),
            ("Floor Schedule 2", "Floors"),
            ("ROOM FINISH SCHEDULE", "Rooms"),
            ("ROOM SCHEDULE - ALL LEVELS", "Rooms"),
            ("WALL FINISH SCHEDULE", "Walls"),
            ("WINDOW SCHEDULE - FIRST FLOOR", "Windows"),
            ("WINDOW SCHEDULE - GROUND FLOOR", "Windows")
        };

        foreach (var item in sampleList)
        {
            AllSchedules.Add(new ScheduleModel
            {
                Name = item.Name,
                Category = item.Category,
                IsSelected = false,
                SelectionChanged = _ => OnScheduleSelectionChanged()
            });
        }
    }

    /// <summary>
    ///     Load actual schedules from Revit.
    ///     Whenever RevitDoc != null, only real ViewSchedule elements from the current model are loaded.
    /// </summary>
    private void LoadSchedulesFromRevit(string scope = "Whole Model")
    {
        if (RevitDoc == null) return;

        // 1. Preserve currently-checked schedule IDs / names so we can restore selection only if the schedule still exists
        var previouslySelectedIds = AllSchedules
            .Where(s => s.IsSelected && !string.IsNullOrEmpty(s.Id))
            .Select(s => s.Id)
            .ToHashSet();
        var previouslySelectedNames = AllSchedules
            .Where(s => s.IsSelected && !string.IsNullOrEmpty(s.Name))
            .Select(s => s.Name)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        // 3. Query actual ViewSchedule elements from current Revit document
        var realSchedules = Services.Revit.ScheduleProvider.GetSchedules(RevitDoc, scope);
        if (realSchedules == null || !realSchedules.Any())
        {
            AllSchedules.Clear();
            FilteredSchedules?.Refresh();
            UpdateScheduleSelectedParameters();
            UpdateAllCounts();
            return;
        }

        // 4. Populate AllSchedules strictly from real ViewSchedule objects
        foreach (var s in realSchedules)
        {
            bool wasSelected = (!string.IsNullOrEmpty(s.Id) && previouslySelectedIds.Contains(s.Id))
                               || (!string.IsNullOrEmpty(s.Name) && previouslySelectedNames.Contains(s.Name));
            s.IsSelected = wasSelected;
            s.SelectionChanged = _ => OnScheduleSelectionChanged();
        }
        AllSchedules.ReplaceRange(realSchedules);

        // 5. Verification: AllSchedules.Count must strictly match eligible ViewSchedule count
        System.Diagnostics.Debug.Assert(AllSchedules.Count == realSchedules.Count,
            $"Schedule count mismatch: AllSchedules has {AllSchedules.Count}, realSchedules has {realSchedules.Count}");

        FilteredSchedules?.Refresh();
        UpdateScheduleSelectedParameters();
        UpdateAllCounts();
    }

    // ── Fast Startup Variants ──────────────────────────────────────────────

    private void InitializeModelCategoriesLight()
    {
        if (RevitDoc != null)
        {
            // Use light provider (no element count queries) for fast startup
            var realCats = Services.Revit.CategoryProvider.GetModelCategoriesLight(RevitDoc);
            foreach (var cat in realCats)
                cat.SelectionChanged = _ => OnCategorySelectionChanged();
            ModelCategories.AddRange(realCats); // single Reset notification
            if (ModelCategories.Any()) return;
        }
        // Design-mode fallback
        InitializeModelCategories();
    }

    private void InitializeAnnotationCategoriesLight()
    {
        if (RevitDoc != null)
        {
            var realAnnos = Services.Revit.CategoryProvider.GetAnnotationCategoriesLight(RevitDoc);
            foreach (var anno in realAnnos)
                anno.SelectionChanged = _ => OnAnnotationCategorySelectionChanged();
            AnnotationCategories.AddRange(realAnnos); // single Reset notification
            if (AnnotationCategories.Any()) return;
        }
        InitializeAnnotationCategories();
    }

    private void InitializeElementCategoriesLight()
    {
        ElementCategories.Clear();
        if (RevitDoc != null)
        {
            // Build category list without querying elements yet (reuse the cached light list)
            var realCats = Services.Revit.CategoryProvider.GetModelCategoriesLight(RevitDoc);
            ElementCategories.AddRange(realCats); // single Reset notification
            if (ElementCategories.Any())
            {
                SelectedElementCategory = ElementCategories.FirstOrDefault()?.Name ?? "Walls";
                // Do NOT call PopulateElementsForCategory here — deferred to LoadRevitData()
                return;
            }
        }
        // Design-mode fallback
        InitializeElementCategories();
    }

    private void InitializeSpatialDataLight()
    {
        SpatialCategories.Add("Rooms");
        SpatialCategories.Add("Spaces");
        SpatialCategories.Add("Areas");
        SpatialCategories.Add("Zones");
        // Do NOT call PopulateSpatialItems here — deferred to LoadRevitData()
    }

    // ── Refresh helpers called by LoadRevitData() ──────────────────────────

    private void RefreshModelCategories()
    {
        if (RevitDoc == null) return;
        // Preserve current selections
        var selectedNames = ModelCategories.Where(c => c.IsSelected).Select(c => c.Name).ToHashSet();

        var realCats = Services.Revit.CategoryProvider.GetModelCategories(RevitDoc, GetModelScopeString());
        foreach (var cat in realCats)
        {
            cat.IsSelected = selectedNames.Contains(cat.Name);
            cat.SelectionChanged = _ => OnCategorySelectionChanged();
        }
        ModelCategories.ReplaceRange(realCats); // single Reset notification
        FilteredModelCategories?.Refresh();
    }

    private void RefreshAnnotationCategories()
    {
        if (RevitDoc == null) return;
        var selectedNames = AnnotationCategories.Where(c => c.IsSelected).Select(c => c.Name).ToHashSet();

        var realAnnos = Services.Revit.CategoryProvider.GetAnnotationCategories(RevitDoc, GetAnnotationScopeString());
        foreach (var anno in realAnnos)
        {
            anno.IsSelected = selectedNames.Contains(anno.Name);
            anno.SelectionChanged = _ => OnAnnotationCategorySelectionChanged();
        }
        AnnotationCategories.ReplaceRange(realAnnos); // single Reset notification
        FilteredAnnotationCategories?.Refresh();
    }

    private string GetModelScopeString() =>
        ModelScopeIsActiveView ? "Active View" : (ModelScopeIsCurrentSelection ? "Current Selection" : "Whole Model");

    private string GetAnnotationScopeString() =>
        AnnotationScopeIsActiveView ? "Active View" : (AnnotationScopeIsCurrentSelection ? "Current Selection" : "Whole Model");

    private string GetElementsScopeString() =>
        ElementsScopeIsActiveView ? "Active View" : (ElementsScopeIsCurrentSelection ? "Current Selection" : "Whole Model");

    private void InitializeParametersPool()
    {
        SelectedParameters.Clear();
        UpdateParametersForActiveTab();
    }

    private void SetupFiltering()
    {
        FilteredModelCategories = CollectionViewSource.GetDefaultView(ModelCategories);
        FilteredModelCategories.Filter = FilterModelCategoryItem;

        FilteredAnnotationCategories = CollectionViewSource.GetDefaultView(AnnotationCategories);
        FilteredAnnotationCategories.Filter = FilterAnnotationCategoryItem;

        FilteredElementCategories = CollectionViewSource.GetDefaultView(ElementCategories);
        FilteredElementCategories.Filter = FilterElementCategoryItem;

        FilteredElementsList = CollectionViewSource.GetDefaultView(ElementsList);
        FilteredElementsList.Filter = FilterElementItem;

        FilteredSpatialRoomsList = CollectionViewSource.GetDefaultView(SpatialRoomsList);
        FilteredSpatialRoomsList.Filter = FilterSpatialRoomItem;

        FilteredSchedules = CollectionViewSource.GetDefaultView(AllSchedules);
        FilteredSchedules.Filter = FilterScheduleItem;

        FilteredAvailableParameters = CollectionViewSource.GetDefaultView(AvailableParameters);
        FilteredAvailableParameters.Filter = FilterAvailableParamItem;

        FilteredSelectedParameters = CollectionViewSource.GetDefaultView(SelectedParameters);
        FilteredSelectedParameters.Filter = FilterSelectedParamItem;
    }

    private bool FilterElementCategoryItem(object obj)
    {
        if (obj is not CategoryModel cat) return false;
        if (!string.Equals(SelectedElementDiscipline, "<All Disciplines>", StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(cat.Discipline, SelectedElementDiscipline, StringComparison.OrdinalIgnoreCase)) return false;
        if (!string.IsNullOrWhiteSpace(SearchElementCategoryText) &&
            cat.Name.IndexOf(SearchElementCategoryText, StringComparison.OrdinalIgnoreCase) < 0) return false;
        return true;
    }

    private bool FilterModelCategoryItem(object obj)
    {
        if (obj is not CategoryModel cat) return false;
        if (HideUncheckedModelCategories && !cat.IsSelected) return false;
        if (!string.Equals(SelectedModelDiscipline, "<All Disciplines>", StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(cat.Discipline, SelectedModelDiscipline, StringComparison.OrdinalIgnoreCase)) return false;
        if (!string.IsNullOrWhiteSpace(SearchModelCategoryText) &&
            cat.Name.IndexOf(SearchModelCategoryText, StringComparison.OrdinalIgnoreCase) < 0) return false;
        return true;
    }

    private bool FilterAnnotationCategoryItem(object obj)
    {
        if (obj is not CategoryModel cat) return false;
        if (HideUncheckedAnnotationCategories && !cat.IsSelected) return false;
        if (!string.Equals(SelectedAnnotationDiscipline, "<All Disciplines>", StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(cat.Discipline, SelectedAnnotationDiscipline, StringComparison.OrdinalIgnoreCase)) return false;
        if (!string.IsNullOrWhiteSpace(SearchAnnotationCategoryText) &&
            cat.Name.IndexOf(SearchAnnotationCategoryText, StringComparison.OrdinalIgnoreCase) < 0) return false;
        return true;
    }

    private bool FilterElementItem(object obj)
    {
        if (obj is not ElementItemModel el) return false;
        if (HideUncheckedElements && !el.IsSelected) return false;
        if (!string.IsNullOrWhiteSpace(SearchElementText) &&
            el.Name.IndexOf(SearchElementText, StringComparison.OrdinalIgnoreCase) < 0) return false;
        return true;
    }

    private bool FilterSpatialRoomItem(object obj)
    {
        if (obj is not RoomItemModel room) return false;
        if (HideUncheckedSpatialRooms && !room.IsSelected) return false;
        if (!string.IsNullOrWhiteSpace(SearchSpatialRoomText))
        {
            bool matchNum = room.Number.IndexOf(SearchSpatialRoomText, StringComparison.OrdinalIgnoreCase) >= 0;
            bool matchName = room.Name.IndexOf(SearchSpatialRoomText, StringComparison.OrdinalIgnoreCase) >= 0;
            if (!matchNum && !matchName) return false;
        }
        return true;
    }

    private bool FilterScheduleItem(object obj)
    {
        if (obj is not ScheduleModel schedule) return false;
        if (HideUncheckedSchedules && !schedule.IsSelected) return false;
        if (!string.IsNullOrWhiteSpace(SearchScheduleText) &&
            schedule.Name.IndexOf(SearchScheduleText, StringComparison.OrdinalIgnoreCase) < 0) return false;
        return true;
    }

    private bool FilterAvailableParamItem(object obj)
    {
        if (obj is not ParameterModel param) return false;
        if (IsSpatialTab && param.IsType) return false; // Spatial only has Instance and Read-only
        if (AvailableParamFilterMode == "Instance Only" && !param.IsInstance) return false;
        if (AvailableParamFilterMode == "Type Only" && !param.IsType) return false;
        if (AvailableParamFilterMode == "Editable Only" && param.IsReadOnly) return false;
        if (!string.IsNullOrWhiteSpace(AvailableParamSearchText) &&
            param.Name.IndexOf(AvailableParamSearchText, StringComparison.OrdinalIgnoreCase) < 0) return false;
        return true;
    }

    private bool FilterSelectedParamItem(object obj)
    {
        if (obj is not ParameterModel param) return false;
        if (IsSpatialTab && param.IsType) return false;
        if (SelectedParamFilterMode == "Instance Only" && !param.IsInstance) return false;
        if (SelectedParamFilterMode == "Type Only" && !param.IsType) return false;
        if (SelectedParamFilterMode == "Editable Only" && param.IsReadOnly) return false;
        if (!string.IsNullOrWhiteSpace(SelectedParamSearchText) &&
            param.Name.IndexOf(SelectedParamSearchText, StringComparison.OrdinalIgnoreCase) < 0) return false;
        return true;
    }

    private void OnCategorySelectionChanged()
    {
        // Skip per-item work during a bulk Select All/None operation.
        // The SelectAll handler calls UpdateParametersForActiveTab() once when done.
        if (_isBulkUpdatingSelection) return;
        _previewDirty = true;
        // Debounce: coalesce rapid consecutive clicks into one Revit API call.
        ScheduleParametersRefresh(andPreview: IsPreviewTab);
    }

    private void OnAnnotationCategorySelectionChanged()
    {
        if (_isBulkUpdatingSelection) return;
        _previewDirty = true;
        ScheduleParametersRefresh(andPreview: IsPreviewTab);
    }

    private void OnElementSelectionChanged()
    {
        if (_isBulkUpdatingSelection) return;
        _previewDirty = true;
        // Element selection only affects the preview, not the parameter list.
        if (IsPreviewTab) SchedulePreviewRefresh();
        // Sync the Select All tri-state checkbox whenever a single element is toggled
        ScheduleCountsRefresh();
    }

    private void OnSpatialSelectionChanged()
    {
        if (_isBulkUpdatingSelection) return;
        _previewDirty = true;
        if (IsPreviewTab) SchedulePreviewRefresh();
    }

    private void OnScheduleSelectionChanged()
    {
        if (_isBulkUpdatingSelection) return;
        _previewDirty = true;
        // Schedules: parameters come directly from schedule fields → need full refresh.
        ScheduleParametersRefresh(andPreview: IsPreviewTab);
    }

    private void UpdateParametersForActiveTab()
    {
        List<ParameterModel> sourceParams;

        if (IsModelCategoriesTab)
        {
            var selectedCats = ModelCategories.Where(c => c.IsSelected).Select(c => c.Name).ToList();
            if (RevitDoc != null && selectedCats.Any())
            {
                sourceParams = Services.Revit.ParameterExtractionService.ExtractParametersFromCategories(RevitDoc, selectedCats, GetModelScopeString());
            }
            else
            {
                sourceParams = Services.Revit.ParameterService.GetParametersForModelCategories(selectedCats);
            }
        }
        else if (IsAnnotationCategoriesTab)
        {
            var selectedAnnos = AnnotationCategories.Where(c => c.IsSelected).Select(c => c.Name).ToList();
            if (RevitDoc != null && selectedAnnos.Any())
            {
                sourceParams = Services.Revit.ParameterExtractionService.ExtractParametersFromAnnotationCategories(
                    RevitDoc, selectedAnnos, GetAnnotationScopeString(), RevitUiDoc);
            }
            else
            {
                sourceParams = Services.Revit.ParameterService.GetParametersForAnnotationCategories(selectedAnnos);
            }
        }
        else if (IsElementsTab)
        {
            if (RevitDoc != null && !string.IsNullOrWhiteSpace(SelectedElementCategory))
            {
                // Use the complete category-based extraction instead of enumerating all loaded elements,
                // so we capture bindings, all types, and all instance params without a .Take(25) cap.
                sourceParams = Services.Revit.ParameterExtractionService.ExtractParametersFromCategories(
                    RevitDoc, new[] { SelectedElementCategory }, GetElementsScopeString());
            }
            else
            {
                sourceParams = Services.Revit.ParameterService.GetParametersForElementCategory(SelectedElementCategory);
            }
        }
        else if (IsSchedulesTab)
        {
            // Schedules tab does NOT use Available Parameters.
            // Instead, actual visible schedule fields are placed directly into SelectedParameters.
            UpdateScheduleSelectedParameters();
            FilteredAvailableParameters?.Refresh();
            FilteredSelectedParameters?.Refresh();
            return;
        }
        else if (IsSpatialTab)
        {
            if (RevitDoc != null)
            {
                sourceParams = Services.Revit.ParameterExtractionService.ExtractParametersForSpatial(
                    RevitDoc, SelectedSpatialCategory, "Whole Model");
            }
            else
            {
                sourceParams = Services.Revit.ParameterService.GetParametersForSpatial(SelectedSpatialCategory);
            }
        }
        else
        {
            return;
        }

        var toAdd = new List<ParameterModel>();
        foreach (var p in sourceParams)
        {
            if (IsSpatialTab && p.IsType) continue; // Spatial strictly instance/readonly
            if (!SelectedParameters.Any(sp => sp.Name.Equals(p.Name, StringComparison.OrdinalIgnoreCase)))
            {
                toAdd.Add(p);
            }
        }
        AvailableParameters.ReplaceRange(toAdd);

        FilteredAvailableParameters?.Refresh();
        FilteredSelectedParameters?.Refresh();
    }

    private void UpdateAllCounts()
    {
        if (IsClosing) return;

        if (IsModelCategoriesTab)
        {
            int selectedCats = ModelCategories.Count(c => c.IsSelected);
            int availParams = AvailableParameters.Count;
            int selParams = SelectedParameters.Count;
            StatusStatisticsText = $"Model categories selected {selectedCats} | parameters found {availParams} | parameters selected {selParams}";
        }
        else if (IsAnnotationCategoriesTab)
        {
            int selectedAnno = AnnotationCategories.Count(c => c.IsSelected);
            int availParams = AvailableParameters.Count;
            int selParams = SelectedParameters.Count;
            StatusStatisticsText = $"Annotation categories selected {selectedAnno} | parameters found {availParams} | parameters selected {selParams}";
        }
        else if (IsElementsTab)
        {
            int selectedEls = ElementsList.Count(e => e.IsSelected);
            int totalEls = FilteredElementsList?.Cast<ElementItemModel>().Count() ?? ElementsList.Count;
            int availParams = AvailableParameters.Count;
            int selParams = SelectedParameters.Count;
            StatusStatisticsText = $"Elements selected {selectedEls} | parameters found {availParams} | parameters selected {selParams}";

            // Sync the Select All tri-state checkbox with current filtered selection state
            _isUpdatingSelectAllElements = true;
            try
            {
                if (totalEls == 0) IsSelectAllElements = false;
                else if (selectedEls >= totalEls) IsSelectAllElements = true;
                else if (selectedEls == 0) IsSelectAllElements = false;
                else IsSelectAllElements = null; // indeterminate
            }
            finally
            {
                _isUpdatingSelectAllElements = false;
            }
        }
        else if (IsSpatialTab)
        {
            int selectedRooms = SpatialRoomsList.Count(r => r.IsSelected);
            int availParams = AvailableParameters.Count;
            int selParams = SelectedParameters.Count;
            StatusStatisticsText = $"Total number of selected rooms {selectedRooms} | parameters found {availParams} | parameters selected {selParams}";
        }
        else if (IsSchedulesTab)
        {
            int selectedScheds = AllSchedules.Count(s => s.IsSelected);
            int selParams = SelectedParameters.Count;
            StatusStatisticsText = $"Total number of selected schedules {selectedScheds} | parameters selected {selParams}";

            var filtered = FilteredSchedules?.Cast<ScheduleModel>().ToList() ?? new List<ScheduleModel>();
            int total = filtered.Count;
            int selected = filtered.Count(s => s.IsSelected);
            _isUpdatingSelectAllSchedules = true;
            try
            {
                if (total == 0) IsSelectAllSchedules = false;
                else if (selected == total) IsSelectAllSchedules = true;
                else if (selected == 0) IsSelectAllSchedules = false;
                else IsSelectAllSchedules = null;
            }
            finally
            {
                _isUpdatingSelectAllSchedules = false;
            }
        }
        else
        {
            StatusStatisticsText = "Ready";
        }
    }

    private void UpdateScheduleSelectedParameters()
    {
        var checkedSchedules = AllSchedules.Where(s => s.IsSelected).ToList();
        if (!checkedSchedules.Any())
        {
            SelectedParameters.Clear();
            AvailableParameters.Clear();
            return;
        }

        var combinedParams = new List<ParameterModel>();

        if (RevitDoc != null)
        {
            // Real Revit document: NEVER use generic parameters; read actual ScheduleFields only
            foreach (var sched in checkedSchedules)
            {
                Element? schedElem = TryGetElement(RevitDoc, sched.Id);
                if (schedElem is Autodesk.Revit.DB.ViewSchedule vs)
                {
                    var fields = Services.Revit.ScheduleProvider.GetScheduleFields(vs, RevitDoc);
                    foreach (var f in fields)
                    {
                        if (!combinedParams.Any(p => p.Name.Equals(f.Name, StringComparison.OrdinalIgnoreCase)))
                        {
                            combinedParams.Add(f);
                        }
                    }
                }
            }
        }
        else
        {
            // Genuine design-mode fallback (only when RevitDoc == null)
            foreach (var sched in checkedSchedules)
            {
                var fields = GetDesignModeScheduleFields(sched.Name, sched.Category);
                foreach (var f in fields)
                {
                    if (!combinedParams.Any(p => p.Name.Equals(f.Name, StringComparison.OrdinalIgnoreCase)))
                    {
                        combinedParams.Add(f);
                    }
                }
            }
        }

        SelectedParameters.Clear();
        foreach (var p in combinedParams)
        {
            SelectedParameters.Add(p);
        }

        AvailableParameters.Clear();
    }

    private List<ParameterModel> GetDesignModeScheduleFields(string scheduleName, string category)
    {
        return Services.Revit.ParameterService.GetParametersForSchedule(scheduleName, category);
    }

    #endregion
}
