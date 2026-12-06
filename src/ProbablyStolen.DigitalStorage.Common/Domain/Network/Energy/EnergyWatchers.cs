using System;
using System.Collections.Generic;
using System.Linq;
using ProbablyStolen.DigitalStorage.Api.Networking.Energy;

namespace ProbablyStolen.DigitalStorage.Common.Domain.Network.Energy;

/// <summary>
/// The watched stored-energy levels of one network. Each check compares the stored energy with the previous check and
/// tells every watcher with a level between the two, once per check.
/// </summary>
public sealed class EnergyWatchers
{
    private readonly SortedSet<EnergyThreshold> _interests = new();
    private readonly Dictionary<IEnergyWatcherNode, EnergyWatcher> _watchers = new();
    private double? _lastStored;

    /// <summary>Gives <paramref name="node"/> a new watcher of this network.</summary>
    public IEnergyWatcher Add(IEnergyWatcherNode node)
    {
        if (node == null) throw new ArgumentNullException(nameof(node));
        Remove(node);
        var watcher = new EnergyWatcher(this, node);
        _watchers[node] = watcher;
        node.UpdateWatcher(watcher);
        return watcher;
    }

    /// <summary>Drops the watcher of <paramref name="node"/> and every level it watched.</summary>
    public void Remove(IEnergyWatcherNode node)
    {
        if (node == null) throw new ArgumentNullException(nameof(node));
        if (!_watchers.TryGetValue(node, out var watcher)) return;
        watcher.Reset();
        watcher.Detach();
        _watchers.Remove(node);
    }

    /// <summary>Compares the stored energy with the previous check and tells the watchers whose levels it passed.</summary>
    public void Check(IEnergyService energy)
    {
        if (energy == null) throw new ArgumentNullException(nameof(energy));
        var stored = energy.GetStoredPower();
        var previous = _lastStored;
        _lastStored = stored;
        if (previous is not { } old || _interests.Count == 0) return;
        var low = new EnergyThreshold(Math.Min(old, stored), int.MinValue);
        var high = new EnergyThreshold(Math.Max(old, stored), int.MaxValue);
        // A watcher's callback may add or remove levels, so the passed watchers are collected first.
        var passed = _interests.GetViewBetween(low, high).Select(threshold => threshold.GetEnergyWatcher())
            .OfType<EnergyWatcher>().Distinct().ToList();
        foreach (var watcher in passed)
            if (watcher.IsAttached) watcher.Host.OnThresholdPass(energy);
    }

    private sealed class EnergyWatcher : IEnergyWatcher
    {
        private readonly EnergyWatchers _owner;
        private readonly HashSet<EnergyThreshold> _mine = new();

        internal EnergyWatcher(EnergyWatchers owner, IEnergyWatcherNode host)
        {
            _owner = owner;
            Host = host;
        }

        internal IEnergyWatcherNode Host { get; }

        internal bool IsAttached { get; private set; } = true;

        internal void Detach() => IsAttached = false;

        public bool Add(double amount)
        {
            if (double.IsNaN(amount) || amount < 0) throw new ArgumentOutOfRangeException(nameof(amount));
            if (!IsAttached) return false;
            var threshold = new EnergyThreshold(amount, this);
            if (_mine.Contains(threshold)) return false;
            return _owner._interests.Add(threshold) && _mine.Add(threshold);
        }

        public bool Remove(double amount)
        {
            if (double.IsNaN(amount) || amount < 0) throw new ArgumentOutOfRangeException(nameof(amount));
            var threshold = new EnergyThreshold(amount, this);
            return _mine.Remove(threshold) && _owner._interests.Remove(threshold);
        }

        public void Reset()
        {
            foreach (var threshold in _mine) _owner._interests.Remove(threshold);
            _mine.Clear();
        }
    }
}
