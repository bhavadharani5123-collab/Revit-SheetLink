using Autodesk.Revit.Attributes;
using Nice3point.Revit.Toolkit.External;
using SheetLink.ViewModels;
using SheetLink.Views;

namespace SheetLink.Commands;

/// <summary>
///     Opens SheetLink with a forced data reload from the current Revit model.
///     Useful after model changes (loaded families, added parameters, etc.)
///     where the cached category/element lists need to be refreshed.
/// </summary>
[UsedImplicitly]
[Transaction(TransactionMode.Manual)]
public class RefreshCommand : ExternalCommand
{
    public override void Execute()
    {
        ExternalEvents.ExternalEventService.Initialize();

        var uidoc = Application.ActiveUIDocument;
        var doc   = uidoc?.Document;

        // Always create a fresh ViewModel to get a clean state
        var viewModel = new SheetLinkViewModel(doc, uidoc);
        var view      = new SheetLinkView(viewModel);

        if (doc != null)
        {
            view.Loaded += async (_, _) =>
            {
                await ExternalEvents.ExternalEventService.RunAsync(uiapp =>
                {
                    viewModel.LoadRevitData();
                    return true;
                }, "SheetLink - Refresh Revit Data");

                // Notify the user the refresh is complete
                viewModel.StatusStatisticsText = "Data refreshed from current Revit model.";
            };
        }
        else
        {
            viewModel.StatusStatisticsText = "No active Revit document — open a model first.";
        }

        view.ShowDialog();
    }
}
