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

    /// <summary>Called after each native hopper window of the night.</summary>
    public static void OnNightWindow(int window) => _service?.OnNightWindow(window);

    /// <summary>Called after native or third-party code decodes a saved item tree.</summary>
    public static void OnItemTreeDecoded(GameItem root) => _service?.OnItemTreeDecoded(root);

    /// <summary>Called after native or third-party code constructs a grid or slot inventory.</summary>
    public static void OnInventoryCreated(GameInventory grid) => _service?.OnInventoryCreated(grid);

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
