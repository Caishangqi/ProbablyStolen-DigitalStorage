using System;
using ProbablyStolen.DigitalStorage.Platform.Compatibility;

namespace ProbablyStolen.DigitalStorage.Platform.Energy;

/// <summary>
/// Marks when the game prices Current Converter service and the night pass of <c>PlayerStore.EndNight</c>. The game
/// prices the service when the store closes and again when the end-of-day screen opens, and charges the last price in
/// the night pass. Turbo boosters and the debug panel also call machines' cycle callbacks outside the night pass, so
/// networks only settle inside it, once per night.
/// </summary>
public static class EnergyCycleHooks
{
    private static Action? _pricing;
    private static Action? _begin;
    private static Action? _end;
    private static Action<Exception>? _failed;

    /// <summary>Gets whether the night pass is running.</summary>
    internal static bool InNight { get; private set; }

    /// <summary>Gets the number of the current or last night pass in this session.</summary>
    internal static long Cycle { get; private set; }

    /// <summary>Gets whether the night pass hook is installed; without it each cycle callback settles.</summary>
    internal static bool Installed => GamePatchStatus.IsActive(GameFeature.EnergyNightCycle);

    internal static IDisposable Attach(Action pricing, Action begin, Action end, Action<Exception> failed)
    {
        if (_begin != null) throw new InvalidOperationException("An energy cycle handler is already attached.");
        _pricing = pricing ?? throw new ArgumentNullException(nameof(pricing));
        _begin = begin ?? throw new ArgumentNullException(nameof(begin));
        _end = end ?? throw new ArgumentNullException(nameof(end));
        _failed = failed ?? throw new ArgumentNullException(nameof(failed));
        return new Registration();
    }

    /// <summary>Called before the game prices Current Converter service.</summary>
    public static void OnServicePricing() => Run(_pricing);

    /// <summary>Called before the native night pass.</summary>
    public static void OnNightBegin()
    {
        Cycle++;
        InNight = true;
        Run(_begin);
    }

    /// <summary>Called after the native night pass, also when it throws.</summary>
    public static void OnNightEnd()
    {
        if (!InNight) return;
        InNight = false;
        Run(_end);
    }

    // A failure here must not break the game's own pricing or night pass.
    private static void Run(Action? handler)
    {
        try { handler?.Invoke(); }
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
            _pricing = null;
            _begin = null;
            _end = null;
            _failed = null;
        }
    }
}
