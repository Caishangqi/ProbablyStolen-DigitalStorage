using System;
using ProbablyStolen.DigitalStorage.Common.Domain.Network.Energy;
using ProbablyStolen.DigitalStorage.Common.Ports;

namespace ProbablyStolen.DigitalStorage.Platform.Energy;

/// <summary>The item in a controller's battery slot and the roles the game gives it.</summary>
/// <remarks>
/// A power source with a maximum charge is a battery and counts where it is. One without, such as a Probably Industrial
/// wireless receiver (created with a maximum of 0), only answers draws: it tops up the buffer and pays a night's
/// shortfall. Current Converters buy energy for the buffer. Hypertech batteries hold no charge and never run down; the
/// game checks their rated output per machine, so one supplies every machine of the network.
/// </remarks>
internal static class NativeControllerSlot
{
    private static readonly InfiniteEnergyStorage InfiniteStorage = new();

    internal static GameItem? Item(GameItem controller) => MachineHelper.GetBatterySlot(controller)?.childItem;

    internal static bool IsConverter(GameItem item) => CurrentConverterHelper.IsCurrentConverter(item);

    internal static GameItem? RefillSource(GameItem controller)
    {
        if (MachineHelper.GetBatterySlot(controller) is not { childItem: { } source } slot ||
            !ReferenceEquals(source.parentInventory, slot) || source.unitCount <= 0 ||
            source is GameItemElement { } element && element.IsDestroyed()) return null;
        return IsConverter(source) || IsInfinite(source) || IsPowerSource(source) ? source : null;
    }

    /// <summary>The slot battery, counted where it is, or null.</summary>
    internal static SlotBattery? Battery(GameItem controller) =>
        Item(controller) is { } item && IsPowerSource(item) && MaxEnergy(item) > 0
            ? new SlotBattery(new BatteryCharge(item), MaxEnergy(item)) : null;

    /// <summary>The charge of the slot battery, or null when the slot holds no battery or its charge cannot be read.</summary>
    internal static int? ChargeOf(GameItem controller) =>
        Item(controller) is { } item && IsPowerSource(item) && MaxEnergy(item) > 0 && TryEnergy(item, out var energy)
            ? energy : null;

    /// <summary>The slot item as a storage that never runs down, or null.</summary>
    internal static InfiniteEnergyStorage? Infinite(GameItem controller) =>
        Item(controller) is { } item && IsInfinite(item) ? InfiniteStorage : null;

    /// <summary>The slot item that pays a shortfall, or null.</summary>
    internal static IFallbackSupplyPort? Fallback(GameItem controller) =>
        Item(controller) is { } item && (IsConverter(item) || IsPullSource(item)) ? new FallbackSupply(item) : null;

    /// <summary>The slot source without a charge of its own that tops up the buffer, or null.</summary>
    internal static IEnergyFunnelSourcePort? FunnelSource(GameItem controller) =>
        Item(controller) is not { } item ? null
        : IsInfinite(item) ? InfiniteStorage
        : IsPullSource(item) ? new PullSource(item) : null;

    private static bool IsInfinite(GameItem item) => HypertechBatteryHelper.IsHypertechBattery(item);

    private static bool IsPowerSource(GameItem item) => item.IsTag(PowerHelper.POWER_SOURCE_ITEM_TAG) &&
        !IsConverter(item) && !IsInfinite(item);

    private static bool IsPullSource(GameItem item) => IsPowerSource(item) && MaxEnergy(item) <= 0;

    // Read the saved state directly: a missing or disabled charge tag is unreadable, not an empty battery.
    private static bool TryEnergy(GameItem item, out int energy)
    {
        energy = 0;
        if (item.state?.dict is not { } tags || !tags.TryGetValue(PowerHelper.POWER_SOURCE_ITEM_ENERGY, out var tag) ||
            tag == null || !tag.IsEnabled()) return false;
        energy = tag.GetInt();
        return energy >= 0;
    }

    private static int MaxEnergy(GameItem item) => item.GetTagReadonly(PowerHelper.POWER_SOURCE_ITEM_MAX_ENERGY).GetInt();

    private sealed class FallbackSupply : IFallbackSupplyPort
    {
        private readonly GameItem _item;

        internal FallbackSupply(GameItem item) => _item = item;

        public bool CanSupply(long amount) => amount <= int.MaxValue && PowerHelper.CanDrawPowerSource(_item, (int)amount);

        public bool TrySupply(long amount) => amount <= int.MaxValue &&
            (!IsConverter(_item) || EnergyCycleHooks.InNight && CurrentConverterHelper.isNightCycle) &&
            PowerHelper.DrawPowerSource(_item, (int)amount);
    }

    /// <summary>The battery's own charge tag, changed through the game's setter so its sprite follows.</summary>
    private sealed class BatteryCharge : IEnergyBalancePort
    {
        private readonly GameItem _item;

        internal BatteryCharge(GameItem item) => _item = item;

        public bool TryRead(out long amount)
        {
            var readable = TryEnergy(_item, out var energy);
            amount = energy;
            return readable;
        }

        public bool TryWrite(long expected, long replacement)
        {
            if (replacement < 0 || replacement > MaxEnergy(_item) || SaveManager.IsDecoding) return false;
            if (!TryEnergy(_item, out var current) || current != expected) return false;
            if (replacement == expected) return true;
            using (EnergyChargeHooks.Suppress()) PowerHelper.SetPowerSourceAt(_item, (int)replacement);
            return TryEnergy(_item, out var written) && written == replacement;
        }
    }

    // Shop machines draw without the bandwidth limit (PowerHelper.DrawPowerSource), so the pull does too.
    // Probably Industrial answers TryRemoveEnergy for its wireless receivers from their upstream source.
    private sealed class PullSource : IEnergyFunnelSourcePort
    {
        private readonly GameItem _item;

        internal PullSource(GameItem item) => _item = item;

        public long Take(long maximum)
        {
            var request = (int)Math.Min(maximum, int.MaxValue);
            if (request <= 0) return 0;
            var taken = PowerHelper.TryRemoveEnergy(_item, request, useBandwidth: false);
            PowerHelper.UpdateEnergyCreditSprite(_item);
            return Math.Max(0, taken);
        }

        // The receiver keeps no charge to put energy back into.
        public bool TryReturn(long amount) => amount == 0;
    }
}
