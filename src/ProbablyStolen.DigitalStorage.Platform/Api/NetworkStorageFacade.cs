using System;
using System.Collections.Generic;
using System.Linq;
using ProbablyStolen.DigitalStorage.Api.Config;
using ProbablyStolen.DigitalStorage.Api.Networking.Security;
using ProbablyStolen.DigitalStorage.Api.Stacks;
using ProbablyStolen.DigitalStorage.Api.Storage;
using ProbablyStolen.DigitalStorage.Client.Terminal.Presentation;
using ProbablyStolen.DigitalStorage.Common.Contracts.Transfers;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage;
using ProbablyStolen.DigitalStorage.Platform.Identity;
using ProbablyStolen.DigitalStorage.Platform.Network;
using ProbablyStolen.DigitalStorage.Platform.Storage;

namespace ProbablyStolen.DigitalStorage.Platform.Api;

/// <summary>
/// The public <see cref="IStorage"/> of one network, addressed by one of its machines. Items are stored and taken out
/// by the same <see cref="StorageService"/> operations the terminal uses; this class only checks that the call may run
/// and translates results. Page cleanup is queued when the caller's scope closes (<see cref="ExternalAccessScope"/>).
/// </summary>
internal sealed class NetworkStorageFacade : IStorage, IWholeRootExtraction, IDirectWholeRootExtraction
{
    private readonly StorageService _storage;
    private readonly GameItem _machine;
    private readonly ExternalAccessScope _access;
    private readonly ApiThread _thread;
    private readonly Action<string> _log;
    private readonly Func<bool> _sameRun;

    internal NetworkStorageFacade(StorageService storage, GameItem machine, ExternalAccessScope access, ApiThread thread,
        Action<string> log, Func<bool> sameRun)
    {
        _sameRun = sameRun ?? throw new ArgumentNullException(nameof(sameRun));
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
        if (!TryEnter(out var refused)) return refused;
        if (!StorageOutcomes.IsWholeRoot(units, root.unitCount)) return StorageResult.None(StorageStatus.Rejected);
        if (mode == Actionable.Simulate)
        {
            if (!TryMount(out _, out refused)) return refused;
            var refusal = _storage.StoreRefusals(_machine, new[] { root }, units, keepContainers: true)[0];
            return refusal == null ? new StorageResult(units, StorageStatus.Done)
                : StorageResult.None(refusal is StorageService.UnavailableKey or StorageService.RestoreUnavailableKey
                    ? StorageStatus.Unavailable : StorageStatus.Rejected);
        }

        try
        {
            var result = _storage.Store(_machine, new[] { root }, operation: null, units, keepContainers: true);
            return StorageOutcomes.Inserted(result.StoredAmount, units,
                result.Status is TerminalInsertionStatus.Offline or TerminalInsertionStatus.Failed);
        }
        catch (Exception error)
        {
            // The root can already be stored when a listener fails afterwards.
            var stored = root.unitCount == units && NativeItemMove.IsSafe(root) && CellPages.CellOfStored(root, out _) != null;
            _log($"Digital Storage: API insert {(stored ? "bookkeeping " : "")}failed ({error.GetType().Name}).");
            return StorageOutcomes.Inserted(stored ? units : 0, units, unavailable: true);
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

        var sink = new InventoryRootSink(destination, topUpStacks: true);
        long simulated = 0;
        var sourceWasEmpty = false;
        _storage.Extract(mounted!, mode, () =>
        {
            var result = mounted!.Storage.Extract(what, amount, sink, mode, source);
            simulated = result.ExtractedUnits;
            sourceWasEmpty = result.StoppedBy.Outcome == TransferOutcome.SourceEmpty;
            return result.StoppedBy;
        }, LogExtractFailure);
        if (mode == Actionable.Simulate) return StorageOutcomes.Extracted(simulated, amount, sourceWasEmpty);

        foreach (var cell in mounted!.Cells) _access.Touched(cell);
        if (sink.MovedUnits > 0) NotifyExtracted();
        return StorageOutcomes.Extracted(sink.MovedUnits, amount, sourceWasEmpty);
    }

    /// <inheritdoc />
    public StorageResult ExtractRoot(GameItem root, int units, GameGridInventory destination, Actionable mode, IActionSource source)
    {
        if (destination == null) throw new ArgumentNullException(nameof(destination));
        return MoveRoot(root, units, new InventoryRootSink(destination, topUpStacks: true), mode, source);
    }

    StorageResult IWholeRootExtraction.ExtractWholeRoot(GameItem root, GameGridInventory destination, Actionable mode,
        IActionSource source) => MoveRoot(root, root?.unitCount ?? 0, new InventoryRootSink(destination), mode, source);

    DirectRootOutcome IDirectWholeRootExtraction.ExtractWholeRoot(GameItem root, int units, GameGridInventory destination,
        SlotMarker slot, Actionable mode, IActionSource source, Func<bool, bool> stillAuthorized, Func<GameItem, bool> canMerge,
        Func<GameItem, bool> acceptPlaced, bool budgeted, Func<bool> sameContents, out Func<bool>? restored)
    {
        restored = null;
        if (!_thread.IsMain || mode != Actionable.Modulate || root.unitCount != units || units <= 0)
            return DirectRootOutcome.Refused;
        var sink = new DirectWholeRootSink(root, units, destination, slot, stillAuthorized, canMerge, acceptPlaced, budgeted, sameContents);
        restored = sink.Restored;
        var result = MoveRoot(root, units, sink, mode, source);
        if (result.Status == StorageStatus.Done && result.Units == units && sink.Outcome == DirectRootOutcome.Moved)
            return DirectRootOutcome.Moved;
        return sink.Outcome == DirectRootOutcome.Refused && result.Units == 0
            ? DirectRootOutcome.Refused : DirectRootOutcome.Uncertain;
    }

    private StorageResult MoveRoot(GameItem root, int units, IRootSink sink, Actionable mode, IActionSource source)
    {
        if (root == null) throw new ArgumentNullException(nameof(root));
        if (source == null) throw new ArgumentNullException(nameof(source));
        if (!StorageOutcomes.IsWholeRoot(units, root.unitCount)) return StorageResult.None(StorageStatus.Rejected);
        if (!TryMount(out var mounted, out var refused)) return refused;

        var cell = CellPages.CellOfStored(root, out var page);
        if (cell == null) return StorageResult.None(StorageStatus.NotStored);
        var inventory = mounted!.InventoryOf(cell);
        if (inventory == null)
        {
            // A cell this network skipped because it cannot be read is unavailable; any other cell is elsewhere.
            return StorageResult.None(CellHealth.Get(cell).IsMountable ? StorageStatus.NotStored : StorageStatus.Unavailable);
        }

        var (x, y) = (root.modifiedShape.minX, root.modifiedShape.minY);
        if (page < 0 || page >= inventory.View.Pages.Count || inventory.View.Pages[page] is not { IsProtected: false } view ||
            (RecordedType(view, x, y) ?? StorageService.Identify(root)) is not { } key)
            return StorageResult.None(StorageStatus.NotStored);
        if (sink is DirectWholeRootSink direct) BindSource(direct, root, cell, page);

        long moved = 0;
        var rootWasMissing = false;
        _storage.Extract(mounted, mode, () =>
        {
            var result = inventory.ExtractRoot(key, page, x, y, sink, mode, source);
            moved = result.ExtractedUnits;
            rootWasMissing = result.StoppedBy.Outcome == TransferOutcome.SourceEmpty;
            return result.StoppedBy;
        }, LogExtractFailure);

        if (mode == Actionable.Modulate && moved > 0)
        {
            _access.Touched(cell);
            NotifyExtracted();
        }
        return StorageOutcomes.ExtractedRoot(moved, units, rootWasMissing);
    }

    // The slot's recorded type selects the root, as for the terminal; the transfer confirms it against the root itself.
    private static ItemKey? RecordedType(PageView page, int x, int y) =>
        page.Kind == PageKind.Strip ? page.KeyAt(StripLayout.SlotIndexAt(page.Geometry, x, y)) : null;

    private void BindSource(DirectWholeRootSink sink, GameItem root, GameItem cell, int page)
    {
        if (root.parentInventory is not GameGridInventory sourcePage || StorageService.Identify(root, out var failure) is not { } key) return;
        var sourceBay = cell.parentInventory;
        bool PageLinked() => CellPages.IsPageLinked(cell, page, sourcePage);
        sink.BindSource(key, failure == NativeItemIdentityFailure.None, PageLinked,
            () => ReferenceEquals(cell.parentInventory, sourceBay) && PageLinked() && GeneralHelper.IsItemEffectivelyOwned(cell) &&
                TryMount(out var live, out _) && live!.InventoryOf(cell) is { } inventory &&
                page < inventory.View.Pages.Count && !inventory.View.Pages[page].IsProtected);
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

    private void LogExtractFailure(Exception error) =>
        _log($"Digital Storage: API extract failed ({error.GetType().Name}: {error.Message}).");

    private void NotifyExtracted()
    {
        try
        {
            _storage.NotifyExtracted();
        }
        catch (Exception error)
        {
            // The move already happened; a failing listener must not turn it into a reported failure.
            _log($"Digital Storage: extraction notice failed ({error.GetType().Name}).");
        }
    }

    private bool TryEnter(out StorageResult refused)
    {
        refused = StorageOutcomes.Refuse(_thread.IsMain, SaveManager.IsDecoding,
            online: _thread.IsMain && _sameRun() && NativeNetworkScanner.CanAccessGrid(_machine)) ?? default;
        return refused.Status == StorageStatus.Done;
    }

    private bool TryMount(out MountedNetwork? mounted, out StorageResult refused)
    {
        mounted = null;
        if (!TryEnter(out refused)) return false;
        mounted = _storage.Mount(_machine);
        if (StorageOutcomes.Refuse(true, false, mounted.Network.Online) is not { } offline) return true;
        refused = offline;
        return false;
    }
}
