using Autodesk.Revit.Attributes;
using Nice3point.Revit.Toolkit.External;
using SheetLink.ViewModels;
using SheetLink.Views;

namespace SheetLink.Commands;

/// <summary>
///     Opens the SheetLink window and navigates directly to the Import tab
///     so the user can immediately load an Excel, CSV, or Google Sheets file
///     and apply the imported values to the active Revit model.
/// </summary>
[UsedImplicitly]
[Transaction(TransactionMode.Manual)]
public class ImportCommand : ExternalCommand
{
    public override void Execute()
    {
        ExternalEvents.ExternalEventService.Initialize();

        var uidoc = Application.ActiveUIDocument;
        var doc   = uidoc?.Document;

        var viewModel = new SheetLinkViewModel(doc, uidoc);
        var view      = new SheetLinkView(viewModel);

        // Pre-navigate to Preview/Edit tab so the import flow is immediately visible
        viewModel.SwitchTabCommand.Execute("Preview/Edit");

        if (doc != null)
        {
            view.Loaded += async (_, _) =>
            {
                await ExternalEvents.ExternalEventService.RunAsync(uiapp =>
                {
                    viewModel.LoadRevitData();
                    return true;
                }, "SheetLink - Load Revit Data (Import)");
            };
        }

        view.ShowDialog();
    }
}
