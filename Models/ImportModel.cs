using System;
using CommunityToolkit.Mvvm.ComponentModel;

namespace SheetLink.Models;

public partial class ImportModel : ObservableObject
{
    [ObservableProperty]
    private string _filePath = string.Empty;

    [ObservableProperty]
    private string _importType = "Excel"; // Excel, CSV
}
