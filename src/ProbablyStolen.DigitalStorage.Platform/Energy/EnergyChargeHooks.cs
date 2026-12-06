using System;
using ProbablyStolen.DigitalStorage.Platform.Content;

namespace ProbablyStolen.DigitalStorage.Platform.Energy;

/// <summary>
/// Reports a charge change of the battery in a controller slot. The game and Probably Industrial change a battery's
/// charge without notice, but every writer (<c>PowerHelper.ChargeBattery</c>, <c>SetPowerSourceAt</c>, reactors,
/// rechargers and energy network ticks) refreshes the battery sprite afterwards, so the refresh is the signal.
/// </summary>
public static class EnergyChargeHooks
{
    private static Action<GameItem>? _changed;
    private static Action<Exception>? _failed;
    private static int _suppressed;

    internal static IDisposable Attach(Action<GameItem> changed, Action<Exception> failed)
    {
        if (_changed != null) throw new InvalidOperationException("A charge handler is already attached.");
        _changed = changed ?? throw new ArgumentNullException(nameof(changed));
        _failed = failed ?? throw new ArgumentNullException(nameof(failed));
        return new Registration();
    }

    /// <summary>Silences the signal while the mod itself changes a slot battery; its callers already report it.</summary>
    internal static IDisposable Suppress()
    {
        _suppressed++;
        return new Suppression();
    }

    /// <summary>Called after the game refreshed a power source's sprite.</summary>
    public static void OnSpriteUpdated(GameItem? item)
    {
        if (_changed is not { } changed || _suppressed > 0 || item == null || SaveManager.IsDecoding) return;
        // The caller may be in the middle of moving energy between items; a failure here must not interrupt it.
        try
        {
            if (item.parentInventory is not GameSlotInventory slot || slot.GetParentItem() is not { } controller ||
                controller.identifier != ControllerItem.ItemId || !ReferenceEquals(MachineHelper.GetBatterySlot(controller), slot))
                return;
            // Only a battery's own charge counts; a receiver refreshes its sprite whenever its upstream changes.
            if (item.GetTagReadonly(PowerHelper.POWER_SOURCE_ITEM_MAX_ENERGY).GetInt() <= 0) return;
            changed(controller);
        }
        catch (Exception error)
        {
            try { _failed?.Invoke(error); }
            catch (Exception) { }
        }
    }

    private sealed class Registration : IDisposable
    {
        public void Dispose()
        {
            _changed = null;
            _failed = null;
        }
    }

    private sealed class Suppression : IDisposable
    {
        private bool _disposed;

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _suppressed--;
        }
    }
}
