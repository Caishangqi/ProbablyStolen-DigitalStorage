using System;
using System.Collections.Generic;
using ProbablyStolen.DigitalStorage.Platform.Client;

internal sealed class RichTextBuilder
{
    internal readonly List<string> Lines = new();
    internal Action<string>? OnAdd;
    internal string? ThrowOn;
    internal void Add(string value, object color)
    {
        if (value == ThrowOn) throw new InvalidOperationException("injected tooltip output failure");
        Lines.Add(value);
        OnAdd?.Invoke(value);
    }
    internal RichTextBuilder AddLine(string value, bool ignoreEmpty, object color, bool bold = false)
    {
        if (value == ThrowOn) throw new InvalidOperationException("injected tooltip output failure");
        Lines.Add(value);
        OnAdd?.Invoke(value);
        return this;
    }
}

internal sealed class CustomUIManager
{
    internal const int LAYER_PAPER = 0;
    internal static CustomUIManager Instance => throw new InvalidOperationException("unexpected restore warning");
    internal static CustomUIManager Window(string id, string title, int layer) => Instance;
    internal CustomUIManager AddWarning(string message) => throw new InvalidOperationException("unexpected warning UI");
    internal CustomUIManager AddCloseButton(Action close) => throw new InvalidOperationException("unexpected warning UI");
    internal void CloseWindow(string id) => throw new InvalidOperationException("unexpected warning UI");
    internal void Show() => throw new InvalidOperationException("unexpected warning UI");
}

internal static class RenderHandler
{
    internal static class ColorPalette
    {
        internal static readonly object LightCyan = new();
        internal static readonly object LightBlue = new();
        internal static readonly object LightRed = new();
        internal static readonly object White = new();
        internal static readonly object Red = new();
        internal static readonly object Gray = new();
        internal static readonly object Yellow = new();
    }
}

internal static class LocHelper
{
    internal static string GetLocalizedMechanic(string key, params object[] args) => key;
    internal static string GetLocalizedMechanicOrDefault(string key, string fallback) => fallback;
}

namespace ProbablyStolen.DigitalStorage.Platform.Localization
{
    internal sealed class ModText
    {
        internal Func<string, string?>? Translation;
        internal string Get(string key, params object[] args)
        {
            var format = Translation?.Invoke(key);
            if (format == null) return Default(key, args);
            return args.Length == 0 ? format : string.Format(format, args);
        }

        private static string Default(string key, object[] args) => key == "workbench_info_count"
            ? $"{args[0]}/{args[1]}" : key is "network_tooltip_device_power" or "controller_energy_stored" or
            "controller_energy_idle" or "module_refusal_typesexceedlimit" or "module_refusal_bytesexceedcapacity"
            or "network_id" or "network_conflict_ids" or "network_bridge_controller_location"
            ? $"{key}:{string.Join(":", args)}" : key;
    }
}

namespace ProbablyStolen.DigitalStorage.Platform.Network
{
    using System.Collections.Generic;
    using ProbablyStolen.DigitalStorage.Client.Terminal.Presentation;
    using ProbablyStolen.DigitalStorage.Common.Domain.Network;
    using ProbablyStolen.DigitalStorage.Common.Domain.Network.Energy;
    using ProbablyStolen.DigitalStorage.Platform.Diagnostics;

    internal sealed class GridNetworkPowerCoordinator
    {
        internal Storage.StorageService Storage { get; init; } = null!;
        internal TerminalInsertionResult StoreSelected(GameItem bus, IReadOnlyList<GameItem> items, TransferOperation operation) =>
            Storage.Store(bus, items, operation);
        internal Storage.StorageService.ExportSession BeginExport(GameItem bus, TransferOperation operation) =>
            Storage.BeginExport(bus, operation);
        internal int Calls { get; private set; }
        internal bool Powered { get; set; }
        internal bool IsPowered(NativeGridSnapshot snapshot, Grid grid)
        {
            Calls++;
            return Powered;
        }

        internal long Stored { get; set; }

        internal bool Unreadable { get; set; }

        // The controller buffer holds every unit.
        internal EnergyService GetEnergyService(NativeGridSnapshot snapshot, Grid grid) =>
            EnergyService.Create(grid, _ => new Balance(Stored, Unreadable), 500);

        private sealed class Balance : ProbablyStolen.DigitalStorage.Common.Ports.IEnergyBalancePort
        {
            private readonly long _amount;
            private readonly bool _unreadable;

            internal Balance(long amount, bool unreadable) => (_amount, _unreadable) = (amount, unreadable);

            public bool TryRead(out long amount)
            {
                amount = _amount;
                return !_unreadable;
            }

            public bool TryWrite(long expected, long replacement) => false;
        }
    }
}
