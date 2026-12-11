using System.Collections.Generic;
using System.Linq;
using System.Windows;
using SheetLink.Services.Revit;

namespace SheetLink.Views;

public partial class MissingParametersView : Window
{
    public List<MissingParameterReportItem> ReportItems { get; }

    public bool ShouldResolveMissing { get; private set; } = true;

    public MissingParametersView(List<MissingParameterReportItem> items)
    {
        InitializeComponent();
        FlowDirection = Services.Localization.LocalizationService.CurrentFlowDirection;
        ReportItems = items ?? new List<MissingParameterReportItem>();
        MissingParamsGrid.ItemsSource = ReportItems;
    }

    private void OnConfirmClicked(object sender, RoutedEventArgs e)
    {
        ShouldResolveMissing = true;
        DialogResult = true;
        Close();
    }

    private void OnSkipClicked(object sender, RoutedEventArgs e)
    {
        ShouldResolveMissing = false;
        foreach (var item in ReportItems)
        {
            item.ProposedCreationMethod = ParameterCreationStrategy.Skip;
            item.UpdateExpectedAction();
        }
        DialogResult = true;
        Close();
    }

    private void OnCancelClicked(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }
}
