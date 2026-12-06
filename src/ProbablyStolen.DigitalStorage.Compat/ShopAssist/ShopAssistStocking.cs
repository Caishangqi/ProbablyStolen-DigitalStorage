using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.CompilerServices;
using ProbablyStolen.DigitalStorage.Api;
using ProbablyStolen.DigitalStorage.Api.Config;
using ProbablyStolen.DigitalStorage.Api.Integration;
using ProbablyStolen.DigitalStorage.Api.Networking;
using ProbablyStolen.DigitalStorage.Api.Networking.Security;
using ProbablyStolen.DigitalStorage.Api.Storage;

namespace ProbablyStolen.DigitalStorage.Compat.ShopAssist;

internal sealed class ShopAssistStocking
{
    private static readonly IActionSource Source = ActionSource.OfMod(ShopAssistTargets.ModId);
    private static readonly RootReferences Identity = new();
    private static readonly ConditionalWeakTable<PlayerStore, Disputed> Disputes = new();
    private readonly ShopAssistTargets _targets;
    private readonly IDigitalStorageRuntime _runtime;
    private readonly IIntegrationLog _log;
    private readonly Func<ShopAssistPlacementPolicy> _policy;
    private Placement? _placement;
    private GameItem? _attemptedRoot;
    private bool _active = true;
    private bool _reading;

    internal ShopAssistStocking(ShopAssistTargets targets, IDigitalStorageRuntime runtime, IIntegrationLog log,
        Func<ShopAssistPlacementPolicy> policy) => (_targets, _runtime, _log, _policy) = (targets, runtime, log, policy);

    internal void Invalidate() => _placement = null;

    internal void Detach()
    {
        _active = false;
        Invalidate();
    }

    internal bool Prepare(object game, bool automatic, bool budgetRun)
    {
        try
        {
            if (_reading) return true;
            _attemptedRoot = null;
            if (Capture(game, automatic, budgetRun) is not { } scope || !CheckDisputed(scope))
            {
                Invalidate();
                return true;
            }

            if (_placement == null || !_placement.Scope.Matches(scope))
                _placement = NewPlacement(scope);
            var placement = _placement;
            placement.Attempted = false;
            if (placement.Ready) return true;
            var deadline = Stopwatch.GetTimestamp() + Stopwatch.Frequency / 1000;
            _reading = true;
            try
            {
                while (placement.Cursor < placement.Roots.Count)
                {
                    var root = placement.Roots[placement.Cursor++];
                    if (ReadTree(scope, root, out var rows))
                    {
                        foreach (var row in rows) placement.Rows.Add(row);
                        placement.ByRow.Add(rows[0]!, (root, rows.Count, new GridShapeBuilder(root.modifiedShape).shape));
                    }
                    if (placement.Cursor % 32 == 0 || Stopwatch.GetTimestamp() >= deadline) break;
                }

                if (placement.Cursor < placement.Roots.Count) return WaitForNextFrame(game);
                placement.Rules ??= MakeRules(placement.Rows);
                placement.Pending ??= new Queue<object>(placement.ByRow.Keys);
                for (var processed = 0; placement.Pending.Count > 0 && processed < 32; processed++)
                {
                    var row = placement.Pending.Dequeue();
                    var (root, size, _) = placement.ByRow[row];
                    if (PassesRootRules(scope, placement.Rules, row, root, size) &&
                        Equals(Check(scope, placement.Rules, row), _targets.None)) placement.Offers.Add(row);
                    if (Stopwatch.GetTimestamp() >= deadline) break;
                }
            }
            finally
            {
                _reading = false;
            }

            if (placement.Pending.Count > 0) return WaitForNextFrame(game);
            if (!SourcesMatch(placement))
            {
                Invalidate();
                return WaitForNextFrame(game);
            }

            Sort(placement.Offers, scope.Order);
            placement.Ready = true;
            return true;
        }
        catch (Exception error)
        {
            Invalidate();
            Warning("shop_assist_prepare_failed", error);
            return true;
        }
    }

    internal bool HasWork(object game) => !_reading && _placement is { Ready: true } placement && ReferenceEquals(placement.Scope.Game, game) &&
        placement.Next < placement.Offers.Count;

    internal int RemainingCount(object game) => HasWork(game) && _placement is { } placement
        ? placement.Offers.Count - placement.Next : 0;

    internal bool ShouldYield(object game) => _placement is { Attempted: true } placement && ReferenceEquals(placement.Scope.Game, game);

    internal bool AllowsPhysical(object game, GameItem root) => !ReferenceEquals(root, _attemptedRoot) &&
        !CellPageIdentity.IsAtOrUnderPage(root.parentInventory) &&
        !(_targets.Store.GetValue(game) is PlayerStore store && Disputes.TryGetValue(store, out var disputed) && ReferenceEquals(root, disputed.Root)) &&
        !(_placement is { } placement && ReferenceEquals(placement.Scope.Game, game) && placement.SourceFacts.ContainsKey(root));

    internal bool HasFeedback(object game) => _placement is { Reported: true } placement && ReferenceEquals(placement.Scope.Game, game);

    internal bool TryDigital(object game, out GameItem? root, out int moved, out object? picked)
    {
        root = null;
        moved = 0;
        picked = null;
        if (!HasWork(game) || _placement is not { Attempted: false } placement) return false;
        var scope = placement.Scope;
        var offer = placement.Offers[placement.Next]!;
        if (_targets.Candidates.GetValue(game) is not IList physical || _targets.Cursor.GetValue(game) is not int cursor) return false;
        try
        {
            if (cursor < physical.Count && !Precedes(placement.Pair, scope.Order, offer, physical[cursor]!)) return false;
            placement.Attempted = true;
            placement.Next++;
            var (candidate, _, shape) = placement.ByRow[offer];
            _attemptedRoot = candidate;
            _reading = true;
            try
            {
                var source = placement.SourceFacts[candidate];
                var outcome = Commit(scope, offer, candidate, source.Page, source.Units, shape, out var movedRoot, out var movedUnits);
                root = movedRoot;
                moved = movedUnits;
                switch (outcome)
                {
                    case DirectRootOutcome.Moved:
                        picked = offer;
                        placement.Next = placement.Offers.Count;
                        return true;
                    case DirectRootOutcome.Uncertain:
                        placement.Next = placement.Offers.Count;
                        picked = offer;
                        moved = -1;
                        return true;
                    default:
                        ReportFailure(placement, offer);
                        return true;
                }
            }
            finally
            {
                _reading = false;
            }
        }
        catch (Exception error)
        {
            placement.Next = placement.Offers.Count;
            Warning("shop_assist_candidate_failed", error);
            return false;
        }
    }

    private DirectRootOutcome Commit(Scope scope, object offered, GameItem candidate, GameInventory? page, int units,
        GridShape shape, out GameItem? receiver, out int moved)
    {
        receiver = null;
        moved = 0;
        if (page == null || !SameSourceSlot(page, candidate, units, shape) || !Fresh(scope) ||
            !_runtime.Grids.TryGetNodeOfStored(candidate, out var node) || node == null || !node.IsOnline ||
            node.Grid is not IGridControllerIdentity { Controller: { } controller } ||
            node.Grid.GetStorageService().GetInventory() is not IDirectWholeRootExtraction storage ||
            page.GetParentItem() is not { } cell || cell.parentInventory is not GameSlotInventory bay ||
            !SourceLinked(page, cell, bay, node.Owner))
            return DirectRootOutcome.Refused;

        var contents = SnapshotContents(candidate);
        if (contents == null) return DirectRootOutcome.Refused;
        SlotMarker? slot;
        using (_runtime.ExternalAccess.Open(Source))
        {
            if (!candidate.MayRemove() || candidate.MaxNumRemove() < units) return DirectRootOutcome.Refused;
            slot = DirectInventorySlot.Find(scope.Destination, candidate, units);
        }

        if (slot == null || !ReferenceEquals(slot.inventory, scope.Destination) || !ReferenceEquals(slot.item, candidate) ||
            slot.numTransfer < units || !SameSourceSlot(page, candidate, units, shape) ||
            !SourceLinked(page, cell, bay, node.Owner) || slot.targetItem != null && contents.Count != 0)
            return DirectRootOutcome.Refused;

        var mergeTarget = slot.targetItem;
        var disputed = new Disputed(candidate, page, scope.Destination, units, mergeTarget, mergeTarget?.unitCount ?? 0,
            contents, node.Owner, controller, cell, bay);
        Disputes.Add(scope.Store, disputed);
        try
        {
            var result = storage.ExtractWholeRoot(candidate, units, scope.Destination, slot, Actionable.Modulate, Source,
                detached => Authorize(scope, offered, disputed, shape, detached),
                target => CanMerge(scope, candidate, target),
                target => AcceptPlaced(scope, offered, target, units, mergeTarget != null),
                scope.Fill || scope.BudgetFilter, () => ContentsMatch(disputed), out var restored);
            disputed.Restored = restored;
            if (result == DirectRootOutcome.Moved && AtDestination(disputed))
            {
                receiver = mergeTarget ?? candidate;
                moved = units;
                Disputes.Remove(scope.Store);
                return DirectRootOutcome.Moved;
            }

            if (result == DirectRootOutcome.Refused && disputed.SourceStillLinked() &&
                (restored?.Invoke() ?? SameSourceSlot(page, candidate, units, shape)))
            {
                Disputes.Remove(scope.Store);
                return DirectRootOutcome.Refused;
            }
        }
        catch (Exception error)
        {
            Warning("shop_assist_commit_failed", error);
        }

        _log.Warning("shop_assist_ownership_unconfirmed", "Digital stocking stopped. Check the digital stock and counter before retrying.");
        return DirectRootOutcome.Uncertain;
    }

    private bool Authorize(Scope scope, object offered, Disputed move, GridShape shape, bool detached)
    {
        var root = move.Root;
        if (!Fresh(scope) || !move.SourceStillLinked() || root.unitCount != move.Units ||
            (detached ? root.parentInventory != null : !SameSourceSlot(move.Page, root, move.Units, shape))) return false;
        if (!detached)
        {
            using var access = _runtime.ExternalAccess.Open(Source);
            if (!root.MayRemove() || root.MaxNumRemove() < move.Units) return false;
        }

        if (!FreshCounter(scope, offered) || !_runtime.Grids.TryGetNode(move.Drive, out var node) || node == null || !node.IsOnline ||
            node.Grid is not IGridControllerIdentity identity || !ReferenceEquals(identity.Controller, move.Controller)) return false;

        if (!TryReadRoots(scope, move.Controller, root, out var roots, out var sourceFound, out var rootInSource) ||
            !sourceFound || (detached ? rootInSource : !rootInSource)) return false;

        var rows = NewRows();
        foreach (var other in roots)
        {
            if (!ReadTree(scope, other, out var stock, price: false)) continue;
            foreach (var entry in stock) rows.Add(entry);
        }

        if (!ReadTree(scope, root, out var tree, allowDetached: detached) ||
            !Equals(_targets.Occupied.GetValue(offered), _targets.Occupied.GetValue(tree[0])) ||
            _targets.SameFacts.Invoke(null, new[] { offered, tree[0], true }) is not true) return false;

        // The original network has already been verified. Include the detached root only as the unit about to be
        // removed. SaleRules debits the whole tree together by type and variant.
        foreach (var entry in tree) rows.Add(entry);
        var rules = MakeRules(rows);
        return PassesRootRules(scope, rules, tree[0]!, root, tree.Count) && Equals(Check(scope, rules, tree[0]!), _targets.None) &&
            ContentsMatch(move) && Fresh(scope) && move.SourceStillLinked();
    }

    private bool AcceptPlaced(Scope scope, object offered, GameItem item, int units, bool merged)
    {
        if (!scope.Fill && !scope.BudgetFilter) return true;
        if (!Fresh(scope) || !ShopAssistPlacementPolicy.FitsBudget(item.GetNegociatedValue(), units, scope.Budget, scope.Fill, scope.BudgetFilter))
            return false;
        return merged ? Equals(_targets.Price.GetValue(offered), item.GetNegociatedValue()) : FreshCounter(scope, offered, item);
    }

    private Scope? Capture(object game, bool automatic, bool budgetRun)
    {
        var policy = _policy();
        if (!_active || _targets.Store.GetValue(game) is not PlayerStore store ||
            _targets.Entry.GetValue(game) is not EmporiumEntry entry || entry == null ||
            !ReferenceEquals(entry, EmporiumEntry.Instance) || entry.invElement == null || entry.backInvinvElement == null ||
            _targets.Client.GetValue(game) is not StoreClient client || store.currentClientInstance is not { } visit ||
            !ReferenceEquals(visit.GetClientBlueprint(), client) ||
            _targets.CurrentOptions.GetValue(null) is not { } options ||
            !policy.AllowsSource(automatic, _targets.Auto.Invoke(options, null) is true) ||
            _targets.Ready.Invoke(game, new object[] { automatic }) != null ||
            !ReferenceEquals(_targets.CurrentStore.Invoke(null, null), store) ||
            !ReferenceEquals(_targets.SupplyOwner.GetValue(null), store) || _targets.SupplyError.GetValue(null) != null ||
            _targets.ProtectionActive.Invoke(null, null) is not true || _targets.ProtectionError.GetValue(null) != null ||
            _targets.SupplyBook.Invoke(null, null) is not { } book ||
            _targets.Order.Invoke(options, null) is not { } order ||
            _targets.PhysicalRules.Invoke(game, null) is not { } rules || _targets.Remaining.GetValue(rules) is not long budget)
            return null;

        return new Scope(game, store, entry, entry.invElement, entry.backInvinvElement, client, visit, options, book, order,
            (int)_targets.Revision.Invoke(game, null)!, budget, automatic, budgetRun,
            (automatic || budgetRun) && _targets.Fill.Invoke(game, null) is true,
            _targets.BudgetFilter.Invoke(options, null) is true, policy);
    }

    private bool Fresh(Scope scope) => Capture(scope.Game, scope.Auto, scope.BudgetRun) is { } current && current.Matches(scope);

    private bool WaitForNextFrame(object game)
    {
        _targets.SetPending.Invoke(game, new object[] { true });
        return false;
    }

    private Placement NewPlacement(Scope scope) => new(scope, ReadRoots(scope), NewRows(), NewRows(), NewRows());

    private bool SourcesMatch(Placement placement)
    {
        var current = ReadRoots(placement.Scope);
        return current.Count == placement.SourceFacts.Count && current.All(root =>
            placement.SourceFacts.TryGetValue(root, out var original) &&
            ReferenceEquals(original.Page, root.parentInventory) && original.Units == root.unitCount);
    }

    private List<GameItem> ReadRoots(Scope scope) => TryReadRoots(scope, null, null, out var roots, out _, out _) ? roots :
        throw new InvalidOperationException("a shop network could not be read");

    private bool TryReadRoots(Scope scope, GameItem? controller, GameItem? candidate, out List<GameItem> roots,
        out bool sourceFound, out bool rootInSource)
    {
        sourceFound = false;
        rootInSource = false;
        roots = new List<GameItem>();
        var seen = new HashSet<GameItem>(Identity);
        var output = new List<GameItem>();
        foreach (var grid in _runtime.Grids.FindOnlineGrids(scope.Source))
        {
            if (!grid.IsOnline) return false;
            output.Clear();
            var status = grid.GetStorageService().GetInventory().GetStoredRoots(output);
            if (status != StorageStatus.Done) return false;
            var source = controller != null && grid is IGridControllerIdentity identity && ReferenceEquals(identity.Controller, controller);
            sourceFound |= source;
            foreach (var root in output)
            {
                if (root == null) continue;
                if (ReferenceEquals(root, candidate))
                {
                    if (!source) return false;
                    rootInSource = true;
                    continue;
                }
                if (seen.Add(root)) roots.Add(root);
            }
        }

        return true;
    }

    private bool ReadTree(Scope scope, GameItem root, out IList rows, bool price = true, bool allowDetached = false)
    {
        rows = NewRows();
        var descendants = SnapshotContents(root);
        if (descendants == null || (root.parentInventory is { } parent ? !Owns(parent, root) : !allowDetached) ||
            ReadRow(scope, root, isRoot: true, price) is not { } rootRow) return false;
        rows.Add(rootRow);
        foreach (var item in descendants.Keys)
        {
            if (GeneralHelper.IsItemLocked(item) || ItemPinHelper.IsPinned(item) ||
                _targets.Registered.Invoke(scope.Book, new object[] { item }) is not false ||
                ReadRow(scope, item, isRoot: false, price: false) is not { } row) return false;
            rows.Add(row);
        }

        return true;
    }

    private object? ReadRow(Scope scope, GameItem item, bool isRoot, bool price)
    {
        if (item is GameItemElement element && element.IsDestroyed() || string.IsNullOrEmpty(item.identifier) || item.unitCount <= 0 || item.IsTag("ITEM_HIDDEN_TAG") ||
            DebrisHelper.IsDebris(item) || GeneralHelper.IsDisplayOnly(item)) return null;
        if (_targets.ReadStock.Invoke(scope.Game, new object[] { item, isRoot && price }) is not { } row ||
            _targets.DemandFailed.GetValue(row) is true || _targets.HighlightOnly.GetValue(row) is true ||
            _targets.ProtectionError.GetValue(null) != null ||
            _targets.Owned.GetValue(row) is not true || _targets.Quantity.GetValue(row) is not int units || units != item.unitCount ||
            _targets.Key.GetValue(row) is not long key || key == 0 || _targets.Id.GetValue(row) is not string id || id != item.identifier)
            return null;

        // Source availability comes from readable digital storage, independently of the helper's physical location classification.
        _targets.InStock.SetValue(row, true);
        _targets.OnCounter.SetValue(row, false);
        if (isRoot)
        {
            _targets.Parent.SetValue(row, 0L);
            _targets.ParentPage.SetValue(row, -1);
            _targets.ParentConfirmation.SetValue(row, string.Empty);
            if (price) _targets.Occupied.SetValue(row, _targets.Cells.Invoke(null, new object?[] { item.modifiedShape }));
        }

        return row;
    }

    private object Check(Scope scope, object rules, object row)
    {
        return _targets.Check.Invoke(rules, new[] { row, scope.Options, false, false, true }) ?? _targets.SourceUnavailable;
    }

    private bool PassesRootRules(Scope scope, object rules, object row, GameItem root, int rowCount)
    {
        var units = root.unitCount;
        if (!scope.Policy.AllowsRoot(units, rowCount > 1, root.IsTag("CONTAINER_TAG"), scope.Fill, scope.Client.isRequireVariety) ||
            _targets.Price.GetValue(row) is not long price || !ShopAssistPlacementPolicy.FitsBudget(price, units, scope.Budget, scope.Fill, scope.BudgetFilter) ||
            _targets.MaxRemovable.Invoke(rules, new[] { row, scope.Options }) is not int max || max < units ||
            _targets.Policy.Invoke(scope.Game, new[] { row, rules }) is not false ||
            GeneralHelper.IsItemLocked(root) || ItemPinHelper.IsPinned(root) || _targets.Registered.Invoke(scope.Book, new object[] { root }) is not false)
            return false;
        if (scope.Fill && scope.Client.isRequireVariety && scope.Client.IsItemInVarietyList(root)) return false;
        return true;
    }

    private bool FreshCounter(Scope scope, object row, GameItem? added = null)
    {
        if (_targets.Items.GetValue(scope.Game) is not IList items ||
            _targets.Native.GetValue(scope.Game) is not Dictionary<long, GameItem> native) return false;
        var freshRows = NewRows();
        var live = new HashSet<GameItem>(Identity);
        foreach (var cached in items)
        {
            if (cached == null || _targets.OnCounter.GetValue(cached) is not true) continue;
            if (_targets.Key.GetValue(cached) is not long key || !native.TryGetValue(key, out var item)) return false;
            if (ReferenceEquals(item, added)) continue;
            if (_targets.ReadStock.Invoke(scope.Game, new object[] { item, true }) is not { } fresh ||
                _targets.OnCounter.GetValue(fresh) is not true || _targets.DemandFailed.GetValue(fresh) is true) return false;
            if (scope.Fill && scope.Client.isRequireVariety && _targets.Owned.GetValue(fresh) is true &&
                Equals(_targets.Id.GetValue(fresh), _targets.Id.GetValue(row))) return false;
            live.Add(item);
            freshRows.Add(fresh);
        }

        foreach (var inventory in new[] { scope.Destination, scope.Entry.frontInvinvElement, scope.Entry.backInvinvElementCounter })
            if (inventory != null && inventory.childItems.Any(item => item == null || !ReferenceEquals(item, added) && !live.Contains(item))) return false;
        var budget = scope.Client.useClientBudget ? (long?)scope.Client.GetBudget() : null;
        var physical = _targets.NewRules.Invoke(new object?[] { freshRows, budget });
        return _targets.Remaining.GetValue(physical) is long remaining && remaining == scope.Budget;
    }

    private bool CanMerge(Scope scope, GameItem root, GameItem target)
    {
        if (!Fresh(scope) || SnapshotContents(root) is not { Count: 0 } || SnapshotContents(target) is not { Count: 0 } ||
            GeneralHelper.IsItemLocked(target) || !GeneralHelper.IsItemEffectivelyOwned(target) ||
            _targets.Registered.Invoke(scope.Book, new object[] { target }) is not false ||
            _targets.ReadStock.Invoke(scope.Game, new object[] { target, true }) is not { } row ||
            _targets.DemandFailed.GetValue(row) is true || _targets.OnCounter.GetValue(row) is not true ||
            _targets.ProtectionFixed.GetValue(row) is not false || _targets.ProtectionForbidden.GetValue(row) is not false ||
            _targets.ProtectionError.GetValue(null) != null) return false;
        return _targets.Price.GetValue(row) is long price && price >= 0 && price == root.GetNegociatedValue();
    }

    private bool CheckDisputed(Scope scope)
    {
        if (!Disputes.TryGetValue(scope.Store, out var disputed)) return true;
        if (!disputed.SourceStillLinked() || disputed.Restored?.Invoke() != true ||
            !_runtime.Grids.TryGetNodeOfStored(disputed.Root, out var node) || node == null || !node.IsOnline ||
            !ReferenceEquals(node.Owner, disputed.Drive) || node.Grid is not IGridControllerIdentity identity ||
            !ReferenceEquals(identity.Controller, disputed.Controller) ||
            !TryReadRoots(scope, disputed.Controller, disputed.Root, out _, out _, out var rootInSource) || !rootInSource ||
            !disputed.SourceStillLinked()) return false;
        Disputes.Remove(scope.Store);
        return true;
    }

    private static bool SourceLinked(GameInventory page, GameItem cell, GameSlotInventory bay, GameItem drive) =>
        ReferenceEquals(page.GetParentItem(), cell) && Owns(bay, cell) && ReferenceEquals(bay.childItem, cell) &&
        ReferenceEquals(bay.GetParentItem(), drive);

    private static bool Owns(GameInventory inventory, GameItem root) => ReferenceEquals(root.parentInventory, inventory) &&
        inventory.childItems.Any(item => ReferenceEquals(item, root)) && (root is not GameItemElement element || !element.IsDestroyed());

    private static bool SameSourceSlot(GameInventory page, GameItem root, int units, GridShape shape) =>
        Owns(page, root) && root.unitCount == units && root.modifiedShape.minX == shape.minX && root.modifiedShape.minY == shape.minY &&
        root.modifiedShape.orientation == shape.orientation && root.modifiedShape.flipped == shape.flipped;

    private static bool AtDestination(Disputed move) => move.Target == null
        ? Owns(move.Destination, move.Root) && move.Root.unitCount == move.Units && ContentsMatch(move)
        : Owns(move.Destination, move.Target) && (long)move.Target.unitCount - move.TargetUnits == move.Units &&
            move.Root.unitCount == 0 && move.Root.parentInventory == null;

    private static Dictionary<GameItem, (GameInventory Page, int Units)>? SnapshotContents(GameItem root)
    {
        var contents = new Dictionary<GameItem, (GameInventory Page, int Units)>(Identity);
        var seen = new HashSet<GraphNodeStorage>(Identity) { root };
        var pending = new Queue<GraphNodeStorage>();
        pending.Enqueue(root);
        while (pending.Count > 0)
        {
            var node = pending.Dequeue();
            if (node is GameItem item && !ReferenceEquals(item, root))
            {
                if (item.parentInventory is not { } page || !Owns(page, item) ||
                    page.GetParentItem() is not { } owner || !ReferenceEquals(owner, root) && !contents.ContainsKey(owner))
                    return null;
                contents.Add(item, (page, item.unitCount));
            }

            if (node.children == null) return null;
            foreach (var child in node.children)
            {
                if (child == null || !seen.Add(child)) return null;
                pending.Enqueue(child);
            }
        }

        return contents;
    }

    private static bool ContentsMatch(Disputed move) => SnapshotContents(move.Root) is { } current &&
        current.Count == move.Contents.Count && current.All(pair => move.Contents.TryGetValue(pair.Key, out var original) &&
            ReferenceEquals(original.Page, pair.Value.Page) && original.Units == pair.Value.Units);

    private IList NewRows() => (IList)Activator.CreateInstance(_targets.Rows)!;

    private object MakeRules(IList rows) => _targets.NewRules.Invoke(new object?[] { rows, null });

    private void Sort(IList rows, object order) => _targets.Sort.Invoke(null, new[] { rows, order });

    private bool Precedes(IList pair, object order, object digital, object physical)
    {
        // Native Key is only a deterministic tie-breaker within each source.
        if (Equals(_targets.Price.GetValue(digital), _targets.Price.GetValue(physical)) &&
            Equals(_targets.Id.GetValue(digital), _targets.Id.GetValue(physical)) &&
            (!_targets.Largest.Equals(order) || Equals(_targets.Occupied.GetValue(digital), _targets.Occupied.GetValue(physical))))
            return false;
        pair.Clear();
        pair.Add(physical);
        pair.Add(digital);
        Sort(pair, order);
        return ReferenceEquals(pair[0], digital);
    }

    private void ReportFailure(Placement placement, object row)
    {
        var scope = placement.Scope;
        var physical = _targets.PhysicalRules.Invoke(scope.Game, null);
        var detail = _targets.RuleDetail.Invoke(null, new[] { row, _targets.SourceUnavailable, physical, scope.Options });
        _targets.AddFailure.Invoke(_targets.Failures.GetValue(scope.Game), new[] { _targets.SourceUnavailable, row, detail });
        placement.Reported = true;
    }

    private void Warning(string code, Exception error) => _log.Warning(code, $"Shop Assist digital stocking stopped ({error.GetType().Name}).");

    private sealed class Scope
    {
        internal Scope(object game, PlayerStore store, EmporiumEntry entry, GraphNodeStorage source, GameGridInventory destination,
            StoreClient client, StoreClientInstance visit, object options, object book, object order, int revision, long budget,
            bool auto, bool budgetRun, bool fill, bool budgetFilter, ShopAssistPlacementPolicy policy)
        {
            (Game, Store, Entry, Source, Destination, Client, Visit) = (game, store, entry, source, destination, client, visit);
            (Options, Book, Order, Revision, Budget) = (options, book, order, revision, budget);
            (Auto, BudgetRun, Fill, BudgetFilter, Policy) = (auto, budgetRun, fill, budgetFilter, policy);
        }

        internal object Game { get; }
        internal PlayerStore Store { get; }
        internal EmporiumEntry Entry { get; }
        internal GraphNodeStorage Source { get; }
        internal GameGridInventory Destination { get; }
        internal StoreClient Client { get; }
        internal StoreClientInstance Visit { get; }
        internal object Options { get; }
        internal object Book { get; }
        internal object Order { get; }
        internal int Revision { get; }
        internal long Budget { get; }
        internal bool Auto { get; }
        internal bool BudgetRun { get; }
        internal bool Fill { get; }
        internal bool BudgetFilter { get; }
        internal ShopAssistPlacementPolicy Policy { get; }

        internal bool Matches(Scope other) => ReferenceEquals(Game, other.Game) && ReferenceEquals(Store, other.Store) &&
            ReferenceEquals(Entry, other.Entry) && ReferenceEquals(Source, other.Source) && ReferenceEquals(Destination, other.Destination) &&
            ReferenceEquals(Client, other.Client) && ReferenceEquals(Visit, other.Visit) && ReferenceEquals(Options, other.Options) &&
            ReferenceEquals(Book, other.Book) && Equals(Order, other.Order) && Revision == other.Revision && Budget == other.Budget &&
            Auto == other.Auto && BudgetRun == other.BudgetRun && Fill == other.Fill && BudgetFilter == other.BudgetFilter && Policy.Equals(other.Policy);
    }

    private sealed class Disputed
    {
        internal Disputed(GameItem root, GameInventory page, GameGridInventory destination,
            int units, GameItem? target, int targetUnits, Dictionary<GameItem, (GameInventory Page, int Units)> contents,
            GameItem drive, GameItem controller, GameItem cell, GameSlotInventory bay)
        {
            (Root, Page, Destination, Units, Target, TargetUnits, Contents) = (root, page, destination, units, target, targetUnits, contents);
            (Drive, Controller, _cell, _bay) = (drive, controller, cell, bay);
        }

        private readonly GameItem _cell;
        private readonly GameSlotInventory _bay;
        internal bool SourceStillLinked() => SourceLinked(Page, _cell, _bay, Drive);

        internal GameItem Drive { get; }
        internal GameItem Controller { get; }
        internal Func<bool>? Restored { get; set; }
        internal GameItem Root { get; }
        internal GameInventory Page { get; }
        internal GameGridInventory Destination { get; }
        internal int Units { get; }
        internal GameItem? Target { get; }
        internal int TargetUnits { get; }
        internal Dictionary<GameItem, (GameInventory Page, int Units)> Contents { get; }
    }

    private sealed class Placement
    {
        internal Placement(Scope scope, List<GameItem> roots, IList rows, IList offers, IList pair)
        {
            (Scope, Roots, Rows, Offers, Pair) = (scope, roots, rows, offers, pair);
            foreach (var root in roots) SourceFacts.Add(root, (root.parentInventory, root.unitCount));
        }

        internal Scope Scope { get; }
        internal List<GameItem> Roots { get; }
        internal Dictionary<GameItem, (GameInventory? Page, int Units)> SourceFacts { get; } = new(Identity);
        internal IList Rows { get; }
        internal IList Offers { get; }
        internal Dictionary<object, (GameItem Root, int Size, GridShape Shape)> ByRow { get; } = new();
        internal IList Pair { get; }
        internal object? Rules { get; set; }
        internal Queue<object>? Pending { get; set; }
        internal int Cursor { get; set; }
        internal int Next { get; set; }
        internal bool Ready { get; set; }
        internal bool Attempted { get; set; }
        internal bool Reported { get; set; }
    }

    private sealed class RootReferences : IEqualityComparer<GraphNodeStorage>
    {
        public bool Equals(GraphNodeStorage? left, GraphNodeStorage? right) => ReferenceEquals(left, right);

        public int GetHashCode(GraphNodeStorage item) => RuntimeHelpers.GetHashCode(item);
    }
}
