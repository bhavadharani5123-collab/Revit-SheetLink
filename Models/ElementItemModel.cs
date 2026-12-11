using System;
using CommunityToolkit.Mvvm.ComponentModel;

namespace SheetLink.Models;

public partial class ElementItemModel : ObservableObject
{
    [ObservableProperty]
    private string _id = string.Empty;

    [ObservableProperty]
    private string _name = string.Empty;

    [ObservableProperty]
    private string _category = string.Empty;

    [ObservableProperty]
    private string _familyAndType = string.Empty;

    [ObservableProperty]
    private bool _isSelected;

    public string DisplayName =>
        !string.IsNullOrWhiteSpace(FamilyAndType) ? $"{Id} - {FamilyAndType}" :
        (!string.IsNullOrWhiteSpace(Name) ? $"{Id} - {Name}" : Id);

    public Action<ElementItemModel>? SelectionChanged { get; set; }

    partial void OnIsSelectedChanged(bool value)
    {
        SelectionChanged?.Invoke(this);
    }
}
