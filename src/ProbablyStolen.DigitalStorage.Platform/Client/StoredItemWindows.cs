using System;
using System.Linq;
using ProbablyStolen.DigitalStorage.Common.Application.Events;
using ProbablyStolen.DigitalStorage.Platform.Events;

namespace ProbablyStolen.DigitalStorage.Platform.Client;

internal sealed class StoredItemWindows : IDisposable
{
    private readonly IDisposable _subscription;
    private readonly Action<Exception> _reportError;

    internal StoredItemWindows(StorageEventBus bus, Action<Exception> reportError)
    {
        _reportError = reportError;
        _subscription = bus.Subscribe<ItemStored>(OnStored);
    }

    private void OnStored(ItemStored entry)
    {
        TryClose(() => PartitionWindow.CloseForStored(entry));
        TerminalOpenRouter.CloseForStored(entry, TryClose);
        if (WindowsHandler.current?.visibleWindows is not { } windows) return;
        foreach (var window in windows.ToArray())
        {
            if (window.handler != null && window.IsVisible() && window.parentItems.Any(entry.Contains))
                TryClose(() =>
                {
                    if (window is not (MachinePixelWindow or CellWorkbenchPixelWindow)) window.closeCallback?.Invoke();
                    if (window.handler != null && window.IsVisible()) window.Hide();
                });
        }
    }

    private void TryClose(Action close)
    {
        try { close(); }
        catch (Exception error) { _reportError(error); }
    }

    public void Dispose() => _subscription.Dispose();
}
