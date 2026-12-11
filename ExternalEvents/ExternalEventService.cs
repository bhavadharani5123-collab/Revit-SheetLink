using System;
using System.Threading.Tasks;
using Autodesk.Revit.UI;

namespace SheetLink.ExternalEvents;

/// <summary>
///     Service for raising external events to execute code inside the Revit API context.
/// </summary>
public static class ExternalEventService
{
    private static SheetLinkExternalEventHandler? _handler;
    private static ExternalEvent? _externalEvent;

    public static void Initialize()
    {
        if (_handler == null)
        {
            _handler = new SheetLinkExternalEventHandler();
            _externalEvent = ExternalEvent.Create(_handler);
        }
    }

    public static Task<T> RunAsync<T>(Func<UIApplication, T> func, string description = "")
    {
        var tcs = new TaskCompletionSource<T>();
        if (_handler == null || _externalEvent == null)
        {
            Initialize();
        }

        if (_handler == null || _externalEvent == null)
        {
            tcs.SetException(new InvalidOperationException("ExternalEvent failed to initialize."));
            return tcs.Task;
        }

        _handler.AddRequest(new RevitRequest
        {
            Description = description,
            Action = uiapp =>
            {
                try
                {
                    var result = func(uiapp);
                    tcs.SetResult(result);
                }
                catch (Exception ex)
                {
                    tcs.SetException(ex);
                }
            }
        });

        _externalEvent.Raise();
        return tcs.Task;
    }

    public static Task RunAsync(Action<UIApplication> action, string description = "")
    {
        return RunAsync(uiapp =>
        {
            action(uiapp);
            return true;
        },  description);
    }
}
