using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using ProbablyStolen.DigitalStorage.Api.Networking.Security;
using ProbablyStolen.DigitalStorage.Api.Stacks;
using ProbablyStolen.DigitalStorage.Common.Application.Storage;
using ProbablyStolen.DigitalStorage.Common.Application.Transfers;
using ProbablyStolen.DigitalStorage.Common.Contracts.Storage;
using ProbablyStolen.DigitalStorage.Common.Contracts.Transfers;
using ProbablyStolen.DigitalStorage.Common.Domain.Machines.Bus;
using ProbablyStolen.DigitalStorage.Common.Domain.Machines.Bus.Quantity;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage.Fluids;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage.Partition;
using ProbablyStolen.DigitalStorage.Common.Ports;

namespace ProbablyStolen.DigitalStorage.IntegrationTests;

/// <summary>Bus moves over the real transfer service and cell inventory, with buckets and containers in memory.</summary>
[TestFixture]
public sealed class FluidBusWorkTests
{
    private const long Ml = 1_000;
    private static readonly FluidKey Water = FluidKey.Of("water");
    private static readonly FluidKey Alcohol = FluidKey.Of("alcohol");
    private static readonly FluidCellUsage Usage = FluidCellUsage.Of(StorageTier.All[0]);
    private readonly RestockLatch _latch = new();
    private MemoryFluidBucketPort _port = null!;
    private Mover _mover = null!;

    [SetUp]
    public void SetUp()
    {
        _port = new MemoryFluidBucketPort { Spares = 4 };
        _mover = new Mover();
    }

    [Test]
    public void Import_WithoutRules_PoursEverythingIntoTheNetwork()
    {
        var bottle = new Container(Mix((Water, 300 * Ml)));

        var (result, more) = Import(bottle, Slot());

        Assert.That((result.MovedUnits, result.StuckUnits, more), Is.EqualTo((300 * Ml, 0L, false)));
        Assert.That(bottle.Contents.IsEmpty, Is.True);
        Assert.That(_port.ContentsOf(0).Get(Water), Is.EqualTo(300 * Ml));
    }

    [TestCase(PartitionMode.Whitelist, false)]
    [TestCase(PartitionMode.Blacklist, true)]
    public void Import_ListMode_DecidesOverTheWholeBatch(PartitionMode mode, bool moves)
    {
        var bottle = new Container(Mix((Water, 10 * Ml)));

        var (result, _) = Import(bottle, Slot(Rule("a", Alcohol)).With(mode: mode));

        Assert.That(result.MovedUnits, Is.EqualTo(moves ? 10 * Ml : 0));
        Assert.That(bottle.Contents.IsEmpty, Is.EqualTo(moves));
    }

    [Test]
    public void Import_MixesByDefaultIntoABucketThatTakesAnything()
    {
        _port.Fill(0, Mix((Alcohol, 10 * Ml)));

        var (result, _) = Import(new Container(Mix((Water, 10 * Ml))), Slot());

        Assert.That(result.MovedUnits, Is.EqualTo(10 * Ml));
        Assert.That(_port.ContentsOf(0).Total, Is.EqualTo(20 * Ml));
    }

    [Test]
    public void Import_SourceFloor_LeavesThatMuchInTheContainer()
    {
        var bottle = new Container(Mix((Water, 300 * Ml)));

        Import(bottle, Slot(Rule("w", Water)), Limits(AdvancedLogisticsNode.ForFluid("w", sourceFloor: QuantityLimit.OfVolume(50 * Ml))));

        Assert.That(bottle.Contents.Total, Is.EqualTo(50 * Ml));
    }

    [Test]
    public void Export_AnotherRuleTakesTheHeldLiquid_ReportsNoMismatch()
    {
        _port.Fill(0, Mix((Water, 50 * Ml)));
        var bottle = new Container(FluidMixture.Empty, 200 * Ml);

        var run = Export(new[] { Out(0, bottle, Rule("w", Water), Rule("a", Alcohol).At(1)) });

        Assert.That((run.Results[0].MovedUnits, run.Results[0].ReasonKey), Is.EqualTo((50 * Ml, (string?)null)));
    }

    [Test]
    public void Import_Offline_LeavesTheLiquidAndSaysWhy()
    {
        var bottle = new Container(Mix((Water, 10 * Ml)));
        var scene = new FluidTransferScene(false, bottle, Array.Empty<FluidCellMount>(), new Guard());

        var (result, _) = FluidBusWork.Import(0, new BusFluidFilter(IOBusKind.Import, Slot()), BusQuantityPolicySource.Unlimited, _latch,
            scene, _mover);

        Assert.That((result.StuckUnits, result.ReasonKey), Is.EqualTo((10 * Ml, FluidBusWork.OfflineReason)));
        Assert.That(_mover.Requests, Is.Zero);
    }

    [Test]
    public void Import_Unconfirmed_StopsWithAFaultAndIsNotRepeated()
    {
        _mover.Forced = FluidTransferOutcome.Uncertain;

        var (result, more) = Import(new Container(Mix((Water, 10 * Ml))), Slot());

        Assert.That((result.Wait, result.ReasonKey, more), Is.EqualTo((BusWait.Fault, FluidBusWork.UncertainReason, false)));
        Assert.That(_mover.Requests, Is.EqualTo(1));
    }

    [Test]
    public void Export_FillsTheContainerToItsCapacity()
    {
        _port.Fill(0, Mix((Water, 500 * Ml)));
        var bottle = new Container(FluidMixture.Empty, 200 * Ml);

        var run = Export(new[] { Out(0, bottle, Rule("w", Water)) });

        Assert.That(run.Results[0].MovedUnits, Is.EqualTo(200 * Ml));
        Assert.That(bottle.Contents.Get(Water), Is.EqualTo(200 * Ml));
        Assert.That(_port.ContentsOf(0).Total, Is.EqualTo(300 * Ml));
    }

    [Test]
    public void Export_NeverMixesIntoAContainerItsRuleDoesNotMatch()
    {
        _port.Fill(0, Mix((Water, 500 * Ml)));
        var bottle = new Container(Mix((Alcohol, 10 * Ml)));

        var run = Export(new[] { Out(0, bottle, Rule("w", Water)) });

        Assert.That((run.DidWork, run.Results[0].ReasonKey), Is.EqualTo((false, FluidBusWork.MismatchReason)));
        Assert.That(bottle.Contents.Total, Is.EqualTo(10 * Ml));
        Assert.That(_mover.Requests, Is.Zero);
    }

    [Test]
    public void Export_WithoutRules_SendsNothing()
    {
        _port.Fill(0, Mix((Water, 500 * Ml)));
        var bottle = new Container(FluidMixture.Empty);

        Assert.That(Export(new[] { Out(0, bottle) }).DidWork, Is.False);
        Assert.That(bottle.Contents.IsEmpty, Is.True);
    }

    [Test]
    public void Export_CeilingAndNetworkFloor_BoundTheVolume()
    {
        _port.Fill(0, Mix((Water, 500 * Ml)));
        var capped = new Container(FluidMixture.Empty);
        Export(new[] { Out(0, capped, Rule("w", Water)) },
            Limits(AdvancedLogisticsNode.ForFluid("w", targetCeiling: QuantityLimit.OfVolume(120 * Ml))));
        Assert.That(capped.Contents.Total, Is.EqualTo(120 * Ml));

        var kept = new Container(FluidMixture.Empty);
        var run = Export(new[] { Out(1, kept, Rule("w", Water)) },
            Limits(AdvancedLogisticsNode.ForFluid("w", sourceFloor: QuantityLimit.OfVolume(300 * Ml))));
        Assert.That(kept.Contents.Total, Is.EqualTo(80 * Ml));
        Assert.That(_port.ContentsOf(0).Total, Is.EqualTo(300 * Ml));
        Assert.That(run.Results[1].Wait, Is.EqualTo(BusWait.Items));
    }

    [Test]
    public void Export_LimitWaitingForANumber_BlocksItsRule()
    {
        _port.Fill(0, Mix((Water, 500 * Ml)));
        var bottle = new Container(FluidMixture.Empty);

        var run = Export(new[] { Out(0, bottle, Rule("w", Water)) },
            Limits(AdvancedLogisticsNode.ForFluid("w", targetCeiling: QuantityLimit.Pending)));

        Assert.That(run.DidWork, Is.False);
        Assert.That(bottle.Contents.IsEmpty, Is.True);
    }

    [Test]
    public void Export_OpensALaterSlotsCellsOnlyAfterTheEarlierSlotMoved()
    {
        _port.Fill(0, Mix((Water, 500 * Ml)));
        var first = new Container(FluidMixture.Empty, 100 * Ml);
        var second = new Container(FluidMixture.Empty, 100 * Ml);
        long seen = -1;
        var later = new FluidExportSlot(1, Filter(Rule("w", Water)), () =>
        {
            seen = first.Contents.Total;
            return Scene(second);
        });

        Export(new[] { Out(0, first, Rule("w", Water)), later });

        Assert.That(seen, Is.EqualTo(100 * Ml));
        Assert.That(second.Contents.Total, Is.EqualTo(100 * Ml));
    }

    private (BusRunResult Result, bool More) Import(Container container, BusSlotConfig slot, IBusQuantityPolicySource? policies = null) => FluidBusWork.Import(0, new BusFluidFilter(IOBusKind.Import, slot),
        policies ?? BusQuantityPolicySource.Unlimited, _latch, Scene(container), _mover);

    private ExportBusRun Export(IReadOnlyList<FluidExportSlot> slots, IBusQuantityPolicySource? policies = null) =>
        FluidBusWork.Export(slots, policies ?? BusQuantityPolicySource.Unlimited, BusSchedulingMode.Default, new BusScheduleCursor(),
            new Random(1), _latch, _mover);

    private FluidExportSlot Out(int ordinal, Container container, params BusFluidRule[] rules) =>
        new(ordinal, Filter(rules), () => Scene(container));

    private static BusFluidFilter Filter(params BusFluidRule[] rules) => new(IOBusKind.Export, Slot(rules));

    private FluidTransferScene Scene(Container container) => new(true, container, new[]
    {
        new FluidCellMount(1, new FluidCellInventory(Usage, FluidPartitionConfig.Of(Usage.RuleSlots,
            new[] { (0, new FluidRuleSlot(0, Array.Empty<FluidCondition>(), "any")) }, 1), _port, CellWriteState.Writable), 0)
    }, new Guard());

    private static BusSlotConfig Slot(params BusFluidRule[] rules) => BusSlotConfig.New(0).With(content: BusSlotContent.Fluids, fluidRules: rules);

    private static BusFluidRule Rule(string id, FluidKey liquid) =>
        new(id, 0, new[] { new FluidCondition(liquid, PartitionOperator.Contains) });

    private static IBusQuantityPolicySource Limits(params AdvancedLogisticsNode[] nodes) =>
        BusQuantityPolicySource.Of(AdvancedLogisticsConfig.Of(nodes));

    private static FluidMixture Mix(params (FluidKey Key, long Amount)[] parts) =>
        FluidMixture.Of(parts.Select(part => new KeyValuePair<FluidKey, long>(part.Key, part.Amount)));

    private sealed class Mover : IFluidBusMover
    {
        private readonly FluidTransferService _service = new(new FluidOperationLedger(), ActionSource.OfPlayer("tester"));
        internal int Requests { get; private set; }
        internal FluidTransferOutcome? Forced { get; set; }

        public FluidTransferResult Execute(FluidTransferKind kind, FluidBucketTarget? target, long amount, FluidTransferScene scene)
        {
            var request = new FluidTransferRequest(++Requests, kind, target, amount);
            if (Forced == FluidTransferOutcome.Uncertain)
                ((Container)scene.Container!).Outcome = FluidWriteOutcome.Mismatch;
            return _service.Execute(request, scene);
        }

        public bool IsCurrent(int ordinal) => true;

        public string? ReasonKey(FluidTransferOutcome outcome, FluidStoreReason reason) => reason.ToString();
    }

    private sealed class Guard : IFluidCellGuard
    {
        public void Protect(int cellToken)
        {
        }
    }

    private sealed class Container : IFluidEndpoint
    {
        private readonly long _capacity;

        internal Container(FluidMixture contents, long capacity = 1_000 * Ml) => (Contents, _capacity) = (contents, capacity);

        internal FluidMixture Contents { get; private set; }

        internal FluidWriteOutcome? Outcome { get; set; }

        public FluidMixture Read() => Contents;

        public long GetCapacity() => _capacity;

        public FluidWriteOutcome Write(FluidMixture next)
        {
            if (Outcome is { } forced)
            {
                // The first write changes the liquid without confirming it, and the restoring one is refused.
                Outcome = FluidWriteOutcome.Refused;
                if (forced == FluidWriteOutcome.Mismatch) Contents = next;
                return forced;
            }

            if (next.Total > _capacity) return FluidWriteOutcome.Refused;
            Contents = next;
            return FluidWriteOutcome.Written;
        }
    }
}
