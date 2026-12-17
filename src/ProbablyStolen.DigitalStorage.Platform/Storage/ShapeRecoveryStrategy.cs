using System;
using System.Collections.Generic;
using System.Linq;
using ProbablyStolen.DigitalStorage.Api.Stacks;
using ProbablyStolen.DigitalStorage.Common.Application.Transfers;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage;
using ProbablyStolen.DigitalStorage.Common.Diagnostics;
using ProbablyStolen.DigitalStorage.Platform.Diagnostics;
using ProbablyStolen.DigitalStorage.Platform.Network;
using ProbablyStolen.DigitalStorage.Platform.Content;

namespace ProbablyStolen.DigitalStorage.Platform.Storage;

/// <summary>
/// Audits and repairs restored schema 2 strip roots once during late load. It is deliberately a load-only adapter:
/// normal operations continue to use <see cref="CellPages"/> and no Harmony hook is involved.
/// </summary>
internal sealed class ShapeRecoveryStrategy : ICellRecoveryStrategy
{
    private readonly CellDiagnostics _diagnostics;
    private readonly List<GameItem> _heldRecoveryItems = new();

    internal ShapeRecoveryStrategy(CellDiagnostics diagnostics)
    {
        _diagnostics = diagnostics ?? throw new ArgumentNullException(nameof(diagnostics));
    }

    public void Run()
    {
        if (SaveManager.IsDecoding) return;
        var worldItems = StoredScans.Everything(EmporiumEntry.Instance).ToArray();
        var cells = worldItems.Where(item => CellPages.Tabs(item) != null).Distinct().ToArray();

        foreach (var cell in cells) TryRecover(cell);
    }

    private bool TryRecover(GameItem cell)
    {
        // Bucket pages are owned by the fluid record, so the item shape strategy cannot relocate their roots.
        if (CellFamily.Of(cell.identifier) != CellFamily.Items || !CellHealth.Get(cell).IsMountable) return true;
        if (!CellTags.TryReadLayout(cell, out var layout))
        {
            return Fail(cell, "reason=layout_unreadable", -1, -1);
        }
        if (!CellPages.IsComplete(cell, out var linkFailure))
            return Fail(cell, linkFailure ?? "reason=page_links_unverified", -1, -1);

        var pages = CellPages.Pages(cell);
        var observations = new List<Observation>();
        var unknownFootprintPages = new HashSet<int>();
        var excluded = new HashSet<GameItem>();
        var rootReferences = new HashSet<GameItem>();
        var rootPages = new Dictionary<GameItem, int>();
        var pageViews = new List<PageView>(pages.Count);
        try
        {
            for (var pageIndex = 0; pageIndex < pages.Count; pageIndex++)
            {
                var page = pages[pageIndex];
                var geometry = layout!.Pages[pageIndex];
                var slots = new HashSet<int>();
                var slotRoots = new Dictionary<int, GameItem>();
                foreach (var item in page.childItems.ToArray())
                {
                    if (item == null)
                    {
                        unknownFootprintPages.Add(pageIndex);
                        LogRootFailure(cell, pageIndex, -1, "audit", "root_reference_missing");
                        continue;
                    }
                    if (!ReferenceEquals(item.parentInventory, page))
                    {
                        CellPages.ExcludeRoot(cell, item);
                        excluded.Add(item);
                        unknownFootprintPages.Add(pageIndex);
                        LogRootFailure(cell, pageIndex, -1, "audit", "ownership_unverified");
                        continue;
                    }
                    if (!rootReferences.Add(item))
                    {
                        CellPages.ExcludeRoot(cell, item);
                        excluded.Add(item);
                        unknownFootprintPages.Add(pageIndex);
                        if (rootPages.TryGetValue(item, out var firstPage))
                        {
                            unknownFootprintPages.Add(firstPage);
                            observations.RemoveAll(observation => ReferenceEquals(observation.Item, item));
                        }
                        LogRootFailure(cell, pageIndex, -1, "audit", "duplicate_root_reference");
                        _diagnostics.Once(cell, LogVerbosity.Error, "cell_recovery_root_retention_failed",
                            "Native ownership of a duplicated root could not be verified.",
                            () => CellLogFields.For(cell, LogField.Of("page", pageIndex), LogField.Of("slot", -1),
                                LogField.Of("strategy", "shape"), LogField.Of("phase", "retention_verify"),
                                LogField.Of("failure", "native_retention_unverified")),
                            new RecoveryException($"{pageIndex}:duplicate:retention:native_retention_unverified"));
                        continue;
                    }
                    rootPages.Add(item, pageIndex);
                    BoundingSize size;
                    int slot;
                    try
                    {
                        size = CellPages.SizeOf(item);
                        slot = geometry.Kind == PageKind.Strip
                            ? StripLayout.SlotIndexAt(geometry, item.modifiedShape.minX, item.modifiedShape.minY)
                            : -1;
                    }
                    catch
                    {
                        CellPages.ExcludeRoot(cell, item);
                        excluded.Add(item);
                        if (geometry.Kind == PageKind.Strip) unknownFootprintPages.Add(pageIndex);
                        LogRootFailure(cell, pageIndex, -1, "audit", "shape_unreadable");
                        continue;
                    }
                    if (item.unitCount < 1)
                    {
                        observations.Add(new Observation(item, pageIndex, page, slot, null, item.unitCount,
                            item.modifiedShape, size) { PageGeometry = geometry });
                        CellPages.ExcludeRoot(cell, item);
                        excluded.Add(item);
                        if (geometry.Kind == PageKind.Strip && slot >= 0)
                        {
                            if (!slots.Add(slot) && slotRoots.TryGetValue(slot, out var conflicting))
                            {
                                CellPages.ExcludeRoot(cell, conflicting);
                                excluded.Add(conflicting);
                                observations.RemoveAll(observation => ReferenceEquals(observation.Item, conflicting));
                            }
                            else slotRoots.TryAdd(slot, item);
                        }
                        else if (geometry.Kind == PageKind.Strip) unknownFootprintPages.Add(pageIndex);
                        _diagnostics.Once(cell, LogVerbosity.Error, "cell_recovery_root_failed", "A stored root count could not be verified.",
                            () => CellLogFields.For(cell, LogField.Of("page", pageIndex), LogField.Of("slot", slot),
                                LogField.Of("strategy", "shape"), LogField.Of("phase", "audit"),
                                LogField.Of("expected_shape", $"{geometry.SlotSize.Width}x{geometry.SlotSize.Height}"),
                                LogField.Of("actual_shape", $"{size.Width}x{size.Height}"),
                                LogField.Of("failure", "invalid_unit_count")),
                            new RecoveryException($"{pageIndex}:{slot}:audit:invalid_unit_count"));
                        continue;
                    }
                    var observation = new Observation(item, pageIndex, page, slot, null, item.unitCount,
                        item.modifiedShape, size) { PageGeometry = geometry };
                    var needsMove = NeedsMove(observation);
                    ItemKey? key;
                    var identityFailed = false;
                    try { key = StorageService.Identify(item); }
                    catch
                    {
                        key = null;
                        identityFailed = true;
                    }
                    GameItem[]? descendants = null;
                    var descendantsFailed = false;
                    if (needsMove && key != null)
                    {
                        try { descendants = GraphUtils.FindAllChildrenType<GameItem>(item).ToArray(); }
                        catch { descendantsFailed = true; }
                    }
                    if (descendantsFailed)
                    {
                        key = null;
                        identityFailed = true;
                    }
                    observation = new Observation(item, pageIndex, page, slot, key, item.unitCount,
                        item.modifiedShape, size)
                    {
                        PageGeometry = geometry,
                        Descendants = descendants
                    };
                    if (key == null)
                    {
                        CellPages.ExcludeRoot(cell, item);
                        excluded.Add(item);
                        if (geometry.Kind == PageKind.Strip && slot < 0) unknownFootprintPages.Add(pageIndex);
                        _diagnostics.Once(cell, LogVerbosity.Error, "cell_recovery_root_failed", "A stored root identity could not be verified.",
                            () => CellLogFields.For(cell, LogField.Of("page", pageIndex), LogField.Of("slot", slot),
                                LogField.Of("strategy", "shape"), LogField.Of("phase", "identify"),
                                LogField.Of("expected_shape", $"{geometry.SlotSize.Width}x{geometry.SlotSize.Height}"),
                                LogField.Of("actual_shape", $"{size.Width}x{size.Height}"),
                                LogField.Of("failure", identityFailed ? "identity_read_failed" : "identity_unavailable")),
                            new RecoveryException($"{pageIndex}:{slot}:identify:{(identityFailed ? "identity_read_failed" : "identity_unavailable")}"));
                    }
                    if (geometry.Kind == PageKind.Strip && slot >= 0 && !slots.Add(slot))
                    {
                        CellPages.ExcludeRoot(cell, item);
                        excluded.Add(item);
                        if (slotRoots.TryGetValue(slot, out var conflicting))
                        {
                            CellPages.ExcludeRoot(cell, conflicting);
                            excluded.Add(conflicting);
                            observations.RemoveAll(existing => ReferenceEquals(existing.Item, conflicting));
                        }
                        LogRootFailure(cell, pageIndex, slot, "audit", "duplicate_slot");
                        continue;
                    }
                    if (key == null) excluded.Add(item);
                    if (geometry.Kind == PageKind.Strip && slot >= 0) slotRoots[slot] = item;
                    observations.Add(observation);
                }

                if (geometry.Kind == PageKind.Strip)
                {
                    if (unknownFootprintPages.Contains(pageIndex)) slots.UnionWith(Enumerable.Range(0, geometry.SlotCount));
                    pageViews.Add(PageView.StripWithRootCount(geometry,
                        slots.OrderBy(slot => slot).Select(slot => (slot, (ItemKey?)null, 0L)), page.childItems.Count));
                }
                else pageViews.Add(PageView.Unslotted(geometry, page.childItems.Count));
            }
        }
        catch
        {
            return Fail(cell, "reason=audit_failed", -1, -1);
        }

        var candidates = observations.Where(item => item.Key != null && NeedsMove(item)).ToArray();
        var planningPages = pageViews.Select(page => page.Clone()).ToList();
        var applied = new List<AppliedMove>();
        var attempts = new List<RecoveryAttempt>();
        var journal = observations.Select(item => new Journal(item, pages[item.Page])).ToArray();
        for (var index = 0; index < candidates.Length; index++)
        {
            var entry = candidates[index];
            RecoveryRoot recoveryRoot;
            try { recoveryRoot = new RecoveryRoot(entry.Page, entry.Slot, entry.Size, entry.Key!, entry.Units); }
            catch
            {
                CellPages.ExcludeRoot(cell, entry.Item);
                excluded.Add(entry.Item);
                if (entry.PageGeometry.Kind == PageKind.Strip && entry.Slot < 0)
                    ReserveRetainedRoot(planningPages, entry.Page, -1, cell);
                LogRootFailure(cell, entry.Page, entry.Slot, "plan", "invalid_recovery_input");
                continue;
            }
            RecoveryRootPlan outcome;
            try { outcome = CellRecoveryPlanner.PlanOne(planningPages, recoveryRoot); }
            catch
            {
                CellPages.ExcludeRoot(cell, entry.Item);
                excluded.Add(entry.Item);
                if (entry.PageGeometry.Kind == PageKind.Strip && entry.Slot < 0)
                    ReserveRetainedRoot(planningPages, entry.Page, -1, cell);
                LogRootFailure(cell, entry.Page, entry.Slot, "plan", "planner_failed");
                continue;
            }
            if (!outcome.IsSafe)
            {
                CellPages.ExcludeRoot(cell, entry.Item);
                excluded.Add(entry.Item);
                if (entry.PageGeometry.Kind == PageKind.Strip && entry.Slot < 0)
                    ReserveRetainedRoot(planningPages, entry.Page, -1, cell);
                _diagnostics.Once(cell, LogVerbosity.Error, "cell_recovery_root_failed", "A stored root could not be recovered.",
                    () => CellLogFields.For(cell, LogField.Of("page", entry.Page), LogField.Of("slot", entry.Slot),
                        LogField.Of("strategy", "shape"), LogField.Of("phase", "plan"),
                        LogField.Of("expected_shape", $"{entry.PageGeometry.SlotSize.Width}x{entry.PageGeometry.SlotSize.Height}"),
                        LogField.Of("actual_shape", $"{entry.Size.Width}x{entry.Size.Height}"),
                        LogField.Of("failure", FailureCode(outcome.Failure))),
                    new RecoveryException($"{entry.Page}:{entry.Slot}:plan:{FailureCode(outcome.Failure)}"));
                continue;
            }
            if (outcome.Move is not { } move) continue;

            var attempt = new RecoveryAttempt(entry, move);
            attempts.Add(attempt);
            string failure = "recovery_failed";
            try
            {
                if (!PageOrderMatches(cell, pages, attempts)) throw new RecoveryException("page_order_changed");
                if (move.AppendPage)
                {
                    if (move.TargetPage != CellPages.Pages(cell).Count) throw new RecoveryException("append_refused");
                    if (!CellPages.TryAppendStripPage(cell, StripLayout.PageFor(move.Size), page =>
                        {
                            attempt.AppendedPage = page;
                            attempt.Target = page;
                        }))
                    {
                        attempt.AppendedPage = null;
                        if (!PageOrderMatches(cell, pages, attempts)) throw new RecoveryException("append_rollback_unverified");
                        throw new RecoveryException("append_refused");
                    }
                    if (!ReferenceEquals(attempt.AppendedPage, CellPages.Pages(cell)[move.TargetPage]))
                        throw new RecoveryException("appended_page_changed");
                }

                var livePages = CellPages.Pages(cell);
                if (move.TargetPage >= livePages.Count) throw new RecoveryException("target_page_missing");
                var target = livePages[move.TargetPage];
                attempt.Target = target;
                var targetGeometry = StripLayout.PageFor(move.Size);
                var (x, y) = StripLayout.SlotOrigin(targetGeometry, move.TargetSlot);
                var targetShape = new GridShapeBuilder(entry.Item.modifiedShape).SetPosition(x, y).Build();
                if (!Move(entry, target, targetShape)) throw new RecoveryException("native_move_refused");
                applied.Add(new AppliedMove(entry, target, targetShape, move));
                if (!Postcheck(cell, journal, applied, ExpectedPageOrder(pages, attempts), excluded))
                {
                    applied.RemoveAt(applied.Count - 1);
                    throw new RecoveryException("postcheck_failed");
                }
                RebuildPlanningPages(cell, planningPages);
            }
            catch (Exception error)
            {
                if (error is RecoveryException recoveryError) failure = recoveryError.Message;
                var rolledBack = false;
                try
                {
                    rolledBack = RollbackAttempt(cell, pages, journal, applied, attempts, attempt, excluded);
                }
                catch { }
                if (!rolledBack)
                {
                    if (!_heldRecoveryItems.Contains(entry.Item)) _heldRecoveryItems.Add(entry.Item);
                    (int Page, int Slot)? retention;
                    try { retention = FindNativeRetention(cell, entry.Item); }
                    catch { retention = null; }
                    if (retention == null)
                    {
                        try { TryRetainNativeRoot(cell, entry); }
                        catch { }
                        try { retention = FindNativeRetention(cell, entry.Item); }
                        catch { retention = null; }
                    }
                    CellPages.ExcludeRoot(cell, entry.Item);
                    excluded.Add(entry.Item);
                    if (retention == null)
                    {
                        ReserveRetainedRoot(planningPages, entry.Page, -1, cell);
                        if (attempt.Target != null)
                            ReserveRetainedRoot(planningPages, move.TargetPage, -1, cell);
                        _diagnostics.Once(cell, LogVerbosity.Error, "cell_recovery_root_retention_failed",
                            "Native ownership of a failed recovery root could not be verified.",
                            () => CellLogFields.For(cell, LogField.Of("page", entry.Page), LogField.Of("slot", entry.Slot),
                                LogField.Of("strategy", "shape"), LogField.Of("phase", "retention_verify"),
                                LogField.Of("failure", "native_retention_unverified")),
                            new RecoveryException($"{entry.Page}:{entry.Slot}:retention:native_retention_unverified"));
                    }
                    else if (retention.Value.Page != entry.Page || retention.Value.Slot != entry.Slot || entry.Slot < 0)
                    {
                        ReserveRetainedRoot(planningPages, retention.Value.Page, retention.Value.Slot, cell);
                    }
                    if (attempt.AppendedPage != null && PageOrderMatches(cell, pages, attempts.Concat(new[] { attempt }).ToArray()))
                        attempts.Add(attempt);
                }
                else
                {
                    CellPages.ExcludeRoot(cell, entry.Item);
                    excluded.Add(entry.Item);
                }
                if (entry.PageGeometry.Kind == PageKind.Strip && entry.Slot < 0)
                    ReserveRetainedRoot(planningPages, entry.Page, -1, cell);
                try { RebuildPlanningPages(cell, planningPages); }
                catch { }
                if (!rolledBack)
                {
                    (int Page, int Slot)? retained;
                    try { retained = FindNativeRetention(cell, entry.Item); }
                    catch { retained = null; }
                    if (retained == null)
                    {
                        ReserveRetainedRoot(planningPages, entry.Page, -1, cell);
                        if (attempt.Target != null) ReserveRetainedRoot(planningPages, move.TargetPage, -1, cell);
                    }
                }
                _diagnostics.Once(cell, LogVerbosity.Error, "cell_recovery_root_failed", "A stored root could not be recovered.",
                    () => CellLogFields.For(cell, LogField.Of("page", entry.Page), LogField.Of("slot", entry.Slot),
                        LogField.Of("strategy", "shape"), LogField.Of("phase", "apply_verify_rollback"),
                        LogField.Of("expected_shape", $"{entry.PageGeometry.SlotSize.Width}x{entry.PageGeometry.SlotSize.Height}"),
                        LogField.Of("actual_shape", $"{entry.Size.Width}x{entry.Size.Height}"),
                        LogField.Of("failure", failure)),
                    new RecoveryException($"{entry.Page}:{entry.Slot}:apply_verify_rollback:{failure}"));
            }
        }

        var expectedPages = ExpectedPageOrder(pages, attempts);
        foreach (var move in applied.ToArray())
        {
            if (AppliedRootMatches(cell, move)) continue;
            CellPages.ExcludeRoot(cell, move.Entry.Item);
            excluded.Add(move.Entry.Item);
            LogRootFailure(cell, move.Entry.Page, move.Entry.Slot, "verify", "postcheck_failed");
        }
        bool topologyVerified;
        try { topologyVerified = Postcheck(cell, journal, applied, expectedPages, excluded); }
        catch { topologyVerified = false; }
        if (!topologyVerified)
        {
            _diagnostics.Once(cell, LogVerbosity.Error, "cell_recovery_verify_failed",
                "Independent roots remain available, but recovery topology verification failed.",
                () => CellLogFields.For(cell, LogField.Of("strategy", "shape"), LogField.Of("phase", "verify"),
                    LogField.Of("failure", "postcheck_failed")),
                new RecoveryException("cell:verify:postcheck_failed"));
        }
        BasicCellHandler.Instance.InvalidateWithRoots(cell);
        return true;
    }

    private bool Move(Observation entry, GameGridInventory target, GridShape targetShape)
    {
        var source = entry.Item.parentInventory;
        if (source == null || !ReferenceEquals(source, entry.SourcePage) || !source.childItems.Contains(entry.Item))
            return false;
        if (ReferenceEquals(entry.SourcePage, target))
        {
            if (!target.CheckShapePlacement(entry.Item, targetShape, new List<GameItem> { entry.Item })) return false;
            entry.Item.modifiedShape = targetShape;
            if (OwnsAt(entry.Item, target, targetShape, entry)) return true;
            entry.Item.modifiedShape = entry.OriginalShape;
            return false;
        }
        if (!target.CheckShapePlacement(entry.Item, targetShape, new List<GameItem>())) return false;

        var result = ItemMove.Run(NativeItemMove.Into(entry.Item, target, targetShape));
        return result.Outcome == ItemMoveOutcome.Moved && OwnsAt(entry.Item, target, targetShape, entry);
    }

    private bool RollbackAttempt(GameItem cell, IReadOnlyList<GameGridInventory> originalPages,
        IReadOnlyList<Journal> journal, IReadOnlyList<AppliedMove> applied, List<RecoveryAttempt> attempts,
        RecoveryAttempt current, HashSet<GameItem> excluded)
    {
        var restored = GuardedRestore(current.Entry, cell, current.Target);
        if (current.Move.AppendPage)
        {
            if (restored && current.AppendedPage != null)
                restored = CellPages.TryRemoveEmptyTailStripPage(cell, current.Move.TargetPage,
                    current.Move.Size, current.AppendedPage);
            else if (current.AppendedPage != null)
                restored = false;
        }
        attempts.Remove(current);
        if (!restored || !PageOrderMatches(cell, originalPages, attempts)) return false;
        return Postcheck(cell, journal, applied, ExpectedPageOrder(originalPages, attempts), excluded);
    }

    private static bool GuardedRestore(Observation entry, GameItem cell, GameGridInventory? attemptedTarget)
    {
        var pages = CellPages.Pages(cell);
        if (entry.Page >= pages.Count || !ReferenceEquals(pages[entry.Page], entry.SourcePage) ||
            entry.Item is GameItemElement element && element.IsDestroyed() ||
            entry.Item.unitCount != entry.Units || !DescendantsMatch(entry) || entry.Key != null &&
            (StorageService.Identify(entry.Item) is not { } key || !key.Equals(entry.Key)))
            return false;
        var source = entry.SourcePage;
        if (ReferenceEquals(entry.Item.parentInventory, source) && source.childItems.Contains(entry.Item))
        {
            entry.Item.modifiedShape = entry.OriginalShape;
            return OwnsAt(entry.Item, source, entry.OriginalShape, entry);
        }
        if (entry.Item.parentInventory != null &&
            (!ReferenceEquals(entry.Item.parentInventory, attemptedTarget) || attemptedTarget == null ||
                !attemptedTarget.childItems.Contains(entry.Item))) return false;
        if (attemptedTarget != null && ReferenceEquals(entry.Item.parentInventory, attemptedTarget) &&
            !attemptedTarget.Expel(entry.Item)) return false;
        if (entry.Item.parentInventory != null || source.childItems.Contains(entry.Item)) return false;

        entry.Item.modifiedShape = entry.OriginalShape;
        source.UncheckedAccept(entry.Item);
        return OwnsAt(entry.Item, source, entry.OriginalShape, entry);
    }

    private static bool TryRetainNativeRoot(GameItem cell, Observation entry)
    {
        var pages = CellPages.Pages(cell);
        if (entry.Page < 0 || entry.Page >= pages.Count || !ReferenceEquals(pages[entry.Page], entry.SourcePage))
            return false;
        if (pages.Any(page => page.childItems.Any(item => ReferenceEquals(item, entry.Item))) ||
            entry.Item.parentInventory != null)
            return false;

        entry.Item.modifiedShape = entry.OriginalShape;
        entry.SourcePage.UncheckedAccept(entry.Item);
        return FindNativeRetention(cell, entry.Item) is { } retention && retention.Page == entry.Page &&
            ReferenceEquals(entry.Item.parentInventory, entry.SourcePage);
    }

    private static (int Page, int Slot)? FindNativeRetention(GameItem cell, GameItem root)
    {
        var pages = CellPages.Pages(cell);
        var foundPage = -1;
        for (var page = 0; page < pages.Count; page++)
        {
            var occurrences = pages[page].childItems.Count(item => ReferenceEquals(item, root));
            if (occurrences == 0) continue;
            if (occurrences != 1 || foundPage >= 0 || !ReferenceEquals(root.parentInventory, pages[page])) return null;
            foundPage = page;
        }
        if (foundPage < 0) return null;
        if (!CellTags.TryReadLayout(cell, out var layout) || foundPage >= layout!.Pages.Count) return null;
        var geometry = layout.Pages[foundPage];
        var slot = geometry.Kind == PageKind.Strip
            ? StripLayout.SlotIndexAt(geometry, root.modifiedShape.minX, root.modifiedShape.minY)
            : -1;
        return (foundPage, slot);
    }

    private static bool AppliedRootMatches(GameItem cell, AppliedMove move)
    {
        try
        {
            var retention = FindNativeRetention(cell, move.Entry.Item);
            return retention is { } location && location.Page == move.Move.TargetPage &&
                ReferenceEquals(move.Entry.Item.parentInventory, move.Target) &&
                OwnsAt(move.Entry.Item, move.Target, move.Shape, move.Entry);
        }
        catch { return false; }
    }

    private static void RebuildPlanningPages(GameItem cell, List<PageView> pages)
    {
        if (!CellTags.TryReadLayout(cell, out var layout) || !CellPages.IsComplete(cell))
            throw new RecoveryException("planning_layout_unavailable");
        var nativePages = CellPages.Pages(cell);
        var rebuilt = new List<PageView>(nativePages.Count);
        for (var pageIndex = 0; pageIndex < nativePages.Count; pageIndex++)
        {
            var geometry = layout!.Pages[pageIndex];
            var native = nativePages[pageIndex];
            if (geometry.Kind != PageKind.Strip)
            {
                rebuilt.Add(PageView.Unslotted(geometry, native.childItems.Count));
                continue;
            }

            var slots = new HashSet<int>();
            var unknownFootprint = false;
            foreach (var root in native.childItems)
            {
                if (root == null || !ReferenceEquals(root.parentInventory, native))
                {
                    unknownFootprint = true;
                    continue;
                }
                var slot = StripLayout.SlotIndexAt(geometry, root.modifiedShape.minX, root.modifiedShape.minY);
                var size = CellPages.SizeOf(root);
                if (slot < 0 || !size.Equals(geometry.SlotSize)) unknownFootprint = true;
                if (slot >= 0 && !slots.Add(slot)) unknownFootprint = true;
            }
            if (unknownFootprint) slots.UnionWith(Enumerable.Range(0, geometry.SlotCount));
            rebuilt.Add(PageView.StripWithRootCount(geometry,
                slots.OrderBy(slot => slot).Select(slot => (slot, (ItemKey?)null, 0L)), native.childItems.Count));
        }
        pages.Clear();
        pages.AddRange(rebuilt);
    }

    private static void ReserveRetainedRoot(List<PageView> pages, int page, int slot, GameItem cell)
    {
        if (!CellTags.TryReadLayout(cell, out var layout) || page >= layout!.Pages.Count) return;
        while (pages.Count <= page)
        {
            var geometry = layout!.Pages[pages.Count];
            pages.Add(geometry.Kind == PageKind.Strip
                ? PageView.Strip(geometry, Array.Empty<int>())
                : PageView.Unslotted(geometry, 0));
        }
        var view = pages[page];
        if (view.Kind != PageKind.Strip) return;
        if (slot >= 0 && slot < view.Geometry.SlotCount && !view.IsOccupied(slot))
        {
            view.Occupy(slot, null, 0);
            return;
        }
        for (var at = 0; at < view.Geometry.SlotCount; at++)
            if (!view.IsOccupied(at)) view.Occupy(at, null, 0);
    }

    private static bool Postcheck(GameItem cell, IReadOnlyList<Journal> journal, IReadOnlyList<AppliedMove> applied,
        IReadOnlyList<GameGridInventory> expectedPages, HashSet<GameItem>? excluded = null)
    {
        if (!CellPages.IsComplete(cell)) return false;
        var livePages = CellPages.Pages(cell);
        if (livePages.Count != expectedPages.Count) return false;
        for (var index = 0; index < expectedPages.Count; index++)
            if (!ReferenceEquals(livePages[index], expectedPages[index])) return false;
        var pageSet = new HashSet<GameGridInventory>(livePages);
        var locations = new Dictionary<GameItem, GameGridInventory>();
        foreach (var page in livePages)
        foreach (var item in page.childItems)
        {
            if (item == null) return false;
            if (excluded?.Contains(item) == true) continue;
            if (!locations.TryAdd(item, page)) return false;
        }
        var expectedLocationCount = journal.Count(entry => excluded?.Contains(entry.Item) != true);
        if (locations.Count != expectedLocationCount) return false;
        var appliedByRoot = applied.ToDictionary(move => move.Entry.Item);
        foreach (var entry in journal)
        {
            if (excluded?.Contains(entry.Item) == true) continue;
            if (entry.Page >= livePages.Count || !ReferenceEquals(livePages[entry.Page], entry.SourcePage)) return false;
            var moved = appliedByRoot.TryGetValue(entry.Item, out var move);
            if (moved && (move.Move.TargetPage >= livePages.Count ||
                !ReferenceEquals(livePages[move.Move.TargetPage], move.Target))) return false;
            var expectedPage = moved ? move.Target : entry.SourcePage;
            var expectedShape = moved ? move.Shape : entry.OriginalShape;
            if (!locations.TryGetValue(entry.Item, out var actualPage) || !ReferenceEquals(actualPage, expectedPage) ||
                entry.Item.parentInventory != expectedPage || entry.Item.unitCount != entry.Units ||
                !DescendantsMatch(entry) ||
                entry.Key != null && (StorageService.Identify(entry.Item) is not { } key || !key.Equals(entry.Key)) ||
                entry.Item.modifiedShape.minX != expectedShape.minX || entry.Item.modifiedShape.minY != expectedShape.minY ||
                entry.Item.modifiedShape.globalWidth != expectedShape.globalWidth ||
                entry.Item.modifiedShape.globalHeight != expectedShape.globalHeight || !pageSet.Contains(expectedPage))
                return false;
        }

        return true;
    }

    private static GameGridInventory[] ExpectedPageOrder(IReadOnlyList<GameGridInventory> originals,
        IReadOnlyList<RecoveryAttempt> attempts) => originals.Concat(attempts
            .Where(attempt => attempt.AppendedPage != null).Select(attempt => attempt.AppendedPage!)).ToArray();

    private static bool PageOrderMatches(GameItem cell, IReadOnlyList<GameGridInventory> originals,
        IReadOnlyList<RecoveryAttempt> attempts)
    {
        var pages = CellPages.Pages(cell);
        var appended = attempts.Where(attempt => attempt.AppendedPage != null)
            .Select(attempt => attempt.AppendedPage!).ToArray();
        if (pages.Count != originals.Count + appended.Length) return false;
        for (var index = 0; index < originals.Count; index++)
            if (!ReferenceEquals(pages[index], originals[index])) return false;
        for (var index = 0; index < appended.Length; index++)
            if (!ReferenceEquals(pages[originals.Count + index], appended[index])) return false;
        return true;
    }

    private static bool DescendantsMatch(Observation entry)
    {
        if (entry.Descendants == null) return true;
        var current = GraphUtils.FindAllChildrenType<GameItem>(entry.Item).ToArray();
        if (current.Length != entry.Descendants.Length) return false;
        for (var index = 0; index < current.Length; index++)
            if (!ReferenceEquals(current[index], entry.Descendants[index])) return false;
        return true;
    }

    private static bool OwnsAt(GameItem item, GameGridInventory page, GridShape shape, Observation entry) =>
        item.parentInventory == page && page.childItems.Contains(item) && item.unitCount == entry.Units &&
        (entry.Key == null || StorageService.Identify(item) is { } key && key.Equals(entry.Key)) &&
        item.modifiedShape.minX == shape.minX && item.modifiedShape.minY == shape.minY &&
        item.modifiedShape.globalWidth == shape.globalWidth && item.modifiedShape.globalHeight == shape.globalHeight;

    private static string FailureCode(RecoveryFailure failure) => failure switch
    {
        RecoveryFailure.UnknownPage => "unknown_page",
        RecoveryFailure.UnsupportedSize => "unsupported_size",
        RecoveryFailure.DuplicateSlot => "duplicate_slot",
        RecoveryFailure.Collision => "ownership_collision",
        RecoveryFailure.PageLimit => "page_limit",
        RecoveryFailure.InvalidOwnership => "invalid_ownership",
        RecoveryFailure.NativeRefused => "native_refused",
        RecoveryFailure.CallbackChangedPlacement => "callback_changed_placement",
        RecoveryFailure.RollbackFailed => "rollback_failed",
        _ => "none"
    };

    private static bool NeedsMove(Observation item) => item.PageGeometry.Kind != PageKind.Strip ||
        !item.Size.Equals(item.PageGeometry.SlotSize) || item.Slot < 0;

    private void LogRootFailure(GameItem cell, int page, int slot, string phase, string failure) =>
        _diagnostics.Once(cell, LogVerbosity.Error, "cell_recovery_root_failed", "A stored root could not be recovered.",
            () => CellLogFields.For(cell, LogField.Of("page", page), LogField.Of("slot", slot),
                LogField.Of("strategy", "shape"), LogField.Of("phase", phase), LogField.Of("failure", failure)),
            new RecoveryException($"{page}:{slot}:{phase}:{failure}"));

    private bool Fail(GameItem cell, string reason, int page, int slot)
    {
        var normalizedFailure = reason.Replace("reason=", string.Empty).ToLowerInvariant();
        _diagnostics.Once(cell, LogVerbosity.Error, "cell_recovery_audit_failed",
            "Storage recovery could not audit this cell without guessing ownership.",
            () => CellLogFields.For(cell, LogField.Of("strategy", "shape"), LogField.Of("phase", "audit"),
                LogField.Of("page", page), LogField.Of("slot", slot), LogField.Of("failure", normalizedFailure)),
            new RecoveryException($"{page}:{slot}:audit:{normalizedFailure}"));
        return true;
    }

    private class Observation
    {
        internal Observation(GameItem item, int page, GameGridInventory sourcePage, int slot, ItemKey? key, int units,
            GridShape originalShape, BoundingSize size)
        {
            Item = item;
            Page = page;
            SourcePage = sourcePage;
            Slot = slot;
            Key = key;
            Units = units;
            OriginalShape = originalShape;
            Size = size;
            PageGeometry = default;
        }

        internal GameItem Item { get; }
        internal int Page { get; }
        internal GameGridInventory SourcePage { get; }
        internal int Slot { get; }
        internal ItemKey? Key { get; }
        internal int Units { get; }
        internal GridShape OriginalShape { get; }
        internal BoundingSize Size { get; }
        internal PageGeometry PageGeometry { get; set; }
        internal GameItem[]? Descendants { get; set; }
    }

    private sealed class Journal : Observation
    {
        internal Journal(Observation source, GameGridInventory sourcePage) : base(source.Item, source.Page,
            sourcePage, source.Slot, source.Key, source.Units, source.OriginalShape, source.Size)
        {
            PageGeometry = source.PageGeometry;
            Descendants = source.Descendants;
        }
    }

    private readonly struct AppliedMove
    {
        internal AppliedMove(Observation entry, GameGridInventory target, GridShape shape, RecoveryMove move)
        {
            Entry = entry;
            Target = target;
            Shape = shape;
            Move = move;
        }

        internal Observation Entry { get; }
        internal GameGridInventory Target { get; }
        internal GridShape Shape { get; }
        internal RecoveryMove Move { get; }
    }

    private sealed class RecoveryAttempt
    {
        internal RecoveryAttempt(Observation entry, RecoveryMove move)
        {
            Entry = entry;
            Move = move;
        }

        internal Observation Entry { get; }
        internal RecoveryMove Move { get; }
        internal GameGridInventory? Target { get; set; }
        internal GameGridInventory? AppendedPage { get; set; }
    }

    private sealed class RecoveryException : Exception
    {
        internal RecoveryException(string message) : base(message) { }
    }
}
