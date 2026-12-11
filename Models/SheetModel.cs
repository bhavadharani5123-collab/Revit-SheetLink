using System;
using CommunityToolkit.Mvvm.ComponentModel;

namespace SheetLink.Models;

public partial class SheetModel : ObservableObject
{
    [ObservableProperty]
    private string _sheetNumber = string.Empty;

    [ObservableProperty]
    private string _sheetName = string.Empty;

    [ObservableProperty]
    private bool _isSelected;
}
