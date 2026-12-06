using System;
using System.Runtime.CompilerServices;
using System.Threading;

namespace ProbablyStolen.DigitalStorage.Api.Networking.Energy;

/// <summary>
/// One watched stored-energy level of one watcher. Thresholds order by level, then by watcher, so the thresholds
/// between two levels can be looked up with the bounding constructor. Each watcher gets its own order number, so two
/// watchers at one level never compare as the same threshold.
/// </summary>
public sealed class EnergyThreshold : IComparable<EnergyThreshold>, IEquatable<EnergyThreshold>
{
    private static readonly ConditionalWeakTable<IEnergyWatcher, object> Orders = new();
    private static long _nextOrder;

    private readonly double _threshold;
    private readonly IEnergyWatcher? _watcher;
    private readonly long _order;

    /// <summary>Creates the threshold of <paramref name="watcher"/> at <paramref name="limit"/>.</summary>
    public EnergyThreshold(double limit, IEnergyWatcher watcher)
    {
        _threshold = limit;
        _watcher = watcher ?? throw new ArgumentNullException(nameof(watcher));
        _order = (long)Orders.GetValue(watcher, _ => Interlocked.Increment(ref _nextOrder));
    }

    /// <summary>
    /// Creates a bound for looking up thresholds at <paramref name="limit"/>: <see cref="int.MinValue"/> sorts before
    /// and <see cref="int.MaxValue"/> after every watcher at the same level.
    /// </summary>
    public EnergyThreshold(double limit, int bound)
    {
        _threshold = limit;
        _watcher = null;
        _order = bound == int.MinValue ? long.MinValue : bound == int.MaxValue ? long.MaxValue : bound;
    }

    /// <summary>Gets the level.</summary>
    public double Threshold => _threshold;

    /// <summary>Gets the watcher, or null for a bound.</summary>
    public IEnergyWatcher? GetEnergyWatcher() => _watcher;

    /// <inheritdoc />
    public int CompareTo(EnergyThreshold? other)
    {
        if (other == null) return 1;
        var level = _threshold.CompareTo(other._threshold);
        return level != 0 ? level : _order.CompareTo(other._order);
    }

    /// <inheritdoc />
    public bool Equals(EnergyThreshold? other) =>
        other != null && _threshold.Equals(other._threshold) && ReferenceEquals(_watcher, other._watcher);

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is EnergyThreshold other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode() =>
        unchecked(_threshold.GetHashCode() * 31 + (_watcher == null ? 0 : RuntimeHelpers.GetHashCode(_watcher)));
}
