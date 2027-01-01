using System;
using System.Runtime.CompilerServices;
using ProbablyStolen.DigitalStorage.Platform.Client.Terminal;
using ProbablyStolen.DigitalStorage.Platform.Diagnostics;
using ProbablyStolen.DigitalStorage.Platform.Events;
using ProbablyStolen.DigitalStorage.Platform.Storage;

namespace ProbablyStolen.DigitalStorage.Platform.Client;

/// <summary>
/// Routes opening a terminal to its terminal window instead of the native machinery window. The module bay is
/// reached through the terminal's modules page; nothing opens the native window on purpose.
/// </summary>
public static class TerminalOpenRouter
{
    private static readonly ConditionalWeakTable<GameItem, TerminalWindowHost> Windows = new();

    internal static void Register(GameItem terminal, TerminalWindowHost window)
    {
        Windows.Remove(terminal);
        Windows.Add(terminal, window);
    }

    internal static void Unregister(GameItem terminal) => Windows.Remove(terminal);

    internal static bool IsRegistered(GameItem terminal) => Windows.TryGetValue(terminal, out _);

    internal static void CloseAll(bool disabling)
    {
        foreach (var binding in Windows) binding.Value.CloseIfOpen();
        if (disabling) Windows.Clear();
    }

    internal static void CloseForStored(ItemStored entry, Action<Action> tryClose)
    {
        foreach (var binding in Windows)
            if (binding.Value.IsOpen && entry.Contains(binding.Key)) tryClose(binding.Value.CloseIfOpen);
    }

    /// <summary>
    /// Called before <c>ItemMouseDoubleClickHandler.OpenContentAction</c>, which double-click, single-click interact
    /// and the context-menu Open all use. Returns whether the terminal window handled it.
    /// </summary>
    public static bool TryOpen(GameItem? item)
    {
        if (item == null || !Windows.TryGetValue(item, out var window)) return false;
        if (StoredItemVisibility.IsStoredInventory(item.parentInventory)) return true;
        try
        {
            window.Toggle();
            return true;
        }
        catch (Exception error)
        {
            PlatformLogs.Current?.Ui.Error("terminal_open_failed", $"terminal window failed to open ({error.GetType().Name}); opening the native window");
            return false;
        }
    }
}
