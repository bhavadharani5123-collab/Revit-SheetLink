using Autodesk.Revit.UI;
using SheetLink.Commands;

namespace SheetLink.Startup;

/// <summary>
///     Responsible for building the SheetLink ribbon panel and all its
///     push-buttons inside Revit's Add-Ins tab.
/// </summary>
public static class Ribbon
{
    private const string TabName   = "SheetLink";
    private const string PanelName = "SheetLink";

    /// <summary>
    ///     Creates the ribbon tab, panel, and all push-buttons.
    ///     Called from the main <c>Application.OnStartup()</c> method.
    /// </summary>
    public static void CreateRibbon(UIControlledApplication app)
    {
        // Create a dedicated tab for the add-in
        try { app.CreateRibbonTab(TabName); }
        catch { /* Tab may already exist — ignore */ }

        var panel = app.CreateRibbonPanel(TabName, PanelName);

        // ── Main launch button ───────────────────────────────────────────
        var openBtn = panel.AddItem(new PushButtonData(
            nameof(OpenSheetLinkCommand),
            "Open\nSheetLink",
            typeof(OpenSheetLinkCommand).Assembly.Location,
            typeof(OpenSheetLinkCommand).FullName!))
            as PushButton;

        if (openBtn != null)
        {
            openBtn.ToolTip    = "Open the SheetLink parameter export/import window.";
            openBtn.LargeImage = LoadImage("/SheetLink;component/Resources/Icons/RibbonIcon32.png");
            openBtn.Image      = LoadImage("/SheetLink;component/Resources/Icons/RibbonIcon16.png");
        }

        panel.AddSeparator();

        // ── Import button ────────────────────────────────────────────────
        AddButton<ImportCommand>(panel, "Import",
            "Import parameter values from Excel, CSV, or Google Sheets.");

        // ── Export button ────────────────────────────────────────────────
        AddButton<ExportCommand>(panel, "Export",
            "Export selected element parameters to Excel, CSV, or Google Sheets.");

        // ── Preview button ───────────────────────────────────────────────
        AddButton<PreviewCommand>(panel, "Preview",
            "Open SheetLink and go directly to the Preview/Edit tab.");

        // ── Refresh button ───────────────────────────────────────────────
        AddButton<RefreshCommand>(panel, "Refresh",
            "Reload category and element data from the current Revit model.");
    }

    private static void AddButton<TCommand>(RibbonPanel panel, string label, string tooltip)
        where TCommand : class
    {
        var btn = panel.AddItem(new PushButtonData(
            typeof(TCommand).Name,
            label,
            typeof(TCommand).Assembly.Location,
            typeof(TCommand).FullName!))
            as PushButton;

        if (btn != null)
        {
            btn.ToolTip = tooltip;
            btn.Image   = LoadImage("/SheetLink;component/Resources/Icons/RibbonIcon16.png");
        }
    }

    private static System.Windows.Media.ImageSource? LoadImage(string uriPath)
    {
        try
        {
            var uri = new System.Uri(uriPath, System.UriKind.RelativeOrAbsolute);
            return new System.Windows.Media.Imaging.BitmapImage(uri);
        }
        catch { return null; }
    }
}
