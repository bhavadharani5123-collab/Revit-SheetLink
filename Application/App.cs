using Autodesk.Revit.UI;

namespace SheetLink.Startup;

/// <summary>
///     Convenience facade over <see cref="ApplicationContext"/> that provides
///     quick static access to session-level application state.
///     The actual Revit ExternalApplication entry point is the root-level
///     <c>Application.cs</c> class (namespace <c>SheetLink</c>).
/// </summary>
public static class App
{
    /// <summary>
    ///     <c>true</c> once <see cref="ApplicationContext.Initialize"/> has run
    ///     and the add-in is fully registered with Revit.
    /// </summary>
    public static bool IsReady => ApplicationContext.IsInitialized;

    /// <summary>
    ///     The <see cref="UIControlledApplication"/> held for this Revit session.
    /// </summary>
    public static UIControlledApplication? ControlledApplication => ApplicationContext.ControlledApp;
}
