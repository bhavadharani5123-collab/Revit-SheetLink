using Autodesk.Revit.Attributes;
using Nice3point.Revit.Toolkit.External;
using SheetLink.ViewModels;
using SheetLink.Views;

namespace SheetLink.Commands;

/// <summary>
///     Opens SheetLink and immediately navigates to the Preview/Edit tab.
///     Use this command to quickly review the current element parameter values
///     without going through category selection first.
/// </summary>
[UsedImplicitly]
[Transaction(TransactionMode.Manual)]
public class PreviewCommand : ExternalCommand
{
    public override void Execute()
    {
        ExternalEvents.ExternalEventService.Initialize();

        var uidoc = Application.ActiveUIDocument;
        var doc   = uidoc?.Document;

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
                }, "SheetLink - Load Revit Data (Preview)");
            };
        }

        // Navigate to Preview/Edit tab after loading so the user sees data immediately
        viewModel.SwitchTabCommand.Execute("Preview/Edit");

        view.ShowDialog();
    }
}
