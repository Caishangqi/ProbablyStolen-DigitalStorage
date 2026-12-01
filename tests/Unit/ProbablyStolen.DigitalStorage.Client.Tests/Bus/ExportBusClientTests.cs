using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using ProbablyStolen.DigitalStorage.Api.Stacks;
using ProbablyStolen.DigitalStorage.Client.Machines.Bus;
using ProbablyStolen.DigitalStorage.Client.Terminal.Features.IOBus;
using ProbablyStolen.DigitalStorage.Common.Contracts.Transfers;
using ProbablyStolen.DigitalStorage.Common.Domain.Machines.Bus;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage.Partition;

namespace ProbablyStolen.DigitalStorage.Client.Tests.Bus;

[TestFixture]
public sealed class ExportBusClientTests
{
    private static readonly IReadOnlyList<(int Ordinal, int X, int Y)> Row = new[] { (0, 0, 0), (1, 1, 0) };
    private static readonly BusLayoutDefinition Layout = IOBusLayout.Create();

    private static BusDraft Draft(IOBusKind kind, BusConfig config)
    {
        var next = 0;
        return new BusDraft(kind, config, false, () => Row, () => $"id{next++}");
    }

    private static BusSlotConfig Linked(int ordinal, bool listed) => BusSlotConfig.New(ordinal).With(target: BusTargetKey.Item(9, 0),
        lastPath: "shelf", itemRules: listed ? new[] { PartitionRule.ForSample("r", 0, new ItemKey("apple")) } : null);

    private static BusPanelState State(IOBusKind kind, BusConfig config, params int[] loops) =>
        BusPanelState.From(new BusPanelSnapshot(kind, Layout, 0, config, true, "network_status_online",
            new Dictionary<int, BusTargetStatus>(), new Dictionary<int, BusRunResult>(), loops));

    [Test]
    public void ExportDraft_KeepsSlotsWhitelists()
    {
        var draft = Draft(IOBusKind.Export, BusConfig.Of(new[] { Linked(0, true) }));
        draft.Open(0);
        var changes = 0;
        draft.Changed += () => changes++;

        Assert.That(draft.ToggleMode(), Is.False);
        Assert.That(draft.Config.TryGet(0, out var slot) && slot.Mode == PartitionMode.Whitelist, Is.True);
        Assert.That(changes, Is.Zero);
    }

    [Test]
    public void SetScheduling_ChangesOnlyAnExportBus()
    {
        var export = Draft(IOBusKind.Export, BusConfig.Empty);
        var import = Draft(IOBusKind.Import, BusConfig.Empty);
        var changes = 0;
        export.Changed += () => changes++;

        Assert.That(export.SetScheduling(BusSchedulingMode.Random), Is.True);
        Assert.That(export.SetScheduling(BusSchedulingMode.Random), Is.False, "An unchanged mode is not saved again.");
        Assert.That((export.Config.Scheduling, changes), Is.EqualTo((BusSchedulingMode.Random, 1)));
        Assert.That(import.SetScheduling(BusSchedulingMode.Random), Is.False);
    }

    [Test]
    public void LinkedExportSlotWithoutWhitelist_ShowsWhyItSendsNothing()
    {
        var state = State(IOBusKind.Export, BusConfig.Of(new[] { Linked(0, false), Linked(1, true) }));

        Assert.That(state.Slot(0)!.State, Is.EqualTo(BusSlotState.WhitelistEmpty));
        Assert.That(state.Slot(0)!.AdmitsEverything, Is.False);
        Assert.That(state.Slot(0)!.Tooltip.Select(line => line.Key), Does.Contain("bus_whitelist_empty"));
        Assert.That(state.Slot(1)!.State, Is.EqualTo(BusSlotState.Connected));
    }

    [Test]
    public void ImportSlotWithoutRules_StillMovesEverything()
    {
        var state = State(IOBusKind.Import, BusConfig.Of(new[] { Linked(0, false) }));

        Assert.That(state.Slot(0)!.State, Is.EqualTo(BusSlotState.Connected));
        Assert.That(state.Slot(0)!.AdmitsEverything, Is.True);
    }

    [Test]
    public void LoopSlots_CarryAWarning()
    {
        var state = State(IOBusKind.Export, BusConfig.Of(new[] { Linked(0, true), Linked(1, true) }), 1);

        Assert.That(state.Slot(0)!.LoopWarning, Is.False);
        Assert.That(state.Slot(1)!.LoopWarning, Is.True);
        Assert.That(state.Slot(1)!.Tooltip.Select(line => line.Key), Does.Contain("bus_loop_warning"));
    }

    [Test]
    public void ExportInfo_NamesTheSchedulingMode()
    {
        var export = State(IOBusKind.Export, BusConfig.Empty.With(BusSchedulingMode.RoundRobin));
        var import = State(IOBusKind.Import, BusConfig.Empty);

        Assert.That(export.Info.Any(line => line.Key == "bus_info_scheduling" &&
            ((PanelText)line.Args[0]).Key == "bus_scheduling_round_robin"), Is.True);
        Assert.That(import.Info.Any(line => line.Key == "bus_info_scheduling"), Is.False);
    }

    [Test]
    public void SchedulingButton_CyclesThroughTheThreeModes()
    {
        Assert.That(IOBusTerminalFeature.NextScheduling(BusSchedulingMode.Default), Is.EqualTo(BusSchedulingMode.RoundRobin));
        Assert.That(IOBusTerminalFeature.NextScheduling(BusSchedulingMode.RoundRobin), Is.EqualTo(BusSchedulingMode.Random));
        Assert.That(IOBusTerminalFeature.NextScheduling(BusSchedulingMode.Random), Is.EqualTo(BusSchedulingMode.Default));
        Assert.That(IOBusTerminalFeature.SchedulingAppearance(BusSchedulingMode.Random).IconKey, Is.EqualTo("button_bus_schedule_random"));

        var appearance = IOBusTerminalFeature.SchedulingAppearance(BusSchedulingMode.RoundRobin);
        Assert.That(appearance.TooltipKey, Is.EqualTo("bus_scheduling_button"));
        Assert.That(appearance.DetailKeys, Is.EqualTo(new[] { "bus_scheduling_round_robin", "bus_scheduling_round_robin_desc" }),
            "The mode's name goes under the heading and its description under the name.");
    }
}
