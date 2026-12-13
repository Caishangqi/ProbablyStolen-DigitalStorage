using System;
using System.Collections.Generic;
using NUnit.Framework;
using ProbablyStolen.DigitalStorage.Api.Stacks;
using ProbablyStolen.DigitalStorage.Client.Terminal.Presentation;
using ProbablyStolen.DigitalStorage.Common.Application.Transfers;
using ProbablyStolen.DigitalStorage.Common.Contracts.Storage;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage.Fluids;

namespace ProbablyStolen.DigitalStorage.IntegrationTests;

[TestFixture]
public sealed class StorageMenuFluidActionTests
{
    private StorageMenu _menu = null!;
    private RecordingPort _port = null!;

    [SetUp]
    public void Build()
    {
        _menu = new StorageMenu();
        _port = new RecordingPort();
    }

    [Test]
    public void Fill_SendsTheDraggedBucket()
    {
        var result = _menu.HandleInventoryAction(InventoryAction.FillItem, new FluidBucketKey(3, 2), 500, _port);

        Assert.That(_port.Calls, Is.EqualTo(new[] { "FillItem cell 3 slot 2 500" }));
        Assert.That(result.Target, Is.EqualTo(new FluidBucketTarget(3, new FluidSlotRef(2))));
    }

    [Test]
    public void Empty_LetsTheNetworkChooseWithoutATarget()
    {
        _menu.HandleInventoryAction(InventoryAction.EmptyItem, null, 1000, _port);
        _menu.HandleInventoryAction(InventoryAction.EmptyItem, new FluidBucketKey(1, 0), 1000, _port);

        Assert.That(_port.Calls, Is.EqualTo(new[] { "EmptyItem auto 1000", "EmptyItem cell 1 slot 0 1000" }));
    }

    [Test]
    public void InvalidIntentsNeverReachThePort()
    {
        Assert.Throws<ArgumentException>(new Action(() =>
            _menu.HandleInventoryAction(InventoryAction.FillItem, null, 1, _port)));
        Assert.Throws<ArgumentException>(new Action(() =>
            _menu.HandleInventoryAction(InventoryAction.EmptyItem, new ItemKey("apple"), 1, _port)));
        Assert.Throws<ArgumentOutOfRangeException>(new Action(() =>
            _menu.HandleInventoryAction(InventoryAction.EmptyItem, null, 0, _port)));
        Assert.That(_port.Calls, Is.Empty);
    }

    [Test]
    public void EmptyingAction_KeepsTheAmountWithinTheContents()
    {
        var water = FluidMixture.Of(FluidKey.Of("water"), 300);

        Assert.That(new EmptyingAction("bottle", water, 300).MaxAmount, Is.EqualTo(300));
        Assert.Throws<ArgumentOutOfRangeException>(new Action(() => _ = new EmptyingAction("bottle", water, 301)));
        Assert.Throws<ArgumentException>(new Action(() => _ = new EmptyingAction("", water, 0)));
    }

    private sealed class RecordingPort : IFluidActionPort
    {
        public List<string> Calls { get; } = new();

        public EmptyingAction? GetEmptyingAction() => null;

        public FluidDropPreview Preview(InventoryAction action, FluidBucketTarget? target, long amount) =>
            throw new NotSupportedException();

        public FluidTransferResult Transfer(InventoryAction action, FluidBucketTarget? target, long amount, FluidPreviewStamp? stamp)
        {
            Calls.Add($"{action} {(target?.ToString() ?? "auto")} {amount}");
            return FluidTransferResult.Nothing(FluidTransferOutcome.Rejected, FluidStoreReason.None, target);
        }

        public FluidDrainResult Drain(IReadOnlyList<FluidBucketTarget> targets)
        {
            Calls.Add("drain " + string.Join(", ", targets));
            return new FluidDrainResult(FluidTransferOutcome.Moved, Array.Empty<FluidDrainEntry>());
        }
    }
}
