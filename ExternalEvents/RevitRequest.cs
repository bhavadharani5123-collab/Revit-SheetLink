using System;
using Autodesk.Revit.UI;

namespace SheetLink.ExternalEvents;

/// <summary>
///     Encapsulates an action to execute safely in Revit's API context.
/// </summary>
public class RevitRequest
{
    public Action<UIApplication>? Action { get; set; }
    public string Description { get; set; } = string.Empty;
}
