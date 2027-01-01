using System.Linq;
using System.Runtime.CompilerServices;

namespace ProbablyStolen.DigitalStorage.Platform.Client;

internal sealed class NativeItemWindows
{
    // The game removes a window from its root list when a GameItem becomes its parent.
    private readonly ConditionalWeakTable<NativeItemPixelWindow, NativeItemPixelWindow> _windows = new();

    internal bool Closing { get; private set; }

    internal void Track(NativeItemPixelWindow window) => _windows.Add(window, window);

    internal void CloseAll(bool disabling = false)
    {
        if (Closing) return;
        Closing = true;
        try
        {
            foreach (var window in _windows.Select(entry => entry.Key).ToArray())
            {
                if (window.handler != null && window.IsVisible()) window.Hide();
                else NativeMachinePageHost.Hidden(window);
                if (disabling) window.DisableModUi();
            }
            WorkbenchModuleBand.Clear();
            TerminalOpenRouter.CloseAll(disabling);
        }
        finally { Closing = false; }
    }
}
