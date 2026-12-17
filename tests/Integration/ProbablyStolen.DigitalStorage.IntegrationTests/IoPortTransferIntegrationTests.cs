using System;
using System.Linq;
using NUnit.Framework;
using ProbablyStolen.DigitalStorage.Api.Config;
using ProbablyStolen.DigitalStorage.Api.Networking.Energy;
using ProbablyStolen.DigitalStorage.Client.Terminal.Presentation;
using ProbablyStolen.DigitalStorage.Common.Contracts.Transfers;
using ProbablyStolen.DigitalStorage.Common.Diagnostics;
using ProbablyStolen.DigitalStorage.Common.Domain.Machines;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage;
using ProbablyStolen.DigitalStorage.Platform.Network;
using ProbablyStolen.DigitalStorage.Platform.Content;
using ProbablyStolen.DigitalStorage.Platform.Energy;
using ProbablyStolen.DigitalStorage.Platform.Storage;

namespace ProbablyStolen.DigitalStorage.IntegrationTests;

[TestFixture]
public sealed class IoPortTransferIntegrationTests
{
    [Test]
    public void Forward_OneSecondMovesEveryWholeRootAndChargesOnce()
    {
        using var fixture = new IoPortTransferFixture(IoPortDirection.Forward);
        var source = fixture.Left[0].childItem!;
        var roots = new[] { fixture.AddRoot(source, 51), fixture.AddRoot(source, 52), fixture.AddRoot(source, 53) };
        roots[0].unitCount = 3;

        var display = fixture.Callback();

        Assert.That(display.Status, Is.EqualTo(IoPortRuntimeStatus.Working));
        Assert.That(fixture.Roots(source), Is.Empty);
        Assert.That(fixture.Roots(fixture.DriveCell!), Is.EquivalentTo(roots));
        Assert.That(roots[0].unitCount, Is.EqualTo(3));
        Assert.That((fixture.FeeDraws, fixture.Energy), Is.EqualTo((1, 99)));
        Assert.That(fixture.State.CommittedRoots(0, source.uniqueId), Is.EqualTo(3));
        Assert.That(display.Progress.Value, Is.EqualTo(1d));
    }

    [Test]
    public void Forward_StoredRootChangedWithoutAReport_KeepsTheContentsAndMovesItAfterwards()
    {
        using var fixture = new IoPortTransferFixture(IoPortDirection.Forward);
        var source = fixture.Left[0].childItem!;
        var root = fixture.AddRoot(source, 51);
        var usage = BasicCellHandler.Instance.LoadView(source, CellWriteState.Writable).Usage;
        root.identifier = "test.changed";

        fixture.Callback();

        Assert.That(fixture.Logs, Has.Some.Contain("StoredRootChanged"));
        Assert.That(fixture.Roots(source), Is.EqualTo(new[] { root }), "Nothing moved.");
        Assert.That(BasicCellHandler.Instance.LoadView(source, CellWriteState.Writable).Usage, Is.SameAs(usage));
        Assert.That(usage.Types.Keys.Single(), Is.EqualTo(StorageService.Identify(root)));

        fixture.CallbackAfterRetry();

        Assert.That(fixture.Roots(fixture.DriveCell!), Is.EqualTo(new[] { root }));
    }

    [Test]
    public void Fee_SignalsTheStoredEnergyChangeOnlyWhenCharged()
    {
        using var fixture = new IoPortTransferFixture(IoPortDirection.Forward);
        var changes = 0;
        using var subscription = fixture.NetworkEvents.SubscribeEnergyChanged(() => changes++);
        var source = fixture.Left[0].childItem!;
        fixture.AddRoot(source, 91);
        Assert.That(fixture.Coordinator.TryChangeSettings(fixture.Machine, settings => settings.WithRunning(false)), Is.True);

        fixture.Callback();
        Assert.That(changes, Is.Zero, "A paused port takes no fee.");

        Assert.That(fixture.Coordinator.TryChangeSettings(fixture.Machine, settings => settings.WithRunning(true)), Is.True);
        fixture.Callback();

        Assert.That((fixture.FeeDraws, changes), Is.EqualTo((1, 1)));
    }

    [Test]
    public void Reverse_FillsTheInputCellFromTheDrive()
    {
        using var fixture = new IoPortTransferFixture(IoPortDirection.Reverse, completion: IoPortCompletionMode.Full);
        var target = fixture.Left[0].childItem!;
        var root = fixture.AddRoot(fixture.DriveCell!, 61);

        fixture.Callback();

        Assert.That(fixture.Roots(fixture.DriveCell!), Is.Empty);
        Assert.That(fixture.Roots(target), Is.EqualTo(new[] { root }));
        Assert.That((fixture.FeeDraws, fixture.Energy), Is.EqualTo((1, 99)));
        Assert.That(fixture.Right[0].childItem, Is.Null, "The cell is not full, so it stays for more work.");
    }

    [Test]
    public void Reverse_ProgressCountsTheNetworkRootsTheCellStillAccepts()
    {
        using var fixture = new IoPortTransferFixture(IoPortDirection.Reverse, completion: IoPortCompletionMode.Full);
        fixture.AddRoot(fixture.DriveCell!, 131);
        fixture.AddRoot(fixture.DriveCell!, 132);
        fixture.Tuning.RootsPerSecond = 1;

        var half = fixture.Callback();
        var whole = fixture.Callback();

        Assert.That(half.Progress.Value, Is.EqualTo(0.5d), "One of two eligible network roots has moved.");
        Assert.That(whole.Progress.Value, Is.EqualTo(1d));
    }

    [Test]
    public void Reverse_NetworkLargerThanTheCell_ProgressFollowsTheCellsRoom()
    {
        using var fixture = new IoPortTransferFixture(IoPortDirection.Reverse);
        for (var id = 141; id < 145; id++) fixture.AddRoot(fixture.DriveCell!, id).unitCount = 2000;
        fixture.Tuning.RootsPerSecond = 1;

        var first = fixture.Callback();
        var second = fixture.Callback();

        // A 1k cell takes 8176 area units of one type; each root is 2000 units of a 1x2 item, 4000 area units.
        Assert.That(first.Progress.Value, Is.EqualTo(4000d / 8176d).Within(1e-9));
        Assert.That(second.Progress.Value, Is.EqualTo(8000d / 8176d).Within(1e-9));
    }

    [Test]
    public void Forward_SliceSpentBeforeTheFirstRoot_StillMovesOneRootPerStep()
    {
        using var fixture = new IoPortTransferFixture(IoPortDirection.Forward, frameBudget: TimeSpan.FromTicks(1));
        var source = fixture.Left[0].childItem!;
        fixture.AddRoot(source, 151);
        fixture.AddRoot(source, 152);
        fixture.AddRoot(source, 153);

        // One step only: the slice ends before the step reaches its first root, however fast the machine is.
        fixture.SecondWithoutFrames();

        Assert.That(fixture.Roots(fixture.DriveCell!), Is.Not.Empty, "A slow first root must not stall the machine.");
    }

    [Test]
    public void WorkComplete_EjectsAfterASecondThatMovesNothingAndEndsTheJob()
    {
        using var fixture = new IoPortTransferFixture(IoPortDirection.Forward);
        var source = fixture.Left[0].childItem!;
        fixture.AddRoot(source, 71);

        fixture.Callback();
        Assert.That(fixture.Left[0].childItem, Is.SameAs(source), "A second that moved items is not proof the work is done.");

        var finished = fixture.Callback();

        Assert.That(fixture.Right[0].childItem, Is.SameAs(source));
        Assert.That(source.parentInventory, Is.SameAs(fixture.Right[0]));
        Assert.That(fixture.Left[0].childItem, Is.Null);
        Assert.That(fixture.State.CommittedRoots(0, source.uniqueId), Is.Zero);
        Assert.That((fixture.FeeDraws, fixture.Energy), Is.EqualTo((1, 99)));
        Assert.That(finished.Status, Is.EqualTo(IoPortRuntimeStatus.Completed));
        Assert.That(fixture.State.Settings.Running, Is.False, "With every input cell processed the machine pauses itself.");

        fixture.AddCellToSlot(fixture.Left[1], 401);
        fixture.Coordinator.Wake(fixture.Machine);
        Assert.That(fixture.Callback().Status, Is.EqualTo(IoPortRuntimeStatus.Completed),
            "A new cell waits for Start; the window keeps showing that the last work finished.");
    }

    [Test]
    public void Empty_EjectsInTheSameSecondThatEmptiesTheCell()
    {
        using var fixture = new IoPortTransferFixture(IoPortDirection.Forward, completion: IoPortCompletionMode.Empty);
        var source = fixture.Left[0].childItem!;
        fixture.AddRoot(source, 72);

        fixture.Callback();

        Assert.That(fixture.Right[0].childItem, Is.SameAs(source));
    }

    [Test]
    public void FullOutputBank_KeepsTheCellAndReportsIt()
    {
        using var fixture = new IoPortTransferFixture(IoPortDirection.Forward, completion: IoPortCompletionMode.Empty);
        var source = fixture.Left[0].childItem!;
        foreach (var slot in fixture.Right) fixture.AddCellToSlot(slot, 300 + System.Array.IndexOf(fixture.Right, slot));

        var display = fixture.Callback();

        Assert.That(display.Status, Is.EqualTo(IoPortRuntimeStatus.OutputFull));
        Assert.That(fixture.Left[0].childItem, Is.SameAs(source));
    }

    [Test]
    public void Paused_DoesNothingUntilStarted()
    {
        using var fixture = new IoPortTransferFixture(IoPortDirection.Forward);
        var source = fixture.Left[0].childItem!;
        var root = fixture.AddRoot(source, 81);
        Assert.That(fixture.Coordinator.TryChangeSettings(fixture.Machine, settings => settings.WithRunning(false)), Is.True);

        var paused = fixture.Callback();

        Assert.That(paused.Status, Is.EqualTo(IoPortRuntimeStatus.Paused));
        Assert.That(fixture.Roots(source), Is.EqualTo(new[] { root }));
        Assert.That(fixture.FeeDraws, Is.Zero);

        Assert.That(fixture.Coordinator.TryChangeSettings(fixture.Machine, settings => settings.WithRunning(true)), Is.True);
        fixture.Callback();

        Assert.That(fixture.Roots(fixture.DriveCell!), Is.EqualTo(new[] { root }));
    }

    [Test]
    public void Cancel_PausesAndRestartsTheFeeBlock()
    {
        using var fixture = new IoPortTransferFixture(IoPortDirection.Forward, completion: IoPortCompletionMode.Full);
        var source = fixture.Left[0].childItem!;
        fixture.AddRoot(source, 91);
        fixture.Callback();
        Assert.That(fixture.State.CommittedRoots(0, source.uniqueId), Is.EqualTo(1));

        Assert.That(fixture.Coordinator.Cancel(fixture.Machine), Is.True);

        Assert.That(fixture.State.Settings.Running, Is.False);
        Assert.That(fixture.State.CommittedRoots(0, source.uniqueId), Is.Zero);
        Assert.That(fixture.Roots(fixture.DriveCell!).Length, Is.EqualTo(1), "Cancelling never moves items back.");
        Assert.That(fixture.Coordinator.ReadDisplay(fixture.Machine).Status, Is.EqualTo(IoPortRuntimeStatus.Paused));

        fixture.Coordinator.TryChangeSettings(fixture.Machine, settings => settings.WithRunning(true));
        fixture.AddRoot(source, 92);
        fixture.Callback();
        Assert.That(fixture.FeeDraws, Is.EqualTo(2), "The next root after a cancel opens a new fee block.");
    }

    [Test]
    public void TransferRetry_WakesWaitingPortWithoutPostingNetworkChange()
    {
        using var fixture = new IoPortTransferFixture(IoPortDirection.Forward, completion: IoPortCompletionMode.Full);
        var source = fixture.Left[0].childItem!;

        Assert.That(fixture.Callback().Status, Is.EqualTo(IoPortRuntimeStatus.NoEligibleContent));
        var root = fixture.AddRoot(source, 95);
        fixture.Callback();
        Assert.That(fixture.Roots(source), Is.EqualTo(new[] { root }), "The machine waits before trying again.");

        var networkChanges = 0;
        using var listener = fixture.NetworkEvents.Subscribe(_ => networkChanges++);
        fixture.NetworkEvents.PostTransferRetry();
        fixture.Callback();

        Assert.That(networkChanges, Is.Zero);
        Assert.That(fixture.Roots(fixture.DriveCell!), Is.EqualTo(new[] { root }));
    }

    [Test]
    public void EnergyInjection_WakesFeeBlockedPortWhileGridStaysOnline()
    {
        using var fixture = new IoPortTransferFixture(IoPortDirection.Forward);
        var energy = fixture.OpenEnergyService();
        Assert.That(energy.ExtractPower(99, Actionable.Modulate, PowerMultiplier.One), Is.EqualTo(99));
        Assert.That(energy.IsNetworkPowered(), Is.True);
        var source = fixture.Left[0].childItem!;
        var root = fixture.AddRoot(source, 96);

        Assert.That(fixture.Callback().Status, Is.EqualTo(IoPortRuntimeStatus.Unpowered));
        Assert.That(fixture.Roots(source), Is.EqualTo(new[] { root }));
        var changes = 0;
        using var listener = fixture.NetworkEvents.Subscribe(_ => changes++);
        Assert.That(energy.InjectPower(1, Actionable.Simulate), Is.Zero);
        fixture.Callback();
        Assert.That(fixture.Roots(source), Is.EqualTo(new[] { root }));

        Assert.That(energy.InjectPower(1, Actionable.Modulate), Is.Zero);
        Assert.That(energy.IsNetworkPowered(), Is.True);
        fixture.Callback();

        Assert.That(fixture.Roots(fixture.DriveCell!), Is.EqualTo(new[] { root }));
        Assert.That(fixture.Energy, Is.EqualTo(1));
        Assert.That(changes, Is.Zero);
    }

    [Test]
    public void NothingToMove_LogsWhyOnceUntilSomethingMoves()
    {
        using var fixture = new IoPortTransferFixture(IoPortDirection.Forward, completion: IoPortCompletionMode.Full,
            logLevel: LogVerbosity.Info);
        var source = fixture.Left[0].childItem!;
        string[] Stalls() => fixture.Logs.Where(line => line.Contains("io_port_stalled")).ToArray();

        fixture.Callback();
        fixture.Coordinator.Wake(fixture.Machine);
        fixture.Callback();

        Assert.That(Stalls(), Has.Length.EqualTo(1), "The same reason is logged once.");
        Assert.That(Stalls()[0], Does.Contain("ending=\"closed\"").And.Contain("direction=\"Forward\"")
            .And.Contain("status=\"NoEligibleContent\"").And.Contain("slots=\"0:0/Writable/NoEligibleContent/settled/batches=1/time_halts=0/keys=0\""));

        fixture.AddRoot(source, 96);
        fixture.Coordinator.Wake(fixture.Machine);
        fixture.Callback();
        fixture.Coordinator.Wake(fixture.Machine);
        fixture.Callback();

        Assert.That(Stalls(), Has.Length.EqualTo(2), "A session that moved something resets the reason.");
    }

    [Test]
    public void SameFrameCallbacks_DoNotBypassAnExhaustedFrameBudget()
    {
        using var fixture = new IoPortTransferFixture(frameBudget: TimeSpan.FromTicks(1));
        var source = fixture.Left[0].childItem!;
        var roots = new[] { fixture.AddRoot(source, 97), fixture.AddRoot(source, 98), fixture.AddRoot(source, 99) };

        fixture.SecondWithoutFrames();
        var moved = fixture.Roots(fixture.DriveCell!);
        Assert.That(moved, Has.Length.EqualTo(1));

        fixture.Coordinator.OnGameSecond(fixture.Machine);
        fixture.Coordinator.OnFrame();

        Assert.That(fixture.Roots(fixture.DriveCell!), Is.EqualTo(moved));
        Assert.That(fixture.Roots(source), Is.EquivalentTo(roots.Except(moved)));
        Assert.That(fixture.FeeDraws, Is.EqualTo(1));

        fixture.Frame();
        Assert.That(fixture.Roots(fixture.DriveCell!), Has.Length.EqualTo(2));
    }

    [Test]
    public void Forward_BetweenSlices_ReportsCheckpointedCountsAndResumesTheJob()
    {
        using var fixture = new IoPortTransferFixture(frameBudget: TimeSpan.FromTicks(1));
        var source = fixture.Left[0].childItem!;
        var roots = new[] { fixture.AddRoot(source, 91), fixture.AddRoot(source, 92), fixture.AddRoot(source, 93) };

        var first = fixture.SecondWithoutFrames();

        Assert.That(first.Status, Is.EqualTo(IoPortRuntimeStatus.Working));
        Assert.That(first.Progress.Value, Is.EqualTo(1d / 3));
        Assert.That(fixture.State.CommittedRoots(0, source.uniqueId), Is.EqualTo(1));
        Assert.That(fixture.Storage.ReadCell(source)!.GetStoredItemCount(), Is.EqualTo(4));
        Assert.That(fixture.Storage.ReadCell(fixture.DriveCell!)!.GetStoredItemCount(), Is.EqualTo(2));

        fixture.Frame();
        fixture.Frame();

        Assert.That(fixture.Roots(fixture.DriveCell!), Is.EquivalentTo(roots));
        Assert.That(fixture.Roots(source), Is.Empty);
        Assert.That(fixture.State.CommittedRoots(0, source.uniqueId), Is.EqualTo(3));
        Assert.That(fixture.FeeDraws, Is.EqualTo(1));
    }

    [Test]
    public void OutsideCellChange_BetweenSlices_DropsHeldViewsUntilTheNextSecond()
    {
        using var fixture = new IoPortTransferFixture(frameBudget: TimeSpan.FromTicks(1));
        var source = fixture.Left[0].childItem!;
        var roots = new[] { fixture.AddRoot(source, 91), fixture.AddRoot(source, 92), fixture.AddRoot(source, 93) };
        fixture.SecondWithoutFrames();
        var moved = fixture.Roots(fixture.DriveCell!);
        Assert.That(moved, Has.Length.EqualTo(1));
        var outside = fixture.AddRoot(fixture.DriveCell!, 94);

        fixture.Frame();

        Assert.That(fixture.Roots(source), Is.EquivalentTo(roots.Except(moved)));
        Assert.That(fixture.Roots(fixture.DriveCell!), Is.EquivalentTo(moved.Append(outside)));
        Assert.That(fixture.State.CommittedRoots(0, source.uniqueId), Is.EqualTo(1));

        fixture.Callback();

        Assert.That(fixture.Roots(fixture.DriveCell!), Is.EquivalentTo(roots.Append(outside)));
        Assert.That(fixture.Roots(source), Is.Empty);
        Assert.That(fixture.FeeDraws, Is.EqualTo(1));
    }

    [Test]
    public void Forward_RefusedSlotAndEmptySlotAcrossSlices_ReportsWaitingForCapacity()
    {
        using var fixture = new IoPortTransferFixture(completion: IoPortCompletionMode.Full, frameBudget: TimeSpan.FromTicks(1));
        var source = fixture.Left[0].childItem!;
        fixture.AddCellToSlot(fixture.Left[1], 102);
        var oversized = fixture.AddRoot(source, 100);
        oversized.unitCount = 5000;

        Assert.That(fixture.SecondWithoutFrames().Status, Is.EqualTo(IoPortRuntimeStatus.Working));
        fixture.Frame();

        Assert.That(fixture.Coordinator.ReadDisplay(fixture.Machine).Status, Is.EqualTo(IoPortRuntimeStatus.WaitingForCapacity));
        Assert.That(fixture.Roots(source), Is.EqualTo(new[] { oversized }));
        Assert.That(fixture.Roots(fixture.DriveCell!), Is.Empty);
        Assert.That(fixture.FeeDraws, Is.Zero);
    }

    [TestCase(true)]
    [TestCase(false)]
    public void Night_DropsTheBatchAndResumesOnTheNextDaytimeSecond(bool useNightHook)
    {
        using var fixture = new IoPortTransferFixture(completion: IoPortCompletionMode.Empty,
            frameBudget: TimeSpan.FromTicks(1));
        var source = fixture.Left[0].childItem!;
        var roots = new[] { fixture.AddRoot(source, 97), fixture.AddRoot(source, 98), fixture.AddRoot(source, 99) };
        fixture.SecondWithoutFrames();
        var beforeNight = fixture.Roots(source);
        var movedBeforeNight = fixture.Roots(fixture.DriveCell!);
        Assert.That(movedBeforeNight, Is.Not.Empty);
        Assert.That(beforeNight, Is.Not.Empty);
        Assert.That(fixture.FeeDraws, Is.EqualTo(1));
        var state = fixture.State.Encode();

        using var hook = useNightHook ? EnergyCycleHooks.Attach(() => { }, fixture.Coordinator.SuspendForNight,
            () => { }, error => Assert.Fail(error.ToString())) : null;
        if (useNightHook) EnergyCycleHooks.OnNightBegin();
        else CurrentConverterHelper.isNightCycle = true;
        try
        {
            fixture.Frame();
            for (var second = 0; second < 360; second++) fixture.Coordinator.OnGameSecond(fixture.Machine);

            Assert.That(fixture.Roots(source), Is.EqualTo(beforeNight));
            Assert.That(fixture.Roots(fixture.DriveCell!), Is.EqualTo(movedBeforeNight));
            Assert.That(fixture.Right[0].childItem, Is.Null);
            Assert.That(fixture.State.Encode(), Is.EqualTo(state));
            Assert.That(fixture.FeeDraws, Is.EqualTo(1));
        }
        finally
        {
            if (useNightHook) EnergyCycleHooks.OnNightEnd();
            else CurrentConverterHelper.isNightCycle = false;
        }

        fixture.Frame();
        Assert.That(fixture.Roots(source), Is.EqualTo(beforeNight));
        fixture.Callback();
        Assert.That(fixture.Roots(fixture.DriveCell!), Is.EquivalentTo(roots));
        Assert.That(fixture.Right[0].childItem, Is.SameAs(source));
        Assert.That(fixture.Pages(source), Has.Length.EqualTo(1));
        Assert.That(fixture.FeeDraws, Is.EqualTo(1), "The resumed job stays in the same fee block.");
    }

    [Test]
    public void Night_PreservesDeferredCompactionForAnAlreadyDrainedCell()
    {
        using var fixture = new IoPortTransferFixture(completion: IoPortCompletionMode.Empty,
            frameBudget: TimeSpan.FromTicks(1));
        var drained = fixture.Left[0].childItem!;
        var waiting = fixture.AddCellToSlot(fixture.Left[1], 102);
        fixture.AddRoot(drained, 110);
        var remaining = fixture.AddRoot(waiting, 111);

        fixture.SecondWithoutFrames();
        Assert.That(fixture.Roots(drained), Is.Empty);
        Assert.That(fixture.Pages(drained), Has.Length.EqualTo(2));
        Assert.That(fixture.Roots(waiting), Is.EqualTo(new[] { remaining }));

        using var hook = EnergyCycleHooks.Attach(() => { }, fixture.Coordinator.SuspendForNight,
            () => { }, error => Assert.Fail(error.ToString()));
        EnergyCycleHooks.OnNightBegin();
        try
        {
            Assert.That(fixture.Left[0].childItem, Is.SameAs(drained));
            Assert.That(fixture.Pages(drained), Has.Length.EqualTo(2));
        }
        finally { EnergyCycleHooks.OnNightEnd(); }

        fixture.Callback();
        Assert.That(fixture.Right[0].childItem, Is.SameAs(drained));
        Assert.That(fixture.Pages(drained), Has.Length.EqualTo(1));
    }

    [Test]
    public void Night_DoesNotStartNewTransfersOrEjectEmptyCells()
    {
        using var fixture = new IoPortTransferFixture(IoPortDirection.Reverse, completion: IoPortCompletionMode.Empty);
        var cell = fixture.Left[0].childItem!;
        var root = fixture.AddRoot(fixture.DriveCell!, 100);
        CurrentConverterHelper.isNightCycle = true;
        try
        {
            fixture.SecondWithoutFrames();
            fixture.Frame();
            Assert.That(fixture.Roots(fixture.DriveCell!), Is.EqualTo(new[] { root }));
            Assert.That(fixture.Left[0].childItem, Is.SameAs(cell));
            Assert.That(fixture.Right[0].childItem, Is.Null);
            Assert.That(fixture.FeeDraws, Is.Zero);
        }
        finally
        {
            CurrentConverterHelper.isNightCycle = false;
        }

        fixture.Callback();
        Assert.That(fixture.Roots(cell), Is.EqualTo(new[] { root }));
        Assert.That(fixture.FeeDraws, Is.EqualTo(1));
    }

    [Test]
    public void NewMachine_WaitsForStart()
    {
        using var fixture = new IoPortTransferFixture(IoPortDirection.Forward);
        var source = fixture.Left[0].childItem!;
        var root = fixture.AddRoot(source, 98);
        Assert.That(IoPortNativeState.TryWrite(fixture.Machine, fixture.State, IoPortNativeState.Default), Is.True);

        Assert.That(fixture.Callback().Status, Is.EqualTo(IoPortRuntimeStatus.Paused));
        Assert.That(fixture.Roots(source), Is.EqualTo(new[] { root }));
    }

    [Test]
    public void Tuning_RateAndFeeApplyFromTheNextSecond()
    {
        using var fixture = new IoPortTransferFixture(IoPortDirection.Forward, completion: IoPortCompletionMode.Full);
        var source = fixture.Left[0].childItem!;
        fixture.AddRoot(source, 101);
        fixture.AddRoot(source, 102);
        fixture.Tuning.RootsPerSecond = 1;
        fixture.Tuning.RootsPerFee = 1;

        fixture.Callback();
        Assert.That((fixture.Roots(source).Length, fixture.FeeDraws), Is.EqualTo((1, 1)));

        fixture.Callback();
        Assert.That((fixture.Roots(source).Length, fixture.FeeDraws), Is.EqualTo((0, 2)));
    }

    [Test]
    public void CellRootSource_LookupAgreesWithTheFullListing()
    {
        using var fixture = new IoPortTransferFixture(IoPortDirection.Forward);
        var cell = fixture.Left[0].childItem!;
        var kept = fixture.AddRoot(cell, 141);
        var leaving = fixture.AddRoot(cell, 142);
        var view = fixture.ReadCell(cell);
        var key = StorageService.Identify(kept)!;
        var source = (CellRootSource)new CellRootPort(cell, StorageService.Identify, view).StoredRoots(key);
        var listed = source.Snapshot().ToArray();
        Assert.That(listed.Length, Is.EqualTo(2));
        static bool Finds(CellRootSource roots, RootSnapshot root) => roots.TryPeekAt(root.Page, root.X, root.Y, out var found) && found.Equals(root);
        Assert.That(listed.All(root => Finds(source, root)), Is.True);

        var stranger = (CellRootSource)new CellRootPort(cell, StorageService.Identify, view).StoredRoots(key);
        Assert.That(Finds(stranger, listed[0]), Is.False, "A snapshot from another listing is not this source's root.");

        var gone = listed.Single(root => root.X == leaving.modifiedShape.minX);
        new GameGridInventory().Place(leaving);
        Assert.That(Finds(source, gone), Is.False);
        Assert.That(source.Snapshot().Any(root => root.Equals(gone)), Is.False);
    }

    [Test]
    public void CellVersion_ChangesWhenThePagesChangeNotWhenTheContentsAreReused()
    {
        using var fixture = new IoPortTransferFixture(IoPortDirection.Forward);
        var cell = fixture.Left[0].childItem!;
        BasicCellHandler.Instance.LoadView(cell, CellWriteState.Writable);
        var kept = BasicCellHandler.Instance.Version(cell);

        BasicCellHandler.Instance.LoadView(cell, CellWriteState.Writable);
        Assert.That(BasicCellHandler.Instance.Version(cell), Is.EqualTo(kept), "Using the loaded contents again is not a change.");

        fixture.AddRoot(cell, 120);
        var changed = BasicCellHandler.Instance.Version(cell);
        Assert.That(changed, Is.Not.EqualTo(kept));
        Assert.That(BasicCellHandler.Instance.IsLoaded(cell), Is.False, "An outside page change drops the contents.");

        BasicCellHandler.Instance.LoadView(cell, CellWriteState.Writable);
        BasicCellHandler.Instance.Invalidate(cell);
        Assert.That(BasicCellHandler.Instance.Version(cell), Is.Not.EqualTo(changed));
    }

    [Test]
    public void NoInputCell_SleepsAsIdle()
    {
        using var fixture = new IoPortTransferFixture(IoPortDirection.Forward);
        fixture.Left[0].Expel(fixture.Left[0].childItem!);

        Assert.That(fixture.Callback().Status, Is.EqualTo(IoPortRuntimeStatus.Idle));
        Assert.That(fixture.FeeDraws, Is.Zero);
    }

    [Test]
    public void OutputBank_AdmitsOnlyTheCellBeingEjectedIntoThatSlot()
    {
        using var fixture = new IoPortTransferFixture(completion: IoPortCompletionMode.Empty);
        var cell = fixture.Left[0].childItem!;
        var other = fixture.AddCellToSlot(fixture.Left[1], 102);
        var root = fixture.AddRoot(other, 140);
        root.unitCount = 5000; // Does not fit in the drive, so this cell stays in the input bank.
        var output = fixture.Right[0];
        var nextOutput = fixture.Right[1];
        nextOutput.AdmissionProbe = candidate => fixture.Coordinator.IsEjecting(fixture.Machine, candidate, nextOutput);
        bool? admittedWrongCell = null;
        SlotMarker? wrongSlot = null;
        output.AdmissionProbe = candidate =>
        {
            admittedWrongCell = fixture.Coordinator.IsEjecting(fixture.Machine, other, output);
            wrongSlot = nextOutput.TryFindOneValidInventorySlot(candidate);
            return fixture.Coordinator.IsEjecting(fixture.Machine, candidate, output);
        };

        Assert.That(output.TryFindOneValidInventorySlot(cell), Is.Null, "Manual placement is refused.");
        fixture.Callback();

        Assert.That(output.childItem, Is.SameAs(cell));
        Assert.That(admittedWrongCell, Is.False);
        Assert.That(wrongSlot, Is.Null);
        Assert.That(nextOutput.childItem, Is.Null);
        Assert.That(output.Expel(cell), Is.True);
        Assert.That(output.TryFindOneValidInventorySlot(cell), Is.Null, "Authorization ends with ejection.");
    }

    [Test]
    public void TerminalStore_UsesVerifiedPageWhenAnotherPageIsBroken()
    {
        using var fixture = new IoPortTransferFixture(IoPortDirection.Forward);
        var terminal = fixture.AddTerminal();
        var cell = fixture.DriveCell!;
        fixture.AddRoot(cell, 120);
        Assert.That(CellPages.TryAppendStripPage(cell, PageGeometry.Strip(new BoundingSize(1, 2), 16)), Is.True);
        var verifiedPage = fixture.Pages(cell)[2];
        var resident = new GameItem("test.material")
        {
            uniqueId = 121,
            shape = new GameItemShape { width = 1, height = 2 },
            modifiedShape = new GridShape(0, 0)
        };
        verifiedPage.Place(resident);
        verifiedPage.onSlotAddItemEndFunc?.Invoke(resident, verifiedPage, null);
        fixture.Pages(cell)[1].inventoryShape.width--;
        BasicCellHandler.Instance.Invalidate(cell);
        var external = new GameInventory();
        var candidate = new GameItem("test.material")
        {
            uniqueId = 122,
            shape = new GameItemShape { width = 1, height = 2 },
            modifiedShape = new GridShape(0, 0)
        };
        external.Place(candidate);

        var result = fixture.Store(terminal, candidate);

        Assert.That(result.Status, Is.EqualTo(TerminalInsertionStatus.Success));
        Assert.That(candidate.parentInventory, Is.SameAs(verifiedPage));
        Assert.That(candidate.modifiedShape.minX, Is.EqualTo(1));
        Assert.That(CellHealth.Get(cell).Status, Is.EqualTo(CellHealthStatus.Available));
    }

    [Test]
    public void TerminalStore_ReloadedDriveWithInvalidPageLayoutRejectsItemWithoutLockingCell()
    {
        using var fixture = new IoPortTransferFixture(IoPortDirection.Forward);
        var terminal = fixture.AddTerminal();
        var cell = fixture.DriveCell!;
        var page = fixture.Pages(cell)[1];
        var external = new GameInventory();
        var resident = new GameItem("test.resident");
        external.Place(resident);
        Assert.That(fixture.Store(terminal, resident).Status, Is.EqualTo(TerminalInsertionStatus.Success));
        Assert.That(resident.parentInventory, Is.SameAs(page));
        Assert.That(BasicCellHandler.Instance.IsLoaded(cell), Is.True);
        page.inventoryShape.width--;
        BasicCellHandler.Instance.Invalidate(cell);
        var candidate = new GameItem("test.candidate");
        external.Place(candidate);

        var result = fixture.Store(terminal, candidate);

        Assert.That(result.Status, Is.EqualTo(TerminalInsertionStatus.Rejected));
        Assert.That(result.StoredAmount, Is.Zero);
        Assert.That(candidate.parentInventory, Is.SameAs(external));
        Assert.That(fixture.Roots(cell), Is.EqualTo(new[] { resident }));
        Assert.That(CellHealth.Get(cell).Status, Is.EqualTo(CellHealthStatus.Available));
    }
}
