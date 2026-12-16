using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using ProbablyStolen.DigitalStorage.Api.Networking.Security;
using ProbablyStolen.DigitalStorage.Api.Stacks;
using ProbablyStolen.DigitalStorage.Common.Application.Storage;
using ProbablyStolen.DigitalStorage.Common.Application.Transfers;
using ProbablyStolen.DigitalStorage.Common.Contracts.Storage;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage.Fluids;
using ProbablyStolen.DigitalStorage.Common.Ports;

namespace ProbablyStolen.DigitalStorage.IntegrationTests;

[TestFixture]
public sealed class FluidTransferServiceTests
{
    private const long Litre = FluidKeys.Litre;
    private static readonly FluidKey Water = FluidKey.Of("water");
    private static readonly FluidKey Alcohol = FluidKey.Of("alcohol");
    private static readonly FluidCellUsage Usage = FluidCellUsage.Of(StorageTier.All[0]);
    private static readonly FluidLabels Tested = new(90, false, true);

    private FluidOperationLedger _ledger = null!;
    private FluidTransferService _service = null!;
    private RecordingGuard _guard = null!;
    private long _nextId;

    [SetUp]
    public void SetUp()
    {
        _ledger = new FluidOperationLedger();
        _service = new FluidTransferService(_ledger, ActionSource.OfPlayer("tester"));
        _guard = new RecordingGuard();
        _nextId = 1;
    }

    [Test]
    public void Deposit_WholeContainer_MovesEverythingAndEmptiesContainer()
    {
        var port = new MemoryFluidBucketPort();
        var container = new MemoryContainer(Mix(30.0, Tested, (Water, 3 * Litre)));

        var result = _service.Execute(Deposit(), Scene(container, Mount(1, port, WaterRule(0))));

        Assert.That((result.Outcome, result.Reason, result.Amount), Is.EqualTo((FluidTransferOutcome.Moved, FluidStoreReason.None, 3 * Litre)));
        Assert.That(result.Target, Is.EqualTo(new FluidBucketTarget(1, new FluidSlotRef(0))));
        Assert.That(container.Contents, Is.EqualTo(FluidMixture.Empty));
        Assert.That(port.ContentsOf(0).Total, Is.EqualTo(3 * Litre));
        Assert.That((port.ContentsOf(0).TemperatureC, port.ContentsOf(0).Labels), Is.EqualTo((30.0, Tested)));
    }

    [Test]
    public void Deposit_RequestedPart_LeavesRestWithLabels()
    {
        var port = new MemoryFluidBucketPort();
        var container = new MemoryContainer(Mix(30.0, Tested, (Water, 3 * Litre)));

        var result = _service.Execute(Deposit(Litre), Scene(container, Mount(1, port, WaterRule(0))));

        Assert.That(result.Amount, Is.EqualTo(Litre));
        Assert.That((container.Contents.Total, container.Contents.Labels), Is.EqualTo((2 * Litre, Tested)));
        Assert.That(port.ContentsOf(0).Total, Is.EqualTo(Litre));
    }

    [Test]
    public void Deposit_CellRunsOutOfBytes_MovesWhatFitsAndReportsCapacity()
    {
        var port = new MemoryFluidBucketPort();
        port.Fill(0, Mix((Water, 90 * Litre)), 100 * Litre);
        var container = new MemoryContainer(Mix((Water, 10 * Litre)));

        var result = _service.Execute(Deposit(), Scene(container, Mount(1, port, WaterRule(0))));

        Assert.That((result.Outcome, result.Reason, result.Amount),
            Is.EqualTo((FluidTransferOutcome.Moved, FluidStoreReason.Capacity, 68 * Litre / 10)));
        Assert.That(container.Contents.Total, Is.EqualTo(32 * Litre / 10));
    }

    [Test]
    public void Deposit_KeepsEveryComponentBetweenBothEnds()
    {
        var port = new MemoryFluidBucketPort();
        var start = Mix((Water, 7_777_777), (Alcohol, 3_333_333));
        var container = new MemoryContainer(start);

        var result = _service.Execute(Deposit(5_000_001), Scene(container, Mount(1, port, MixRule(0))));

        Assert.That(container.Contents.Plus(port.ContentsOf(0)).SameAmounts(start), Is.True);
        Assert.That(port.ContentsOf(0).SameAmounts(result.Moved), Is.True);
    }

    [Test]
    public void Preview_ShowsTargetMixAndDilutionWithoutChangingAnything()
    {
        var port = new MemoryFluidBucketPort();
        port.Fill(0, Mix(10.0, FluidLabels.None, (Water, 9 * Litre), (Alcohol, Litre)));
        var container = new MemoryContainer(Mix(30.0, FluidLabels.None, (Water, Litre), (Alcohol, Litre)));

        var preview = _service.Preview(Deposit(), Scene(container, Mount(1, port, MixRule(0))));

        Assert.That((preview.Outcome, preview.Amount, preview.Remaining), Is.EqualTo((FluidTransferOutcome.Moved, 2 * Litre, 0L)));
        Assert.That(preview.After.Total, Is.EqualTo(12 * Litre));
        Assert.That(preview.After.TemperatureC, Is.EqualTo((10.0 * 10 + 30.0 * 2) / 12).Within(1e-9));
        Assert.That(preview.Warnings.Select(warning => warning.Key), Is.EquivalentTo(new[] { Water, Alcohol }));
        Assert.That(port.ContentsOf(0).Total, Is.EqualTo(10 * Litre));
        Assert.That(container.Contents.Total, Is.EqualTo(2 * Litre));
        Assert.That(_ledger.TryBegin(_nextId - 1), Is.True);
    }

    [Test]
    public void Execute_WithMatchingStamp_Runs()
    {
        var port = new MemoryFluidBucketPort();
        var container = new MemoryContainer(Mix((Water, Litre)));
        var scene = Scene(container, Mount(1, port, WaterRule(0)));
        var preview = _service.Preview(Deposit(), scene);

        var result = _service.Execute(new FluidTransferRequest(_nextId++, FluidTransferKind.Deposit, null, Litre, preview.Stamp), scene);

        Assert.That(result.Outcome, Is.EqualTo(FluidTransferOutcome.Moved));
    }

    [Test]
    public void Deposit_SamePriority_PrefersAnEmptySlotInALaterCellOverMixing()
    {
        var mixing = new MemoryFluidBucketPort();
        mixing.Fill(0, Mix((Alcohol, Litre)));
        var empty = new MemoryFluidBucketPort();
        var container = new MemoryContainer(Mix((Water, Litre)));

        var result = _service.Execute(Deposit(), Scene(container, Mount(1, mixing, AnyRule(0)), Mount(2, empty, AnyRule(0))));

        Assert.That((result.Outcome, result.Target), Is.EqualTo((FluidTransferOutcome.Moved, new FluidBucketTarget(2, new FluidSlotRef(0)))));
        Assert.That(mixing.ContentsOf(0), Is.EqualTo(Mix((Alcohol, Litre))));
        Assert.That(empty.ContentsOf(0).SameAmounts(Mix((Water, Litre))), Is.True);
    }

    [Test]
    public void Deposit_HigherPriorityStillWinsOverAnUnmixedSlotOfALowerPriority()
    {
        var mixing = new MemoryFluidBucketPort();
        mixing.Fill(0, Mix((Alcohol, Litre)));
        var empty = new MemoryFluidBucketPort();
        var container = new MemoryContainer(Mix((Water, Litre)));

        var result = _service.Execute(Deposit(),
            Scene(container, Mount(1, 5, mixing, AnyRule(0)), Mount(2, 0, empty, AnyRule(0))));

        Assert.That(result.Target, Is.EqualTo(new FluidBucketTarget(1, new FluidSlotRef(0))));
        Assert.That(mixing.ContentsOf(0).SameAmounts(Mix((Alcohol, Litre), (Water, Litre))), Is.True);
        Assert.That(empty.IsBound(0), Is.False);
    }

    [Test]
    public void Deposit_NoUnmixedSlotLeft_MixesInTheFirstCell()
    {
        var first = new MemoryFluidBucketPort();
        first.Fill(0, Mix((Alcohol, Litre)));
        var second = new MemoryFluidBucketPort();
        second.Fill(0, Mix((Alcohol, Litre)));
        var container = new MemoryContainer(Mix((Water, Litre)));

        var result = _service.Execute(Deposit(), Scene(container, Mount(1, first, AnyRule(0)), Mount(2, second, AnyRule(0))));

        Assert.That(result.Target, Is.EqualTo(new FluidBucketTarget(1, new FluidSlotRef(0))));
        Assert.That(second.ContentsOf(0), Is.EqualTo(Mix((Alcohol, Litre))));
    }

    [Test]
    public void Execute_StateChangedSincePreview_AsksForNewPreview()
    {
        var port = new MemoryFluidBucketPort();
        port.Fill(0, Mix((Water, Litre)));
        var container = new MemoryContainer(Mix((Water, Litre)));
        var scene = Scene(container, Mount(1, port, WaterRule(0)));
        var preview = _service.Preview(Deposit(), scene);
        port.Fill(0, Mix((Water, 2 * Litre)));

        var result = _service.Execute(new FluidTransferRequest(_nextId++, FluidTransferKind.Deposit, null, Litre, preview.Stamp), scene);

        Assert.That(result.Outcome, Is.EqualTo(FluidTransferOutcome.Replan));
        Assert.That((container.Contents.Total, port.ContentsOf(0).Total), Is.EqualTo((Litre, 2 * Litre)));
    }

    [Test]
    public void Execute_SameIdTwice_RunsOnce()
    {
        var port = new MemoryFluidBucketPort();
        var container = new MemoryContainer(Mix((Water, 2 * Litre)));
        var scene = Scene(container, Mount(1, port, WaterRule(0)));
        var request = new FluidTransferRequest(42, FluidTransferKind.Deposit, null, Litre);

        _service.Execute(request, scene);
        var again = _service.Execute(request, scene);

        Assert.That(again.Outcome, Is.EqualTo(FluidTransferOutcome.Duplicate));
        Assert.That(container.Contents.Total, Is.EqualTo(Litre));
    }

    [Test]
    public void Execute_WhileCommitting_ReportsBusy()
    {
        var port = new MemoryFluidBucketPort();
        var container = new MemoryContainer(Mix((Water, 2 * Litre)));
        var scene = Scene(container, Mount(1, port, WaterRule(0)));
        FluidTransferResult? nested = null;
        container.OnWrite = () => nested ??= _service.Execute(Deposit(), scene);

        _service.Execute(Deposit(), scene);

        Assert.That(nested!.Outcome, Is.EqualTo(FluidTransferOutcome.Busy));
    }

    [Test]
    public void Execute_OfflineOrNoContainer_IsUnavailable()
    {
        var port = new MemoryFluidBucketPort();
        var mount = Mount(1, port, WaterRule(0));
        var container = new MemoryContainer(Mix((Water, Litre)));

        var offline = _service.Execute(Deposit(), new FluidTransferScene(false, container, new[] { mount }, _guard));
        var missing = _service.Execute(Deposit(), new FluidTransferScene(true, null, new[] { mount }, _guard));

        Assert.That((offline.Outcome, missing.Outcome), Is.EqualTo((FluidTransferOutcome.Unavailable, FluidTransferOutcome.Unavailable)));
        Assert.That(container.Contents.Total, Is.EqualTo(Litre));
    }

    [Test]
    public void Deposit_NoRuleAccepts_IsRejectedWithMismatch()
    {
        var container = new MemoryContainer(Mix((Alcohol, Litre)));

        var result = _service.Execute(Deposit(), Scene(container, Mount(1, new MemoryFluidBucketPort(), WaterRule(0))));

        Assert.That((result.Outcome, result.Reason), Is.EqualTo((FluidTransferOutcome.Rejected, FluidStoreReason.Mismatch)));
    }

    [Test]
    public void Deposit_Target_GoesToNamedCell()
    {
        var first = new MemoryFluidBucketPort();
        var second = new MemoryFluidBucketPort();
        var container = new MemoryContainer(Mix((Water, Litre)));
        var target = new FluidBucketTarget(2, new FluidSlotRef(0));

        var result = _service.Execute(new FluidTransferRequest(_nextId++, FluidTransferKind.Deposit, target, Litre),
            Scene(container, Mount(1, first, WaterRule(0)), Mount(2, second, WaterRule(0))));

        Assert.That(result.Target, Is.EqualTo(target));
        Assert.That((first.IsBound(0), second.ContentsOf(0).Total), Is.EqualTo((false, Litre)));
    }

    [Test]
    public void Deposit_ContainerRefuses_ChangesNothing()
    {
        var port = new MemoryFluidBucketPort();
        var container = new MemoryContainer(Mix((Water, Litre))) { Fault = _ => FluidWriteOutcome.Refused };

        var result = _service.Execute(Deposit(), Scene(container, Mount(1, port, WaterRule(0))));

        Assert.That((result.Outcome, result.Reason), Is.EqualTo((FluidTransferOutcome.Rejected, FluidStoreReason.Refused)));
        Assert.That(port.IsBound(0), Is.False);
    }

    [Test]
    public void Deposit_ContainerMisreports_RestoresSnapshot()
    {
        var port = new MemoryFluidBucketPort();
        var start = Mix((Water, Litre));
        var container = new MemoryContainer(start) { Fault = index => index == 0 ? FluidWriteOutcome.Mismatch : null };

        var result = _service.Execute(Deposit(), Scene(container, Mount(1, port, WaterRule(0))));

        Assert.That(result.Outcome, Is.EqualTo(FluidTransferOutcome.Restored));
        Assert.That(container.Contents, Is.EqualTo(start));
        Assert.That(port.IsBound(0), Is.False);
    }

    [Test]
    public void Deposit_ContainerCannotBeRestored_IsUncertainAndNeverReplayed()
    {
        var container = new MemoryContainer(Mix((Water, Litre)))
        {
            Fault = index => index == 0 ? FluidWriteOutcome.Mismatch : FluidWriteOutcome.Refused,
            WriteOnMismatch = true
        };
        var request = Deposit();
        var scene = Scene(container, Mount(1, new MemoryFluidBucketPort(), WaterRule(0)));

        var result = _service.Execute(request, scene);

        Assert.That(result.Outcome, Is.EqualTo(FluidTransferOutcome.Uncertain));
        Assert.That(_ledger.TryBegin(request.RequestId), Is.False);
        Assert.That(_service.Execute(request, scene).Outcome, Is.EqualTo(FluidTransferOutcome.Duplicate));
    }

    [Test]
    public void Deposit_BucketRefuses_RestoresContainer()
    {
        var port = new MemoryFluidBucketPort { Spares = 1, RefuseWrites = true };
        var start = Mix(30.0, Tested, (Water, Litre));
        var container = new MemoryContainer(start);

        var result = _service.Execute(Deposit(), Scene(container, Mount(1, port, WaterRule(0))));

        Assert.That((result.Outcome, result.Reason), Is.EqualTo((FluidTransferOutcome.Restored, FluidStoreReason.Refused)));
        Assert.That(container.Contents, Is.EqualTo(start));
        Assert.That((port.IsBound(0), port.Spares), Is.EqualTo((false, 1)));
        Assert.That(_guard.Protected, Is.Empty);
    }

    [Test]
    public void Deposit_BucketRefusesAndContainerRestoreFails_LeavesCellUnprotected()
    {
        var port = new MemoryFluidBucketPort { RefuseWrites = true };
        port.Fill(0, Mix((Water, Litre)));
        var container = new MemoryContainer(Mix((Water, Litre))) { Fault = index => index >= 1 ? FluidWriteOutcome.Refused : null };

        var result = _service.Execute(Deposit(), Scene(container, Mount(7, port, WaterRule(0))));

        Assert.That(result.Outcome, Is.EqualTo(FluidTransferOutcome.Uncertain));
        Assert.That(result.CellChanged, Is.False);
        Assert.That(_guard.Protected, Is.Empty);
    }

    [Test]
    public void Deposit_BucketWriteNotConfirmed_ProtectsCellAndKeepsContainerAsIs()
    {
        var port = new MemoryFluidBucketPort { MisreportWrites = true };
        port.Fill(0, Mix((Water, Litre)));
        var container = new MemoryContainer(Mix((Water, Litre)));
        var request = Deposit();

        var result = _service.Execute(request, Scene(container, Mount(7, port, WaterRule(0))));

        Assert.That(result.Outcome, Is.EqualTo(FluidTransferOutcome.Uncertain));
        Assert.That(_guard.Protected, Is.EqualTo(new[] { 7 }));
        Assert.That(_ledger.TryBegin(request.RequestId), Is.False);
        Assert.That(container.Contents, Is.EqualTo(FluidMixture.Empty));
    }

    [Test]
    public void Fill_FilterReceiverReportsConsumedSourceAndShowsFilteredContents()
    {
        var port = new MemoryFluidBucketPort();
        port.Fill(0, Mix((Water, Litre), (Alcohol, Litre)));
        var container = new FilteringContainer(Mix((Water, Litre)), 5 * Litre);
        var scene = Scene(container, Mount(1, port, AnyRule(0)));
        var request = Fill(1, 0);

        var preview = _service.Preview(request, scene);
        var result = _service.Execute(new FluidTransferRequest(request.RequestId, FluidTransferKind.Fill,
            request.Target, request.RequestedAmount, preview.Stamp), scene);

        Assert.That((preview.Amount, preview.After.Get(Water), preview.After.Get(Alcohol)),
            Is.EqualTo((2 * Litre, 2 * Litre, 0L)));
        Assert.That((result.Outcome, result.Amount, container.Contents.Get(Water), container.Contents.Get(Alcohol)),
            Is.EqualTo((FluidTransferOutcome.Moved, 2 * Litre, 2 * Litre, 0L)));
        Assert.That((container.AppliedEffects, port.ContentsOf(0).Total), Is.EqualTo((1, 0L)));
    }

    [Test]
    public void Fill_FilterEffectFailsAfterExtraction_ProtectsCellAndDoesNotReplay()
    {
        var port = new MemoryFluidBucketPort();
        port.Fill(0, Mix((Water, Litre), (Alcohol, Litre)));
        var container = new FilteringContainer(FluidMixture.Empty, 5 * Litre) { FailApply = true };

        var result = _service.Execute(Fill(1, 0), Scene(container, Mount(1, port, AnyRule(0))));

        Assert.That((result.Outcome, result.Amount, result.CellChanged),
            Is.EqualTo((FluidTransferOutcome.Uncertain, 2 * Litre, true)));
        Assert.That(_guard.Protected, Is.EqualTo(new[] { 1 }));
        Assert.That((port.ContentsOf(0).Total, container.Contents.Get(Water), container.Contents.Get(Alcohol)),
            Is.EqualTo((0L, Litre, 0L)));
    }

    [Test]
    public void Deposit_FilterEquippedSourceTransfersItsContentsWithoutFiltering()
    {
        var port = new MemoryFluidBucketPort();
        var container = new FilteringContainer(Mix((Water, Litre), (Alcohol, Litre)), 5 * Litre);

        var result = _service.Execute(Deposit(), Scene(container, Mount(1, port, AnyRule(0))));

        Assert.That((result.Outcome, result.Amount, port.ContentsOf(0).Get(Water), port.ContentsOf(0).Get(Alcohol)),
            Is.EqualTo((FluidTransferOutcome.Moved, 2 * Litre, Litre, Litre)));
        Assert.That(container.AppliedEffects, Is.Zero);
    }

    [Test]
    public void Fill_FilterStateChangedAfterPreview_RequestsReplan()
    {
        var port = new MemoryFluidBucketPort();
        port.Fill(0, Mix((Water, Litre), (Alcohol, Litre)));
        var container = new FilteringContainer(FluidMixture.Empty, 5 * Litre);
        var scene = Scene(container, Mount(1, port, AnyRule(0)));
        var preview = _service.Preview(Fill(1, 0), scene);
        container.FilterState++;

        var result = _service.Execute(new FluidTransferRequest(_nextId++, FluidTransferKind.Fill,
            preview.Target, long.MaxValue, preview.Stamp), scene);

        Assert.That(result.Outcome, Is.EqualTo(FluidTransferOutcome.Replan));
        Assert.That((port.ContentsOf(0).Total, container.Contents.Total), Is.EqualTo((2 * Litre, 0L)));
    }

    [Test]
    public void Fill_EmptyContainer_TakesBucketLabelsUpToCapacity()
    {
        var port = new MemoryFluidBucketPort();
        port.Fill(0, Mix(12.0, Tested, (Water, 3 * Litre)));
        var container = new MemoryContainer(FluidMixture.Empty, 2 * Litre);

        var result = _service.Execute(Fill(1, 0), Scene(container, Mount(1, port, WaterRule(0))));

        Assert.That((result.Outcome, result.Reason, result.Amount), Is.EqualTo((FluidTransferOutcome.Moved, FluidStoreReason.TargetFull, 2 * Litre)));
        Assert.That((container.Contents.Total, container.Contents.TemperatureC, container.Contents.Labels),
            Is.EqualTo((2 * Litre, 12.0, Tested)));
        Assert.That(port.ContentsOf(0).Total, Is.EqualTo(Litre));
    }

    [Test]
    public void Fill_MatchingContainer_MixesAndClearsStripTest()
    {
        var port = new MemoryFluidBucketPort();
        port.Fill(0, Mix(10.0, Tested, (Water, 3 * Litre)));
        var container = new MemoryContainer(Mix(30.0, new FluidLabels(70, true, true), (Water, Litre)), 5 * Litre);

        _service.Execute(Fill(1, 0, Litre), Scene(container, Mount(1, port, WaterRule(0))));

        Assert.That(container.Contents.TemperatureC, Is.EqualTo(20.0));
        Assert.That(container.Contents.Labels, Is.EqualTo(new FluidLabels(70, true, false)));
    }

    [Test]
    public void Fill_ContainerLiquidBreaksRule_IsRejected()
    {
        var port = new MemoryFluidBucketPort();
        port.Fill(0, Mix((Water, Litre)));
        var container = new MemoryContainer(Mix((Alcohol, Litre)), 5 * Litre);

        var result = _service.Execute(Fill(1, 0), Scene(container, Mount(1, port, WaterRule(0))));

        Assert.That((result.Outcome, result.Reason), Is.EqualTo((FluidTransferOutcome.Rejected, FluidStoreReason.Mismatch)));
        Assert.That(port.ContentsOf(0).Total, Is.EqualTo(Litre));
    }

    [Test]
    public void Fill_FullContainer_IsRejected()
    {
        var port = new MemoryFluidBucketPort();
        port.Fill(0, Mix((Water, Litre)));
        var container = new MemoryContainer(Mix((Water, Litre)), Litre);

        var result = _service.Execute(Fill(1, 0), Scene(container, Mount(1, port, WaterRule(0))));

        Assert.That((result.Outcome, result.Reason), Is.EqualTo((FluidTransferOutcome.Rejected, FluidStoreReason.TargetFull)));
    }

    [Test]
    public void Fill_WholeBucket_ReleasesIt()
    {
        var port = new MemoryFluidBucketPort();
        port.Fill(0, Mix((Water, Litre)));
        var container = new MemoryContainer(FluidMixture.Empty, 5 * Litre);

        var result = _service.Execute(Fill(1, 0), Scene(container, Mount(1, port, WaterRule(0))));

        Assert.That((result.Outcome, result.Reason), Is.EqualTo((FluidTransferOutcome.Moved, FluidStoreReason.Empty)));
        Assert.That((port.IsBound(0), port.Released), Is.EqualTo((false, 1)));
    }

    [Test]
    public void Fill_BucketRefuses_RestoresContainer()
    {
        var port = new MemoryFluidBucketPort { RefuseWrites = true };
        port.Fill(0, Mix((Water, Litre)));
        var container = new MemoryContainer(FluidMixture.Empty, 5 * Litre);

        var result = _service.Execute(Fill(1, 0), Scene(container, Mount(1, port, WaterRule(0))));

        Assert.That(result.Outcome, Is.EqualTo(FluidTransferOutcome.Restored));
        Assert.That(container.Contents, Is.EqualTo(FluidMixture.Empty));
        Assert.That(port.ContentsOf(0).Total, Is.EqualTo(Litre));
    }

    [Test]
    public void Fill_BucketWriteNotConfirmed_ProtectsCell()
    {
        var port = new MemoryFluidBucketPort { MisreportWrites = true };
        port.Fill(0, Mix((Water, Litre)));
        var container = new MemoryContainer(FluidMixture.Empty, 5 * Litre);

        var result = _service.Execute(Fill(3, 0), Scene(container, Mount(3, port, WaterRule(0))));

        Assert.That(result.Outcome, Is.EqualTo(FluidTransferOutcome.Uncertain));
        Assert.That(_guard.Protected, Is.EqualTo(new[] { 3 }));
    }

    [Test]
    public void Fill_UnknownCell_IsUnavailable()
    {
        var container = new MemoryContainer(FluidMixture.Empty, 5 * Litre);

        var result = _service.Execute(Fill(9, 0), Scene(container, Mount(1, new MemoryFluidBucketPort(), WaterRule(0))));

        Assert.That(result.Outcome, Is.EqualTo(FluidTransferOutcome.Unavailable));
    }

    [Test]
    public void Drain_EmptiesEachBucketAndKeepsRules()
    {
        var port = new MemoryFluidBucketPort();
        port.Fill(0, Mix(40.0, Tested, (Water, Litre)));
        port.Fill(1, Mix((Alcohol, 2 * Litre)));
        var mount = Mount(1, port, WaterRule(0), AlcoholRule(1));

        var result = _service.Drain(Drain((1, 0), (1, 1)), Scene(null, mount));

        Assert.That((result.Outcome, result.Drained, result.Failed, result.Volume),
            Is.EqualTo((FluidTransferOutcome.Moved, 2, 0, 3 * Litre)));
        Assert.That((port.IsBound(0), port.IsBound(1)), Is.EqualTo((false, false)));
        var refill = _service.Execute(Deposit(), Scene(new MemoryContainer(Mix((Water, Litre))), mount));
        Assert.That(refill.Target, Is.EqualTo(new FluidBucketTarget(1, new FluidSlotRef(0))));
        Assert.That(port.ContentsOf(0).Labels, Is.EqualTo(FluidLabels.None));
    }

    [Test]
    public void Drain_SkipsEmptyAndMissingBucketsAndReportsThem()
    {
        var port = new MemoryFluidBucketPort();
        port.Fill(0, Mix((Water, Litre)));

        var result = _service.Drain(Drain((1, 0), (1, 1), (5, 0)), Scene(null, Mount(1, port, WaterRule(0), WaterRule(1))));

        Assert.That(result.Entries.Select(entry => (entry.Outcome, entry.Reason)), Is.EqualTo(new[]
        {
            (FluidTransferOutcome.Moved, FluidStoreReason.None),
            (FluidTransferOutcome.Rejected, FluidStoreReason.Empty),
            (FluidTransferOutcome.Unavailable, FluidStoreReason.None)
        }));
        Assert.That((result.Drained, result.Failed), Is.EqualTo((1, 2)));
    }

    [Test]
    public void Drain_SameIdTwice_RunsOnce()
    {
        var port = new MemoryFluidBucketPort();
        port.Fill(0, Mix((Water, Litre)));
        var scene = Scene(null, Mount(1, port, WaterRule(0)));
        var request = new FluidDrainRequest(77, new[] { new FluidBucketTarget(1, new FluidSlotRef(0)) });

        _service.Drain(request, scene);
        port.Fill(0, Mix((Water, Litre)));
        var again = _service.Drain(request, scene);

        Assert.That(again.Outcome, Is.EqualTo(FluidTransferOutcome.Duplicate));
        Assert.That(port.ContentsOf(0).Total, Is.EqualTo(Litre));
    }

    [Test]
    public void Drain_WriteNotConfirmed_ProtectsCellAndGoesOn()
    {
        var bad = new MemoryFluidBucketPort { MisreportWrites = true };
        bad.Fill(0, Mix((Water, Litre)));
        var good = new MemoryFluidBucketPort();
        good.Fill(0, Mix((Water, Litre)));
        var request = Drain((1, 0), (2, 0));

        var result = _service.Drain(request, Scene(null, Mount(1, bad, WaterRule(0)), Mount(2, good, WaterRule(0))));

        Assert.That(result.Entries.Select(entry => entry.Outcome),
            Is.EqualTo(new[] { FluidTransferOutcome.Uncertain, FluidTransferOutcome.Moved }));
        Assert.That(_guard.Protected, Is.EqualTo(new[] { 1 }));
        Assert.That(_ledger.TryBegin(request.RequestId), Is.False);
    }

    [Test]
    public void Drain_Offline_SkipsEverything()
    {
        var port = new MemoryFluidBucketPort();
        port.Fill(0, Mix((Water, Litre)));

        var result = _service.Drain(Drain((1, 0)), new FluidTransferScene(false, null, new[] { Mount(1, port, WaterRule(0)) }, _guard));

        Assert.That(result.Entries.Single().Outcome, Is.EqualTo(FluidTransferOutcome.Unavailable));
        Assert.That(port.ContentsOf(0).Total, Is.EqualTo(Litre));
    }

    [Test]
    public void Batch_LaterContainerSeesEarlierDeposit()
    {
        var first = new MemoryFluidBucketPort();
        var second = new MemoryFluidBucketPort();
        var cells = new[] { Mount(1, first, WaterRule(0)), Mount(2, second, WaterRule(0)) };
        var containers = new Dictionary<long, MemoryContainer>
        {
            [100] = new(Mix((Water, 968 * Litre / 10))),
            [101] = new(Mix((Alcohol, Litre))),
            [102] = new(Mix((Water, Litre)))
        };
        var requests = containers.Keys.Select(id => new FluidTransferRequest(id, FluidTransferKind.Deposit, null, long.MaxValue));

        var summary = FluidDepositBatch.Run(_service, requests, request => Scene(containers[request.RequestId], cells));

        Assert.That(summary.Results.Select(result => result.Target?.CellToken), Is.EqualTo(new int?[] { 1, null, 2 }));
        Assert.That((summary.Succeeded, summary.Rejected, summary.Amount), Is.EqualTo((2, 1, 978 * Litre / 10)));
        Assert.That(summary.Reasons, Is.EqualTo(new Dictionary<FluidStoreReason, int> { [FluidStoreReason.Mismatch] = 1 }));
        Assert.That(first.ContentsOf(0).Total, Is.EqualTo(968 * Litre / 10));
    }

    private FluidTransferRequest Deposit(long amount = long.MaxValue) =>
        new(_nextId++, FluidTransferKind.Deposit, null, amount);

    private FluidTransferRequest Fill(int cellToken, int slotId, long amount = long.MaxValue) =>
        new(_nextId++, FluidTransferKind.Fill, new FluidBucketTarget(cellToken, new FluidSlotRef(slotId)), amount);

    private FluidDrainRequest Drain(params (int Cell, int Slot)[] targets) =>
        new(_nextId++, targets.Select(target => new FluidBucketTarget(target.Cell, new FluidSlotRef(target.Slot))));

    private FluidTransferScene Scene(IFluidEndpoint? container, params FluidCellMount[] cells) =>
        new(true, container, cells, _guard);

    private static FluidCellMount Mount(int token, MemoryFluidBucketPort port, params FluidRuleSlot[] slots) =>
        new(token, new FluidCellInventory(Usage,
            FluidPartitionConfig.Of(Usage.RuleSlots, slots.Select((slot, index) => (index, slot)), slots.Max(slot => slot.SlotId) + 1), port,
            CellWriteState.Writable), 0);

    private static FluidCellMount Mount(int token, int priority, MemoryFluidBucketPort port, params FluidRuleSlot[] slots) =>
        new(token, Mount(token, port, slots).Storage, priority);

    private static FluidRuleSlot AnyRule(int id) => new(id, Array.Empty<FluidCondition>(), "any");

    private static FluidRuleSlot WaterRule(int id) => FluidRuleSlot.FromSample(id, Mix((Water, 1)), "water");

    private static FluidRuleSlot AlcoholRule(int id) => FluidRuleSlot.FromSample(id, Mix((Alcohol, 1)), "alcohol");

    private static FluidRuleSlot MixRule(int id) => FluidRuleSlot.FromSample(id, Mix((Water, 1), (Alcohol, 1)), "mix");

    private static FluidMixture Mix(params (FluidKey Key, long Amount)[] parts) =>
        Mix(FluidMixture.EmptyTemperature, FluidLabels.None, parts);

    private static FluidMixture Mix(double temperature, FluidLabels labels, params (FluidKey Key, long Amount)[] parts) =>
        FluidMixture.Of(parts.Select(part => new KeyValuePair<FluidKey, long>(part.Key, part.Amount)), temperature, labels);

    private sealed class RecordingGuard : IFluidCellGuard
    {
        internal List<int> Protected { get; } = new();

        public void Protect(int cellToken) => Protected.Add(cellToken);
    }

    private sealed class FilteringContainer : IFluidEndpoint, IFluidReceiveEndpoint
    {
        private readonly long _capacity;

        internal FilteringContainer(FluidMixture contents, long capacity)
        {
            Contents = contents;
            _capacity = capacity;
        }

        internal FluidMixture Contents { get; private set; }
        internal int FilterState { get; set; }
        internal int AppliedEffects { get; private set; }
        internal bool FailApply { get; set; }

        public FluidMixture Read() => Contents;
        public long GetCapacity() => _capacity;

        public FluidWriteOutcome Write(FluidMixture next)
        {
            if (next.Total > _capacity) return FluidWriteOutcome.Refused;
            Contents = next;
            return FluidWriteOutcome.Written;
        }

        public FluidReceivePreview PreviewReceive(FluidMixture incoming) =>
            new(Mix(incoming.TemperatureC, incoming.Labels,
                (Water, incoming.Get(Water))), FilterState.ToString());

        public bool ApplyReceive(FluidMixture incoming, FluidReceivePreview preview)
        {
            if (preview.StateToken != FilterState.ToString() || FailApply) return false;
            FilterState++;
            AppliedEffects++;
            return true;
        }
    }

    private sealed class MemoryContainer : IFluidEndpoint
    {
        private readonly long _capacity;
        private int _writes;

        internal MemoryContainer(FluidMixture contents, long capacity = 1_000 * Litre)
        {
            Contents = contents;
            _capacity = capacity;
        }

        internal FluidMixture Contents { get; private set; }

        /// <summary>Forces the outcome of a write by its index.</summary>
        internal Func<int, FluidWriteOutcome?> Fault { get; set; } = _ => null;

        internal Action? OnWrite { get; set; }

        internal bool WriteOnMismatch { get; set; }

        public FluidMixture Read() => Contents;

        public long GetCapacity() => _capacity;

        public FluidWriteOutcome Write(FluidMixture next)
        {
            OnWrite?.Invoke();
            var forced = Fault(_writes++);
            if (forced != null)
            {
                if (forced == FluidWriteOutcome.Mismatch && WriteOnMismatch) Contents = next;
                return forced.Value;
            }
            if (next.Total > _capacity) return FluidWriteOutcome.Refused;
            Contents = next;
            return FluidWriteOutcome.Written;
        }
    }
}
