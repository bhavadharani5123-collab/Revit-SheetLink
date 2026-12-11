using System;
using Autodesk.Revit.UI;
using Nice3point.Revit.Toolkit.External;
using SheetLink.Commands;

namespace SheetLink;

/// <summary>
///     Application entry point
/// </summary>
[UsedImplicitly]
public class Application : ExternalApplication
{
    public override void OnStartup()
    {
        try
        {
            CreateRibbon();
        }
        catch (Exception ex)
        {
            TaskDialog.Show("SheetExport Startup Error", $"Failed to initialize ribbon:\n{ex.Message}");
        }
    }

    private void CreateRibbon()
    {
        var panel = Application.CreatePanel("Commands", "SheetExport");

        panel.AddPushButton<StartupCommand>("SheetExport")
            .SetImage("/SheetLink;component/Resources/Icons/RibbonIcon16.png")
            .SetLargeImage("/SheetLink;component/Resources/Icons/RibbonIcon32.png");
    }
}