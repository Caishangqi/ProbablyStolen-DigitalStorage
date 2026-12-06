using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using ProbablyStolen.DigitalStorage.Client.Network;

namespace ProbablyStolen.DigitalStorage.Client.Terminal.Features.Controller;

/// <summary>One kind of machine on a network: how many there are and the standby draw they add together.</summary>
public sealed class MachineGroup
{
    /// <summary>Creates a group.</summary>
    public MachineGroup(string key, string display, int count, long idlePowerUsage)
    {
        Key = string.IsNullOrEmpty(key) ? throw new ArgumentException("A key is required.", nameof(key)) : key;
        Display = display ?? string.Empty;
        Count = count > 0 ? count : throw new ArgumentOutOfRangeException(nameof(count));
        IdlePowerUsage = idlePowerUsage >= 0 ? idlePowerUsage : throw new ArgumentOutOfRangeException(nameof(idlePowerUsage));
    }

    /// <summary>Orders groups by standby draw, highest first, then by name.</summary>
    public static IComparer<MachineGroup> Comparer { get; } = new GroupComparer();

    /// <summary>Gets the stable machine identity the group stands for.</summary>
    public string Key { get; }

    /// <summary>Gets the localized machine name.</summary>
    public string Display { get; }

    /// <summary>Gets the number of machines.</summary>
    public int Count { get; }

    /// <summary>Gets the standby draw of all machines in the group.</summary>
    public long IdlePowerUsage { get; }

    /// <summary>Gets the standby draw of one machine.</summary>
    public long UnitIdlePowerUsage => IdlePowerUsage / Count;

    private sealed class GroupComparer : IComparer<MachineGroup>
    {
        public int Compare(MachineGroup? x, MachineGroup? y)
        {
            if (ReferenceEquals(x, y)) return 0;
            if (x == null) return 1;
            if (y == null) return -1;
            var power = y.IdlePowerUsage.CompareTo(x.IdlePowerUsage);
            if (power != 0) return power;
            var name = string.Compare(x.Display, y.Display, StringComparison.CurrentCultureIgnoreCase);
            return name != 0 ? name : string.CompareOrdinal(x.Key, y.Key);
        }
    }
}

/// <summary>The energy figures and machine groups of one network, read once for the controller window.</summary>
public sealed class NetworkStatus
{
    /// <summary>Creates a status from one entry per network machine.</summary>
    /// <param name="machines">The key, localized name and standby draw of each machine.</param>
    /// <param name="state">The controller arrangement and whether the network is powered.</param>
    /// <param name="storedPower">The stored energy, or null when a machine's balance could not be read.</param>
    /// <param name="maxStoredPower">The capacity.</param>
    /// <param name="idlePowerUsage">The standby draw of the network.</param>
    public NetworkStatus(IEnumerable<(string Key, string Display, long IdlePower)> machines, GridNetworkDisplayStatus state,
        long? storedPower, long maxStoredPower, long idlePowerUsage)
    {
        if (machines == null) throw new ArgumentNullException(nameof(machines));
        GroupedMachines = machines
            .GroupBy(machine => machine.Key, StringComparer.Ordinal)
            .Select(group => new MachineGroup(group.Key, group.First().Display, group.Count(), group.Sum(item => item.IdlePower)))
            .OrderBy(group => group, MachineGroup.Comparer)
            .ToArray();
        State = state;
        StoredPower = storedPower is { } stored ? Math.Max(0, stored) : null;
        MaxStoredPower = Math.Max(0, maxStoredPower);
        IdlePowerUsage = Math.Max(0, idlePowerUsage);
    }

    /// <summary>Gets the machine groups in display order.</summary>
    public IReadOnlyList<MachineGroup> GroupedMachines { get; }

    /// <summary>Gets the controller arrangement and whether the network is powered.</summary>
    public GridNetworkDisplayStatus State { get; }

    /// <summary>Gets the stored energy, or null when it could not be read.</summary>
    public long? StoredPower { get; }

    /// <summary>Gets the capacity.</summary>
    public long MaxStoredPower { get; }

    /// <summary>Gets the standby draw.</summary>
    public long IdlePowerUsage { get; }

    /// <summary>Gets whether the network is powered.</summary>
    public bool IsPowered => State == GridNetworkDisplayStatus.Online;

    /// <summary>Gets the number of machines.</summary>
    public int MachineCount => GroupedMachines.Sum(group => group.Count);

    /// <summary>Gets the share of the capacity that is filled, capped at 1; 0 for no capacity.</summary>
    public float FillRatio => StoredPower is { } stored && MaxStoredPower > 0
        ? (float)Math.Min(1.0, (double)stored / MaxStoredPower) : 0f;

    /// <summary>
    /// Gets whether the network is down because a night of standby draw is more than it can ever store. A network the
    /// slot item keeps powered is not flagged.
    /// </summary>
    public bool DrawExceedsCapacity => State == GridNetworkDisplayStatus.Unpowered && IdlePowerUsage > MaxStoredPower;

    /// <summary>Gets the groups whose name or key contains <paramref name="query"/>, ignoring case.</summary>
    public IReadOnlyList<MachineGroup> Filter(string? query)
    {
        var text = query?.Trim() ?? string.Empty;
        if (text.Length == 0) return GroupedMachines;
        return GroupedMachines.Where(group =>
            group.Display.IndexOf(text, StringComparison.CurrentCultureIgnoreCase) >= 0 ||
            group.Key.IndexOf(text, StringComparison.OrdinalIgnoreCase) >= 0).ToArray();
    }

    /// <summary>Gets whether <paramref name="other"/> lists the same groups with the same counts and draw.</summary>
    public bool SameGroups(NetworkStatus? other) => other != null && GroupedMachines.Count == other.GroupedMachines.Count &&
        GroupedMachines.Zip(other.GroupedMachines, (a, b) => a.Key == b.Key && a.Display == b.Display &&
            a.Count == b.Count && a.IdlePowerUsage == b.IdlePowerUsage).All(same => same);

    /// <summary>Formats an amount with grouped digits, shortened to thousands such as <c>123k</c> from 100,000 up.</summary>
    public static string FormatAmount(long amount) =>
        Math.Abs(amount) >= 100_000
            ? (amount / 1000).ToString("N0", CultureInfo.CurrentCulture) + "k"
            : amount.ToString("N0", CultureInfo.CurrentCulture);
}
