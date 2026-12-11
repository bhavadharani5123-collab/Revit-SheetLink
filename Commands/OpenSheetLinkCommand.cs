using System;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.UI;
using Nice3point.Revit.Toolkit.External;
using SheetLink.ViewModels;
using SheetLink.Views;

namespace SheetLink.Commands;

/// <summary>
///     The primary entry point that opens the SheetLink window.
/// </summary>
[UsedImplicitly]
[Transaction(TransactionMode.Manual)]
public class OpenSheetLinkCommand : ExternalCommand
{
    public override void Execute()
    {
        try
        {
            ExternalEvents.ExternalEventService.Initialize();

            var uidoc = Application.ActiveUIDocument;
            var doc   = uidoc?.Document;

            var viewModel = new SheetLinkViewModel(doc, uidoc);
            if (doc != null)
            {
                viewModel.LoadRevitData();
            }

            var view = new SheetLinkView(viewModel);
            view.ShowDialog();
        }
        catch (Exception ex)
        {
            TaskDialog.Show("SheetExport Error", $"Failed to launch SheetExport:\n\n{ex.Message}\n\n{ex.StackTrace}");
        }
    }
}
