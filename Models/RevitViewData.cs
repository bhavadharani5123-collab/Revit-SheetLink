using System;
using System.Collections.Generic;
using CommunityToolkit.Mvvm.ComponentModel;

namespace SheetLink.Models;

public partial class RevitViewData : ObservableObject
{
    [ObservableProperty]
    private string _viewName = string.Empty;

    [ObservableProperty]
    private string _viewType = string.Empty;

    [ObservableProperty]
    private bool _isSelected;
}
