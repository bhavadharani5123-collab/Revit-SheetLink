using Autodesk.Revit.UI;

namespace SheetLink.Startup;

/// <summary>
///     Holds application-wide shared state that must persist for the
///     entire Revit session (e.g. the <see cref="UIControlledApplication"/>
///     reference and any session-level flags).
/// </summary>
public static class ApplicationContext
{
    /// <summary>The Revit controlled application for this session.</summary>
    public static UIControlledApplication? ControlledApp { get; private set; }

    /// <summary>Whether the SheetLink add-in has been fully initialised.</summary>
    public static bool IsInitialized { get; private set; }

    /// <summary>
    ///     Stores the application reference and performs one-time startup tasks.
    ///     Called from the main <c>Application.OnStartup()</c> method.
    /// </summary>
    public static void Initialize(UIControlledApplication app)
    {
        ControlledApp = app;
        IsInitialized = true;
        System.Diagnostics.Debug.WriteLine("[SheetLink] ApplicationContext initialized.");
    }

    /// <summary>
    ///     Releases resources and resets state.
    ///     Called from the main <c>Application.OnShutdown()</c> method.
    /// </summary>
    public static void Cleanup()
    {
        ControlledApp = null;
        IsInitialized = false;
        System.Diagnostics.Debug.WriteLine("[SheetLink] ApplicationContext cleaned up.");
    }
}
