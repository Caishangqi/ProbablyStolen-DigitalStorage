using System;
using System.Collections.Generic;

namespace ProbablyStolen.DigitalStorage.Platform.Storage;

/// <summary>Entry points the night patches call into <see cref="StoredItemNightSettlement"/>.</summary>
public static class NightSettlementHooks
{
    private static StoredItemNightSettlement? _settlement;

    internal static IDisposable Attach(StoredItemNightSettlement settlement)
    {
        if (_settlement != null) throw new InvalidOperationException("A night settlement is already attached.");
        _settlement = settlement ?? throw new ArgumentNullException(nameof(settlement));
        return new Registration(settlement);
    }

    /// <summary>Called when the store's night pass starts.</summary>
    public static void OnNightBegin() => _settlement?.OnNightBegin();

    /// <summary>Called when the store's night pass ends, normally or not.</summary>
    public static void OnNightEnd() => _settlement?.OnNightEnd();

    /// <summary>Called before each native hopper window.</summary>
    public static void OnWindowStarting(int window) => _settlement?.OnWindowStarting(window);

    /// <summary>Gets the list that collects the stored items an owned-item walk leaves out, or null.</summary>
    public static List<GameItem>? LeftOutCollector() => _settlement?.LeftOutCollector();

    private sealed class Registration : IDisposable
    {
        private StoredItemNightSettlement? _owned;

        internal Registration(StoredItemNightSettlement settlement) => _owned = settlement;

        public void Dispose()
        {
            if (ReferenceEquals(_settlement, _owned)) _settlement = null;
            _owned = null;
        }
    }
}
