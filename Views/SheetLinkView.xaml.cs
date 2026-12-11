using System;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using SheetLink.ViewModels;

namespace SheetLink.Views;

public sealed partial class SheetLinkView
{
    public SheetLinkView(SheetLinkViewModel viewModel)
    {
        DataContext = viewModel;
        InitializeComponent();

        // Fast close: immediately signal the ViewModel so pending
        // ExternalEvent callbacks abort, then hide the window so
        // the user sees it disappear instantly.
        Closing += (_, e) =>
        {
            if (DataContext is SheetLinkViewModel vm)
                vm.BeginClose();

            // Hide the window right away; WPF Close() will finish async.
            Hide();
        };
    }

    private void PreviewGrid_AutoGeneratingColumn(object? sender, DataGridAutoGeneratingColumnEventArgs e)
    {
        e.Column.Header = e.PropertyName.Replace("_", "__");

        string propName = e.PropertyName;
        if (string.Equals(propName, "ElementId", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(propName, "Id", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(propName, "Category", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(propName, "Schedule", StringComparison.OrdinalIgnoreCase))
        {
            e.Column.IsReadOnly = true;
            return;
        }

        if (DataContext is SheetLinkViewModel vm)
        {
            var pm = vm.SelectedParameters.FirstOrDefault(p =>
                string.Equals(p.Name, propName, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(p.RevitName, propName, StringComparison.OrdinalIgnoreCase));
            if (pm != null && pm.IsReadOnly)
            {
                e.Column.IsReadOnly = true;
            }
        }
    }

    /// <summary>
    ///     Commits any pending DataGrid cell edit before Update Model runs.
    ///     Called from the Update Model button Click event (before the command executes)
    ///     so that the user's last edited cell value is flushed into the DataTable.
    /// </summary>
    private void UpdateModelButton_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            PreviewGrid.CommitEdit(DataGridEditingUnit.Cell, exitEditingMode: true);
            PreviewGrid.CommitEdit(DataGridEditingUnit.Row, exitEditingMode: true);
        }
        catch { }
    }

    /// <summary>
    ///     Cancels any pending DataGrid cell edit before Reset Values runs so WPF does not throw an error.
    /// </summary>
    private void ResetValuesButton_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            PreviewGrid?.CancelEdit();

            if (DataContext is SheetLinkViewModel vm)
            {
                vm.ResetValuesCommand.Execute(null);
            }
        }
        catch (Exception ex)
        {
            if (DataContext is SheetLinkViewModel vm)
            {
                vm.StatusStatisticsText = $"Reset error: {ex.Message}";
            }
        }
    }
}