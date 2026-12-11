using System;
using CommunityToolkit.Mvvm.ComponentModel;

namespace SheetLink.Models;

public partial class ExportModel : ObservableObject
{
    [ObservableProperty]
    private string _exportPath = string.Empty;

    [ObservableProperty]
    private string _exportFormat = "xlsx";
}
