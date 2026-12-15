using System;

namespace ProbablyStolen.DigitalStorage.Platform.Logistics;

/// <summary>Forwards native hooks to the bus tick manager of the enabled composition.</summary>
public static class IOBusHooks
{
    private static BusTickManagerService? _service;

    internal static IDisposable Attach(BusTickManagerService service)
    {
        if (_service != null) throw new InvalidOperationException("A bus tick manager is already attached.");
        _service = service ?? throw new ArgumentNullException(nameof(service));
        return new Registration(service);
    }

    /// <summary>Lets linked import buses take a remainder after the original hopper route ran.</summary>
    public static bool AfterNativeOverflow(GameInventory grid, GameItem item, bool ranNative, bool nativeReentry, bool nativeHandled)
    {
        if (!ImportBusOverflowRouter.CanOffer(ranNative, nativeReentry, nativeHandled) || _service == null)
            return nativeHandled;
        // The native boolean also stops fallback when another attempt would be unsafe.
        return ImportBusOverflowRouter.StopsFallback(_service.RouteOverflow(grid, item));
    }

    /// <summary>Called after native or third-party code decodes a saved item tree.</summary>
    public static void OnItemTreeDecoded(GameItem root) => _service?.OnItemTreeDecoded(root);

    /// <summary>Called after native or third-party code constructs a grid or slot inventory.</summary>
    public static void OnInventoryCreated(GameInventory grid) => _service?.OnInventoryCreated(grid);

    /// <summary>Captures an in-place count change only for a live root in a watched inventory.</summary>
    public static UnitCountChange BeforeSetUnitCount(GameItem item)
    {
        if (_service is not { } service) return default;
        try { return service.Subscriptions.CaptureUnitCount(item); }
        catch (Exception error)
        {
            service.Transfers.Warning("bus_unit_count_signal_failed", $"Could not read the stack before SetUnitCount ({error.GetType().Name}).");
            return default;
        }
    }

    /// <summary>Queues bus slots affected by an in-place change to the same root.</summary>
    public static void AfterSetUnitCount(GameItem item, UnitCountChange before)
    {
        if (before.Target == null || _service is not { } service) return;
        try { service.Subscriptions.NotifyUnitCountChanged(item, before); }
        catch (Exception error)
        {
            service.Transfers.Warning("bus_unit_count_signal_failed", $"Could not check the stack after SetUnitCount ({error.GetType().Name}).");
        }
    }

    /// <summary>State carried between the two halves of one native stack change.</summary>
    public readonly struct UnitCountChange
    {
        internal UnitCountChange(BusTargetSubscriptions.Watch target, int units) => (Target, Units) = (target, units);
        internal BusTargetSubscriptions.Watch? Target { get; }
        internal int Units { get; }
    }

    private sealed class Registration : IDisposable
    {
        private BusTickManagerService? _owned;
        internal Registration(BusTickManagerService service) => _owned = service;
        public void Dispose()
        {
            if (ReferenceEquals(_service, _owned)) _service = null;
            _owned = null;
        }
    }
}
