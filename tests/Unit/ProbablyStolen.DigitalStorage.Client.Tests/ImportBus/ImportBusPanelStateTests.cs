using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using ProbablyStolen.DigitalStorage.Api.Stacks;
using ProbablyStolen.DigitalStorage.Client.Machines.ImportBus;
using ProbablyStolen.DigitalStorage.Common.Contracts.Transfers;
using ProbablyStolen.DigitalStorage.Common.Domain.Machines.Bus;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage.Partition;

namespace ProbablyStolen.DigitalStorage.Client.Tests.ImportBus;

[TestFixture]
public sealed class ImportBusPanelStateTests
{
    private static readonly BusLayoutDefinition Layout = ImportBusLayout.Create();

    private static ImportBusPanelState State(int modules, IEnumerable<ImportBusSlotConfig> slots,
        Dictionary<int, BusTargetStatus>? targets = null, Dictionary<int, ImportBusRunResult>? results = null, bool readable = true) =>
        ImportBusPanelState.From(new ImportBusPanelSnapshot(Layout, modules, ImportBusConfig.Of(slots), readable, "bus_status_online",
            targets ?? new Dictionary<int, BusTargetStatus>(), results ?? new Dictionary<int, ImportBusRunResult>()));

    private static ImportBusSlotConfig Linked(int ordinal) =>
        ImportBusSlotConfig.New(ordinal).With(target: BusTargetKey.Item(5, 0), lastPath: "shelf");

    [Test]
    public void EachSlotShowsOneOfFiveStates()
    {
        var state = State(0, new[] { ImportBusSlotConfig.New(1), Linked(2), Linked(3) },
            new Dictionary<int, BusTargetStatus> { [2] = BusTargetStatus.Connected, [3] = BusTargetStatus.Lost });

        Assert.That(state.Slot(0)!.State, Is.EqualTo(ImportBusSlotState.Empty));
        Assert.That(state.Slot(1)!.State, Is.EqualTo(ImportBusSlotState.Unlinked));
        Assert.That(state.Slot(2)!.State, Is.EqualTo(ImportBusSlotState.Connected));
        Assert.That(state.Slot(3)!.State, Is.EqualTo(ImportBusSlotState.Lost));
        Assert.That(state.Slot(3)!.Tooltip.Select(line => line.Key), Does.Contain("bus_slot_last_path"));
    }

    [Test]
    public void EmptyTarget_StaysConnectedWithAZeroResult()
    {
        var state = State(0, new[] { Linked(2) }, new Dictionary<int, BusTargetStatus> { [2] = BusTargetStatus.Connected },
            new Dictionary<int, ImportBusRunResult> { [2] = ImportBusRunResult.Nothing });

        Assert.That(state.Slot(2)!.State, Is.EqualTo(ImportBusSlotState.Connected));
        Assert.That(state.Info.Any(line => line.Key == "bus_info_moved" && (int)line.Args[0] == 0), Is.True);
        Assert.That(state.Info.Select(line => line.Key).First(), Is.EqualTo("bus_info_state"));
    }

    [Test]
    public void AfterRemovingModules_ConfiguredSlotsBeyondTheStageAreGreyedInPlace()
    {
        // Ordinal 30 needs stage 2 (36 slots); with one module only 20 slots are active.
        var state = State(1, new[] { Linked(30), Linked(5) });

        Assert.That(state.DrawStage.Index, Is.EqualTo(2));
        Assert.That(state.CurrentSlotCount, Is.EqualTo(20));
        Assert.That(state.Slot(30)!.State, Is.EqualTo(ImportBusSlotState.OutOfStage));
        Assert.That(state.Slot(30)!.NeededModules, Is.EqualTo(2));
        Assert.That(state.Slot(25), Is.Null, "empty slots beyond the stage are not drawn");
        Assert.That(state.Slots.Count(slot => slot.Ordinal < 20), Is.EqualTo(20));
        var stage2 = Layout.Stages[2].Slots.Single(slot => slot.Ordinal == 30);
        Assert.That((state.Slot(30)!.X, state.Slot(30)!.Y), Is.EqualTo((stage2.X, stage2.Y)));
    }

    [Test]
    public void WithoutAnyRule_TheSlotWarnsThatItMovesEverything()
    {
        var listed = ImportBusSlotConfig.New(1).With(itemRules: new[] { PartitionRule.ForSample("r", 0, new ItemKey("apple")) });
        var state = State(0, new[] { ImportBusSlotConfig.New(0), listed });

        Assert.That(state.Slot(0)!.MovesEverything, Is.True);
        Assert.That(state.Slot(0)!.Tooltip.Select(line => line.Key), Does.Contain("bus_moves_everything"));
        Assert.That(state.Slot(1)!.MovesEverything, Is.False);
    }

    [Test]
    public void UnreadableConfiguration_ShowsTheProblemAndNoActionHints()
    {
        var state = State(0, new ImportBusSlotConfig[0], readable: false);

        Assert.That(state.Readable, Is.False);
        Assert.That(((PanelText)state.Info[0].Args[0]).Key, Is.EqualTo("bus_status_config_unreadable"));
        Assert.That(state.Slot(0)!.Tooltip.Select(line => line.Key), Does.Not.Contain("slot_hint_double"));
    }

    [Test]
    public void EmptySlotTooltip_OnlyOffersConfiguration()
    {
        Assert.That(State(0, new ImportBusSlotConfig[0]).Slot(4)!.Tooltip.Select(line => line.Key),
            Is.EqualTo(new[] { "bus_slot_empty", "partition_hint_title", "slot_hint_double" }));
    }
}
