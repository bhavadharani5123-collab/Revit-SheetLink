using System;
using CommunityToolkit.Mvvm.ComponentModel;

namespace SheetLink.Models;

public partial class ScheduleModel : ObservableObject
{
    [ObservableProperty]
    private bool _isSelected;

    [ObservableProperty]
    private string _name = string.Empty;

    [ObservableProperty]
    private string _category = "all";

    [ObservableProperty]
    private int _elementCount;

    [ObservableProperty]
    private string _id = string.Empty;

    public Action<ScheduleModel>? SelectionChanged { get; set; }

    partial void OnIsSelectedChanged(bool value)
    {
        SelectionChanged?.Invoke(this);
    }
}
