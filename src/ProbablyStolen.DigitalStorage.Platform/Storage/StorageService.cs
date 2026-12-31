using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using ProbablyStolen.DigitalStorage.Api.Config;
using ProbablyStolen.DigitalStorage.Api.Networking.Security;
using ProbablyStolen.DigitalStorage.Api.Stacks;
using ProbablyStolen.DigitalStorage.Client.Terminal.Features.ExtractDestination;
using ProbablyStolen.DigitalStorage.Client.Terminal.Presentation;
using ProbablyStolen.DigitalStorage.Client.Terminal.Search;
using ProbablyStolen.DigitalStorage.Common.Application.Queries;
using ProbablyStolen.DigitalStorage.Common.Application.Storage;
using ProbablyStolen.DigitalStorage.Common.Application.Transfers;
using ProbablyStolen.DigitalStorage.Common.Contracts.Storage;
using ProbablyStolen.DigitalStorage.Common.Contracts.Transfers;
using ProbablyStolen.DigitalStorage.Common.Diagnostics;
using ProbablyStolen.DigitalStorage.Common.Domain.Items;
using ProbablyStolen.DigitalStorage.Common.Domain.Network;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage;
using ProbablyStolen.DigitalStorage.Platform.Diagnostics;
using ProbablyStolen.DigitalStorage.Platform.Events;
using ProbablyStolen.DigitalStorage.Platform.Identity;
using ProbablyStolen.DigitalStorage.Platform.Integration;
using ProbablyStolen.DigitalStorage.Platform.Network;

namespace ProbablyStolen.DigitalStorage.Platform.Storage;

/// <summary>
/// Terminal store, extract and read operations over the cells of one live network. Every call scans the network
/// again and mounts each cell over its loaded contents (<see cref="BasicCellHandler"/>); items only move through
/// <see cref="CellPages"/>. An operation that ends with every move accounted for keeps the contents its views ended
/// with; any other ending drops them so the next use loads the cells again.
/// </summary>
internal sealed partial class StorageService
{
    internal const string UnavailableKey = "terminal_storage_unavailable";
    internal const string RestoreUnavailableKey = "storage_restore_unavailable";
    private readonly NativeNetworkScanner _scanner;
    private readonly Func<NativeGridSnapshot, Grid, bool> _isPowered;
    private readonly CellDiagnostics _diagnostics;
    private readonly Action<string> _nativeLog;
    private readonly StoredItemEvents? _storedItems;
    private const string NoSpaceKey = "terminal_storage_reject_no_space";
    private static readonly IActionSource Player = new PlayerSource("player");
    private readonly List<ITerminalEntrySource> _entrySources = new();
    private readonly HashSet<GameItem> _pageCleanup = new(ReferenceEquality<GameItem>.Instance);
    // Set when a move ended without being accounted for: a failed native move or an exception during an operation.
    private bool _contentsUncertain;
    // Name, picture and search text per type. They follow from the stored state, which the key encodes, and from the
    // language; only the amounts change between reads.
    private Dictionary<ItemKey, TerminalEntry> _entryTexts = new();
    private long _entryTextRevision;
    private bool? _restoreApplied;

    internal StorageService(NativeNetworkScanner scanner, Func<NativeGridSnapshot, Grid, bool> isPowered,
        Action<string> nativeLog, CellDiagnostics diagnostics, InventoryPolicies? inventoryPolicies = null,
        StoredItemEvents? storedItems = null)
    {
        _nativeLog = nativeLog;
        _storedItems = storedItems;
        InventoryPolicies = inventoryPolicies ?? new InventoryPolicies();
        _scanner = scanner ?? throw new ArgumentNullException(nameof(scanner));
        _isPowered = isPowered ?? throw new ArgumentNullException(nameof(isPowered));
        _diagnostics = diagnostics ?? throw new ArgumentNullException(nameof(diagnostics));
    }

    private static readonly ConditionalWeakTable<GameItem, ItemKey> FallbackKeys = new();
    private static readonly Dictionary<string, ItemKey> UnverifiedKeys = new(StringComparer.Ordinal);
    private static readonly Dictionary<ItemKey, FallbackReason> FallbackReasons = new();
    // Identify has no log, so each item ID and reason seen for the first time waits here for the next network read.
    private static readonly HashSet<(string, FallbackReason, bool)> SeenFallbacks = new();
    private static readonly List<(string ItemId, FallbackReason Reason, bool Unverified)> UnreportedFallbacks = new();
    private static volatile bool _mergeUnreadable;

    internal InventoryPolicies InventoryPolicies { get; }

    /// <summary>Raised after a confirmed store. Listeners may only queue work for its mounted component.</summary>
    internal event Action<NativeGridSnapshot, Grid>? Stored;

    internal event Action? InventorySourceTransferred;

    /// <summary>
    /// Raised after an extraction moved items out of the network, freeing room that refused stores may now use.
    /// Handlers must not store or extract during the call.
    /// </summary>
    internal event Action? Extracted;
    private readonly HashSet<ItemKey> _anomalyChecked = new();
    private readonly HashSet<(string, string, string)> _reportedAnomalies = new();
    private static long _nextFallback;

    /// <summary>
    /// Sets whether unreadable items with the same identifier share one key. Called when a game loads, before its items
    /// are read: the cells of a game keep the keys they were loaded with, so a change mid-game would no longer match
    /// them and would only take effect at the next load anyway.
    /// </summary>
    internal static void SetMergeUnreadable(bool merge) => _mergeUnreadable = merge;

    /// <summary>
    /// Gets an item's type. Items whose full state cannot be read get a fallback key: by default one shared by every
    /// unreadable item with the same identifier, or, with merging turned off, one unique to that item for this session.
    /// Either way they can still be stored, never equal a key read in full, and match partitions by identifier only.
    /// </summary>
    internal static ItemKey? Identify(GameItem item) => Identify(item, out _);

    /// <summary>Gets an item's type and, for a fallback key, why its state could not be read.</summary>
    internal static ItemKey? Identify(GameItem item, out NativeItemIdentityFailure failure)
    {
        failure = NativeItemIdentityFailure.None;
        if (item == null || string.IsNullOrWhiteSpace(item.identifier))
        {
            return null;
        }

        var mark = TransferProfile.Mark();
        var result = NativeItemIdentityReader.Read(item);
        TransferProfile.Add(TransferPart.Identify, mark);
        if (result.Status == NativeItemIdentityReadStatus.Success)
        {
            return result.Identity;
        }

        failure = result.Failure;
        var reason = new FallbackReason(result.Failure, result.Rule, result.At);
        var identifier = item.identifier;
        var unverified = _mergeUnreadable && !string.IsNullOrWhiteSpace(identifier);
        if (SeenFallbacks.Add((identifier ?? "", reason, unverified)))
            UnreportedFallbacks.Add((identifier ?? "", reason, unverified));
        if (unverified)
        {
            if (!UnverifiedKeys.TryGetValue(identifier!, out var shared))
            {
                shared = FallbackItemKey.CreateUnverified(identifier!);
                UnverifiedKeys.Add(identifier!, shared);
                FallbackReasons[shared] = reason;
            }

            return shared;
        }

        return FallbackKeys.GetValue(item, unread =>
        {
            var key = FallbackItemKey.Create(unread.identifier, Interlocked.Increment(ref _nextFallback).ToString(CultureInfo.InvariantCulture));
            FallbackReasons[key] = reason;
            return key;
        });
    }

    /// <summary>Gets why a fallback key's item could not be read, or false for a key that was read normally.</summary>
    internal static bool TryGetFallbackReason(ItemKey key, out FallbackReason reason) =>
        FallbackReasons.TryGetValue(key, out reason);

    private TerminalEntry ReadEntryText(ItemKey key, GameItem sample)
    {
        ReportFallbacks();
        ReportAnomalies(key, sample.identifier);
        return Entry(key, 0, 0, sample);
    }

    // Items merged by identifier are a warning: one entry may then hold items whose states differ.
    private void ReportFallbacks()
    {
        if (UnreportedFallbacks.Count == 0) return;
        foreach (var (itemId, reason, unverified) in UnreportedFallbacks)
        {
            var level = unverified ? LogVerbosity.Warning : LogVerbosity.Info;
            if (!_diagnostics.IsEnabled(level)) continue;
            _diagnostics.Write(level, "identity_fallback", unverified
                    ? "Item identity could not be read; it is merged with other unreadable items of the same ID."
                    : "Stored item identity uses a fallback.",
                () => FallbackFields(itemId, reason, unverified));
        }

        UnreportedFallbacks.Clear();
    }

    private static LogField[] FallbackFields(string itemId, FallbackReason reason, bool unverified)
    {
        var fields = new List<LogField> { LogField.Of("item_id", itemId), LogField.Of("reason", reason.Failure.ToString()) };
        if (reason.Rule != null) fields.Add(LogField.Of("rule", reason.Rule));
        if (reason.At != null) fields.Add(LogField.Of("at", reason.At));
        if (unverified) fields.Add(LogField.Of("merged", true));
        return fields.ToArray();
    }

    // Values other mods wrote that the game would not, such as NaN or a lone surrogate, are kept in the type as they
    // are; each is reported once per item and place. A stored type is checked once while it stays stored.
    private void ReportAnomalies(ItemKey key, string itemId)
    {
        if (!key.IsCanonical || !_diagnostics.IsEnabled(LogVerbosity.Warning) || !_anomalyChecked.Add(key)) return;
        foreach (var (rule, at) in NativeItemIdentityReader.FindAnomalies(key))
        {
            if (!_reportedAnomalies.Add((itemId, rule, at))) continue;
            _diagnostics.Write(LogVerbosity.Warning, "identity_anomaly",
                "Stored item holds a value the game would not write; it is kept as it is.",
                () => new[] { LogField.Of("item_id", itemId), LogField.Of("rule", rule), LogField.Of("at", at) });
        }
    }

    /// <summary>Drops the kept entry texts, so the next read builds them again in the current language.</summary>
    internal void ForgetEntryTexts()
    {
        _entryTextRevision++;
        _entryTexts = new Dictionary<ItemKey, TerminalEntry>();
    }

    // Only storage page grids have insertion locked by this mod (CellPages.AddPage).
    private static bool IsStoredIn(GameItem item, IReadOnlyList<GameItem> cells) =>
        !(item is GameItemElement element && element.IsDestroyed()) && item.parentInventory is GameGridInventory page &&
        page.childItems.Contains(item) && cells.Any(cell => CellPages.Pages(cell).Contains(page));

    /// <summary>Mounts usable cells in the terminal's network.</summary>
    internal MountedNetwork GetInventory(GameItem terminal) => Mount(terminal);

    /// <summary>Mounts usable cells in a network for the public API.</summary>
    internal MountedNetwork Mount(GameItem machine) => Mount(Connect(machine), operation: null);

    /// <summary>Reads the units of every key in a machine's network, or null when the network is offline.</summary>
    internal KeyCounter? ReadStock(GameItem machine)
    {
        var mounted = Mount(machine);
        if (!mounted.Network.Online) return null;
        var counter = new KeyCounter();
        try { mounted.Storage.GetAvailableStacks(counter); }
        finally { Settle(mounted.Inventories); }
        return counter;
    }

    private MountedNetwork Mount(Network network, TransferOperation? operation)
    {
        ReportFallbacks();
        var storage = new NetworkStorage();
        var inventories = new List<(GameItem, BasicCellInventory)>();
        var handlers = new Dictionary<IRootStorage, BasicCellInventory>();
        // A native callback can reenter through another storage entry point before a draft's source debit.
        if (_sourceTransferActive)
            return new MountedNetwork(new Network(network.Anchor, network.Revision, network.Snapshot, network.Grid,
                GridStorageStatus.StorageUnavailable, true, Array.Empty<GameItem>()), storage, inventories, handlers);
        if (!network.Online) return new MountedNetwork(network, storage, inventories, handlers);

        var drives = new List<(GameItem? Drive, List<IRootStorage> Inventories, List<IFluidStorage> Fluids)>();
        foreach (var cell in network.Cells)
        {
            var bay = cell.parentInventory;
            bool StillMounted() => ReferenceEquals(cell.parentInventory, bay) && NativeCellResolver.IsInDriveBay(cell) &&
                NativeNetworkScanner.CanAccessGrid(network.Anchor) &&
                (_scanner.TopologyRevision == network.Revision || Connect(network.Anchor).Cells.Contains(cell));
            Action<ItemStored>? notify = _storedItems == null ? null : _storedItems.Queue;
            var opened = StorageCells.GetCellInventory(cell, new CellMountContext(_diagnostics, operation, StillMounted, notify));
            if (opened == null) continue;
            var drive = bay?.GetParentItem();
            if (drives.Count == 0 || !ReferenceEquals(drives[drives.Count - 1].Drive, drive))
                drives.Add((drive, new List<IRootStorage>(), new List<IFluidStorage>()));
            if (opened is IFluidStorage fluid)
            {
                drives[drives.Count - 1].Fluids.Add(fluid);
                continue;
            }
            if (opened is not BasicCellInventory inventory) continue;
            var readOnly = inventory.View.WriteState == CellWriteState.ExtractOnly;
            var handler = new InventoryHandler(inventory, inventory.View.Partition, allowInsertion: !readOnly);
            drives[drives.Count - 1].Inventories.Add(handler);
            handlers.Add(handler, inventory);
            inventories.Add((cell, inventory));
        }

        foreach (var (drive, opened, fluids) in drives)
        {
            if (drive != null) new DriveHost(drive, opened, fluids).MountInventories(storage);
            // A cell caught without a drive, as while a save loads, keeps the default priority like an untagged drive.
            else
            {
                foreach (var handler in opened) storage.Mount(handler, IStorageMounts.DefaultPriority);
                foreach (var fluid in fluids) storage.Mount(fluid, IStorageMounts.DefaultPriority);
            }
        }
        return new MountedNetwork(network, storage, inventories, handlers);
    }

    /// <summary>
    /// Ends an operation on mounted cells. When every move was accounted for, the cells keep the contents their views
    /// ended with; otherwise their contents are dropped and loaded again on next use. Call before removing empty
    /// pages, after which the views are no longer current.
    /// </summary>
    internal void Settle(MountedNetwork mounted)
    {
        Settle(mounted.Inventories);
        _contentsUncertain = false;
    }

    private void Settle(IEnumerable<(GameItem Cell, BasicCellInventory Inventory)> inventories)
    {
        foreach (var (cell, inventory) in inventories)
        {
            // Contents dropped during the operation may have been loaded again while an item was between two places.
            if (_contentsUncertain || !BasicCellHandler.Instance.IsCurrent(cell, inventory.View))
                BasicCellHandler.Instance.Invalidate(cell);
            else BasicCellHandler.Instance.Keep(cell, inventory.View);
        }
    }

    // A cell dropped during the operation, such as one whose items native callbacks moved.
    private static bool HasStaleView(IEnumerable<(GameItem Cell, BasicCellInventory Inventory)> inventories) =>
        inventories.Any(pair => !BasicCellHandler.Instance.IsCurrent(pair.Cell, pair.Inventory.View));

    internal BasicCellInventory? ReadCell(GameItem cell) =>
        BasicCellHandler.Instance.GetItemInventory(cell, new CellMountContext(_diagnostics));

    /// <summary>
    /// Mounts the drives of a grid the IO Port already captured and reads its input cells the same way, so one
    /// <see cref="Settle(MountedNetwork, IReadOnlyList{ValueTuple{GameItem, BasicCellInventory}})"/> keeps or drops
    /// every touched cell's contents.
    /// </summary>
    internal MountedNetwork MountCaptured(GameItem machine, NativeGridSnapshot snapshot, Grid grid, IReadOnlyList<GameItem> localCells,
        out IReadOnlyList<(GameItem Cell, BasicCellInventory Inventory)> local)
    {
        if (_sourceTransferActive)
        {
            local = Array.Empty<(GameItem, BasicCellInventory)>();
            return Mount(Connect(machine, snapshot, grid), operation: null);
        }
        _contentsUncertain = false;
        var mounted = Mount(Connect(machine, snapshot, grid), operation: null);
        var read = new List<(GameItem, BasicCellInventory)>(localCells.Count);
        foreach (var cell in localCells)
            if (BasicCellHandler.Instance.GetItemInventory(cell, new CellMountContext(_diagnostics)) is { } inventory)
                read.Add((cell, inventory));
        local = read;
        return mounted;
    }

    /// <summary>
    /// Keeps the contents of the cells an IO Port step changed, so its views stay valid into the next frame. Returns
    /// false, after dropping those cells' contents, when a move of the step was not accounted for; the caller then
    /// stops using its views. Either way the next step starts with no recorded uncertainty.
    /// </summary>
    internal bool Checkpoint(IEnumerable<(GameItem Cell, BasicCellInventory Inventory)> touched)
    {
        var inventories = touched.ToArray();
        var certain = !_contentsUncertain && !HasStaleView(inventories);
        Settle(inventories);
        _contentsUncertain = false;
        return certain;
    }

    /// <summary>Settles the mounted drives and the IO Port's own input cells together.</summary>
    internal void Settle(MountedNetwork mounted, IReadOnlyList<(GameItem Cell, BasicCellInventory Inventory)> local)
    {
        Settle(local);
        Settle(mounted);
    }

    /// <summary>
    /// Removes a cell's empty pages now, for work that is over, such as an IO Port job.
    /// </summary>
    internal void RemoveEmptyPages(GameItem cell) => CellPages.RemoveEmptyPages(cell, _diagnostics);

    /// <summary>
    /// Leaves a cell's empty pages to the next night. Until then they take new items of their size, so taking the last
    /// item of a page and storing it again rebuilds nothing.
    /// </summary>
    internal void QueuePageCleanup(GameItem cell) => _pageCleanup.Add(cell);

    /// <summary>
    /// Removes empty pages from the queued cells that gathered enough of them. Runs when a night ends, where the wait is
    /// not noticed.
    /// </summary>
    internal void CleanUpPages()
    {
        if (_pageCleanup.Count == 0 || SaveManager.IsDecoding) return;
        var cells = _pageCleanup.ToArray();
        _pageCleanup.Clear();
        foreach (var cell in cells)
            if (cell is not GameItemElement element || !element.IsDestroyed())
                CellPages.RemoveEmptyPages(cell, _diagnostics, onlyWhenDue: true);
    }

    /// <summary>Forgets the cells of the previous game.</summary>
    internal void DiscardPageCleanup() => _pageCleanup.Clear();

    // All cells, so empty pages from an earlier save count as well.
    private void QueueMountedPages(MountedNetwork mounted)
    {
        foreach (var cell in mounted.Cells) QueuePageCleanup(cell);
    }

    /// <summary>Records that a move ended without being accounted for, so the operation's cells are read again.</summary>
    internal void MarkUncertain() => _contentsUncertain = true;

    /// <summary>Stores each item independently in selection order; stored items are never rolled back.</summary>
    internal TerminalInsertionResult Store(GameItem terminal, IReadOnlyList<GameItem> items, TransferOperation? operation,
        int? amount = null, IReadOnlyDictionary<GameItem, ImportRequest>? imports = null, bool keepContainers = false)
    {
        if (_sourceTransferActive) return TerminalInsertionResult.Create(TerminalInsertionStatus.Rejected, 0, SourceLockedKey);
        if (SaveManager.IsDecoding) return TerminalInsertionResult.Create(TerminalInsertionStatus.Offline, 0, RestoreUnavailableKey);
        var run = InventoryPolicies.Run;
        var sourceRevision = InventoryPolicies.Revision;
        InventoryPolicies.Match? singleMatch = null;
        if (amount.HasValue && items.Count == 1 && items[0] is { } single)
        {
            singleMatch = InventoryPolicies.Inspect(single, automated: false, keepContainers);
            if (!singleMatch.Value.Claimed && amount < single.unitCount)
            {
                if (operation == null)
                    _nativeLog($"Digital Storage: store rejected item={single.identifier} units={single.unitCount} dragged={amount} reason=PartialStack");
                return TerminalInsertionResult.Create(TerminalInsertionStatus.Rejected, 0, WholeStackOnlyKey);
            }
        }
        if (!IsRestoreApplied())
        {
            return TerminalInsertionResult.Create(TerminalInsertionStatus.Offline, 0, RestoreUnavailableKey);
        }

        var mounted = Mount(Connect(terminal), operation);
        if (!mounted.Network.Online)
        {
            return TerminalInsertionResult.Create(TerminalInsertionStatus.Offline, 0, UnavailableKey);
        }

        _contentsUncertain = false;
        long stored = 0;
        var storedOnMount = false;
        var sourceTransferred = false;
        var candidates = 0;
        string? firstRejection = null;
        try
        {
            foreach (var item in items.Where(item => item != null).Distinct())
            {
                if (!SameRun(run)) return TerminalInsertionResult.Create(TerminalInsertionStatus.Failed, stored, SourceFailedKey);
                candidates++;
                var request = imports == null
                    ? new ImportRequest(amount, singleMatch ?? InventoryPolicies.Inspect(item, automated: false, keepContainers),
                        keepContainer: keepContainers)
                    : imports[item];
                if (_contentsUncertain || HasStaleView(mounted.Inventories) || mounted.Network.Revision != _scanner.TopologyRevision)
                {
                    var previous = mounted;
                    var notify = storedOnMount;
                    storedOnMount = false;
                    SettleStore(previous, notify);
                    mounted = Mount(Connect(terminal), operation);
                }

                if (!SameRun(run) || imports == null && sourceRevision != InventoryPolicies.Revision)
                    return TerminalInsertionResult.Create(TerminalInsertionStatus.Failed, stored, SourceFailedKey);
                var result = StoreInput(mounted, item, request, imports != null, operation);
                stored += result.Units;
                storedOnMount |= result.Units > 0;
                sourceTransferred |= result.Units > 0 && request.Match.Claimed;
                if (result.Stopped)
                    return TerminalInsertionResult.Create(TerminalInsertionStatus.Failed, stored, result.Refusal ?? UnavailableKey);
                if (result.Refusal is { } rejection)
                {
                    firstRejection ??= rejection;
                    if (operation == null)
                        _nativeLog($"Digital Storage: store rejected item={item.identifier} units={item.unitCount} " +
                            $"size={CellPages.SizeOf(item)} reason={rejection}");
                }
            }
        }
        finally
        {
            if (SameRun(run))
            {
                try { SettleStore(mounted, storedOnMount); }
                finally { if (sourceTransferred && SameRun(run)) InventorySourceTransferred?.Invoke(); }
            }
            else _contentsUncertain = false;
        }

        if (!SameRun(run)) return TerminalInsertionResult.Create(TerminalInsertionStatus.Failed, stored, SourceFailedKey);
        if (candidates == 0)
        {
            return TerminalInsertionResult.Create(TerminalInsertionStatus.NoItems, 0, "terminal_storage_capacity_rejected");
        }

        if (stored == 0)
        {
            return TerminalInsertionResult.Create(TerminalInsertionStatus.Rejected, 0, firstRejection ?? NoSpaceKey);
        }

        // Partly stored batches report the stored amount and the first reason the rest stayed behind.
        return TerminalInsertionResult.Create(TerminalInsertionStatus.Success, stored,
            firstRejection == null ? "terminal_storage_inserted" : PartlyStoredKey);
    }

    /// <summary>Offers a native overflow remainder to the live network.</summary>
    internal OverflowOutcome StoreOverflow(GameItem bus, DetachedOverflowRoot root)
    {
        if (root.Observe() != OverflowOutcome.PendingFallback) return OverflowOutcome.StoppedUnsafe;
        if (InventoryPolicies.IsContainer(root.Item) || InventoryPolicies.IsFailedContainer(root.Item)) return root.Observe();
        if (!IsRestoreApplied() || root.Key == null) return root.Observe();
        var mounted = Mount(bus);
        if (!mounted.Network.Online || AdmissionRefusal(mounted.Network, root.Item) != null) return root.Observe();
        try
        {
            mounted.Storage.Insert(root, Actionable.Modulate, Player);
        }
        catch (Exception error)
        {
            root.Record(error);
            _contentsUncertain = true;
        }

        var outcome = root.Observe();
        if (root.Error != null || outcome == OverflowOutcome.StoppedUnsafe) _contentsUncertain = true;
        try { SettleStore(mounted, outcome == OverflowOutcome.Stored); }
        catch (Exception error) { root.Record(error); }
        return outcome;
    }

    /// <summary>
    /// Gets, for each item, why it could not be stored right now as a text key, or null; nothing moves. Each item is
    /// checked alone against the current contents. The network is mounted once for the whole list, and not at all
    /// when every item is refused before storage is asked.
    /// </summary>
    internal string?[] StoreRefusals(GameItem terminal, IReadOnlyList<GameItem> items, int? amount = null,
        bool checkCapacity = true, bool keepContainers = false)
    {
        var network = Connect(terminal);
        var refusals = new string?[items.Count];
        var matches = new InventoryPolicies.Match[items.Count];
        var pending = false;
        for (var index = 0; index < items.Count; index++)
        {
            var item = items[index];
            refusals[index] = AdmissionRefusal(network, item);
            if (refusals[index] != null) continue;
            matches[index] = InventoryPolicies.Inspect(item, automated: false, keepContainers);
            refusals[index] = IsRestoreApplied() ? InputRefusal(item, matches[index], amount) : RestoreUnavailableKey;
            if (refusals[index] == null && checkCapacity && !matches[index].Claimed && !NetworkStoreAdmission.CanRemoveWhole(item))
                refusals[index] = NetworkStoreAdmission.LockedSourceKey;
            if (refusals[index] == null && !network.Online) refusals[index] = UnavailableKey;
            pending |= refusals[index] == null;
        }

        if (!pending || !checkCapacity) return refusals;
        var mounted = Mount(network, operation: null);
        for (var index = 0; index < items.Count; index++)
        {
            if (refusals[index] != null) continue;
            refusals[index] = mounted.Network.Online ? PreviewInput(mounted, items[index], matches[index]) : UnavailableKey;
        }

        return refusals;
    }

    /// <summary>
    /// Extracts up to <paramref name="pieces"/> whole items of one type. The chosen <paramref name="preference"/> sets
    /// which inventory is tried first for each item. An item that neither inventory can fit stays in storage.
    /// </summary>
    internal TerminalExtractionResult ExtractPieces(GameItem terminal, ItemKey key, long pieces, ExtractionPreference preference,
        TransferOperation operation)
    {
        if (pieces <= 0)
        {
            return TerminalExtractionResult.Create(TerminalExtractionStatus.InvalidAmount, pieces, 0,
                "terminal_storage_invalid_amount");
        }

        var mounted = GetInventory(terminal);
        if (!mounted.Network.Online)
        {
            return TerminalExtractionResult.Create(TerminalExtractionStatus.Offline, pieces, 0, UnavailableKey);
        }

        var available = new KeyCounter();
        mounted.Storage.GetAvailablePieces(available);
        if (available.Get(key) == 0)
        {
            return TerminalExtractionResult.Create(TerminalExtractionStatus.NoItems, pieces, 0, "terminal_storage_no_items");
        }

        // Extraction starts at the lowest priority, so drives with higher priority keep their items longest.
        var destination = new PieceLimitSink(ClickDestinations(preference, operation), pieces);
        var completed = Extract(mounted, Actionable.Modulate,
            () => mounted.Storage.Extract(key, long.MaxValue, destination, Actionable.Modulate, Player).StoppedBy, operation.Record);
        QueueMountedPages(mounted);

        var moved = destination.Accepted;
        if (moved > 0) NotifyExtracted();
        if (!completed)
            return TerminalExtractionResult.Create(TerminalExtractionStatus.Failed, pieces, moved, UnavailableKey);
        if (moved == 0)
        {
            return TerminalExtractionResult.Create(TerminalExtractionStatus.TargetRejected, pieces, 0,
                "terminal_storage_target_rejected");
        }

        return TerminalExtractionResult.Create(
            moved >= pieces ? TerminalExtractionStatus.Success : TerminalExtractionStatus.Partial,
            pieces, moved, "terminal_storage_extracted");
    }

    /// <summary>
    /// Uses the back counter only in the player's shop. Elsewhere the game can reuse that inventory for another
    /// trader's counter and clear it when the player leaves.
    /// </summary>
    private static IRootSink ClickDestinations(ExtractionPreference preference, TransferOperation operation)
    {
        var store = EmporiumEntry.Instance;
        var sinks = new List<IRootSink>();
        foreach (var destination in ExtractionOrder.For(preference))
        {
            if (destination == ExtractionDestination.Warehouse)
                sinks.Add(new InventoryRootSink(store.invElement, operation: operation));
            else if (MapUIManager.Instance == null || !MapUIManager.Instance.IsOutside)
                sinks.Add(new InventoryRootSink(store.backInvinvElement, operation: operation));
        }

        return new FallbackRootSink(sinks);
    }

    /// <summary>Moves a display-ordered batch of whole roots into the resolved destination.</summary>
    internal TerminalExtractionResult ExtractBatchTo(GameItem terminal, TerminalDragBatch batch,
        InventoryDropTarget target, TransferOperation operation)
    {
        if (batch == null) throw new ArgumentNullException(nameof(batch));
        if (target == null) throw new ArgumentNullException(nameof(target));
        var requested = batch.RequestedPieces;
        if (requested <= 0 || batch.Steps.Count == 0)
            return TerminalExtractionResult.Create(TerminalExtractionStatus.InvalidAmount, requested, 0,
                "terminal_storage_invalid_amount");

        var mounted = GetInventory(terminal);
        if (!mounted.Network.Online)
            return TerminalExtractionResult.Create(TerminalExtractionStatus.Offline, requested, 0, UnavailableKey);

        var sink = new InventoryRootSink(target.Inventory,
            pointPlacement: target.ForSinglePlacement(requested), useNativeDragSearch: true,
            containerTarget: target.HoveredItem, itemInventories: target.ItemInventories, operation: operation);
        long moved = 0;
        var status = TerminalExtractionStatus.Success;
        var completed = Extract(mounted, Actionable.Modulate, () =>
        {
            foreach (var step in batch.Steps)
            {
                var limited = new PieceLimitSink(sink, step.Pieces);
                ExtractResult result;
                try
                {
                    result = mounted.Storage.Extract(step.Key, long.MaxValue, limited, Actionable.Modulate, Player);
                }
                finally
                {
                    moved += limited.Accepted;
                }

                // RequestFilled is the limiter's normal stop, not a destination refusal.
                if (limited.Accepted == step.Pieces &&
                    (result.StoppedBy.Outcome == TransferOutcome.SourceEmpty ||
                     result.StoppedBy.Rejection == StoreRejection.RequestFilled))
                    continue;

                status = result.StoppedBy.Outcome == TransferOutcome.SourceEmpty
                    ? TerminalExtractionStatus.NoItems
                    : result.StoppedBy.Outcome == TransferOutcome.Rejected
                        ? TerminalExtractionStatus.TargetRejected
                        : TerminalExtractionStatus.Failed;
                return result.StoppedBy;
            }
            return TransferStep.Moved;
        }, operation.Record);
        if (!completed) status = TerminalExtractionStatus.Failed;
        QueueMountedPages(mounted);

        // Earlier successful roots can remain moved, but unknown ownership or an unexpected
        // recovery failure must stay Failed rather than looking like an ordinary partial transfer.
        if (status != TerminalExtractionStatus.Failed && moved > 0 && moved < requested)
            status = TerminalExtractionStatus.Partial;
        else if (status == TerminalExtractionStatus.Success && moved == 0)
            status = TerminalExtractionStatus.NoItems;
        var message = status switch
        {
            TerminalExtractionStatus.Success or TerminalExtractionStatus.Partial => "terminal_storage_extracted",
            TerminalExtractionStatus.NoItems => "terminal_storage_no_items",
            TerminalExtractionStatus.TargetRejected => "terminal_storage_target_rejected",
            _ => UnavailableKey
        };
        if (moved > 0) NotifyExtracted();
        return TerminalExtractionResult.Create(status, requested, moved, message);
    }

    /// <summary>
    /// Takes roots out of a mounted network and ends the operation; the terminal and the public API both extract
    /// through it. The cells keep their contents unless a move was not accounted for. The caller then queues the cells
    /// for page cleanup and, when items left, calls <see cref="NotifyExtracted"/>.
    /// </summary>
    /// <param name="mounted">The mounted network.</param>
    /// <param name="mode">Whether items move.</param>
    /// <param name="move">Moves the roots and returns the step that stopped it.</param>
    /// <param name="failed">Receives the exception that ended the move, if any.</param>
    /// <returns>False when the move ended in an exception or left a root without a confirmed owner.</returns>
    internal bool Extract(MountedNetwork mounted, Actionable mode, Func<TransferStep> move, Action<Exception> failed)
    {
        _contentsUncertain = false;
        try
        {
            if (move().Outcome != TransferOutcome.Unowned) return true;
            _contentsUncertain = true;
        }
        catch (Exception error)
        {
            MarkExtractFailure(error);
            failed(error);
        }
        finally
        {
            if (mode == Actionable.Modulate) Settle(mounted);
            else _contentsUncertain = false;
        }
        return false;
    }

    /// <summary>Tells logistics that items left storage, so refused stores can use the room.</summary>
    internal void NotifyExtracted() => Extracted?.Invoke();

    // A root that changed while stored stops the extraction before it moves, with its record already corrected.
    private void MarkExtractFailure(Exception error)
    {
        if (error is not RootTransferNotStartedException { IsStoredRootChange: true }) _contentsUncertain = true;
    }

    private void SettleStore(MountedNetwork mounted, bool stored)
    {
        try { Settle(mounted); }
        finally
        {
            if (stored) Stored?.Invoke(mounted.Network.Snapshot, mounted.Network.Grid);
        }
    }

    private string? AdmissionRefusal(Network network, GameItem item)
    {
        if (network.Revision != _scanner.TopologyRevision) network = Connect(network.Anchor);
        return NetworkStoreAdmission.Refusal(item, network.Snapshot, network.Grid);
    }

    internal string?[] CheckStoreAdmission(GameItem machine, IReadOnlyList<GameItem> items)
    {
        var snapshot = _scanner.Capture(machine);
        var grid = snapshot.FindGrid(machine);
        return items.Select(item => NetworkStoreAdmission.Refusal(item, snapshot, grid)).ToArray();
    }

    /// <summary>Stores or simulates one item; returns the rejection text key, or null when it went in.</summary>
    private string? TryStore(MountedNetwork mounted, GameItem item, Actionable mode, TransferOperation? operation = null,
        ItemKey? sourceKey = null, NativeItemMove.Checks checks = default)
    {
        if (AdmissionRefusal(mounted.Network, item) is { } refusal) return refusal;
        if ((sourceKey ?? Identify(item)) is not { } key) return NetworkStoreAdmission.UnsupportedKey;
        if (mounted.Cells.Count == 0) return "terminal_storage_reject_no_cell";
        var units = item.unitCount;
        try
        {
            var result = InsertRoot(mounted, item, key, mode, out var refused, checks);
            return result.InsertedUnits > 0 ? null : refused ?? MessageKey(result.StoppedBy, operation);
        }
        catch (Exception error)
        {
            // A verified native move can still fail in the operation's bookkeeping; the item is then
            // stored, and reporting a rejection would be wrong.
            var stored = mode == Actionable.Modulate && item.unitCount == units && IsStoredIn(item, mounted.Cells);
            if (mode == Actionable.Modulate) _contentsUncertain = true;
            if (operation != null) operation.Record(error);
            else if (mode == Actionable.Modulate)
                _nativeLog($"Digital Storage: store {(stored ? "bookkeeping " : "")}failed ({error.GetType().Name}: {error.Message}).");
            return stored ? null : NoSpaceKey;
        }
    }

    private InsertResult InsertRoot(MountedNetwork mounted, GameItem item, ItemKey key, Actionable mode,
        out string? refusal, NativeItemMove.Checks checks = default)
    {
        refusal = AdmissionRefusal(mounted.Network, item);
        var run = InventoryPolicies.Run;
        var home = item.parentInventory;
        var units = item.unitCount;
        if (refusal == null && (!NetworkStoreAdmission.CanRemoveWhole(item) || !SameRun(run) || units != item.unitCount ||
            !ReferenceEquals(home, item.parentInventory))) refusal = NetworkStoreAdmission.LockedSourceKey;
        if (refusal != null)
            return new InsertResult(0, TransferStep.Rejected(StoreRejection.PhysicalLimit), new StorageChangeSet());
        if (mode == Actionable.Modulate)
        {
            var original = checks;
            checks = new NativeItemMove.Checks(
                () => original.BeforeDetach?.Invoke() != false && NetworkStoreAdmission.CanRemoveWhole(item) &&
                    SameRun(run) && item.unitCount == units && ReferenceEquals(item.parentInventory, home) &&
                    AdmissionRefusal(mounted.Network, item) == null,
                original.ObserveDetach,
                () => original.ApproveAttach?.Invoke() != false && SameRun(run) && item.unitCount == units,
                () => SameRun(run) && original.ApproveReturn?.Invoke() != false);
        }
        return mounted.Storage.Insert(new ItemListSource(new[] { item }, new[] { key }, checks), mode, Player);
    }

    private string MessageKey(TransferStep step, TransferOperation? operation)
    {
        if (step.Outcome == TransferOutcome.Unowned)
        {
            _contentsUncertain = true;
            if (operation != null) operation.RecordUnowned();
            else _nativeLog("Digital Storage: a store left an item without an owner.");
        }
        return step.Rejection switch
        {
            StoreRejection.TypeLimit => "terminal_storage_reject_type_limit",
            StoreRejection.TooLarge => "terminal_storage_reject_too_large",
            StoreRejection.Capacity => "terminal_storage_reject_capacity",
            StoreRejection.DistributionQuota => "terminal_storage_reject_quota",
            StoreRejection.ReadOnly => "terminal_storage_reject_read_only",
            StoreRejection.PartitionRejected => "terminal_storage_reject_no_cell",
            StoreRejection.PartitionUnknown => "terminal_storage_reject_partition_unknown",
            StoreRejection.PartitionInvalid => "terminal_storage_reject_partition_invalid",
            _ => NoSpaceKey
        };
    }

    private bool IsRestoreApplied() => _restoreApplied ??= CellPageRestore.IsApplied();

    /// <summary>
    /// Lists the bays holding a cell on the terminal's grid, numbered by drive order and bay position, for partition
    /// editing. Power is not required: partitions only change cell tags, never stored items.
    /// </summary>
    internal IReadOnlyList<CellBayReference> ListCellBays(GameItem terminal)
    {
        var snapshot = _scanner.Capture(terminal);
        var grid = snapshot.FindGrid(terminal);
        var result = new List<CellBayReference>();
        var drive = 0;
        foreach (var node in grid.Nodes.Where(node => node.Kind == GridNodeKind.Drive))
        {
            drive++;
            var bays = NativeCellResolver.GetBays(snapshot.FindMachine(node));
            for (var index = 0; index < bays.Count; index++)
            {
                if (StorageCells.IsCellHandled(bays[index].childItem))
                {
                    result.Add(new CellBayReference(drive, index + 1, bays[index]));
                }
            }
        }

        return result;
    }

    /// <summary>Lists another cell family's entries in terminal reads; the same source again is ignored.</summary>
    internal void AddEntrySource(ITerminalEntrySource source)
    {
        if (source == null) throw new ArgumentNullException(nameof(source));
        if (!_entrySources.Contains(source)) _entrySources.Add(source);
    }

    private Network Connect(GameItem terminal)
    {
        var snapshot = _scanner.Capture(terminal);
        return Connect(terminal, snapshot, snapshot.FindGrid(terminal));
    }

    private Network Connect(GameItem anchor, NativeGridSnapshot snapshot, Grid grid)
    {
        var revision = _scanner.TopologyRevision;
        var status = NativeNetworkScanner.CanAccessGrid(anchor)
            ? new GridStorage(grid, _isPowered(snapshot, grid)).GetStatus()
            : GridStorageStatus.StorageUnavailable;
        if (status != GridStorageStatus.Online)
        {
            return new Network(anchor, revision, snapshot, grid, status, false, Array.Empty<GameItem>());
        }

        var all = grid.Nodes.Where(node => node.Kind == GridNodeKind.Drive)
            .SelectMany(node => NativeCellResolver.GetCellItems(snapshot.FindMachine(node)))
            .Where(cell => CellPages.Tabs(cell) != null)
            .ToArray();
        var available = all.Where(cell => CellHealth.Get(cell).IsMountable).ToArray();
        return new Network(anchor, revision, snapshot, grid, status, available.Length < all.Length, available);
    }

    private static TerminalEntry Entry(ItemKey key, long pieces, long units, GameItem sample)
    {
        var name = string.IsNullOrWhiteSpace(sample.name) ? sample.identifier : sample.name;
        var sprite = $"{sample.spriteAtlasPath}|{sample.spritePath}";
        var enabledTags = sample.state?.dict == null
            ? Array.Empty<KeyValuePair<string, TagState>>()
            : sample.state.dict.Where(pair => pair.Value != null && pair.Value.valueEnabled).ToArray();
        var tags = enabledTags
            .SelectMany(pair => new[] { pair.Key, pair.Value.identifier, pair.Value.identifierName })
            .Where(value => !string.IsNullOrWhiteSpace(value));
        var document = TerminalSearchMetadata.WithTypeNames(new SearchDocument(name,
            string.Join(" ", new[] { sample.identifier, sample.identifierName }), tags,
            sample.itemTypes, new[] { sample.shortDescription, sample.longDescription, sample.flavorText }),
            enabledTags.Select(pair => pair.Key),
            type => LocHelper.GetLocalizedMechanicOrDefault("type_" + type.ToLowerInvariant(), type));
        return new TerminalEntry(key, pieces, string.IsNullOrWhiteSpace(name) ? "?" : name, sprite,
            Math.Max(1, sample.shape.globalWidth), Math.Max(1, sample.shape.globalHeight), document: document,
            totalUnits: units);
    }

    internal readonly struct Network
    {
        internal Network(GameItem anchor, long revision, NativeGridSnapshot snapshot, Grid grid, GridStorageStatus status,
            bool storageUnavailable, IReadOnlyList<GameItem> cells)
        {
            Anchor = anchor;
            Revision = revision;
            Snapshot = snapshot;
            Grid = grid;
            Status = status;
            StorageUnavailable = storageUnavailable;
            Cells = cells;
        }

        internal GameItem Anchor { get; }

        internal long Revision { get; }

        internal NativeGridSnapshot Snapshot { get; }

        internal Grid Grid { get; }

        internal GridStorageStatus Status { get; }

        internal bool Online => Status == GridStorageStatus.Online;

        internal bool StorageUnavailable { get; }

        internal IReadOnlyList<GameItem> Cells { get; }
    }
}

/// <summary>One cell bay found on a grid, with drive and bay display numbers starting at one.</summary>
internal sealed class CellBayReference
{
    internal CellBayReference(int drive, int slot, GameSlotInventory bay)
    {
        Drive = drive;
        Slot = slot;
        Bay = bay;
    }

    internal int Drive { get; }

    internal int Slot { get; }

    internal GameSlotInventory Bay { get; }
}

/// <summary>The storage mounted for one terminal operation.</summary>
internal sealed class MountedNetwork
{
    private readonly IReadOnlyDictionary<IRootStorage, BasicCellInventory> _handlers;

    internal MountedNetwork(StorageService.Network network, NetworkStorage storage,
        IReadOnlyList<(GameItem Cell, BasicCellInventory Inventory)> inventories,
        IReadOnlyDictionary<IRootStorage, BasicCellInventory> handlers)
    {
        Network = network;
        Storage = storage;
        Inventories = inventories;
        _handlers = handlers;
        Cells = inventories.Select(pair => pair.Cell).ToArray();
    }

    /// <summary>Gets the mounted cell inventories in the network's extraction order.</summary>
    internal IReadOnlyList<BasicCellInventory> ExtractOrder() =>
        Storage.ExtractOrder().Select(handler => _handlers[handler]).ToArray();

    internal StorageService.Network Network { get; }

    internal NetworkStorage Storage { get; }

    /// <summary>Gets the mounted cells with the inventory mounted for each.</summary>
    internal IReadOnlyList<(GameItem Cell, BasicCellInventory Inventory)> Inventories { get; }

    /// <summary>Gets the inventory mounted for a cell, or null when the cell is not mounted.</summary>
    internal BasicCellInventory? InventoryOf(GameItem cell) =>
        Inventories.FirstOrDefault(pair => ReferenceEquals(pair.Cell, cell)).Inventory;

    /// <summary>Gets the mounted cells.</summary>
    internal IReadOnlyList<GameItem> Cells { get; }
}

/// <summary>Why one item got a fallback key: the reading failure and, for a refused encoding, its rule and place.</summary>
internal readonly struct FallbackReason : IEquatable<FallbackReason>
{
    internal FallbackReason(NativeItemIdentityFailure failure, string? rule, string? at)
    {
        Failure = failure;
        Rule = rule;
        At = at;
    }

    internal NativeItemIdentityFailure Failure { get; }
    internal string? Rule { get; }
    internal string? At { get; }

    public bool Equals(FallbackReason other) => Failure == other.Failure &&
        string.Equals(Rule, other.Rule, StringComparison.Ordinal) && string.Equals(At, other.At, StringComparison.Ordinal);

    public override bool Equals(object? obj) => obj is FallbackReason other && Equals(other);

    public override int GetHashCode() => ((int)Failure * 397) ^ StringComparer.Ordinal.GetHashCode(Rule ?? "") ^
        (StringComparer.Ordinal.GetHashCode(At ?? "") * 31);
}
