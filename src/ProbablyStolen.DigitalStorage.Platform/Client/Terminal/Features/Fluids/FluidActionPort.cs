using System;
using System.Collections.Generic;
using System.Linq;
using ProbablyStolen.DigitalStorage.Api.Stacks;
using ProbablyStolen.DigitalStorage.Client.Terminal.Presentation;
using ProbablyStolen.DigitalStorage.Common.Application.Transfers;
using ProbablyStolen.DigitalStorage.Common.Contracts.Storage;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage.Fluids;
using ProbablyStolen.DigitalStorage.Platform.Behaviors;
using ProbablyStolen.DigitalStorage.Platform.Storage;

namespace ProbablyStolen.DigitalStorage.Platform.Client.Terminal.Features.Fluids;

/// <summary>One bucket as the terminal describes it.</summary>
internal sealed class FluidBucketDetail
{
    internal FluidBucketDetail(FluidBucketView bucket, string driveName, int bay)
    {
        Bucket = bucket;
        DriveName = driveName;
        Bay = bay;
    }

    internal FluidBucketView Bucket { get; }
    internal string DriveName { get; }
    internal int Bay { get; }
}

/// <summary>
/// Carries one terminal's fluid intents for one player container to the transfer service. Every call reads the
/// network, the buckets and the container again on the game thread, so a port can be kept across frames.
/// </summary>
internal sealed class FluidActionPort : IFluidActionPort
{
    private readonly StorageService _service;
    private readonly GameItem _terminal;
    private readonly GameItem? _container;

    /// <summary>Creates a port; a null container only drains.</summary>
    internal FluidActionPort(StorageService service, GameItem terminal, GameItem? container)
    {
        _service = service ?? throw new ArgumentNullException(nameof(service));
        _terminal = terminal ?? throw new ArgumentNullException(nameof(terminal));
        _container = container;
    }

    /// <summary>Gets why the container cannot take part, or <see cref="ContainerRefusal.None"/>.</summary>
    internal ContainerRefusal Refusal
    {
        get
        {
            if (_container == null || Strategy is not { } strategy) return ContainerRefusal.NotContainer;
            return strategy.Judge(_container);
        }
    }

    /// <summary>
    /// Gets whether the container may be filled from a bucket of <paramref name="rule"/>: one the player may pour, with
    /// room left, holding nothing the rule refuses. The transfer service still decides when the drop happens.
    /// </summary>
    internal bool MayFillFrom(FluidRuleSlot rule)
    {
        if (rule == null) throw new ArgumentNullException(nameof(rule));
        if (_container == null || Strategy?.FindCarriedContext(_container, out _) is not { } context) return false;
        var contents = context.Read();
        return contents.Total < context.GetCapacity() && (contents.IsEmpty || FluidRuleMatcher.Accepts(rule, contents));
    }

    /// <inheritdoc />
    public EmptyingAction? GetEmptyingAction()
    {
        if (_container == null || Strategy?.FindCarriedContext(_container, out _) is not { } context) return null;
        var contents = context.Read();
        return contents.IsEmpty ? null : new EmptyingAction(_container.identifier, contents, contents.Total);
    }

    /// <inheritdoc />
    public FluidDropPreview Preview(InventoryAction action, FluidBucketTarget? target, long amount) =>
        _service.FluidTransfers.Preview(Request(0, action, target, amount, null), Scene());

    /// <inheritdoc />
    public FluidTransferResult Transfer(InventoryAction action, FluidBucketTarget? target, long amount, FluidPreviewStamp? stamp)
    {
        var result = Execute(Request(_service.NextFluidRequestId(), action, target, amount, stamp));
        Settle(action, result);
        return result;
    }

    /// <summary>Pours each container into the network one at a time, choosing a bucket again for each.</summary>
    internal FluidDepositSummary DepositAll(IReadOnlyList<GameItem> containers)
    {
        if (containers == null) throw new ArgumentNullException(nameof(containers));
        var ports = new Dictionary<long, FluidActionPort>();
        var requests = new List<FluidTransferRequest>();
        foreach (var container in containers)
        {
            var port = new FluidActionPort(_service, _terminal, container);
            if (port.GetEmptyingAction() is not { } offer || offer.MaxAmount <= 0) continue;
            var request = Request(_service.NextFluidRequestId(), InventoryAction.EmptyItem, null, offer.MaxAmount, null);
            ports.Add(request.RequestId, port);
            requests.Add(request);
        }

        var summary = FluidDepositBatch.Settle(requests, request => ports[request.RequestId].Execute(request));
        foreach (var pair in requests.Zip(summary.Results, (request, result) => (Port: ports[request.RequestId], Result: result)))
            pair.Port.Settle(InventoryAction.EmptyItem, pair.Result);
        return summary;
    }

    /// <inheritdoc />
    public FluidDrainResult Drain(IReadOnlyList<FluidBucketTarget> targets)
    {
        if (targets == null) throw new ArgumentNullException(nameof(targets));
        var reading = _service.ReadFluids(_terminal, protectInvalidRecord: true);
        var request = new FluidDrainRequest(_service.NextFluidRequestId(), targets);
        var scene = _service.FluidScene(reading, null);
        return FluidCellSettlement.Drain(_service.FluidTransfers, request, scene);
    }

    /// <summary>Gets whether the terminal's network has a readable fluid cell mounted.</summary>
    internal bool HasCells => _service.ReadFluids(_terminal, protectInvalidRecord: false).Cells.Count > 0;

    /// <summary>Reads one bucket and where its cell sits, or null when the bucket is gone.</summary>
    internal FluidBucketDetail? Describe(FluidBucketKey key)
    {
        if (key == null) throw new ArgumentNullException(nameof(key));
        var reading = _service.ReadFluids(_terminal, protectInvalidRecord: false);
        var mount = reading.Cells.FirstOrDefault(cell => cell.CellToken == key.CellToken);
        if (mount == null || !reading.Places.TryGetValue(key.CellToken, out var place)) return null;
        var buckets = new List<FluidBucketView>();
        mount.Storage.GetAvailableBuckets(buckets);
        var bucket = buckets.FirstOrDefault(view => view.Rule.SlotId == key.SlotId);
        return bucket == null ? null : new FluidBucketDetail(bucket, place.DriveName, place.Bay);
    }

    private static IContainerItemStrategy<FluidMixture, FluidContainerContext>? Strategy =>
        ContainerItemStrategies.Find<FluidMixture, FluidContainerContext>(KeyType.Fluids());

    private FluidTransferScene Scene() => Scene(_service.ReadFluids(_terminal, protectInvalidRecord: false));

    private FluidTransferScene Scene(FluidReading reading)
    {
        var context = _container == null ? null : Strategy?.FindCarriedContext(_container, out _);
        return _service.FluidScene(reading, context);
    }

    private FluidTransferResult Execute(FluidTransferRequest request)
    {
        var scene = Scene(_service.ReadFluids(_terminal, protectInvalidRecord: true));
        return FluidCellSettlement.Execute(_service.FluidTransfers, request, scene);
    }

    private void Settle(InventoryAction action, FluidTransferResult result)
    {
        if (result.Outcome != FluidTransferOutcome.Moved || _container == null || Strategy is not { } strategy) return;
        if (action == InventoryAction.FillItem) strategy.PlayFillSound(_container);
        else strategy.PlayEmptySound(_container);
    }

    private static FluidTransferRequest Request(long id, InventoryAction action, FluidBucketTarget? target, long amount,
        FluidPreviewStamp? stamp) => new(id, action switch
        {
            InventoryAction.FillItem => FluidTransferKind.Fill,
            InventoryAction.EmptyItem => FluidTransferKind.Deposit,
            _ => throw new ArgumentOutOfRangeException(nameof(action), action, "Unknown inventory action."),
        }, target, amount, stamp);
}
