using System;
using System.Collections.Generic;
using System.Linq;
using ProbablyStolen.DigitalStorage.Api.Config;
using ProbablyStolen.DigitalStorage.Api.Integration;
using ProbablyStolen.DigitalStorage.Api.Stacks;
using ProbablyStolen.DigitalStorage.Common.Application.Transfers;
using ProbablyStolen.DigitalStorage.Platform.Diagnostics;
using ProbablyStolen.DigitalStorage.Platform.Identity;
using ProbablyStolen.DigitalStorage.Platform.Integration;
using ProbablyStolen.DigitalStorage.Platform.Logistics;

namespace ProbablyStolen.DigitalStorage.Platform.Storage;

internal sealed partial class StorageService
{
    internal const string PartlyStoredKey = "terminal_storage_inserted_partial";
    private const string WholeStackOnlyKey = "terminal_storage_whole_stack_only";
    private const string SourceLockedKey = NetworkStoreAdmission.LockedSourceKey;
    private const string SourceIdentityKey = "terminal_storage_source_identity";
    private const string SourceFailedKey = "terminal_storage_source_failed";
    private bool _sourceTransferActive;

    internal readonly struct ImportRequest
    {
        internal ImportRequest(int? amount, InventoryPolicies.Match match, GameInventory? grid = null,
            ItemKey? key = null, Func<bool>? links = null, int sourceFloor = 0, Func<ItemKey, bool>? admits = null, bool keepContainer = false) =>
            (Amount, Match, Grid, Key, Links, SourceFloor, Admits, KeepContainer) =
            (amount, match, grid, key, links, Math.Max(0, sourceFloor), admits, keepContainer);
        internal int? Amount { get; }
        internal InventoryPolicies.Match Match { get; }
        internal GameInventory? Grid { get; }
        internal ItemKey? Key { get; }
        internal Func<bool>? Links { get; }

        /// <summary>Gets the units of the item id a bus leaves in its target grid; storing rechecks it live.</summary>
        internal int SourceFloor { get; }

        /// <summary>Gets the bus filter. Units in one container can differ, so each is checked after it is taken out.</summary>
        internal Func<ItemKey, bool>? Admits { get; }

        internal bool KeepContainer { get; }
    }

    private string? InputRefusal(GameItem root, InventoryPolicies.Match match, int? amount)
    {
        if (SaveManager.IsDecoding || match.Decision == InventoryTargetDecision.Denied || !InventoryPolicies.IsCurrent(match))
            return SourceLockedKey;
        if (!match.Claimed) return amount < root.unitCount ? WholeStackOnlyKey : null;
        if (match.Transfer == InventoryTransferMode.Refused)
            return SourceLockedKey;
        if (match.Container != null) return amount <= 0 ? SourceLockedKey : ContentsRefusal(match);
        if (BusItemExtractionGuard.SourceRefusal(root) is { } refusal) return refusal;
        var available = Math.Min(root.unitCount, root.MaxNumRemove());
        if (amount <= 0 || available <= 0 || match.Transfer == InventoryTransferMode.Whole && available < root.unitCount)
            return SourceLockedKey;
        if (match.Transfer == InventoryTransferMode.Whole && amount < root.unitCount) return WholeStackOnlyKey;
        return null;
    }

    private string? PreviewInput(MountedNetwork mounted, GameItem root, InventoryPolicies.Match match)
    {
        if (!match.Claimed) return TryStore(mounted, root, Actionable.Simulate);
        if (!InventoryPolicies.IsCurrent(match)) return SourceLockedKey;
        if (match.Stock is { } stock) return PreviewContents(mounted, stock);
        if (match.Transfer == InventoryTransferMode.Whole)
        {
            var key = NativeItemIdentityReader.Read(root).Identity;
            return key == null ? SourceIdentityKey : TryStore(mounted, root, Actionable.Simulate, sourceKey: key);
        }

        GameItem? unit = null;
        try
        {
            var identity = NativeItemIdentityReader.ReadExact(root).Identity;
            if (identity == null || root.contentWindow != null) return SourceIdentityKey;
            unit = match.Policy!.CreateUnit(root);
            if (InvalidDraft(root, unit))
            {
                InventoryPolicies.Fault(match, "inventory_source_invalid_draft");
                return SourceFailedKey;
            }
            if (!InventoryPolicies.IsCurrent(match) || !IsExactUnit(root, unit, identity) || DetachedOverflowRoot.ReadIdentity(unit!) is not { } key)
                return SourceIdentityKey;
            return TryStore(mounted, unit!, Actionable.Simulate, sourceKey: key);
        }
        catch (Exception error)
        {
            InventoryPolicies.Fault(match, "inventory_source_preview_failed", error);
            return SourceFailedKey;
        }
        finally { DestroyDraft(root, unit); }
    }

    private (int Units, string? Refusal, bool Stopped) StoreInput(MountedNetwork mounted, GameItem root,
        ImportRequest request, bool automated, TransferOperation? operation)
    {
        var floor = automated ? request.SourceFloor : 0;
        if (AdmissionRefusal(mounted.Network, root) is { } rejected) return (0, rejected, false);
        var expected = request.Match;
        if (!InventoryPolicies.IsCurrent(expected)) return (0, SourceLockedKey, expected.Claimed);
        var match = InventoryPolicies.Inspect(root, automated, request.KeepContainer);
        var inspectedRevision = match.Revision;
        if (!InventoryPolicies.IsCurrent(match) || match.Decision == InventoryTargetDecision.Denied ||
            match.Transfer == InventoryTransferMode.Refused || match.Decision != expected.Decision ||
            !ReferenceEquals(match.Registration, expected.Registration))
            return (0, SourceLockedKey, !InventoryPolicies.IsCurrent(expected) && expected.Claimed);
        if (automated && !ImportSourceStillMatches(root, request)) return (0, SourceLockedKey, false);

        if (!match.Claimed)
        {
            var units = root.unitCount;
            if (request.Amount < units) return (0, WholeStackOnlyKey, false);
            string? refusal;
            if (automated)
            {
                if (BusItemExtractionGuard.Refusal(root) is { } blocked) return (0, blocked, false);
                var importRun = InventoryPolicies.Run;
                var revision = InventoryPolicies.Revision;
                bool BeforeDetach()
                {
                    if (!SameRun(importRun) || BusItemExtractionGuard.Refusal(root) != null ||
                        !ImportSourceStillMatches(root, request) || !UnclaimedImportStillMatches(root, request, units)) return false;
                    revision = InventoryPolicies.Revision;
                    return true;
                }
                bool ApproveAttach() => request.Links?.Invoke() != false && SameRun(importRun) &&
                    InventoryPolicies.Revision == revision && root.unitCount == units && root.parentInventory == null &&
                    request.Key!.Equals(Identify(root)) && PolicyStillMatches(request.Grid, InventoryUse.BusImport, match);
                refusal = TryStore(mounted, root, Actionable.Modulate, operation, request.Key,
                    new NativeItemMove.Checks(BeforeDetach, approveAttach: ApproveAttach, approveReturn: () => SameRun(importRun)));
            }
            else
            {
                var sourceInventory = root.parentInventory;
                bool BeforeDetach() => ReferenceEquals(root.parentInventory, sourceInventory) &&
                    (sourceInventory == null || HasRoot(sourceInventory, root)) &&
                    PolicyStillMatches(sourceInventory, InventoryUse.TerminalStore, match);
                refusal = TryStore(mounted, root, Actionable.Modulate, operation, checks: new NativeItemMove.Checks(
                    BeforeDetach, approveAttach: () => PolicyStillMatches(sourceInventory, InventoryUse.TerminalStore, match), approveReturn: () => SameRun(match.Run)));
            }
            return (refusal == null ? units : 0, refusal, refusal != null && _contentsUncertain);
        }

        if (!InventoryPolicies.IsCurrent(match)) return (0, SourceFailedKey, true);
        if (InputRefusal(root, match, request.Amount) is { } refusalKey) return (0, refusalKey, false);
        if (root.parentInventory is not { } source || !HasRoot(source, root)) return (0, SourceLockedKey, false);

        if (match.Container != null)
            return StoreContents(mounted, root, request, match, automated, floor, operation);

        var moved = 0;
        var run = InventoryPolicies.Run;
        bool ApproveManagedSource() => (!automated || ImportSourceStillMatches(root, request)) &&
            HasRoot(source, root) && PolicyStillMatches(source, automated ? InventoryUse.BusImport : InventoryUse.TerminalStore, match);
        _sourceTransferActive = true;
        try
        {
            using var reservation = match.Policy!.Reserve(root);
            if (reservation == null || !InventoryPolicies.IsCurrent(match)) return (0, SourceLockedKey, false);
            var requested = Math.Min(request.Amount ?? root.unitCount, root.unitCount);
            var limit = Math.Min(requested, root.MaxNumRemove());
            var logical = match.Ledger?.GetImportStock(source, root.identifier);
            if (automated) limit = Math.Min(limit, StockAboveFloor(source, root.identifier, logical, floor));
            if (limit <= 0) return (0, SourceLockedKey, false);
            if (match.Transfer == InventoryTransferMode.Whole)
            {
                if (limit < root.unitCount) return (0, SourceLockedKey, false);
                return StoreNativeWhole(mounted, root, source, match, operation, ApproveManagedSource, request.Links,
                    floor, run, inspectedRevision);
            }

            if (root.contentWindow != null || NativeItemIdentityReader.ReadExact(root).Identity is not { } identity)
                return (0, SourceIdentityKey, false);
            while (moved < limit)
            {
                if (!InventoryPolicies.IsCurrent(match)) return (moved, SourceFailedKey, true);
                if (InventoryPolicies.Revision != inspectedRevision || !HasRoot(source, root))
                    return (moved, SourceLockedKey, false);
                if (root.unitCount == 1)
                {
                    var last = StoreNativeWhole(mounted, root, source, match, operation, ApproveManagedSource, request.Links,
                        floor, run, inspectedRevision);
                    return (moved + last.Units, last.Refusal, last.Stopped);
                }
                var unit = StoreSplitUnit(mounted, root, source, identity, match, floor, operation,
                    inspectedRevision, ApproveManagedSource, request.Links);
                moved += unit.Units;
                if (unit.Refusal != null || unit.Stopped) return (moved, unit.Refusal, unit.Stopped);
            }
            return (moved, moved < requested ? SourceLockedKey : null, false);
        }
        catch (Exception error)
        {
            return (moved, FailSource(match, operation, error), true);
        }
        finally { _sourceTransferActive = false; }
    }

    private bool PolicyStillMatches(GameInventory? inventory, InventoryUse use, InventoryPolicies.Match expected)
    {
        if (!InventoryPolicies.IsCurrent(expected)) return false;
        var actual = InventoryPolicies.Classify(inventory, use);
        return actual.Decision == expected.Decision && ReferenceEquals(actual.Registration, expected.Registration) &&
            InventoryPolicies.IsCurrent(expected);
    }

    private bool ImportSourceStillMatches(GameItem root, ImportRequest request)
    {
        if (request.Links?.Invoke() == false || SaveManager.IsDecoding || request.Grid is not { } grid ||
            request.Key == null || request.Match.Claimed && !InventoryPolicies.IsCurrent(request.Match) || !HasRoot(grid, root)) return false;
        return request.Key.Equals(ImportIdentity(root, request.Match));
    }

    private bool UnclaimedImportStillMatches(GameItem root, ImportRequest request, int units)
    {
        var revision = InventoryPolicies.Revision;
        return !InventoryPolicies.Inspect(root, automated: true).Claimed && InventoryPolicies.Revision == revision &&
            !SaveManager.IsDecoding && HasRoot(request.Grid!, root) && root.unitCount == units && request.Key!.Equals(Identify(root));
    }

    internal static ItemKey? ImportIdentity(GameItem root, InventoryPolicies.Match match) =>
        !match.Claimed ? Identify(root) :
        match.Decision == InventoryTargetDecision.Managed && match.Transfer == InventoryTransferMode.Singles && match.Stock is { } stock
            ? NativeItemIdentityReader.Read(stock).Identity : NativeItemIdentityReader.Read(root).Identity;

    private (int Units, string? Refusal, bool Stopped) StoreNativeWhole(MountedNetwork mounted, GameItem root,
        GameInventory source, InventoryPolicies.Match match, TransferOperation? operation, Func<bool>? approveImport,
        Func<bool>? linked, int floor, long run, long inspectedRevision)
    {
        var units = root.unitCount;
        var uniqueId = root.uniqueId;
        var key = NativeItemIdentityReader.Read(root).Identity;
        if (key == null) return (0, SourceIdentityKey, false);
        WholeOfferDebit? debit = null;
        var paid = false;
        var uncertain = false;

        bool BeforeDetach()
        {
            debit = null;
            if (!InventoryPolicies.IsCurrent(match) || !root.MayRemove() || root.MaxNumRemove() < units ||
                floor > 0 && StockAboveFloor(source, root.identifier, match.Ledger?.GetImportStock(source, root.identifier), floor) < units)
                return false;
            if (match.Ledger is { } offers)
            {
                if (!offers.TryReadOffer(root, out var offer)) return false;
                if (offer != null)
                {
                    debit = WholeOfferDebit.Read(offer);
                    if (units != 1 || ReferenceEquals(root, offer.BackingRoot) || debit == null || !debit.MatchesOffer(root))
                        return false;
                }
            }
            return approveImport?.Invoke() != false && SameRun(run) && InventoryPolicies.IsCurrent(match) &&
                HasRoot(source, root) && root.unitCount == units &&
                root.uniqueId == uniqueId && key.Equals(NativeItemIdentityReader.Read(root).Identity) &&
                (debit == null || debit.IsLinkedAndUnchanged()) && InventoryPolicies.Revision == inspectedRevision;
        }

        void ObserveDetach()
        {
            if (debit == null) return;
            // Native detach can throw either before withdrawal or after its synchronous backing debit.
            uncertain = true;
            if (!SameRun(run)) return;
            paid = debit.WasPaid();
            uncertain = !paid && (!HasRoot(source, root) || !debit.IsLinkedAndUnchanged());
        }

        bool ApproveAttach() => linked?.Invoke() != false && SameRun(run) && InventoryPolicies.IsCurrent(match) && (debit == null || paid) &&
            root.parentInventory == null && DetachedOverflowRoot.IsLive(root) && root.unitCount == units && root.uniqueId == uniqueId &&
            key.Equals(NativeItemIdentityReader.Read(root).Identity) && InventoryPolicies.Revision == inspectedRevision;

        bool ApproveReturn() => SameRun(run) && root.unitCount == units && root.uniqueId == uniqueId &&
            (debit == null || paid || debit.IsLinkedAndUnchanged());

        var checks = new NativeItemMove.Checks(BeforeDetach, ObserveDetach, ApproveAttach, ApproveReturn);
        var refusal = TryStore(mounted, root, Actionable.Modulate, operation, key, checks);
        if (uncertain || _contentsUncertain && refusal != null) return (0, FailSource(match, operation), true);
        if (HasStoredRoot(mounted, root) && root.unitCount == units && (debit == null || paid))
            return SameRun(run) && InventoryPolicies.IsCurrent(match) ? (units, null, false) : (units, SourceFailedKey, true);

        // A paid offer returned by native recovery stays a real unit until its provider reconciles that exact pair.
        if (refusal != null && SameRun(run) && HasRoot(source, root) && root.unitCount == units) return (0, refusal, false);
        return (0, FailSource(match, operation), true);
    }

    private sealed class WholeOfferDebit
    {
        private readonly IInventoryOffer _offer;
        private readonly GameItem _root;
        private readonly GameInventory _inventory;
        private readonly ItemKey _identity;
        private readonly int _count;
        private readonly int _uniqueId;

        private WholeOfferDebit(IInventoryOffer offer, GameItem root, GameInventory inventory, ItemKey identity) =>
            (_offer, _root, _inventory, _identity, _count, _uniqueId) = (offer, root, inventory, identity, root.unitCount, root.uniqueId);

        internal static WholeOfferDebit? Read(IInventoryOffer offer)
        {
            var root = offer.BackingRoot;
            var inventory = offer.BackingInventory;
            return offer.IsLinked && HasRoot(inventory, root) &&
                NativeItemIdentityReader.ReadExact(root).Identity is { } identity
                ? new WholeOfferDebit(offer, root, inventory, identity) : null;
        }

        internal bool MatchesOffer(GameItem item) =>
            _identity.Equals(NativeItemIdentityReader.ReadExact(item).Identity);

        internal bool IsLinkedAndUnchanged() => _offer.IsLinked && SourceUnchanged(_root, _inventory, _count, _uniqueId, _identity);

        internal bool WasPaid() => _offer.WasWithdrawn && (_count > 1
            ? SourceUnchanged(_root, _inventory, _count - 1, _uniqueId, _identity)
            : _root is GameItemElement element && element.IsDestroyed() && _root.uniqueId == _uniqueId &&
              _root.parentInventory == null && !_inventory.childItems.Any(item => ReferenceEquals(item, _root)));
    }

    private (int Units, string? Refusal, bool Stopped) StoreSplitUnit(MountedNetwork mounted, GameItem root,
        GameInventory source, ItemKey identity, InventoryPolicies.Match match, int floor, TransferOperation? operation,
        long inspectedRevision, Func<bool>? approveImport = null, Func<bool>? linked = null)
    {
        var before = root.unitCount;
        var uniqueId = root.uniqueId;
        var run = InventoryPolicies.Run;
        GameItem? unit = null;
        var paid = false;
        DetachedOverflowRoot? draft = null;
        try
        {
            if (!SourceUnchanged(root, source, before, uniqueId, identity)) return (0, SourceLockedKey, false);
            unit = match.Policy!.CreateUnit(root);
            if (InvalidDraft(root, unit)) return (0, FailSource(match, operation), true);
            if (!IsExactUnit(root, unit, identity)) return (0, SourceIdentityKey, false);

            draft = new DetachedOverflowRoot(unit!, DetachedOverflowRoot.ReadIdentity, () => linked?.Invoke() != false &&
                SameRun(run) && InventoryPolicies.IsCurrent(match) && SourceUnchanged(root, source, before - 1, uniqueId, identity) &&
                InventoryPolicies.Revision == inspectedRevision);
            if (draft.Identify() == null) return (0, SourceIdentityKey, false);
            if (mounted.Cells.Count == 0) return (0, "terminal_storage_reject_no_cell", false);
            if (!root.MayRemove() || root.MaxNumRemove() < 1 ||
                floor > 0 && StockAboveFloor(source, root.identifier, match.Ledger?.GetImportStock(source, root.identifier), floor) == 0 ||
                approveImport?.Invoke() == false)
                return (0, SourceLockedKey, false);

            // The native count setter is an auto-property on both builds. Its SetUnitCount helper additionally
            // runs Validate callbacks, so refresh after the debit and settlement have both been observed.
            if (!SameRun(run) || !InventoryPolicies.IsCurrent(match) || before <= 1 ||
                !SourceUnchanged(root, source, before, uniqueId, identity) || !draft.IsExactDraft(identity, null) ||
                InventoryPolicies.Revision != inspectedRevision)
                return (0, SourceLockedKey, false);
            if (AdmissionRefusal(mounted.Network, root) != null || !InventoryPolicies.IsCurrent(match))
                return (0, SourceLockedKey, false);
            root.unitCount = before - 1;
            paid = true;

            string? refusal = null;
            var placedUnits = 0L;
            Exception? error = null;
            try
            {
                var result = mounted.Storage.Insert(draft, Actionable.Modulate, Player);
                placedUnits = result.InsertedUnits;
                if (placedUnits == 0) refusal = MessageKey(result.StoppedBy, operation);
            }
            catch (Exception placementError) { error = placementError; }

            if (SameRun(run) && draft.Observe() == OverflowOutcome.Stored && draft.IsExactDraft(identity, unit!.parentInventory))
            {
                error ??= draft.Error;
                if (placedUnits != 1) error ??= new InvalidOperationException("Confirmed placement was not counted as one unit.");
                error = RefreshSource(root, source, error);
                if (SameRun(run) && draft.Observe() == OverflowOutcome.Stored && draft.IsExactDraft(identity, unit.parentInventory))
                {
                    var changed = !InventoryPolicies.IsCurrent(match) || !SourceUnchanged(root, source, before - 1, uniqueId, identity);
                    return error == null && !changed ? (1, null, false) : (1, FailSource(match, operation, error), true);
                }
                error ??= new InvalidOperationException("Confirmed draft ownership changed during source refresh.");
            }

            var unexpected = error != null || draft.Error != null || unit!.parentInventory != null;
            var refunded = RefundSplit(root, source, identity, before, uniqueId, run, match, draft);
            if (refunded && !unexpected && draft.Error == null) return (0, refusal ?? NoSpaceKey, false);
            return (0, FailSource(match, operation, error ?? draft.Error), true);
        }
        catch (Exception error)
        {
            // Once debited, a draft may already have left the network. Never grant a refund based on an exception.
            if (paid && draft != null)
            {
                try { RefundSplit(root, source, identity, before, uniqueId, run, match, draft); }
                catch (Exception recoveryError) { draft.Record(recoveryError); }
            }
            return (0, FailSource(match, operation, error), true);
        }
        finally { if (!paid) DestroyDraft(root, unit); }
    }

    private bool RefundSplit(GameItem root, GameInventory source, ItemKey identity, int before, int uniqueId, long run,
        InventoryPolicies.Match match, DetachedOverflowRoot draft)
    {
        if (!SameRun(run)) return false;
        var item = draft.Item;
        var owner = item.parentInventory;
        if (owner != null && !SourceUnchanged(root, source, before - 1, uniqueId, identity)) return false;
        var originalShape = item.modifiedShape;
        if (owner != null && !draft.IsPlacementInventory(owner))
        {
            var revision = InventoryPolicies.Revision;
            if (!InventoryPolicies.IsCurrent(match) || InventoryPolicies.Inspect(item, automated: false).Claimed ||
                InventoryPolicies.Revision != revision) return false;
        }
        var sourceCount = owner == null ? root.unitCount : before - 1;
        if (!SameRun(run) || sourceCount == int.MaxValue || !draft.IsExactDraft(identity, owner) ||
            !SourceUnchanged(root, source, sourceCount, uniqueId, identity)) return false;
        if (owner != null)
        {
            try { owner.Expel(item); }
            catch (Exception error) { draft.Record(error); }
            if (owner.childItems.Any(candidate => ReferenceEquals(candidate, item))) return false;
        }
        if (!SameRun(run) || !draft.IsExactDraft(identity, null)) return false;
        if (!SourceUnchanged(root, source, sourceCount, uniqueId, identity))
        {
            if (owner != null && originalShape != null) ItemMove.Recover(NativeItemMove.ReturnTo(item, owner, originalShape,
                    new NativeItemMove.Checks(approveReturn: () => SameRun(run) && draft.IsExactDraft(identity, null))));
            return false;
        }

        // A placement probe may have moved other units from this root. Credit only the recovered unit.
        item.unitCount = 0;
        root.unitCount = sourceCount + 1;
        try { item.Destroy(); }
        catch (Exception error) { draft.Record(error); }
        if (SameRun(run) && RefreshSource(root, source, null) is { } refreshError) draft.Record(refreshError);
        return true;
    }

    private bool SameRun(long run) => !SaveManager.IsDecoding && InventoryPolicies.Run == run;

    private static Exception? RefreshSource(GameItem root, GameInventory source, Exception? error)
    {
        try { if (HasRoot(source, root)) root.Validate(); }
        catch (Exception refreshError) { error ??= refreshError; }
        return error;
    }

    private string FailSource(InventoryPolicies.Match match, TransferOperation? operation, Exception? error = null)
    {
        _contentsUncertain = true;
        if (error != null) operation?.Record(error);
        InventoryPolicies.Fault(match, "inventory_source_transfer_stopped", error);
        return SourceFailedKey;
    }

    private static bool SourceUnchanged(GameItem root, GameInventory source, int units, int uniqueId, ItemKey identity) =>
        HasRoot(source, root) && root.unitCount == units && root.uniqueId == uniqueId &&
        identity.Equals(NativeItemIdentityReader.ReadExact(root).Identity);

    private int StockAboveFloor(GameInventory source, string itemId, int? logical, int floor)
    {
        if (floor == 0 && !logical.HasValue) return int.MaxValue;
        var total = logical ?? source.childItems.Where(item => item != null && ReferenceEquals(item.parentInventory, source))
            .Select(item => InventoryPolicies.StockOf(item) ?? item)
            .Where(item => item.identifier == itemId && item.unitCount > 0).Sum(item => (long)item.unitCount);
        return (int)Math.Min(int.MaxValue, Math.Max(0, total - floor));
    }

    private static bool HasRoot(GameInventory source, GameItem root) => DetachedOverflowRoot.IsLive(root) &&
        ReferenceEquals(root.parentInventory, source) && source.childItems.Any(item => ReferenceEquals(item, root));

    private static bool HasStoredRoot(MountedNetwork mounted, GameItem root) =>
        root.parentInventory is { } page && HasRoot(page, root) && IsStoredIn(root, mounted.Cells);

    private static bool InvalidDraft(GameItem root, GameItem? unit) =>
        unit != null && (ReferenceEquals(root, unit) || unit.parentInventory != null);

    private static bool IsExactUnit(GameItem root, GameItem? unit, ItemKey identity)
    {
        if (unit == null || unit.unitCount != 1 ||
            !DetachedOverflowRoot.IsLive(unit) || !identity.Equals(NativeItemIdentityReader.ReadExact(unit).Identity)) return false;
        var sourceShape = root.shape;
        var unitShape = unit.shape;
        if (sourceShape == null || unitShape == null || sourceShape.width != unitShape.width || sourceShape.height != unitShape.height)
            return false;
        for (var y = 0; y < sourceShape.height; y++)
            for (var x = 0; x < sourceShape.width; x++)
                if (sourceShape.GetLocal(x, y) != unitShape.GetLocal(x, y)) return false;
        return true;
    }

    private static void DestroyDraft(GameItem root, GameItem? draft)
    {
        if (!ReferenceEquals(root, draft) && draft is GameItemElement element && element.parentInventory == null &&
            !element.IsDestroyed()) element.Destroy();
    }
}
