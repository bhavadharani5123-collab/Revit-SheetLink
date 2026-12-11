using System;
using Autodesk.Revit.Attributes;
using Nice3point.Revit.Toolkit.External;
using SheetLink.ViewModels;
using SheetLink.Views;

namespace SheetLink.Commands;

/// <summary>
///     External command entry point.
/// </summary>
[UsedImplicitly]
[Transaction(TransactionMode.Manual)]
public class StartupCommand : ExternalCommand
{
    public override void Execute()
    {
        ExternalEvents.ExternalEventService.Initialize();
        var uidoc = Application.ActiveUIDocument;
        var doc = uidoc?.Document;

        try
        {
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
            Autodesk.Revit.UI.TaskDialog.Show("SheetExport Error", $"Failed to launch SheetExport:\n\n{ex.Message}\n\n{ex.StackTrace}");
        }
    }
}
