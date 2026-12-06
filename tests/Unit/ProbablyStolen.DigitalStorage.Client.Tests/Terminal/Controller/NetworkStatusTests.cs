using System;
using System.Linq;
using NUnit.Framework;
using ProbablyStolen.DigitalStorage.Client.Network;
using ProbablyStolen.DigitalStorage.Client.Terminal.Features.Controller;

namespace ProbablyStolen.DigitalStorage.Client.Tests.Terminal.Controller;

[TestFixture]
public sealed class NetworkStatusTests
{
    private static NetworkStatus Status(GridNetworkDisplayStatus state = GridNetworkDisplayStatus.Online,
        long? stored = 500, long max = 1000, long idle = 10, params (string, string, long)[] machines) =>
        new(machines, state, stored, max, idle);

    [Test]
    public void Groups_CountMachinesOfOneKindAndSortByDrawThenName()
    {
        var status = Status(machines: new[]
        {
            ("drive", "Drive", 2L), ("terminal", "Terminal", 1L), ("drive", "Drive", 2L),
            ("bus", "Bus", 2L), ("controller", "Controller", 3L),
        });

        Assert.That(status.GroupedMachines.Select(group => (group.Key, group.Count, group.IdlePowerUsage)), Is.EqualTo(new[]
        {
            ("drive", 2, 4L), ("controller", 1, 3L), ("bus", 1, 2L), ("terminal", 1, 1L),
        }));
        Assert.That(status.GroupedMachines[0].UnitIdlePowerUsage, Is.EqualTo(2));
        Assert.That(status.MachineCount, Is.EqualTo(5));
    }

    [Test]
    public void Groups_WithEqualDrawAreOrderedByName()
    {
        var status = Status(machines: new[] { ("b", "beta", 1L), ("a", "Alpha", 1L) });

        Assert.That(status.GroupedMachines.Select(group => group.Key), Is.EqualTo(new[] { "a", "b" }));
    }

    [Test]
    public void Filter_MatchesNameOrKeyIgnoringCaseAndEmptyQueryKeepsAll()
    {
        var status = Status(machines: new[] { ("digital_storage.drive", "Drive", 2L), ("digital_storage.terminal", "Terminal", 1L) });

        Assert.That(status.Filter("  dRi ").Select(group => group.Key), Is.EqualTo(new[] { "digital_storage.drive" }));
        Assert.That(status.Filter("TERMINAL").Select(group => group.Key), Is.EqualTo(new[] { "digital_storage.terminal" }));
        Assert.That(status.Filter(null), Has.Count.EqualTo(2));
        Assert.That(status.Filter("missing"), Is.Empty);
    }

    [Test]
    public void FillRatio_IsCappedAndZeroWithoutCapacityOrReading()
    {
        Assert.That(Status(stored: 250, max: 1000).FillRatio, Is.EqualTo(0.25f));
        Assert.That(Status(stored: 2000, max: 1000).FillRatio, Is.EqualTo(1f));
        Assert.That(Status(stored: 10, max: 0).FillRatio, Is.EqualTo(0f));
        Assert.That(Status(stored: null).FillRatio, Is.EqualTo(0f));
        Assert.That(Status(stored: null).StoredPower, Is.Null);
    }

    [Test]
    public void DrawExceedsCapacity_OnlyForUnpoweredNetworks()
    {
        Assert.That(Status(GridNetworkDisplayStatus.Unpowered, max: 100, idle: 101).DrawExceedsCapacity, Is.True);
        Assert.That(Status(GridNetworkDisplayStatus.Unpowered, max: 100, idle: 100).DrawExceedsCapacity, Is.False);
        Assert.That(Status(max: 100, idle: 101).DrawExceedsCapacity, Is.False, "the slot item pays the shortfall");
        Assert.That(Status(GridNetworkDisplayStatus.NoController, max: 0, idle: 5).DrawExceedsCapacity, Is.False);
    }

    [Test]
    public void SameGroups_ComparesKeysCountsAndDraw()
    {
        var one = Status(machines: new[] { ("drive", "Drive", 2L) });

        Assert.That(one.SameGroups(Status(stored: 1, machines: new[] { ("drive", "Drive", 2L) })), Is.True);
        Assert.That(one.SameGroups(Status(machines: new[] { ("drive", "Drive", 2L), ("drive", "Drive", 2L) })), Is.False);
        Assert.That(one.SameGroups(Status(machines: new[] { ("drive", "Drive", 3L) })), Is.False);
        Assert.That(one.SameGroups(null), Is.False);
    }

    [Test]
    public void Group_RejectsMissingKeyAndEmptyCount()
    {
        Assert.Throws<ArgumentException>(new Action(() => _ = new MachineGroup("", "x", 1, 0)));
        Assert.Throws<ArgumentOutOfRangeException>(new Action(() => _ = new MachineGroup("k", "x", 0, 0)));
        Assert.Throws<ArgumentOutOfRangeException>(new Action(() => _ = new MachineGroup("k", "x", 1, -1)));
    }
}
