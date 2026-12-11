using Autodesk.Revit.Attributes;
using Nice3point.Revit.Toolkit.External;
using SheetLink.ViewModels;
using SheetLink.Views;

namespace SheetLink.Commands;

/// <summary>
///     Opens the SheetLink window with the export menu ready.
///     The user can then choose Export to Excel, CSV, or Google Sheets
///     from the export drop-down in the bottom action bar.
/// </summary>
[UsedImplicitly]
[Transaction(TransactionMode.Manual)]
public class ExportCommand : ExternalCommand
{
    public override void Execute()
    {
        ExternalEvents.ExternalEventService.Initialize();

        var uidoc = Application.ActiveUIDocument;
        var doc   = uidoc?.Document;

        var viewModel = new SheetLinkViewModel(doc, uidoc);
        var view      = new SheetLinkView(viewModel);

        // Start on Model Categories so the user immediately selects what to export
        viewModel.SwitchTabCommand.Execute("Model Categories");

        if (doc != null)
        {
            view.Loaded += async (_, _) =>
            {
                await ExternalEvents.ExternalEventService.RunAsync(uiapp =>
                {
                    viewModel.LoadRevitData();
                    return true;
                }, "SheetLink - Load Revit Data (Export)");
            };
        }

        view.ShowDialog();
    }
}
