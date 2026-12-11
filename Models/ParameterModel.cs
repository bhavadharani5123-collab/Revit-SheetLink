using System;
using Autodesk.Revit.DB;
using CommunityToolkit.Mvvm.ComponentModel;

namespace SheetLink.Models;

public partial class ParameterModel : ObservableObject
{
    [ObservableProperty]
    private bool _isSelected;

    [ObservableProperty]
    private string _name = string.Empty;

    /// <summary>
    ///     Actual Revit parameter definition name when it differs from the spreadsheet/schedule heading.
    /// </summary>
    public string? RevitName { get; set; }

    [ObservableProperty]
    private string _parameterType = "Text";

    [ObservableProperty]
    private bool _isInstance = true;

    [ObservableProperty]
    private bool _isType;

    [ObservableProperty]
    private bool _isReadOnly;

    [ObservableProperty]
    private string _category = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasParameterSource))]
    [NotifyPropertyChangedFor(nameof(SourceBadgeBackground))]
    [NotifyPropertyChangedFor(nameof(SourceBadgeForeground))]
    private string _parameterSource = string.Empty;

    public ElementId? ParameterElementId { get; set; }

    public BuiltInParameter BuiltInParam { get; set; } = BuiltInParameter.INVALID;

    public Guid? SharedParameterGuid { get; set; }

    public bool IsSharedParameter { get; set; }

    public StorageType StorageType { get; set; } = StorageType.None;

    public string? SpecTypeId { get; set; }

    public ParameterModel Clone()
    {
        return new ParameterModel
        {
            Name = Name,
            RevitName = RevitName,
            ParameterType = ParameterType,
            IsInstance = IsInstance,
            IsType = IsType,
            IsReadOnly = IsReadOnly,
            Category = Category,
            ParameterSource = ParameterSource,
            ParameterElementId = ParameterElementId,
            BuiltInParam = BuiltInParam,
            SharedParameterGuid = SharedParameterGuid,
            IsSharedParameter = IsSharedParameter,
            StorageType = StorageType,
            SpecTypeId = SpecTypeId,
            IsSelected = IsSelected
        };
    }

    public bool HasParameterSource => !string.IsNullOrWhiteSpace(ParameterSource);

    public string SourceBadgeBackground => ParameterSource switch
    {
        "Built-in" => "#E3F2FD",
        "Shared" => "#EDE7F6",
        "Project" => "#E0F2F1",
        "Family" => "#FFF3E0",
        "Global" => "#FFF8E1",
        "Formula" => "#ECEFF1",
        "Count" => "#ECEFF1",
        "Percentage" => "#ECEFF1",
        _ => "#F5F5F5"
    };

    public string SourceBadgeForeground => ParameterSource switch
    {
        "Built-in" => "#1565C0",
        "Shared" => "#5E35B1",
        "Project" => "#00695C",
        "Family" => "#E65100",
        "Global" => "#FF8F00",
        "Formula" => "#455A64",
        "Count" => "#455A64",
        "Percentage" => "#455A64",
        _ => "#616161"
    };

    public string KindLabel => IsReadOnly ? "Read-only" : (IsType ? "Type" : "Instance");
    public string BadgeBackground => IsReadOnly ? "#FFEBEE" : (IsType ? "#FFF9C4" : "#E8F5E9");
    public string BadgeForeground => IsReadOnly ? "#C62828" : (IsType ? "#F57F17" : "#2E7D32");
    public bool HasDot => IsReadOnly;

    public Action<ParameterModel>? SelectionChanged { get; set; }

    partial void OnIsSelectedChanged(bool value)
    {
        SelectionChanged?.Invoke(this);
    }
}
