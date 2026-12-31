using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using ProbablyStolen.DigitalStorage.Api.Config;
using ProbablyStolen.DigitalStorage.Api.Networking.Energy;
using ProbablyStolen.DigitalStorage.Common.Domain.Network;
using ProbablyStolen.DigitalStorage.Common.Domain.Network.Energy;
using ProbablyStolen.DigitalStorage.Common.Ports;

namespace ProbablyStolen.DigitalStorage.Common.Tests;

[TestFixture]
public sealed class EnergyServiceTests
{
    private const long BufferCapacity = 100;
    private readonly GridPartitioner _partitioner = new();

    // Controller (3) + drive (2) + terminal (1): standby draw 6.
    private Grid Network(params GridNodeKind[] extraControllers)
    {
        var nodes = new List<GridNode>
        {
            new(0, GridNodeKind.Controller, 3),
            new(1, GridNodeKind.Drive, 2, 0, 14),
            new(2, GridNodeKind.Terminal, 1)
        };
        var edges = new List<GridConnection> { new(0, 1), new(1, 2) };
        foreach (var _ in extraControllers)
        {
            nodes.Add(new GridNode(nodes.Count, GridNodeKind.Controller, 3));
            edges.Add(new GridConnection(nodes.Count - 2, nodes.Count - 1));
        }

        return _partitioner.Partition(nodes, edges)[0];
    }

    private static EnergyService Create(Grid grid, FakeBalance buffer, FakeBalance? battery = null,
        long batteryCapacity = 0, IFallbackSupplyPort? fallback = null) =>
        EnergyService.Create(grid, _ => buffer, BufferCapacity,
            battery == null ? null : new SlotBattery(battery, batteryCapacity), fallback);

    [Test]
    public void Totals_SumBufferAndBattery()
    {
        var service = Create(Network(), new FakeBalance(60), new FakeBalance(300), 1000);

        Assert.That(service.GetStoredPower(), Is.EqualTo(360));
        Assert.That(service.GetMaxStoredPower(), Is.EqualTo(1100));
        Assert.That(service.GetIdlePowerUsage(), Is.EqualTo(6));
        Assert.That(service.GetChannelPowerUsage(), Is.Zero);
    }

    [Test]
    public void OnlyControllersHoldBuffers()
    {
        var grid = Network();
        var balances = grid.Nodes.ToDictionary(node => node.Id, _ => new FakeBalance(50));
        var service = EnergyService.Create(grid, node => balances[node.Id], BufferCapacity);

        Assert.That(service.GetStoredPower(), Is.EqualTo(50));
        Assert.That(service.GetMaxStoredPower(), Is.EqualTo(BufferCapacity));
    }

    [Test]
    public void Extract_DrainsBatteryBeforeBuffer()
    {
        var buffer = new FakeBalance(100);
        var battery = new FakeBalance(20);
        var service = Create(Network(), buffer, battery, 1000);

        var taken = service.ExtractPower(30, Actionable.Modulate, PowerMultiplier.One);

        Assert.That(taken, Is.EqualTo(30));
        Assert.That(battery.Amount, Is.Zero);
        Assert.That(buffer.Amount, Is.EqualTo(90));
    }

    [Test]
    public void Inject_FillsBufferThenBatteryAndReturnsRemainder()
    {
        var buffer = new FakeBalance(90);
        var battery = new FakeBalance(995);
        var service = Create(Network(), buffer, battery, 1000);

        var remainder = service.InjectPower(20, Actionable.Modulate);

        Assert.That(remainder, Is.EqualTo(5));
        Assert.That(buffer.Amount, Is.EqualTo(100));
        Assert.That(battery.Amount, Is.EqualTo(1000));
    }

    [Test]
    public void FeeTakenFromBattery_CanBeReturnedWhileBufferIsFull()
    {
        var buffer = new FakeBalance(100);
        var battery = new FakeBalance(500);
        var service = Create(Network(), buffer, battery, 1000);

        Assert.That(service.ExtractPower(7, Actionable.Modulate, PowerMultiplier.One), Is.EqualTo(7));
        var reread = Create(Network(), buffer, battery, 1000);
        Assert.That(reread.InjectPower(7, Actionable.Modulate), Is.Zero);
        Assert.That(buffer.Amount + battery.Amount, Is.EqualTo(600));
    }

    [Test]
    public void Simulate_ChangesNothing()
    {
        var buffer = new FakeBalance(100);
        var battery = new FakeBalance(25);
        var service = Create(Network(), buffer, battery, 1000);

        Assert.That(service.ExtractPower(500, Actionable.Simulate, PowerMultiplier.One), Is.EqualTo(125));
        Assert.That(service.InjectPower(5000, Actionable.Simulate), Is.EqualTo(5000 - 975));
        Assert.That(buffer.Writes + battery.Writes, Is.Zero);
    }

    [Test]
    public void BufferAboveCapacity_IsKeptAndOnlyDrains()
    {
        var buffer = new FakeBalance(1500);
        var service = Create(Network(), buffer);

        Assert.That(service.GetStoredPower(), Is.EqualTo(1500));
        Assert.That(service.InjectPower(10, Actionable.Modulate), Is.EqualTo(10));
        Assert.That(service.ExtractPower(100, Actionable.Modulate, PowerMultiplier.One), Is.EqualTo(100));
        Assert.That(buffer.Amount, Is.EqualTo(1400));
    }

    [Test]
    public void Refill_MovesBatteryEnergyIntoBufferRoomOnly()
    {
        var buffer = new FakeBalance(40);
        var battery = new FakeBalance(500);
        var service = Create(Network(), buffer, battery, 1000);

        Assert.That(service.Refill(), Is.EqualTo(60));
        Assert.That(buffer.Amount, Is.EqualTo(100));
        Assert.That(battery.Amount, Is.EqualTo(440));
        Assert.That(service.GetStoredPower(), Is.EqualTo(540));
        Assert.That(service.Refill(), Is.Zero);
    }

    [Test]
    public void Refill_RefusedWriteMovesNothing()
    {
        var buffer = new FakeBalance(0) { RefuseWrites = true };
        var battery = new FakeBalance(500);
        var service = Create(Network(), buffer, battery, 1000);

        Assert.That(service.Refill(), Is.Zero);
        Assert.That(battery.Amount, Is.EqualTo(500));
    }

    [Test]
    public void Settle_PaysFromBatteryThenBuffer()
    {
        var buffer = new FakeBalance(100);
        var battery = new FakeBalance(3);
        var service = Create(Network(), buffer, battery, 1000);

        var result = service.SettleCycle();

        Assert.That(result.Status, Is.EqualTo(EnergySettlementStatus.Paid));
        Assert.That(result.FromStorage, Is.EqualTo(6));
        Assert.That(battery.Amount, Is.Zero);
        Assert.That(buffer.Amount, Is.EqualTo(97));
    }

    [Test]
    public void Settle_InsufficientTakesNothing()
    {
        var buffer = new FakeBalance(3);
        var battery = new FakeBalance(2);
        var service = Create(Network(), buffer, battery, 1000);

        var result = service.SettleCycle();

        Assert.That(result.Status, Is.EqualTo(EnergySettlementStatus.Unpaid));
        Assert.That(buffer.Writes + battery.Writes, Is.Zero);
        Assert.That(service.IsNetworkPowered(), Is.False);
    }

    [Test]
    public void Settle_FallbackPaysShortfallBeforeBufferChanges()
    {
        var fallback = new FakeFallback(true);
        var buffer = new FakeBalance(4);
        var service = Create(Network(), buffer, fallback: fallback);

        var result = service.SettleCycle();

        Assert.That(result.Status, Is.EqualTo(EnergySettlementStatus.Paid));
        Assert.That(result.FromStorage, Is.EqualTo(4));
        Assert.That(result.FromFallback, Is.EqualTo(2));
        Assert.That(fallback.Paid, Is.EqualTo(2));
        Assert.That(buffer.Amount, Is.Zero);
    }

    [Test]
    public void Settle_RefusingFallbackTakesNothing()
    {
        var buffer = new FakeBalance(4);
        var service = Create(Network(), buffer, fallback: new FakeFallback(false));

        Assert.That(service.SettleCycle().Status, Is.EqualTo(EnergySettlementStatus.Unpaid));
        Assert.That(buffer.Amount, Is.EqualTo(4));
    }

    [Test]
    public void Powered_WhenTheFallbackCoversTheShortfall()
    {
        Assert.That(Create(Network(), new FakeBalance(2), fallback: new FakeFallback(true)).IsNetworkPowered(), Is.True);
        Assert.That(Create(Network(), new FakeBalance(2), fallback: new FakeFallback(false)).IsNetworkPowered(), Is.False);
    }

    [Test]
    public void InfiniteSource_PowersAnyDrawWithoutTouchingBalances()
    {
        var buffer = new FakeBalance(0);
        var grid = _partitioner.Partition(new[] { new GridNode(0, GridNodeKind.Controller, 5000) }, new GridConnection[0])[0];
        var service = EnergyService.Create(grid, _ => buffer, BufferCapacity, infinite: new InfiniteEnergyStorage());

        Assert.That(service.IsNetworkPowered(), Is.True);
        Assert.That(service.CanSpare(1_000_000), Is.True);
        Assert.That(service.ExtractPower(1_000_000, Actionable.Modulate, PowerMultiplier.One), Is.EqualTo(1_000_000));
        Assert.That(service.SettleCycle().Status, Is.EqualTo(EnergySettlementStatus.Paid));
        Assert.That(buffer.Writes, Is.Zero);
        Assert.That(service.GetStoredPower(), Is.Zero);
        Assert.That(service.GetMaxStoredPower(), Is.EqualTo(BufferCapacity));
    }

    [Test]
    public void InfiniteSource_FillsTheBufferBeforeAbsorbingTheRest()
    {
        var buffer = new FakeBalance(40);
        var infinite = new InfiniteEnergyStorage();
        var service = EnergyService.Create(Network(), _ => buffer, BufferCapacity, infinite: infinite);

        Assert.That(service.InjectPower(10, Actionable.Modulate), Is.Zero);
        Assert.That(buffer.Amount, Is.EqualTo(50));
        Assert.That(service.Funnel(infinite), Is.EqualTo(50));
        Assert.That(service.InjectPower(10, Actionable.Modulate), Is.Zero);
        Assert.That(buffer.Amount, Is.EqualTo(BufferCapacity));
    }

    [Test]
    public void InfiniteSource_DoesNotHideAConflictOrAnUnreadableBuffer()
    {
        var infinite = new InfiniteEnergyStorage();
        var conflict = EnergyService.Create(Network(GridNodeKind.Controller), _ => new FakeBalance(0), BufferCapacity, infinite: infinite);
        var unreadable = EnergyService.Create(Network(), _ => new FakeBalance(0) { Readable = false }, BufferCapacity, infinite: infinite);

        foreach (var service in new[] { conflict, unreadable })
        {
            Assert.That(service.IsNetworkPowered(), Is.False);
            Assert.That(service.CanSpare(1), Is.False);
            Assert.That(service.ExtractPower(1, Actionable.Modulate, PowerMultiplier.One), Is.Zero);
        }
    }

    [Test]
    public void CanSpare_KeepsANightOfStandbyDraw()
    {
        var service = Create(Network(), new FakeBalance(10));

        Assert.That(service.CanSpare(4), Is.True);
        Assert.That(service.CanSpare(5), Is.False);
    }

    [Test]
    public void ControllerConflict_NeitherChargesNorPays()
    {
        var buffer = new FakeBalance(500);
        var service = Create(Network(GridNodeKind.Controller), buffer);

        Assert.That(service.SettleCycle().Status, Is.EqualTo(EnergySettlementStatus.NoController));
        Assert.That(service.InjectPower(10, Actionable.Modulate), Is.EqualTo(10));
        Assert.That(service.Funnel(new FakeSource(100)), Is.Zero);
        Assert.That(service.Refill(), Is.Zero);
        Assert.That(service.IsNetworkPowered(), Is.False);
        Assert.That(buffer.Writes, Is.Zero);
    }

    [Test]
    public void UnreadableBattery_IsUnavailableNotEmpty()
    {
        var buffer = new FakeBalance(100);
        var battery = new FakeBalance(100) { Readable = false };
        var service = Create(Network(), buffer, battery, 1000);

        Assert.That(service.IsAvailable, Is.False);
        Assert.That(service.SettleCycle().Status, Is.EqualTo(EnergySettlementStatus.Unavailable));
        Assert.That(service.IsNetworkPowered(), Is.False);
        Assert.That(service.InjectPower(10, Actionable.Modulate), Is.EqualTo(10));
        Assert.That(buffer.Writes + battery.Writes, Is.Zero);
    }

    [Test]
    public void Funnel_TopsUpTheBufferOnly()
    {
        var buffer = new FakeBalance(30);
        var source = new FakeSource(5000);
        var service = Create(Network(), buffer);

        var stored = service.Funnel(source);

        Assert.That(stored, Is.EqualTo(70));
        Assert.That(source.Remaining, Is.EqualTo(4930));
        Assert.That(buffer.Amount, Is.EqualTo(BufferCapacity));
    }

    [Test]
    public void Funnel_RefusedWriteReturnsEnergyToSource()
    {
        var buffer = new FakeBalance(0) { RefuseWrites = true };
        var source = new FakeSource(100);

        Assert.That(Create(Network(), buffer).Funnel(source), Is.Zero);
        Assert.That(source.Remaining, Is.EqualTo(100));
    }

    [Test]
    public void FailedRestore_ThrowsLedgerException()
    {
        var buffer = new FakeBalance(0) { RefuseRestore = true };
        var battery = new FakeBalance(0) { RefuseWrites = true };
        var service = Create(Network(), buffer, battery, 1000);

        Assert.Throws<EnergyLedgerException>(new System.Action(() => service.InjectPower(110, Actionable.Modulate)));
    }

    [Test]
    public void Conservation_OldTotalPlusInputEqualsNewTotalPlusUse()
    {
        var buffer = new FakeBalance(10);
        var battery = new FakeBalance(4);
        var source = new FakeSource(500);
        var input = Create(Network(), buffer).Funnel(source);
        var used = Create(Network(), buffer, battery, 1000, new FakeFallback(false)).SettleCycle().FromStorage;

        Assert.That(10 + 4 + input, Is.EqualTo(buffer.Amount + battery.Amount + used));
    }

    [Test]
    public void ZeroDraw_NeedsOneUnitToBePowered()
    {
        var nodes = new[] { new GridNode(0, GridNodeKind.Controller, 0) };
        var grid = _partitioner.Partition(nodes, new GridConnection[0])[0];
        Assert.That(Create(grid, new FakeBalance(0)).IsNetworkPowered(), Is.False);
        Assert.That(Create(grid, new FakeBalance(1)).IsNetworkPowered(), Is.True);
        Assert.That(Create(grid, new FakeBalance(0), new FakeBalance(1), 10).IsNetworkPowered(), Is.True);
    }

    [Test]
    public void AccessRestriction_ReadAllowsOnlyExtraction()
    {
        Assert.That(AccessRestriction.Read.IsAllowExtraction(), Is.True);
        Assert.That(AccessRestriction.Read.IsAllowInsertion(), Is.False);
        Assert.That(AccessRestriction.ReadWrite.IsAllowInsertion(), Is.True);
        Assert.That(AccessRestriction.NoAccess.IsAllowExtraction(), Is.False);
    }

    private sealed class FakeBalance : IEnergyBalancePort
    {
        internal FakeBalance(long amount) => Amount = amount;

        internal long Amount { get; private set; }

        internal int Writes { get; private set; }

        internal bool Readable { get; set; } = true;

        internal bool RefuseWrites { get; set; }

        internal bool RefuseRestore { get; set; }

        private bool _written;

        public bool TryRead(out long amount)
        {
            amount = Amount;
            return Readable;
        }

        public bool TryWrite(long expected, long replacement)
        {
            if (RefuseWrites || expected != Amount || (_written && RefuseRestore)) return false;
            Amount = replacement;
            Writes++;
            _written = true;
            return true;
        }
    }

    private sealed class FakeFallback : IFallbackSupplyPort
    {
        private readonly bool _pays;

        internal FakeFallback(bool pays) => _pays = pays;

        internal long Paid { get; private set; }

        public bool CanSupply(long amount) => _pays;

        public bool TrySupply(long amount)
        {
            if (!_pays) return false;
            Paid += amount;
            return true;
        }
    }

    private sealed class FakeSource : IEnergyFunnelSourcePort
    {
        internal FakeSource(long remaining) => Remaining = remaining;

        internal long Remaining { get; private set; }

        public long Take(long maximum)
        {
            var taken = System.Math.Min(maximum, Remaining);
            Remaining -= taken;
            return taken;
        }

        public bool TryReturn(long amount)
        {
            Remaining += amount;
            return true;
        }
    }
}
