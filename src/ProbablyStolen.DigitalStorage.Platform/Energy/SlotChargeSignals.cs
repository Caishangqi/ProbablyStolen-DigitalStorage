using System;
using System.Collections.Generic;

namespace ProbablyStolen.DigitalStorage.Platform.Energy;

/// <summary>What a controller battery's charge signal changed.</summary>
internal enum SlotChargeChange
{
    /// <summary>The charge is the one last seen; nothing to report.</summary>
    Unchanged,

    /// <summary>The stored energy changed but the network stayed as powered as it was.</summary>
    Changed,

    /// <summary>The network came back online.</summary>
    Restored,

    /// <summary>The network dropped offline.</summary>
    Lost
}

/// <summary>
/// Remembers the battery charge and powered state last seen per controller, so a sprite refresh without a charge change
/// costs no network scan and a change reports the powered state only when it flipped.
/// </summary>
internal sealed class SlotChargeSignals
{
    private readonly Dictionary<int, Seen> _seen = new();

    /// <summary>Compares a reported charge with the last one seen and remembers it.</summary>
    /// <param name="controllerId">The controller's unique id.</param>
    /// <param name="charge">The battery's charge now.</param>
    /// <param name="readPowered">Scans the network; only called when the charge changed.</param>
    /// <param name="restoredStorage">Whether a powered network gained stored energy.</param>
    internal SlotChargeChange Observe(int controllerId, int charge, Func<bool> readPowered, out bool restoredStorage)
    {
        if (readPowered == null) throw new ArgumentNullException(nameof(readPowered));
        restoredStorage = false;
        var known = _seen.TryGetValue(controllerId, out var seen);
        if (known && seen.Charge == charge) return SlotChargeChange.Unchanged;
        var powered = readPowered();
        restoredStorage = powered && charge > seen.Charge;
        _seen[controllerId] = new Seen(charge, powered);
        if (known ? seen.Powered == powered : !powered) return SlotChargeChange.Changed;
        return powered ? SlotChargeChange.Restored : SlotChargeChange.Lost;
    }

    /// <summary>Sets the baseline after the mod itself moved energy.</summary>
    internal void Remember(GameItem controller, Func<bool> readPowered)
    {
        if (NativeControllerSlot.ChargeOf(controller) is { } charge)
            Remember(controller.GetUniqueID(), charge, readPowered());
        else
            Forget(controller.uniqueId);
    }

    internal void Remember(int controllerId, int charge, bool powered) => _seen[controllerId] = new Seen(charge, powered);

    /// <summary>Forgets a controller whose slot no longer holds a readable battery.</summary>
    internal void Forget(int controllerId) => _seen.Remove(controllerId);

    internal void Clear() => _seen.Clear();

    private readonly struct Seen
    {
        internal Seen(int charge, bool powered)
        {
            Charge = charge;
            Powered = powered;
        }

        internal int Charge { get; }

        internal bool Powered { get; }
    }
}
