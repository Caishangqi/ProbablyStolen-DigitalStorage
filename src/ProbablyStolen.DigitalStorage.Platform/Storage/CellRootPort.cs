using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using ProbablyStolen.DigitalStorage.Api.Config;
using ProbablyStolen.DigitalStorage.Api.Networking.Security;
using ProbablyStolen.DigitalStorage.Api.Stacks;
using ProbablyStolen.DigitalStorage.Common.Application.Storage;
using ProbablyStolen.DigitalStorage.Common.Application.Transfers;
using ProbablyStolen.DigitalStorage.Common.Contracts.Storage;
using ProbablyStolen.DigitalStorage.Common.Contracts.Transfers;
using ProbablyStolen.DigitalStorage.Common.Diagnostics;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage;
using ProbablyStolen.DigitalStorage.Common.Ports;
using ProbablyStolen.DigitalStorage.Platform.Diagnostics;
using ProbablyStolen.DigitalStorage.Platform.Events;
using ProbablyStolen.DigitalStorage.Platform.Identity;
using ProbablyStolen.DigitalStorage.Platform.Integration;
using ProbablyStolen.DigitalStorage.Platform.Logistics;

namespace ProbablyStolen.DigitalStorage.Platform.Storage;

/// <summary>A root source whose snapshots can be resolved back to native items by Platform sinks.</summary>
internal interface INativeRootSource : IRootSource
{
    /// <summary>Gets the native item a snapshot from this source refers to, or null when it is gone.</summary>
    GameItem? Resolve(RootSnapshot root);
}

/// <summary>
/// Native <see cref="ICellPagesPort"/> of one cell. Moves go through <see cref="ItemMove"/> with
/// <see cref="NativeItemMove"/>, and every move is checked against the item's final owner and position.
/// </summary>
internal sealed class CellRootPort : ICellPagesPort
{
    private readonly GameItem _cell;
    private readonly Func<GameItem, ItemKey?> _identify;
    private readonly CellView? _view;
    private readonly TransferOperation? _operation;
    private readonly Func<bool>? _stillMounted;
    private readonly Action<ItemStored>? _itemStored;

    /// <param name="cell">The cell whose pages this port moves roots on.</param>
    /// <param name="identify">Reads a root's type.</param>
    /// <param name="view">
    /// The view whose slot types locate roots of one type; without one, every root's type is read.
    /// </param>
    /// <param name="operation">Collects native move failures for the operation, when present.</param>
    /// <param name="stillMounted">Checks that the destination still belongs to the operation's network.</param>
    /// <param name="itemStored">Queues a notice after a root enters storage.</param>
    internal CellRootPort(GameItem cell, Func<GameItem, ItemKey?> identify, CellView? view = null,
        TransferOperation? operation = null, Func<bool>? stillMounted = null, Action<ItemStored>? itemStored = null)
    {
        _cell = cell ?? throw new ArgumentNullException(nameof(cell));
        _identify = identify ?? throw new ArgumentNullException(nameof(identify));
        _view = view;
        _operation = operation;
        _stillMounted = stillMounted;
        _itemStored = itemStored;
    }

    /// <inheritdoc />
    public bool TryAppendStripPage(PageGeometry page) =>
        _view?.WriteState != CellWriteState.ExtractOnly && _stillMounted?.Invoke() != false &&
        CellPages.TryAppendStripPage(_cell, page);

    /// <inheritdoc />
    /// <exception cref="InvalidOperationException">The root cannot be found, or the target page or layout is not readable.</exception>
    public TransferStep MoveInto(RootSnapshot root, int page, int slot, out ItemKey stored)
    {
        stored = root.Key;
        if (_view?.WriteState == CellWriteState.ExtractOnly)
            return TransferStep.Rejected(StoreRejection.ReadOnly);
        var item = (root.Origin as INativeRootSource)?.Resolve(root)
            ?? throw new RootTransferNotStartedException("The planned root could not be resolved at its source.");
        var layoutMark = TransferProfile.Mark();
        var hasLayout = CellTags.TryReadLayout(_cell, out var layout);
        TransferProfile.Add(TransferPart.LayoutRead, layoutMark);
        if (!hasLayout || page >= layout!.Pages.Count)
            throw new RootTransferNotStartedException("The target page is not in the cell layout.");
        var target = CellPages.PageAt(_cell, page);
        if (target == null || !CellPages.IsPageLinked(_cell, page, target))
            throw new RootTransferNotStartedException("The target page is not linked to the cell.");

        bool CanPlace() => _stillMounted?.Invoke() != false && CellPages.IsPageLinked(_cell, page, target) &&
            NetworkStoreAdmission.HasValidParent(item, target);
        if (!CanPlace()) return TransferStep.Rejected(StoreRejection.PhysicalLimit);

        var original = item.modifiedShape.Clone();
        var (x, y) = StripLayout.SlotOrigin(layout.Pages[page], slot);
        var shape = new GridShapeBuilder(original).SetPosition(x, y).Build();
        if (root.Origin is DetachedOverflowRoot overflow)
        {
            var step = overflow.Place(_cell, target, shape, CanPlace);
            if (step.IsMoved)
            {
                _itemStored?.Invoke(new ItemStored(item, _cell, item.unitCount));
                stored = StoredRootKeys.Remember(item, root.Key);
            }
            return step;
        }

        // The native check also applies item state rules; a refusal leaves the item untouched.
        var placementMark = TransferProfile.Mark();
        var placeable = target.CheckShapePlacement(item, shape, new List<GameItem>());
        TransferProfile.Add(TransferPart.PlacementCheck, placementMark);
        if (root.Origin is ItemListSource selected && !selected.SourceIsCurrent(root, item))
            return TransferStep.Rejected(StoreRejection.PhysicalLimit);
        var checks = (root.Origin as ItemListSource)?.MoveChecks ?? default;
        if (!placeable || checks.BeforeDetach?.Invoke() == false || !CanPlace())
            return TransferStep.Rejected(StoreRejection.PhysicalLimit);
        var placement = new NativeItemMove.Checks(observeDetach: checks.ObserveDetach,
            approveAttach: () => checks.ApproveAttach?.Invoke() != false && CanPlace(), approveReturn: checks.ApproveReturn);
        var source = item.parentInventory;
        var enteringStorage = _itemStored != null && !StoredItemVisibility.IsStoredInventory(source);
        var units = item.unitCount;

        var moveMark = TransferProfile.Mark();
        var result = ItemMove.Run(NativeItemMove.Into(item, target, shape, placement));
        TransferProfile.Add(TransferPart.NativeMove, moveMark);
        NativeItemMove.Report(result, item, "store", _operation);
        if (result.Outcome == ItemMoveOutcome.Moved)
        {
            if (item.unitCount != root.Units || !NativeItemMove.IsSafe(item) || !ReferenceEquals(item.parentInventory, target) ||
                !SameShape(shape, item.modifiedShape) || !CanPlace())
            {
                BasicCellHandler.Instance.Invalidate(_cell);
                return TransferStep.Unowned;
            }

            if (enteringStorage) _itemStored!(new ItemStored(item, _cell, units));

            // Native detach and attach callbacks can change a root's features without changing its slot or units.
            if (_identify(item) is { } actual)
            {
                stored = StoredRootKeys.Remember(item, actual);
                if (!stored.Equals(root.Key))
                    PlatformLogs.Current?.Storage.Verbose("stored_root_changed_on_entry",
                        $"an item changed while it was stored; its slot records the new type. id={item.identifier} " +
                        $"cell={_cell.uniqueId} page={page} slot={slot}");
            }
            // The slot records the offered type until the next read, which finds the root has none and sets it aside.
            else if (!StoredItemChangePipeline.TryRecheck(_cell, item)) BasicCellHandler.Instance.Invalidate(_cell);
            return TransferStep.Moved;
        }

        return item.unitCount == root.Units && ReferenceEquals(item.parentInventory, source) && source != null &&
            NativeItemMove.IsSafe(item) && SameShape(original, item.modifiedShape)
            ? TransferStep.Returned
            : TransferStep.Unowned;
    }

    internal static bool SameShape(GridShape? left, GridShape? right)
    {
        if (left == null || right == null || left.minX != right.minX || left.minY != right.minY ||
            left.orientation != right.orientation || left.flipped != right.flipped ||
            left.width != right.width || left.height != right.height || left.GetOutsideBounds() != right.GetOutsideBounds()) return false;
        for (var y = 0; y < left.height; y++)
            for (var x = 0; x < left.width; x++)
                if (left.GetLocal(x, y) != right.GetLocal(x, y)) return false;
        return true;
    }

    /// <inheritdoc />
    public IRootSource StoredRoots(ItemKey key) => new CellRootSource(_cell, _identify, key, _view);
}

/// <summary>
/// Roots of one type in a cell, in page, row, column order. Each
/// call reads the live pages, so the order always follows the actual items. With a view, a strip root's type is the
/// one its slot records, and only a root about to move has its own type read to confirm it; other types are read and
/// cached for this source's operation only.
/// </summary>
internal sealed class CellRootSource : INativeRootSource, IRootLookup
{
    private static readonly ConditionalWeakTable<GameItem, object> PhysicalIdentities = new();

    private readonly GameItem _cell;
    private readonly Func<GameItem, ItemKey?> _identify;
    private readonly ItemKey _key;
    private readonly CellView? _view;
    private readonly Dictionary<GameItem, ItemKey?> _types = new();
    private readonly HashSet<GameItem> _confirmed = new();

    internal CellRootSource(GameItem cell, Func<GameItem, ItemKey?> identify, ItemKey key,
        CellView? view = null)
    {
        _cell = cell;
        _identify = identify;
        _key = StoredRootKeys.Share(key);
        _view = view;
    }

    public bool TryPeekFirst(out RootSnapshot root)
    {
        var mark = TransferProfile.Mark();
        try { return PeekFirst(out root); }
        finally { TransferProfile.Add(TransferPart.SourcePeek, mark); }
    }

    private bool PeekFirst(out RootSnapshot root)
    {
        foreach (var (index, page) in AllowedPages())
        {
            GameItem? first = null;
            foreach (var item in page.childItems)
            {
                if (!Matches(index, item)) continue;
                if (first == null || Before(item, first)) first = item;
            }

            if (first != null)
            {
                root = Snapshot(index, first);
                return true;
            }
        }

        root = default;
        return false;
    }

    /// <summary>The same answer as finding the position in <see cref="Snapshot()"/>, reading only its page.</summary>
    public bool TryPeekAt(int page, int x, int y, out RootSnapshot root)
    {
        root = default;
        var allowed = AllowedPages().FirstOrDefault(entry => entry.Index == page);
        if (allowed.Page == null) return false;
        foreach (var item in allowed.Page.childItems)
        {
            if (item.modifiedShape.minX != x || item.modifiedShape.minY != y || !Matches(page, item)) continue;
            root = Snapshot(page, item);
            return true;
        }
        return false;
    }

    public IEnumerable<RootSnapshot> Snapshot() => AllowedPages()
        .SelectMany(entry => entry.Page.childItems.Where(item => Matches(entry.Index, item))
            .OrderBy(item => item.modifiedShape.minY).ThenBy(item => item.modifiedShape.minX)
            .Select(item => Snapshot(entry.Index, item)))
        .ToArray();

    /// <exception cref="InvalidOperationException">
    /// The root's own type is not the one its slot records; the slots of that type are read again, and nothing moves.
    /// </exception>
    public GameItem? Resolve(RootSnapshot root)
    {
        var page = CellPages.PageAt(_cell, root.Page);
        var item = page?.childItems.FirstOrDefault(candidate =>
            candidate.modifiedShape.minX == root.X && candidate.modifiedShape.minY == root.Y);
        if (item != null && CellPages.IsExcludedRoot(_cell, item)) return null;
        if (item != null && root.PhysicalIdentity != null && !ReferenceEquals(root.PhysicalIdentity, PhysicalIdentityOf(item)))
            return null;
        if (item == null || _types.ContainsKey(item) || !_confirmed.Add(item)) return item;
        // Its type came from the slot record: the one root about to move is read to confirm it.
        var actual = StorageService.Identify(item, out var failure);
        var nativeId = item.identifier;
        var reason = StoredRootIdentityMismatch.Classify(root.Key, actual, nativeId, failure != NativeItemIdentityFailure.None);
        if (reason == null) return item;
        BasicCellHandler.Instance.RecheckType(_cell, root.Key);
        var slot = _view == null ? -1 : StripLayout.SlotIndexAt(_view.Pages[root.Page].Geometry, root.X, root.Y);
        throw new StoredRootIdentityMismatch(reason, root.Key.Identifier, nativeId, _cell.uniqueId, root.Page, slot,
            ItemIdentityDifference.Between(root.Key, actual));
    }

    private static bool Before(GameItem item, GameItem other) =>
        item.modifiedShape.minY < other.modifiedShape.minY ||
        item.modifiedShape.minY == other.modifiedShape.minY && item.modifiedShape.minX < other.modifiedShape.minX;

    private IEnumerable<(int Index, GameGridInventory Page)> AllowedPages()
    {
        if (!CellTags.TryReadLayout(_cell, out var layout)) yield break;
        for (var index = 0; index < layout!.Pages.Count; index++)
        {
            if (IsAllowed(index) && CellPages.PageAt(_cell, index) is { } page &&
                CellPages.IsPageLinked(_cell, index, page)) yield return (index, page);
        }
    }

    private bool IsAllowed(int page) => _view == null || page < _view.Pages.Count && !_view.Pages[page].IsProtected;


    private bool Matches(int page, GameItem item) => !CellPages.IsExcludedRoot(_cell, item) &&
        _key.Equals(TypeOf(page, item));

    private ItemKey? TypeOf(int page, GameItem item)
    {
        if (RecordedType(page, item) is { } recorded) return recorded;
        if (!_types.TryGetValue(item, out var key)) _types[item] = key = _identify(item);
        return key;
    }

    // The type the view records for a strip root's slot, or null when there is no view or no record.
    private ItemKey? RecordedType(int page, GameItem item)
    {
        if (_view == null || page >= _view.Pages.Count || _view.Pages[page].Kind != PageKind.Strip) return null;
        var slot = StripLayout.SlotIndexAt(_view.Pages[page].Geometry, item.modifiedShape.minX, item.modifiedShape.minY);
        return slot < 0 ? null : _view.KeyAt(page, slot);
    }

    private RootSnapshot Snapshot(int page, GameItem item)
    {
        var key = TypeOf(page, item) ?? throw new InvalidOperationException($"A root on page {page} has no type.");
        return new RootSnapshot(page, item.modifiedShape.minX, item.modifiedShape.minY, CellPages.SizeOf(item), key,
            item.unitCount, this, PhysicalIdentityOf(item));
    }

    internal static object PhysicalIdentityOf(GameItem item) => PhysicalIdentities.GetValue(item, _ => new object());
}

/// <summary>Player selected items offered in selection order while they stay where they were.</summary>
internal sealed class ItemListSource : INativeRootSource
{
    private readonly GameItem[] _items;
    private readonly GameInventory?[] _homes;
    private readonly ItemKey[] _keys;

    /// <summary>Creates a source; every item needs a type.</summary>
    internal ItemListSource(IReadOnlyList<GameItem> items, IReadOnlyList<ItemKey> keys, NativeItemMove.Checks checks = default)
    {
        _items = items.ToArray();
        _keys = keys.ToArray();
        _homes = _items.Select(item => item.parentInventory).ToArray();
        MoveChecks = checks;
    }

    internal NativeItemMove.Checks MoveChecks { get; }

    public bool TryPeekFirst(out RootSnapshot root)
    {
        var first = Snapshot().Take(1).ToArray();
        root = first.FirstOrDefault();
        return first.Length == 1;
    }

    public IEnumerable<RootSnapshot> Snapshot()
    {
        for (var index = 0; index < _items.Length; index++)
        {
            var item = _items[index];
            if (item.unitCount > 0 && item.parentInventory == _homes[index] &&
                !(item is GameItemElement element && element.IsDestroyed()))
                yield return new RootSnapshot(index, 0, 0, CellPages.SizeOf(item), _keys[index], item.unitCount, this);
        }
    }

    internal bool SourceIsCurrent(RootSnapshot root, GameItem item) => root.Page >= 0 && root.Page < _homes.Length &&
        ReferenceEquals(item.parentInventory, _homes[root.Page]) && item.unitCount == root.Units;

    public GameItem? Resolve(RootSnapshot root) => root.Page < _items.Length ? _items[root.Page] : null;
}

/// <summary>
/// Destination for extraction into a native player-accessible inventory. Locked source pages are released only during
/// acceptance, and any root the destination does not take goes back to its page position. A free place takes
/// whole roots only: the native partial accept splits a new item off without copying the root's full state.
/// </summary>
internal sealed class InventoryRootSink : IRootSink
{
    private readonly GameInventory _destination;
    private readonly bool _topUpStacks;
    private readonly long? _exportUnitLimit;
    private readonly InventoryPolicies? _inventoryPolicies;
    private readonly long _exportRun;
    private readonly long _exportRevision;
    private readonly Func<bool>? _exportConfigIsCurrent;
    private readonly InventoryDropTarget? _pointPlacement;
    private readonly bool _useNativeDragSearch;
    private readonly GameItemElement? _containerTarget;
    private readonly IReadOnlyList<GameInventory> _itemInventories;
    private readonly TransferOperation? _operation;
    private readonly ExportRefusals? _refusals;
    private readonly ExportMoveProfile? _profile;

    /// <summary>Creates a sink into a native inventory.</summary>
    /// <param name="destination">The native inventory that receives roots.</param>
    /// <param name="topUpStacks">
    /// Whether a stack already in the destination may take part of a root. A merge creates no new item, so no state is
    /// lost; the rest goes back to its page. An export always may.
    /// </param>
    /// <param name="pointPlacement">The release cell anchoring a single drop onto the visible grid.</param>
    /// <param name="useNativeDragSearch">Whether to use native orientation search within the resolved drop target.</param>
    /// <param name="containerTarget">The visible container icon authorizing insertion while its window is closed.</param>
    /// <param name="itemInventories">The supported inventories owned by <paramref name="containerTarget"/> before commit.</param>
    /// <param name="operation">Collects native move failures for the terminal operation, when present.</param>
    /// <param name="exportUnitLimit">
    /// Caps an export to the units available above its keep amount. Only a merge into an existing stack can take
    /// fewer units than the entire root, because a merge creates no new item.
    /// </param>
    /// <param name="inventoryPolicies">The active inventory sources that can qualify derived export targets.</param>
    /// <param name="exportConfigIsCurrent">Checks that the bus still authorizes the move before accepting a root.</param>
    /// <param name="refusals">The items this target had no room for, which stay in their cell until it changes.</param>
    /// <param name="profile">Times each step of the move, when logging needs it.</param>
    internal InventoryRootSink(GameInventory destination, bool topUpStacks = false,
        InventoryDropTarget? pointPlacement = null, bool useNativeDragSearch = false,
        GameItemElement? containerTarget = null, IReadOnlyList<GameInventory>? itemInventories = null, TransferOperation? operation = null,
        long? exportUnitLimit = null, InventoryPolicies? inventoryPolicies = null, Func<bool>? exportConfigIsCurrent = null,
        ExportRefusals? refusals = null, ExportMoveProfile? profile = null)
    {
        _destination = destination ?? throw new ArgumentNullException(nameof(destination));
        _topUpStacks = topUpStacks || exportUnitLimit.HasValue;
        _exportUnitLimit = exportUnitLimit;
        _inventoryPolicies = inventoryPolicies;
        _exportRun = inventoryPolicies?.Run ?? 0;
        _exportRevision = inventoryPolicies?.Revision ?? 0;
        _exportConfigIsCurrent = exportConfigIsCurrent;
        _pointPlacement = pointPlacement;
        _useNativeDragSearch = useNativeDragSearch;
        _containerTarget = containerTarget;
        _itemInventories = itemInventories ?? Array.Empty<GameInventory>();
        _operation = operation;
        _refusals = refusals;
        _profile = profile;
    }

    /// <summary>Whether a slot that can take <paramref name="transferable"/> units may receive a root of <paramref name="units"/>.</summary>
    internal static bool AcceptsWhole(int transferable, int units) => units > 0 && transferable >= units;

    /// <summary>Gets the units that actually moved, including part of a root the destination only partly took.</summary>
    internal long MovedUnits { get; private set; }

    /// <summary>
    /// Accepts one root. Simulation only checks target eligibility; complete capacity is checked after the root has
    /// been removed from its page. That native search is part of the formal transfer and is never a hover probe.
    /// </summary>
    public TransferStep Accept(RootSnapshot root, Actionable mode, IActionSource source)
    {
        if (mode == Actionable.Simulate)
        {
            if (IsTargetUsable()) return TransferStep.Moved;
            _pointPlacement?.RecordPlacement("target_unavailable_preflight");
            return TransferStep.Rejected(StoreRejection.PhysicalLimit);
        }

        var item = (root.Origin as INativeRootSource)?.Resolve(root)
            ?? throw new InvalidOperationException($"The root {root} cannot be resolved.");
        var page = item.parentInventory;
        if (page == null || !Owns(page, item)) return TransferStep.Unowned;
        var original = item.modifiedShape;
        if (!IsTargetUsable())
        {
            _pointPlacement?.RecordPlacement("target_unavailable", original, requestedUnits: item.unitCount);
            return TransferStep.Rejected(StoreRejection.PhysicalLimit);
        }

        var requested = item.unitCount;
        if (_exportUnitLimit.HasValue && requested != root.Units)
            throw new RootTransferNotStartedException("The export root quantity changed before extraction.");
        if (_refusals?.Contains(_destination, root) == true)
        {
            _profile?.Skip();
            return TransferStep.Rejected(StoreRejection.PhysicalLimit);
        }

        var moved = 0;
        var limited = false;
        var searched = false;
        SlotMarker? slot = null;
        GameItem? mergeTarget = null;
        var targetUnitsBefore = 0;
        Exception? error = null;
        ItemMoveResult recovery = default;
        try
        {
            if (requested <= 0) return TransferStep.Rejected(StoreRejection.PhysicalLimit);
            using var quiet = StoredItemChangePipeline.Silence();
            _profile?.Start();
            var expelled = NativeItemMove.Mutate(page, item, () => page.Expel(item));
            _profile?.Expelled();
            if (!expelled)
            {
                _pointPlacement?.RecordPlacement("source_expel_rejected", original, requestedUnits: requested);
                if (!_exportUnitLimit.HasValue)
                    return Owns(page, item) ? TransferStep.Rejected(StoreRejection.PhysicalLimit) : TransferStep.Unowned;
            }
            // The target can change between the initial qualification and the actual native move.
            else if (IsTargetUsable())
            {
                var shape = item.modifiedShape;
                var pointCenter = _pointPlacement?.CenterFor(shape);
                if (_containerTarget != null)
                {
                    // Item targets own several native inventories (for example a gun's eight mod slots). Native
                    // chooses the actual child only after the stored root has been released from its locked page.
                    if (_containerTarget.MayHaveValidInventorySlot(item))
                        slot = _containerTarget.TryFindOneValidInventorySlot(item);
                    if (slot != null && IsValidItemSlot(slot) && IsDragSlotReady(slot, item, requested) &&
                        AcceptsWhole(slot.numTransfer, requested))
                        moved = AcceptIntoSlot(slot, requested);
                }
                else
                {
                    if (_exportUnitLimit.HasValue && _destination is GameSlotInventory { childItem: { } stack } single)
                        slot = FindOccupiedSlotMerge(single, stack, item);
                    else if (pointCenter is { } center)
                        slot = _destination.TryInventorySlot(item, requested, center, shape, item.modifiedState);
                    else
                        slot = FindUnanchoredSlot(item, requested, shape);
                    searched = true;
                    _profile?.Searched();
                    // Native search may offer a slot inside a child item instead of the linked or hovered inventory.
                    if (slot != null && (!_useNativeDragSearch && !_exportUnitLimit.HasValue || ReferenceEquals(slot.inventory, _destination)) &&
                        (!_exportUnitLimit.HasValue || IsTargetUsable()) &&
                        (!_useNativeDragSearch || _exportUnitLimit.HasValue ||
                            IsTargetUsable() && IsDragSlotReady(slot, item, requested)))
                    {
                        if (_topUpStacks)
                        {
                            if (!ReferenceEquals(slot.item, item) || item.parentInventory != null || item.unitCount != requested)
                                throw new InvalidOperationException("The root changed during slot search.");

                            mergeTarget = slot.targetItem;
                            if (mergeTarget != null)
                            {
                                if (ReferenceEquals(mergeTarget, item) || !Owns(slot.inventory, mergeTarget) ||
                                    mergeTarget.unitCount <= 0 || !NativeItemMove.IsSafe(mergeTarget))
                                    throw new InvalidOperationException("The merge target changed during slot search.");
                                targetUnitsBefore = mergeTarget.unitCount;
                            }

                            var capped = ExportStackLimit.Request(requested, _exportUnitLimit ?? requested, mergeTarget != null);
                            limited = capped == 0;
                            if (capped > 0 && (mergeTarget != null || AcceptsWhole(slot.numTransfer, requested)))
                                moved = AcceptIntoSlot(slot, capped);
                        }
                        else if (AcceptsWhole(slot.numTransfer, requested))
                        {
                            moved = AcceptIntoSlot(slot, requested);
                        }
                    }
                }
                _profile?.Accepted();
                _pointPlacement?.RecordPlacement("native_slot", shape, pointCenter, slot, requested, moved);
            }
            else
            {
                _pointPlacement?.RecordPlacement("target_unavailable_after_expel", original, requestedUnits: requested);
            }
        }
        catch (Exception exception)
        {
            error = exception;
        }
        finally
        {
            recovery = ItemMove.Recover(NativeItemMove.ReturnTo(item, page, original,
                new NativeItemMove.Checks(approveReturn: ExportRunIsCurrent)), error);
            _profile?.Returned();
            NativeItemMove.Report(recovery, item, "extract", _operation);
        }

        if (_topUpStacks)
        {
            if (recovery.Error != null && _exportUnitLimit.HasValue || recovery.Outcome == ItemMoveOutcome.Unowned)
                return TransferStep.Unowned;
            if (mergeTarget != null)
            {
                if (!Owns(slot!.inventory, mergeTarget) || !NativeItemMove.IsSafe(mergeTarget) ||
                    (long)mergeTarget.unitCount - targetUnitsBefore != moved)
                    return TransferStep.Unowned;
                if (moved == requested && item.unitCount == 0 && item.parentInventory == null && !page.childItems.Contains(item))
                {
                    MovedUnits += moved;
                    return TransferStep.Moved;
                }
            }
            else if (moved > 0)
            {
                if (moved != requested || !ReferenceEquals(slot!.item, item) || item.unitCount != requested ||
                    !Owns(slot.inventory, item) || !NativeItemMove.IsSafe(item) || page.childItems.Contains(item))
                    return TransferStep.Unowned;
                MovedUnits += moved;
                return TransferStep.Moved;
            }

            // A refused root is whole and back on its page; a changed type is corrected before it next moves.
            if (moved == 0 && !_exportUnitLimit.HasValue && item.unitCount == requested && Owns(page, item) && NativeItemMove.IsSafe(item))
                return TransferStep.Rejected(StoreRejection.PhysicalLimit);
            if (!Owns(page, item) || !NativeItemMove.IsSafe(item) || item.unitCount != requested - moved ||
                item.modifiedShape.minX != original.minX || item.modifiedShape.minY != original.minY ||
                !root.Size.Equals(CellPages.SizeOf(item)) || !root.Key.Equals(StorageService.Identify(item)))
                return TransferStep.Unowned;
            if (moved == 0)
            {
                // A target that was locked during the move is not full and can reopen with the same contents.
                if (searched && !limited && IsTargetUsable()) _refusals?.Add(_destination, root);
                return TransferStep.Rejected(limited ? StoreRejection.RequestFilled : StoreRejection.PhysicalLimit);
            }

            MovedUnits += moved;
            return TransferStep.Returned;
        }

        var targetOwnsAcceptedItem = moved > 0 && OwnsTarget(slot, item);
        if (moved == requested && targetOwnsAcceptedItem)
        {
            MovedUnits += moved;
            return TransferStep.Moved;
        }

        // A whole-root transfer must never turn a short native acceptance into a successful step. The pre-check
        // prevents this in the normal path; an unexpected native shortfall is still stopped after recovery.
        var home = Owns(page, item) && NativeItemMove.IsSafe(item);
        return moved == 0 && home ? TransferStep.Rejected(StoreRejection.PhysicalLimit) : TransferStep.Unowned;
    }

    private SlotMarker? FindUnanchoredSlot(GameItem item, int requested, GridShape shape)
    {
        if (_exportUnitLimit.HasValue || _useNativeDragSearch && _destination is GameGridInventory or GameGridScrollableInventory)
            return _destination.TryFindOneValidInventorySlot(item);
        if (_destination is GameGridInventory grid)
            return grid.TryFindOneValidInventorySlot(item, keepOrientation: true);
        return _destination.TryInventorySlot(item, requested, shape, item.modifiedState);
    }

    private static bool IsDragSlotReady(SlotMarker slot, GameItem item, int requested) =>
        ReferenceEquals(slot.item, item) && item.parentInventory == null && item.unitCount == requested &&
        (slot.targetItem == null || !ReferenceEquals(slot.targetItem, item) && Owns(slot.inventory, slot.targetItem));

    private static int AcceptIntoSlot(SlotMarker slot, int requested)
    {
        var item = slot.item;
        if (item == null || slot.inventory == null || !NetworkStoreAdmission.HasValidParent(item, slot.inventory)) return 0;
        var stack = slot.targetItem;
        var cell = CellPages.OwnerOfPage(slot.inventory);
        var before = stack?.unitCount;
        try { return slot.TryAcceptOnce(requested); }
        catch (Exception)
        {
            if (cell != null && (stack == null || stack.unitCount != before))
            {
                StoredRootKeys.Forget(stack);
                CellPages.QueueInventoryChange(cell);
            }
            throw;
        }
    }

    private bool IsValidItemSlot(SlotMarker slot)
    {
        if (_containerTarget == null || slot.inventory == null ||
            !InventoryDropTarget.IsSupportedItemInventory(slot.inventory, _itemInventories)) return false;
        return ReferenceEquals(GraphUtils.FindParentType<GameItem>(slot.inventory), _containerTarget) &&
            InventoryDropTarget.IsUsable(slot.inventory, _containerTarget);
    }

    private bool IsTargetUsable()
    {
        if (_exportUnitLimit.HasValue) return ExportRunIsCurrent() && _exportRevision == (_inventoryPolicies?.Revision ?? 0) &&
            BusInventoryEligibility.CanReceiveExport(_destination, _inventoryPolicies) &&
            _exportConfigIsCurrent?.Invoke() != false && ExportRunIsCurrent() && _exportRevision == (_inventoryPolicies?.Revision ?? 0);
        return _containerTarget == null
            ? InventoryDropTarget.IsUsable(_destination, null)
            : InventoryDropTarget.IsItemTargetUsable(_containerTarget, _itemInventories);
    }

    private bool ExportRunIsCurrent() => !_exportUnitLimit.HasValue ||
        !SaveManager.IsDecoding && _exportRun == (_inventoryPolicies?.Run ?? 0);

    private static SlotMarker? FindOccupiedSlotMerge(GameSlotInventory slot, GameItem stack, GameItem item)
    {
        // Dragging onto the existing root uses GetStackSlot. Keep the inventory's own admission checks as well.
        if (!slot.MayHaveValidInventorySlot(item) || !Owns(slot, stack) || stack.unitCount <= 0 || !NativeItemMove.IsSafe(stack))
            return null;
        return stack.GetStackSlot(item);
    }

    private static bool Owns(GameInventory inventory, GameItem item) =>
        item.parentInventory == inventory && inventory.childItems.Contains(item) &&
        (inventory is not GameSlotInventory single || ReferenceEquals(single.childItem, item));

    private bool OwnsTarget(SlotMarker? slot, GameItem item)
    {
        if (slot == null || slot.inventory == null) return false;
        if (_containerTarget != null)
        {
            if (!IsValidItemSlot(slot)) return false;
            var accepted = slot.targetItem ?? slot.item;
            return accepted != null && Owns(slot.inventory, accepted);
        }

        if (slot.inventory != _destination) return false;
        return slot.targetItem != null
            ? Owns(_destination, slot.targetItem)
            : slot.item != null && Owns(_destination, slot.item);
    }
}
