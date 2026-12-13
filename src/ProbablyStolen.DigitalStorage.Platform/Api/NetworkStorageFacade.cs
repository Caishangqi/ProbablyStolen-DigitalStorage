using System;
using System.Collections.Generic;
using System.Linq;
using ProbablyStolen.DigitalStorage.Api.Config;
using ProbablyStolen.DigitalStorage.Api.Networking.Security;
using ProbablyStolen.DigitalStorage.Api.Stacks;
using ProbablyStolen.DigitalStorage.Api.Storage;
using ProbablyStolen.DigitalStorage.Common.Contracts.Transfers;
using ProbablyStolen.DigitalStorage.Platform.Identity;
using ProbablyStolen.DigitalStorage.Platform.Network;
using ProbablyStolen.DigitalStorage.Platform.Storage;

namespace ProbablyStolen.DigitalStorage.Platform.Api;

/// <summary>
/// The public <see cref="IStorage"/> of one network, addressed by one of its machines. Every call mounts the live
/// network again, exactly like a terminal call, and moves roots only through the cell transfer and
/// <see cref="InventoryRootSink"/>/<see cref="ItemListSource"/>, so the pages stay the only record of what is stored.
/// </summary>
internal sealed class NetworkStorageFacade : IStorage, IWholeRootExtraction, IDirectWholeRootExtraction
{
    private readonly StorageService _storage;
    private readonly GameItem _machine;
    private readonly ExternalAccessScope _access;
    private readonly ApiThread _thread;
    private readonly Action<string> _log;
    private readonly Action _retryTransfers;
    private readonly Func<bool> _sameRun;

    internal NetworkStorageFacade(StorageService storage, GameItem machine, ExternalAccessScope access, ApiThread thread,
        Action<string> log, Action retryTransfers, Func<bool> sameRun)
    {
        _sameRun = sameRun ?? throw new ArgumentNullException(nameof(sameRun));
        _retryTransfers = retryTransfers ?? throw new ArgumentNullException(nameof(retryTransfers));
        _storage = storage ?? throw new ArgumentNullException(nameof(storage));
        _machine = machine ?? throw new ArgumentNullException(nameof(machine));
        _access = access ?? throw new ArgumentNullException(nameof(access));
        _thread = thread ?? throw new ArgumentNullException(nameof(thread));
        _log = log ?? throw new ArgumentNullException(nameof(log));
    }

    /// <inheritdoc />
    /// <remarks>A whole network never prefers a type over another network.</remarks>
    public bool IsPreferredStorageFor(ItemKey what, IActionSource source) => false;

    /// <inheritdoc />
    public StorageResult Insert(GameItem root, int units, Actionable mode, IActionSource source)
    {
        if (root == null) throw new ArgumentNullException(nameof(root));
        if (source == null) throw new ArgumentNullException(nameof(source));
        if (!TryMount(out var mounted, out var refused)) return refused;
        if (!StorageOutcomes.IsWholeRoot(units, root.unitCount)) return StorageResult.None(StorageStatus.Rejected);
        if (StorageService.Identify(root) is not { } key || !StorageOutcomes.IsWholeRoot(units, root.unitCount))
        {
            return StorageResult.None(StorageStatus.Rejected);
        }

        try
        {
            var result = _storage.InsertRoot(mounted!, root, key, mode, source, out _);
            if (result.StoppedBy.Outcome == TransferOutcome.Unowned)
            {
                _storage.MarkUncertain();
                _log($"Digital Storage: API insert could not verify ownership or quantity for {root.identifier}.");
                return StorageResult.None(StorageStatus.Unavailable);
            }

            return Report(mode, StorageOutcomes.Inserted(result.InsertedUnits, units));
        }
        catch (Exception error)
        {
            // A verified native move can still fail in the bookkeeping afterwards; the root is then stored.
            _storage.MarkUncertain();
            var stored = mode == Actionable.Modulate && root.unitCount == units && NativeItemMove.IsSafe(root) &&
                CellPages.CellOfStored(root, out _) is { } cell && mounted!.Cells.Contains(cell);
            _log($"Digital Storage: API insert {(stored ? "bookkeeping " : "")}failed ({error.GetType().Name}).");
            return Report(mode, stored ? new StorageResult(units, StorageStatus.Done) : StorageResult.None(StorageStatus.Unavailable));
        }
        finally
        {
            if (mode == Actionable.Modulate) _storage.Settle(mounted!);
        }
    }

    /// <inheritdoc />
    public StorageResult Extract(ItemKey what, long amount, GameGridInventory destination, Actionable mode, IActionSource source)
    {
        if (what == null) throw new ArgumentNullException(nameof(what));
        if (destination == null) throw new ArgumentNullException(nameof(destination));
        if (source == null) throw new ArgumentNullException(nameof(source));
        if (amount <= 0) return StorageResult.None(StorageStatus.Rejected);
        if (!TryMount(out var mounted, out var refused)) return refused;

        var sink = new InventoryRootSink(destination);
        long moved;
        var sourceWasEmpty = false;
        try
        {
            var result = mounted!.Storage.Extract(what, amount, sink, mode, source);
            moved = mode == Actionable.Simulate ? result.ExtractedUnits : sink.MovedUnits;
            sourceWasEmpty = result.StoppedBy.Outcome == TransferOutcome.SourceEmpty;
            if (result.StoppedBy.Outcome == TransferOutcome.Unowned) _storage.MarkUncertain();
        }
        catch (Exception error)
        {
            _storage.MarkUncertain();
            moved = sink.MovedUnits;
            _log($"Digital Storage: API extract failed ({error.GetType().Name}: {error.Message}).");
        }
        finally
        {
            if (mode == Actionable.Modulate)
            {
                _storage.Settle(mounted!);
                foreach (var cell in mounted!.Cells) _access.Touched(cell);
            }
        }

        return Report(mode, StorageOutcomes.Extracted(moved, amount, sourceWasEmpty));
    }

    /// <inheritdoc />
    public StorageResult ExtractRoot(GameItem root, int units, GameGridInventory destination, Actionable mode, IActionSource source) =>
        ExtractRootCore(root, units, destination, mode, source, wholeRootOnly: false);

    StorageResult IWholeRootExtraction.ExtractWholeRoot(GameItem root, GameGridInventory destination, Actionable mode,
        IActionSource source) => ExtractRootCore(root, root?.unitCount ?? 0, destination, mode, source, wholeRootOnly: true);

    DirectRootOutcome IDirectWholeRootExtraction.ExtractWholeRoot(GameItem root, int units, GameGridInventory destination,
        SlotMarker slot, Actionable mode, IActionSource source, Func<bool, bool> stillAuthorized, Func<GameItem, bool> canMerge,
        Func<GameItem, bool> acceptPlaced, bool budgeted, Func<bool> sameContents, out Func<bool>? restored)
    {
        restored = null;
        if (!_thread.IsMain || mode != Actionable.Modulate || root.unitCount != units || units <= 0)
            return DirectRootOutcome.Refused;
        var sink = new DirectWholeRootSink(root, units, destination, slot, stillAuthorized, canMerge, acceptPlaced, budgeted, sameContents);
        restored = sink.Restored;
        var result = ExtractRootCore(root, units, destination, mode, source, wholeRootOnly: true, sink);
        if (result.Status == StorageStatus.Done && result.Units == units && sink.Outcome == DirectRootOutcome.Moved)
            return DirectRootOutcome.Moved;
        return sink.Outcome == DirectRootOutcome.Refused && result.Units == 0
            ? DirectRootOutcome.Refused : DirectRootOutcome.Uncertain;
    }

    private StorageResult ExtractRootCore(GameItem root, int units, GameGridInventory destination,
        Actionable mode, IActionSource source, bool wholeRootOnly, DirectWholeRootSink? direct = null)
    {
        if (root == null) throw new ArgumentNullException(nameof(root));
        if (destination == null) throw new ArgumentNullException(nameof(destination));
        if (source == null) throw new ArgumentNullException(nameof(source));
        if (!StorageOutcomes.IsWholeRoot(units, root.unitCount)) return StorageResult.None(StorageStatus.Rejected);
        if (!TryMount(out var mounted, out var refused)) return refused;

        var cell = CellPages.CellOfStored(root, out var page);
        if (cell == null || StorageService.Identify(root, out var identityFailure) is not { } key) return StorageResult.None(StorageStatus.NotStored);
        if (!mounted!.Cells.Contains(cell))
        {
            // A cell this network skipped because it cannot be read is unavailable; any other cell is elsewhere.
            return StorageResult.None(CellHealth.Get(cell).IsMountable ? StorageStatus.NotStored : StorageStatus.Unavailable);
        }

        var inventory = _storage.ReadCell(cell);
        if (inventory == null || page < 0 || page >= inventory.View.Pages.Count ||
            inventory.View.Pages[page].IsProtected) return StorageResult.None(StorageStatus.NotStored);

        if (direct != null && root.parentInventory is GameGridInventory sourcePage)
        {
            var sourceBay = cell.parentInventory;
            bool PageLinked() => CellPages.IsPageLinked(cell, page, sourcePage);
            direct.BindSource(key, identityFailure == NativeItemIdentityFailure.None, PageLinked, () => ReferenceEquals(cell.parentInventory, sourceBay) && PageLinked() &&
                GeneralHelper.IsItemEffectivelyOwned(cell) && TryMount(out var live, out _) && live!.Inventories.Any(entry => ReferenceEquals(entry.Cell, cell) &&
                    page < entry.Inventory.View.Pages.Count && !entry.Inventory.View.Pages[page].IsProtected));
        }

        var sink = direct == null ? new InventoryRootSink(destination, wholeRootOnly: wholeRootOnly) : null;
        long moved;
        var rootWasMissing = false;
        var settled = false;
        try
        {
            var result = inventory.ExtractRoot(key, page, root.modifiedShape.minX, root.modifiedShape.minY,
                (IRootSink?)direct ?? sink!, mode, source);
            rootWasMissing = result.StoppedBy.Outcome == TransferOutcome.SourceEmpty;
            moved = mode == Actionable.Simulate ? (result.StoppedBy.IsMoved ? units : 0) :
                direct == null ? sink!.MovedUnits : direct.Outcome == DirectRootOutcome.Moved ? units : 0;
            settled = result.StoppedBy.Outcome != TransferOutcome.Unowned;
        }
        catch (Exception error)
        {
            moved = direct?.Outcome == DirectRootOutcome.Moved ? units : sink?.MovedUnits ?? 0;
            _log($"Digital Storage: API root extract failed ({error.GetType().Name}: {error.Message}).");
        }
        finally
        {
            if (mode == Actionable.Modulate)
            {
                // Direct moves can change other slots during source callbacks while cell observers defer invalidation.
                if (direct is { TouchedSource: true } or { Outcome: DirectRootOutcome.Uncertain })
                {
                    BasicCellHandler.Instance.Invalidate(cell);
                    StoredRootKeys.ForgetCell(cell);
                }
                else if (settled) BasicCellHandler.Instance.Keep(cell, inventory.View);
                else BasicCellHandler.Instance.Invalidate(cell);
                if (direct == null || direct.Outcome == DirectRootOutcome.Moved) _access.Touched(cell);
            }
        }

        return Report(mode, StorageOutcomes.ExtractedRoot(moved, units, rootWasMissing));
    }

    /// <inheritdoc />
    public StorageStatus GetAvailableStacks(KeyCounter output)
    {
        if (output == null) throw new ArgumentNullException(nameof(output));
        if (!TryMount(out var mounted, out var refused)) return refused.Status;
        mounted!.Storage.GetAvailableStacks(output);
        return StorageStatus.Done;
    }

    /// <inheritdoc />
    /// <remarks>Lists the same pages <see cref="ExtractRoot"/> accepts: pages of mounted cells that are not protected.</remarks>
    public StorageStatus GetStoredRoots(ICollection<GameItem> output)
    {
        if (output == null) throw new ArgumentNullException(nameof(output));
        if (!TryMount(out var mounted, out var refused)) return refused.Status;
        foreach (var (cell, inventory) in mounted!.Inventories)
        {
            var views = inventory.View.Pages;
            for (var index = 0; index < views.Count; index++)
            {
                if (views[index].IsProtected || CellPages.PageAt(cell, index) is not { } page ||
                    !CellPages.IsPageLinked(cell, index, page)) continue;
                foreach (var root in page.childItems)
                {
                    if (root != null && !CellPages.IsExcludedRoot(cell, root)) output.Add(root);
                }
            }
        }

        return StorageStatus.Done;
    }

    /// <inheritdoc />
    public string GetDescription() => $"digital network of {_machine.identifier}";

    private StorageResult Report(Actionable mode, StorageResult result)
    {
        if (!StorageOutcomes.ShouldRetryTransfers(mode == Actionable.Simulate, result.Units)) return result;
        try
        {
            _retryTransfers();
        }
        catch (Exception error)
        {
            // The move already happened; a failing listener must not turn it into a reported failure.
            _log($"Digital Storage: transfer retry notification failed ({error.GetType().Name}).");
        }

        return result;
    }

    private bool TryMount(out MountedNetwork? mounted, out StorageResult refused)
    {
        mounted = null;
        refused = default;
        var early = StorageOutcomes.Refuse(_thread.IsMain, SaveManager.IsDecoding, online: true);
        if (early is { } before)
        {
            refused = before;
            return false;
        }

        if (!_sameRun() || !NativeNetworkScanner.CanAccessGrid(_machine))
        {
            refused = StorageResult.None(StorageStatus.Unavailable);
            return false;
        }

        mounted = _storage.Mount(_machine);
        if (StorageOutcomes.Refuse(true, false, mounted.Network.Online) is not { } offline) return true;
        refused = offline;
        return false;
    }
}
