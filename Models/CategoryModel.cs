using System;
using Autodesk.Revit.DB;
using CommunityToolkit.Mvvm.ComponentModel;

namespace SheetLink.Models;

public partial class CategoryModel : ObservableObject
{
    [ObservableProperty]
    private string _name = string.Empty;

    [ObservableProperty]
    private string _discipline = "<All Disciplines>";

    [ObservableProperty]
    private bool _isSelected;

    [ObservableProperty]
    private int _elementCount;

    public ElementId? CategoryId { get; set; }

    public BuiltInCategory BuiltInCategory { get; set; } = BuiltInCategory.INVALID;

    public Action<CategoryModel>? SelectionChanged { get; set; }

    partial void OnIsSelectedChanged(bool value)
    {
        SelectionChanged?.Invoke(this);
    }
}
