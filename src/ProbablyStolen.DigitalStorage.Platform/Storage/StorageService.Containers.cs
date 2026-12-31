using System;
using System.Collections.Generic;
using ProbablyStolen.DigitalStorage.Api.Config;
using ProbablyStolen.DigitalStorage.Api.Integration;
using ProbablyStolen.DigitalStorage.Api.Stacks;
using ProbablyStolen.DigitalStorage.Common.Application.Transfers;
using ProbablyStolen.DigitalStorage.Common.Contracts.Transfers;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage;
using ProbablyStolen.DigitalStorage.Platform.Diagnostics;
using ProbablyStolen.DigitalStorage.Platform.Identity;
using ProbablyStolen.DigitalStorage.Platform.Integration;
using ProbablyStolen.DigitalStorage.Platform.Logistics;

namespace ProbablyStolen.DigitalStorage.Platform.Storage;

internal sealed partial class StorageService
{
    private static string? ContentsRefusal(InventoryPolicies.Match match) =>
        BusItemExtractionGuard.SourceRefusal(match.Container!) ??
        (match.Stock!.MayRemove() && match.Stock.MaxNumRemove() > 0 ? null : SourceLockedKey);

    private string? PreviewContents(MountedNetwork mounted, GameItem stock)
    {
        if (NativeItemIdentityReader.Read(stock).Identity is not { } key) return SourceIdentityKey;
        if (mounted.Cells.Count == 0) return "terminal_storage_reject_no_cell";
        try
        {
            var result = mounted.Storage.Insert(new UnitPreview(stock, key), Actionable.Simulate, Player);
            return result.InsertedUnits > 0 ? null : MessageKey(result.StoppedBy, operation: null);
        }
        catch (Exception error)
        {
            _nativeLog($"Digital Storage: container preview failed ({error.GetType().Name}).");
            return NoSpaceKey;
        }
    }

    /// <summary>
    /// A container can hold more units than one native stack. Such a stack could not leave storage again, so units are
    /// stored one by one.
    /// </summary>
    private (int Units, string? Refusal, bool Stopped) StoreContents(MountedNetwork mounted, GameItem root,
        ImportRequest request, InventoryPolicies.Match match, bool automated, int floor, TransferOperation? operation)
    {
        var container = match.Container!;
        var itemId = match.Stock!.identifier;
        if (AdmissionRefusal(mounted.Network, container) is { } refused) return (0, refused, false);

        // The drag amount of a container is 1, but the player is storing everything in it.
        var requested = ReferenceEquals(root, container) && !automated ? int.MaxValue : request.Amount ?? int.MaxValue;
        var moved = 0;
        _sourceTransferActive = true;
        try
        {
            // Taking a unit out and back raises inventory events that would wake the bus again on a full network.
            if (PreviewContents(mounted, match.Stock) is { } full) return (0, full, false);
            while (moved < requested)
            {
                if (!SameRun(match.Run) || !InventoryPolicies.IsCurrent(match)) return (moved, SourceFailedKey, true);
                if (match.Registration!.Container!.GetStock(container) is not { } stock) break;
                if (stock.identifier != itemId || ContentsRefusal(match.WithContents(container, stock)) != null ||
                    automated && (request.Links?.Invoke() == false || request.Grid is not { } grid || !HasRoot(grid, root) ||
                        floor > 0 && StockAboveFloor(grid, itemId, null, floor) == 0))
                    return (moved, SourceLockedKey, false);
                var step = StoreContainerUnit(mounted, container, stock, match, request, operation);
                moved += step.Units;
                if (step.Refusal != null || step.Stopped) return (moved, step.Refusal, step.Stopped);
            }

            return (moved, moved == 0 ? SourceLockedKey : null, false);
        }
        catch (Exception error)
        {
            return (moved, FailSource(match, operation, error), true);
        }
        finally { _sourceTransferActive = false; }
    }

    private (int Units, string? Refusal, bool Stopped) StoreContainerUnit(MountedNetwork mounted, GameItem container,
        GameItem stock, InventoryPolicies.Match match, ImportRequest request, TransferOperation? operation)
    {
        var source = match.Registration!.Container!;
        var itemId = stock.identifier;
        var before = stock.unitCount;
        var unit = source.TakeOne(container);
        if (unit == null)
            // The other mod can fail after counting the unit out. Another try would lose one more.
            return (source.GetStock(container)?.unitCount ?? 0) == before ? (0, SourceLockedKey, false) : (0, FailSource(match, operation), true);

        string? refusal = null;
        Exception? error = null;
        var counted = true;
        try
        {
            var left = source.GetStock(container)?.unitCount ?? 0;
            if (left >= before)
            {
                // The container still counts this unit, so putting it back would duplicate it.
                counted = false;
                if (!ReferenceEquals(unit, container)) DestroyDraft(stock, unit);
                return (0, FailSource(match, operation), true);
            }

            if (ReferenceEquals(unit, container) || unit.identifier != itemId || unit.unitCount != 1 || left != before - 1 ||
                unit.parentInventory != null || !DetachedOverflowRoot.IsLive(unit))
                error = new InvalidOperationException("A container did not hand out exactly one unit.");
            else if (DetachedOverflowRoot.ReadIdentity(unit) is not { } key) refusal = SourceIdentityKey;
            else if (request.Admits?.Invoke(key) == false) refusal = SourceLockedKey;
            else
            {
                var draft = new DetachedOverflowRoot(unit, DetachedOverflowRoot.ReadIdentity,
                    () => request.Links?.Invoke() != false && SameRun(match.Run) && InventoryPolicies.IsCurrent(match));
                draft.Identify();
                try
                {
                    var result = mounted.Storage.Insert(draft, Actionable.Modulate, Player);
                    if (result.InsertedUnits == 0) refusal = MessageKey(result.StoppedBy, operation);
                }
                catch (Exception insertError) { error = insertError; }

                var outcome = draft.Observe();
                error ??= draft.Error;
                if (outcome == OverflowOutcome.Stored)
                    return error == null ? (1, null, false) : (1, FailSource(match, operation, error), true);
                if (outcome == OverflowOutcome.StoppedUnsafe)
                    error ??= new InvalidOperationException("A container unit changed while it was being stored.");
            }
        }
        catch (Exception unitError) { error ??= unitError; }

        var returned = counted && !ReferenceEquals(unit, container) && ReturnUnit(source, container, unit, match, operation);
        return returned && error == null ? (0, refusal ?? NoSpaceKey, false) : (0, FailSource(match, operation, error), true);
    }

    private bool ReturnUnit(IInventoryContainer source, GameItem container, GameItem unit, InventoryPolicies.Match match,
        TransferOperation? operation)
    {
        if (!IsLoose(unit)) return false;
        try
        {
            if (source.PutBack(container, unit)) return true;
        }
        catch (Exception error) { operation?.Record(error); }

        // Outside the shop the game can reuse the back counter for another trader and clear it.
        if (IsLoose(unit) && SameRun(match.Run) && EmporiumEntry.Instance is { } store)
            GraphUtils.EmporiumTryAdd(MapUIManager.Instance != null && MapUIManager.Instance.IsOutside
                ? store.invElement : store.backInvinvElement, unit);
        return false;
    }

    private static bool IsLoose(GameItem unit) =>
        DetachedOverflowRoot.IsLive(unit) && unit.parentInventory == null && unit.unitCount > 0;

    private sealed class UnitPreview : INativeRootSource
    {
        private readonly RootSnapshot _unit;

        internal UnitPreview(GameItem stock, ItemKey key) => _unit = new RootSnapshot(0, 0, 0, CellPages.SizeOf(stock), key, 1, this);

        public bool TryPeekFirst(out RootSnapshot root)
        {
            root = _unit;
            return true;
        }

        public IEnumerable<RootSnapshot> Snapshot() => new[] { _unit };

        public GameItem? Resolve(RootSnapshot root) => null;
    }
}
