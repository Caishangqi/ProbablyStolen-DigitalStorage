using System;
using ProbablyStolen.DigitalStorage.Common.Application.Events;
using ProbablyStolen.DigitalStorage.Platform.Events;

namespace ProbablyStolen.DigitalStorage.Platform.Storage;

/// <summary>
/// Entry points the night pass and hopper window patches call; they post to the event bus of the enabled composition.
/// Without an enabled composition they do nothing.
/// </summary>
public static class NightPassHooks
{
    private static StorageEventBus? _events;
    private static int _nightDepth;

    internal static IDisposable Attach(StorageEventBus events)
    {
        if (_events != null) throw new InvalidOperationException("A night pass event bus is already attached.");
        _events = events ?? throw new ArgumentNullException(nameof(events));
        _nightDepth = 0;
        return new Registration(events);
    }

    /// <summary>Called when the store's night pass starts.</summary>
    public static void OnNightBegin()
    {
        _nightDepth++;
        _events?.Post(new NightPassStarted());
    }

    /// <summary>Called when the store's night pass ends, normally or not.</summary>
    public static void OnNightEnd()
    {
        if (_nightDepth > 0) _nightDepth--;
        _events?.Post(new NightPassEnded());
    }

    /// <summary>Called before a native hopper window runs.</summary>
    public static void OnWindowStarting(int window) => _events?.Post(new HopperWindowStarting(window, _nightDepth > 0));

    /// <summary>Called after a native hopper window ran.</summary>
    public static void OnWindowFinished(int window) => _events?.Post(new HopperWindowFinished(window, _nightDepth > 0));

    private sealed class Registration : IDisposable
    {
        private StorageEventBus? _owned;

        internal Registration(StorageEventBus events) => _owned = events;

        public void Dispose()
        {
            if (ReferenceEquals(_events, _owned))
            {
                _events = null;
                _nightDepth = 0;
            }

            _owned = null;
        }
    }
}
