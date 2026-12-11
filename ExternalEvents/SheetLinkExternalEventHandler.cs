using System;
using System.Collections.Concurrent;
using Autodesk.Revit.UI;

namespace SheetLink.ExternalEvents;

/// <summary>
///     Handler for external events to safely interact with Revit API from modeless UI.
/// </summary>
public class SheetLinkExternalEventHandler : IExternalEventHandler
{
    private readonly ConcurrentQueue<RevitRequest> _requests = new();

    public void AddRequest(RevitRequest request)
    {
        _requests.Enqueue(request);
    }

    public void Execute(UIApplication app)
    {
        while (_requests.TryDequeue(out var req))
        {
            try
            {
                req.Action?.Invoke(app);
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Error executing Revit request '{req.Description}': {ex.Message}");
            }
        }
    }

    public string GetName() => "SheetLink External Event Handler";
}
