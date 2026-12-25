using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Runtime.CompilerServices;
using ProbablyStolen.DigitalStorage.Api.Stacks;
using ProbablyStolen.DigitalStorage.Api.Storage;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage;
using ProbablyStolen.DigitalStorage.Common.Diagnostics;
using ProbablyStolen.DigitalStorage.Platform.Diagnostics;

namespace ProbablyStolen.DigitalStorage.Platform.Storage;

/// <summary>
/// Native page operations on one storage cell item. Pages are locked <see cref="GameGridInventory"/>s inside a
/// <see cref="MachineryTabs"/> on the cell's pages panel (found by role, before the module bay in save order), so the
/// native save graph stores their items.
/// Page sizes follow the cell's layout descriptor: page 0 is the empty 12x12 anchor, schema 1 pages are 12x12, and
/// strip pages are one row of N slots. Items move with the native placement sequence (Expel, then set
/// <c>modifiedShape</c>, then UncheckedAccept, as in <c>ItemMultiSelectHandler.CommitPrecisePlacement</c>); those calls
/// bypass the page locks.
/// </summary>
internal static partial class CellPages
{
    /// <summary>
    /// The pages panel role. It must not be <c>"storage"</c>: the native <c>StorageExpansionHelper.InitTabNames</c>
    /// looks that role up on every decoded item and would take over the tab captions.
    /// </summary>
    internal const string PanelRole = "digital_storage.pages";

    private static readonly ConditionalWeakTable<GameItem, PageSetSwap<MachineryTabs>> Swaps = new();
    private static readonly ConditionalWeakTable<GameItem, ExcludedRoots> Excluded = new();

    internal static bool IsExcludedRoot(GameItem cell, GameItem root) =>
        Excluded.TryGetValue(cell, out var roots) && roots.Items.Contains(root);

    internal static bool HasExcludedRoots(GameItem cell) =>
        Excluded.TryGetValue(cell, out var roots) && roots.Items.Count > 0;

    internal static void ExcludeRoot(GameItem cell, GameItem root)
    {
        if (Excluded.GetValue(cell, _ => new ExcludedRoots()).Items.Add(root))
            BasicCellHandler.Instance.InvalidateWithRoots(cell);
    }

    // A cold read judges every root before publishing. Excluding during the walk would invalidate that read.
    internal static void ExcludeRoots(GameItem cell, HashSet<GameItem> roots)
    {
        if (roots.Count == 0) return;
        var excluded = Excluded.GetValue(cell, _ => new ExcludedRoots()).Items;
        roots.ExceptWith(excluded);
        if (roots.Count == 0) return;
        excluded.UnionWith(roots);
        // The verified roots keep their identities. Only the rejected roots and this cell's saved hint are suspect.
        foreach (var root in roots) StoredRootKeys.Evict(root);
        CellContentsTag.DiscardHint(cell);
    }

    private sealed class ExcludedRoots
    {
        internal readonly HashSet<GameItem> Items = new();
    }

    /// <summary>Creates the pages panel with its anchor page.</summary>
    internal static MachineryPanel CreatePanel(string label)
    {
        var tabs = new MachineryTabs();
        AddPage(tabs, PageGeometry.Anchor);
        return MachineHelper.Panel(label, tabs, PanelRole);
    }

    /// <summary>Gets the page tabs of a cell, or null when the item has no pages panel.</summary>
    internal static MachineryTabs? Tabs(GameItem cell) =>
        (cell.contentWindow?.childElement as MachineryPanelRow)?.GetPanel(PanelRole)?.content as MachineryTabs;

    /// <summary>Gets a page without changing its native tab index.</summary>
    internal static GameGridInventory? PageAt(GameItem cell, int index) =>
        index >= 0 ? Tabs(cell)?.GetTabInventory(index) as GameGridInventory : null;

    internal static bool IsPageLinked(GameItem cell, int index, GameGridInventory page)
    {
        try
        {
            var tabs = Tabs(cell);
            var row = cell.contentWindow?.childElement as MachineryPanelRow;
            var panel = row?.GetPanel(PanelRole);
            return row != null && tabs != null && panel != null && ReferenceEquals(panel.content, tabs) && panel.owner != null &&
                ((PixelElement)tabs).IsRenderingChildOf(panel) && ReferenceEquals(tabs.owner, panel.owner) &&
                index >= 0 && index < tabs.count && ReferenceEquals(tabs.GetTabInventory(index), page) &&
                page.parents.Contains(panel.owner);
        }
        catch
        {
            return false;
        }
    }

    /// <summary>Gets the pages in page order.</summary>
    internal static IReadOnlyList<GameGridInventory> Pages(GameItem cell)
    {
        var tabs = Tabs(cell);
        return tabs == null ? Array.Empty<GameGridInventory>() : Pages(tabs);
    }

    private static IReadOnlyList<GameGridInventory> Pages(MachineryTabs tabs)
    {
        var pages = new List<GameGridInventory>(tabs.count);
        for (var index = 0; index < tabs.count; index++)
        {
            if (tabs.GetTabInventory(index) is GameGridInventory page) pages.Add(page);
        }

        return pages;
    }

    /// <summary>Gets the session page swap of a cell; it keeps an interrupted swap's containers until it finishes.</summary>
    internal static PageSetSwap<MachineryTabs> SwapOf(GameItem cell) => Swaps.GetValue(cell, _ => new PageSetSwap<MachineryTabs>());

    /// <summary>Gets whether the cell's pages match its recorded layout.</summary>
    internal static bool IsComplete(GameItem cell) => IsComplete(cell, out _);

    internal static bool IsComplete(GameItem cell, out string? failure)
    {
        failure = null;
        var tabs = Tabs(cell);
        if (tabs == null)
        {
            failure = "reason=pages_panel_missing";
            return false;
        }
        if (!CellTags.TryReadLayout(cell, out var layout))
        {
            failure = "reason=layout_unreadable";
            return false;
        }
        return IsLinked(cell, tabs, layout!, out failure);
    }

    /// <summary>Gets whether the pages are attached, linked to the cell and sized exactly as the layout says.</summary>
    internal static bool IsLinked(GameItem cell, MachineryTabs tabs, LayoutDescriptor layout) =>
        IsLinked(cell, tabs, layout, out _);

    private static bool IsLinked(GameItem cell, MachineryTabs tabs, LayoutDescriptor layout, out string? failure)
    {
        foreach (var issue in CheckLinks(cell, tabs, layout))
        {
            if (issue == null) continue;
            failure = issue;
            return false;
        }
        failure = null;
        return true;
    }

    internal static IEnumerable<string?> CheckLinks(GameItem cell, MachineryTabs tabs, LayoutDescriptor layout)
    {
        var row = cell.contentWindow?.childElement as MachineryPanelRow;
        var panel = row?.GetPanel(PanelRole);
        var count = layout.Pages.Count;
        if (SaveManager.IsDecoding || panel?.owner == null || !ReferenceEquals(panel.content, tabs) ||
            !((PixelElement)tabs).IsRenderingChildOf(panel) || !ReferenceEquals(tabs.owner, panel.owner) ||
            tabs.count != count)
        {
            yield return StorageDiagnostics.Context(() =>
                $"reason=panel_link_or_page_count expected_pages={count} actual_pages={tabs.count} decoding={SaveManager.IsDecoding}");
            yield break;
        }
        // The native children getter collects every panel once; GetBodyStorage would recollect for every page.
        // Save order is component slot, pages, then the module bay (CellContentWindow), so the bay is last.
        var storage = row!.children;
        if (storage.Count != count + 2 || storage[0] is not GameSlotInventory slot ||
            slot.identifier != Client.CellContentWindow.SlotId || !slot.parents.Contains(panel.owner) ||
            storage[count + 1] is not GameGridInventory { identifier: CellUpgradeInventory.BayId })
        {
            yield return StorageDiagnostics.Context(() =>
                $"reason=storage_order expected_children={count + 2} actual_children={storage.Count}");
            yield break;
        }
        for (var index = 0; index < count; index++)
        {
            var geometry = layout.Pages[index];
            if (tabs.GetTabInventory(index) is not GameGridInventory page)
            {
                yield return $"reason=page_missing page={index}";
                yield break;
            }
            if (!ReferenceEquals(storage[index + 1], page))
            {
                yield return $"reason=page_order page={index}";
                yield break;
            }
            if (page.inventoryShape.width != geometry.Width || page.inventoryShape.height != geometry.Height)
            {
                yield return StorageDiagnostics.Context(() =>
                    $"reason=page_size page={index} expected={geometry.Width}x{geometry.Height} actual={page.inventoryShape.width}x{page.inventoryShape.height}");
                yield break;
            }
            if (!page.parents.Contains(panel.owner))
            {
                yield return $"reason=page_owner page={index}";
                yield break;
            }
            yield return null;
        }
    }

    /// <summary>Gets whether no page holds an item.</summary>
    internal static bool IsEmpty(GameItem cell) => Pages(cell).All(page => page.childItems.Count == 0);

    /// <summary>Gets every item root on every page.</summary>
    internal static IEnumerable<GameItem> Roots(GameItem cell) => Pages(cell).SelectMany(page => page.childItems);

    /// <summary>
    /// Gets the cell whose page directly holds <paramref name="root"/>, and the page index, or null when the root is
    /// not on a storage cell page.
    /// </summary>
    internal static GameItem? CellOfStored(GameItem? root, out int pageIndex)
    {
        pageIndex = -1;
        if (root?.parentInventory is not GameGridInventory page || !page.overrideLockInsert) return null;
        var cell = page.GetParentItem();
        if (!BasicCellHandler.Instance.IsCell(cell)) return null;
        if (!CellTags.TryReadLayout(cell!, out var layout)) return null;
        for (var index = 0; index < layout!.Pages.Count; index++)
        {
            if (ReferenceEquals(PageAt(cell!, index), page))
            {
                pageIndex = index;
                return cell;
            }
        }

        return null;
    }

    /// <summary>
    /// Appends the recorded pages native decoding has not rebuilt yet. Used only by the decode postfix; it never
    /// writes tags, so a cell whose layout cannot be restored keeps its tags for the audit to report.
    /// </summary>
    internal static void RestorePages(GameItem cell)
    {
        var tabs = Tabs(cell);
        if (tabs == null) return;
        var schema = CellTags.ReadSchema(cell);
        if (CellSchema.Classify(schema) == SchemaGate.TooNew) return;
        var layout = CellTags.TryReadLayout(cell, out var read) ? read : null;
        var missing = CellRecord.RestorePlan(schema, layout, tabs.count)
            ?? throw new InvalidOperationException("The recorded cell layout cannot be restored.");
        foreach (var geometry in missing) AddPage(tabs, geometry);
        if (missing.Count == 0) return;
        Refresh(cell);
        BasicCellHandler.Instance.Invalidate(cell);
    }

    /// <summary>Gets an item's bounding size in its current orientation.</summary>
    internal static BoundingSize SizeOf(GameItem item)
    {
        var shape = item.modifiedShape;
        return new BoundingSize(shape.globalWidth, shape.globalHeight);
    }

    /// <summary>
    /// Builds the view for one operation from the cell's live pages.
    /// </summary>
    /// <exception cref="InvalidOperationException">
    /// The layout cannot be read, the pages do not match it, a strip root is off its slot grid, or a root has no
    /// type. The cell is then treated as unavailable, never as empty.
    /// </exception>
    internal static CellView Read(GameItem cell, Func<GameItem, ItemKey?> identify, CellWriteState writeState)
    {
        var (pages, usage) = ReadContent(cell, identify);
        return ViewOf(cell, pages, usage, writeState);
    }

    // Reads every root on the pages, with its type; the slow part of a read.
    private static (IReadOnlyList<PageView> Pages, CellUsage Usage) ReadContent(GameItem cell, Func<GameItem, ItemKey?> identify)
    {
        (IReadOnlyList<PageView>, CellUsage) result = default;
        foreach (var _ in ReadContentSteps(cell, identify, (pages, usage, excluded) =>
        {
            ExcludeRoots(cell, excluded);
            result = (pages, usage);
        })) { }
        return result;
    }

    internal static IEnumerable<int> ReadContentSteps(GameItem cell, Func<GameItem, ItemKey?> identify,
        Action<IReadOnlyList<PageView>, CellUsage, HashSet<GameItem>> complete)
    {
        _ = StorageTier.FromCellId(cell.identifier) ?? throw new InvalidOperationException("Unknown storage cell tier.");
        if (!CellTags.TryReadLayout(cell, out var layout))
            throw new InvalidOperationException("The cell layout cannot be read.");
        var descriptor = layout!;
        var usage = new CellUsage();
        var ambiguousRoots = new HashSet<GameItem>();
        var occurrences = new Dictionary<GameItem, int>();
        for (var pageIndex = 0; pageIndex < descriptor.Pages.Count; pageIndex++)
        {
            if (PageAt(cell, pageIndex) is not { } indexedPage) continue;
            foreach (var root in indexedPage.childItems)
            {
                if (root == null) continue;
                if (occurrences.TryGetValue(root, out var count))
                {
                    occurrences[root] = count + 1;
                    ambiguousRoots.Add(root);
                }
                else occurrences.Add(root, 1);
                yield return pageIndex;
            }
            yield return pageIndex;
        }
        var views = new List<PageView>(descriptor.Pages.Count);
        var seenRoots = new HashSet<GameItem>();
        var excluded = new HashSet<GameItem>();
        for (var index = 0; index < descriptor.Pages.Count; index++)
        {
            CellReadProfile.AddPage();
            var geometry = descriptor.Pages[index];
            var nativePage = PageAt(cell, index);
            if (nativePage == null || !IsPageLinked(cell, index, nativePage) ||
                nativePage.inventoryShape.width != geometry.Width || nativePage.inventoryShape.height != geometry.Height)
            {
                views.Add(PageView.Protected(geometry, nativePage?.childItems.Count ?? 0));
                yield return index + 1;
                continue;
            }
            var roots = nativePage.childItems.ToArray();

            var slots = new Dictionary<int, (ItemKey Key, GameItem Root)>();
            var reservedSlots = new HashSet<int>();
            var accepted = new List<(ItemKey Key, int Units, BoundingSize Size, GameItem Root)>();
            var unknownFootprint = false;
            for (var at = 0; at < roots.Length; at++)
            {
                var root = roots[at];
                if (root == null) continue;
                if (!seenRoots.Add(root) || ambiguousRoots.Contains(root))
                {
                    excluded.Add(root);
                    if (geometry.Kind == PageKind.Strip) unknownFootprint = true;
                    yield return index;
                    continue;
                }
                if (IsExcludedRoot(cell, root))
                {
                    if (geometry.Kind == PageKind.Strip)
                    {
                        var excludedSlot = StripLayout.SlotIndexAt(geometry, root.modifiedShape.minX, root.modifiedShape.minY);
                        if (excludedSlot >= 0) reservedSlots.Add(excludedSlot);
                        else unknownFootprint = true;
                    }
                    yield return index;
                    continue;
                }
                if (!ReferenceEquals(root.parentInventory, nativePage) ||
                    root is GameItemElement element && element.IsDestroyed())
                {
                    excluded.Add(root);
                    if (geometry.Kind == PageKind.Strip) unknownFootprint = true;
                    yield return index;
                    continue;
                }

                if (!TryReadShape(root, geometry, out var size, out var slot))
                {
                    excluded.Add(root);
                    if (geometry.Kind == PageKind.Strip) unknownFootprint = true;
                    yield return index;
                    continue;
                }
                if (geometry.Kind == PageKind.Strip &&
                    (!size.Equals(geometry.SlotSize) || slot < 0 || slots.ContainsKey(slot) || reservedSlots.Contains(slot)))
                {
                    excluded.Add(root);
                    if (slot >= 0)
                    {
                        if (slots.Remove(slot, out var conflicting))
                        {
                            excluded.Add(conflicting.Root);
                            accepted.RemoveAll(item => ReferenceEquals(item.Root, conflicting.Root));
                        }
                        reservedSlots.Add(slot);
                    }
                    else unknownFootprint = true;
                    yield return index;
                    continue;
                }

                var key = IdentifySafely(identify, root);
                if (key == null || root.unitCount <= 0)
                {
                    excluded.Add(root);
                    if (geometry.Kind == PageKind.Strip)
                    {
                        if (slot >= 0) reservedSlots.Add(slot);
                        else unknownFootprint = true;
                    }
                }
                else
                {
                    if (geometry.Kind == PageKind.Strip) slots.Add(slot, (key, root));
                    accepted.Add((key, root.unitCount, size, root));
                }
                yield return index;
            }

            foreach (var item in accepted)
                usage.Add(item.Key, item.Units, CellUsage.AreaOf(item.Size, item.Units));
            var pageRootCount = roots.Length;
            views.Add(geometry.Kind == PageKind.Strip
                ? PageView.StripWithRootCount(geometry,
                    OccupiedSlots(geometry, slots, reservedSlots, unknownFootprint), pageRootCount)
                : PageView.Unslotted(geometry, pageRootCount));
            yield return index + 1;
        }

        complete(views, usage, excluded);
    }

    private static bool TryReadShape(GameItem root, PageGeometry geometry, out BoundingSize size, out int slot)
    {
        try
        {
            size = SizeOf(root);
            slot = geometry.Kind == PageKind.Strip
                ? StripLayout.SlotIndexAt(geometry, root.modifiedShape.minX, root.modifiedShape.minY)
                : -1;
            return true;
        }
        catch
        {
            size = default;
            slot = -1;
            return false;
        }
    }

    private static ItemKey? IdentifySafely(Func<GameItem, ItemKey?> identify, GameItem root)
    {
        var mark = CellReadProfile.BeginIdentify();
        try { return identify(root); }
        catch { return null; }
        finally { CellReadProfile.EndIdentify(mark); }
    }

    private static IEnumerable<(int Slot, ItemKey? Key, long Units)> OccupiedSlots(PageGeometry geometry,
        IReadOnlyDictionary<int, (ItemKey Key, GameItem Root)> verified,
        IReadOnlyCollection<int> reserved, bool unknownFootprint)
    {
        foreach (var pair in verified) yield return (pair.Key, pair.Value.Key, pair.Value.Root.unitCount);
        foreach (var slot in reserved)
            if (!verified.ContainsKey(slot)) yield return (slot, null, 0);
        if (!unknownFootprint) yield break;
        for (var slot = 0; slot < geometry.SlotCount; slot++)
            if (!verified.ContainsKey(slot) && !reserved.Contains(slot)) yield return (slot, null, 0);
    }

    /// <summary>
    /// Appends one strip page, then records it in the layout and verifies. On failure the page is removed again and
    /// the previous layout restored. Appending as the last tab keeps every other tab's index unchanged.
    /// </summary>
    internal static bool TryAppendStripPage(GameItem cell, PageGeometry geometry,
        Action<GameGridInventory>? beforeAttach = null) =>
        geometry.Kind == PageKind.Strip && TryAppendPage(cell, geometry, beforeAttach);

    /// <summary>Appends one empty bucket page the same way as <see cref="TryAppendStripPage"/>.</summary>
    internal static bool TryAppendBucketPage(GameItem cell, PageGeometry geometry,
        Action<GameGridInventory>? beforeAttach = null) =>
        geometry.Kind == PageKind.Bucket && TryAppendPage(cell, geometry, beforeAttach);

    private static bool TryAppendPage(GameItem cell, PageGeometry geometry, Action<GameGridInventory>? beforeAttach)
    {
        var tabs = Tabs(cell);
        if (tabs == null || !CellTags.TryReadLayout(cell, out var before) || before!.Pages.Count >= LayoutDescriptor.MaxPages ||
            !IsLinked(cell, tabs, before)) return false;

        var after = before.WithAppended(geometry);
        AddPage(tabs, geometry, beforeAttach);
        // The caller records the appended page in its view, so loaded contents stay current.
        CellTags.WriteLayout(cell, after, contentsFollow: true);
        Refresh(cell);
        if (IsLinked(cell, tabs, after)) return true;

        var element = tabs.GetPage(tabs.count - 1);
        if (element != null && tabs.Detach(element)) UnityEngine.Object.Destroy(element.handler.gameObject);
        CellTags.WriteLayout(cell, before);
        Refresh(cell);
        return false;
    }

    /// <summary>
    /// Removes empty pages after items left the cell; does nothing while compaction is blocked. The cost grows with
    /// the square of the page count, so it must not run after every move. Failures never
    /// propagate: they are recorded in <see cref="CellHealth"/> (blocked after a rollback, unavailable when the
    /// rollback failed too) and logged with the exception type.
    /// </summary>
    /// <returns>The plan, for callers that record page indices, or null when nothing was removed.</returns>
    internal static PageCompaction? RemoveEmptyPages(GameItem cell, CellDiagnostics diagnostics, bool onlyWhenDue = false)
    {
        var swap = SwapOf(cell);
        var status = CellHealth.Get(cell).Status;
        if (swap.Blocked || status != CellHealthStatus.Available) return null;
        try
        {
            var port = new NativeSwapPort(cell);
            if (!port.CanOperate || port.RecordedLayout is not { } layout) return null;
            var plan = PageCompactionPlanner.Plan(layout, port.RootCounts());
            if (!swap.Pending && !(onlyWhenDue ? plan.IsDue : plan.HasWork)) return null;
            var started = Stopwatch.GetTimestamp();
            Swap(cell, swap, port, plan, diagnostics);
            if (!plan.HasWork || !CellTags.HasLayout(cell, plan.After)) return null;
            var elapsed = Stopwatch.GetTimestamp() - started;
            diagnostics.Write(LogVerbosity.Info, "cell_pages_removed", "Empty pages were removed.",
                () => CellLogFields.For(cell, LogField.Of("removed", plan.Removed.Count),
                    LogField.Of("elapsed_ms", (elapsed * 1000d / Stopwatch.Frequency).ToString("0.###", CultureInfo.InvariantCulture))));
            return plan;
        }
        catch (Exception error)
        {
            diagnostics.Once(cell, LogVerbosity.Warning, "cell_compaction_failed", "Empty page removal failed.",
                () => CellLogFields.For(cell), error);
            return null;
        }
    }

    /// <summary>Removes every page but the anchor from an empty housing.</summary>
    internal static void ResetToAnchor(GameItem cell)
    {
        var port = new NativeSwapPort(cell, housing: true);
        if (!port.CanOperate) return;
        var layout = port.RecordedLayout ?? throw new InvalidOperationException("The housing layout cannot be read.");
        var counts = port.RootCounts();
        if (counts.Any(count => count != 0)) throw new InvalidOperationException("The housing pages are not empty.");
        var swap = SwapOf(cell);
        swap.Request();
        swap.Run(port, PageCompactionPlanner.Plan(layout, counts));
    }

    /// <summary>Gets whether a housing is idle at exactly its empty anchor page, so it may be reassembled.</summary>
    internal static bool IsAtAnchor(GameItem cell) =>
        Tabs(cell) != null && SwapOf(cell).IsAtAnchor(new NativeSwapPort(cell, housing: true));

    /// <summary>Runs a planned swap and records the outcome in the cell health.</summary>
    internal static void Swap(GameItem cell, PageSetSwap<MachineryTabs> swap, IPageSetSwapPort<MachineryTabs> port,
        PageCompaction plan, CellDiagnostics diagnostics)
    {
        try
        {
            swap.Run(port, plan);
        }
        catch (AggregateException)
        {
            CellHealth.Set(cell, new CellHealthState(CellHealthStatus.Protected, CellUnavailableReason.RollbackFailed));
            diagnostics.Once(cell, LogVerbosity.Error, "cell_page_cleanup_failed", "Page cleanup failed; roots remain protected.",
                () => CellLogFields.For(cell), new InvalidOperationException("Page cleanup and rollback failed."));
            throw;
        }
        catch (Exception) when (swap.Blocked)
        {
            // The swap flag blocks compaction without changing an existing extraction restriction.
            if (CellHealth.Get(cell).Status == CellHealthStatus.Available)
                CellHealth.Set(cell, new CellHealthState(CellHealthStatus.CompactionBlocked));
            throw;
        }
    }

    /// <summary>Removes only an empty tail strip page created by a guarded recovery attempt.</summary>
    internal static bool TryRemoveEmptyTailStripPage(GameItem cell, int pageIndex, BoundingSize size,
        GameGridInventory? expectedPage) =>
        TryRemoveEmptyTailPage(cell, pageIndex, page => page.Kind == PageKind.Strip && page.SlotSize.Equals(size),
            expectedPage);

    internal static bool CanRemoveNewBucketPage(GameItem cell, LayoutDescriptor before, PageGeometry geometry,
        GameGridInventory page)
    {
        if (geometry.Kind != PageKind.Bucket || Tabs(cell) is not { } tabs) return false;
        var appended = before.WithAppended(geometry);
        return (CellTags.HasLayout(cell, before) || CellTags.HasLayout(cell, appended)) &&
            ReferenceEquals(tabs.GetTabInventory(before.Pages.Count), page) && IsLinked(cell, tabs, appended);
    }

    internal static bool TryRemoveNewBucketPage(GameItem cell, LayoutDescriptor before, PageGeometry geometry,
        GameGridInventory page)
    {
        if (page.childItems.Count != 0 || !CanRemoveNewBucketPage(cell, before, geometry, page) ||
            Tabs(cell) is not { } tabs || tabs.GetPage(before.Pages.Count) is not { } element || !tabs.Detach(element))
            return false;

        try
        {
            if (!CellTags.HasLayout(cell, before)) CellTags.WriteLayout(cell, before);
            Refresh(cell);
            return CellTags.HasLayout(cell, before) && IsLinked(cell, tabs, before);
        }
        finally
        {
            UnityEngine.Object.Destroy(element.handler.gameObject);
        }
    }

    private static bool TryRemoveEmptyTailPage(GameItem cell, int pageIndex, Func<PageGeometry, bool> expected,
        GameGridInventory? expectedPage)
    {
        var tabs = Tabs(cell);
        if (expectedPage == null || tabs == null || !CellTags.TryReadLayout(cell, out var before) ||
            before!.Pages.Count != pageIndex + 1 || pageIndex <= 0 || tabs.count != before.Pages.Count ||
            !IsLinked(cell, tabs, before)) return false;
        if (!expected(before.Pages[pageIndex]) ||
            tabs.GetTabInventory(pageIndex) is not GameGridInventory page || !ReferenceEquals(page, expectedPage) ||
            page.childItems.Count != 0 || page.parents.Count == 0) return false;

        var element = tabs.GetPage(pageIndex);
        if (element == null || !tabs.Detach(element)) return false;
        var after = before.Without(new[] { pageIndex });
        CellTags.WriteLayout(cell, after);
        Refresh(cell);
        if (IsLinked(cell, tabs, after))
        {
            UnityEngine.Object.Destroy(element.handler.gameObject);
            return true;
        }

        CellTags.WriteLayout(cell, before);
        Refresh(cell);
        if (tabs.count != pageIndex) return false;
        tabs.AddTab((tabs.count + 1).ToString(), element);
        Refresh(cell);
        var restored = IsLinked(cell, tabs, before) &&
            ReferenceEquals(tabs.GetTabInventory(pageIndex), expectedPage);
        return restored;
    }

    internal static GameGridInventory AddPage(MachineryTabs tabs, PageGeometry geometry,
        Action<GameGridInventory>? beforeAttach = null)
    {
        var page = new GameGridInventory(geometry.Width, geometry.Height).SetMachineryStyle();
        CellPageIdentity.Mark(page);
        // Players reach page items only through the terminal: no drag in or out, and no "use" from the cell window.
        // Insertion uses the native lock because it is checked before HopperHelper.MayBypassGridRules; removal uses
        // callbacks instead of the native lock, because a page locked both ways makes every item tooltip show
        // "locked, machine running" (GameItemElement.GetTooltipBasic). Returning false for the inventory vetoes activation
        // even when the item allows it (GameItem.MayActivateSlotItem). Expel/UncheckedAccept ignore all of these.
        // Removal is refused unless a public API external access scope is open and the cell is online; even then the
        // caller moves roots through the API, the callbacks only let another mod's scan see them.
        page.overrideLockInsert = true;
        page.mayInventoryRemoveItemFunc = (item, _) => ExternalAccessScope.AllowsRemoval(item);
        page.maxSlotRemoveItemFunc = (item, _, _) => ExternalAccessScope.AllowsRemoval(item) ? item.unitCount : 0;
        page.mayActivateSlotItemFunc = (_, _, _) => false;
        page.canActivateSlotItemFunc = (_, _, _) => false;
        ObserveRootChanges(page);
        beforeAttach?.Invoke(page);
        tabs.AddTab((tabs.count + 1).ToString(), MachineHelper.WrapInIntake(page));
        return page;
    }

    internal static void Refresh(GameItem cell)
    {
        (cell.contentWindow?.childElement as MachineryPanelRow)?.Validate();
        cell.contentWindow?.Validate();
    }

    /// <summary>
    /// Native steps of <see cref="PageSetSwap{T}"/>. A replacement <see cref="MachineryTabs"/> takes the kept page
    /// intakes in order (AddTab reparents their transforms immediately); attaching it through
    /// <c>MachineryPanel.SetContent</c> unlinks and relinks storage in two <c>RelinkStorage</c> calls. Destroying
    /// the original container then only destroys what is still under it: tab captions and the removed empty pages.
    /// </summary>
    private sealed class NativeSwapPort : IPageSetSwapPort<MachineryTabs>
    {
        private readonly GameItem _cell;
        private readonly MachineryPanel _panel;
        private readonly bool _housing;
        private readonly Dictionary<GameGridInventory, GameItem[]> _keptRoots = new();
        private IReadOnlyList<int>? _keptPages;

        internal NativeSwapPort(GameItem cell, bool housing = false)
        {
            _cell = cell;
            _housing = housing;
            _panel = (cell.contentWindow?.childElement as MachineryPanelRow)?.GetPanel(PanelRole)
                ?? throw new InvalidOperationException("The cell pages panel is unavailable.");
        }

        public bool CanOperate => !SaveManager.IsDecoding && CellHealth.Get(_cell).IsMountable &&
            _cell.unitCount == 1 && (!_housing || CellFamily.OfHousing(_cell.identifier) != null &&
                !Client.CellContentWindow.IsMounted(_cell) && Client.CellContentWindow.Component(_cell) == null);

        public MachineryTabs Current => _panel.content as MachineryTabs
            ?? throw new InvalidOperationException("The current pages are unavailable.");

        public LayoutDescriptor? RecordedLayout => CellTags.TryReadLayout(_cell, out var layout) ? layout : null;

        public IReadOnlyList<int> RootCounts() => Pages(Current).Select(page => page.childItems.Count).ToArray();

        public bool CanStart(PageCompaction plan)
        {
            if (!CanOperate || RecordedLayout is not { } layout || !CellPages.IsLinked(_cell, Current, layout)) return false;
            var pages = Pages(Current);
            return plan.Removed.All(index => index < pages.Count && pages[index].childItems.Count == 0);
        }

        public void Prepare(IReadOnlyList<int> keep, Action<MachineryTabs> retain)
        {
            var original = Current;
            var replacement = new MachineryTabs();
            retain(replacement);
            _keptRoots.Clear();
            foreach (var index in keep)
            {
                var element = original.GetPage(index) ?? throw new InvalidOperationException($"Page {index} is missing.");
                if (original.GetTabInventory(index) is GameGridInventory page) _keptRoots[page] = page.childItems.ToArray();
                replacement.AddTab((replacement.count + 1).ToString(), element);
            }
            _keptPages = keep;
        }

        public void Attach(MachineryTabs pages) => _panel.SetContent(pages);

        public bool IsLinked(MachineryTabs pages, LayoutDescriptor layout)
        {
            if (!CellPages.IsLinked(_cell, pages, layout)) return false;
            // Kept pages must hold exactly the roots they held before the swap.
            foreach (var page in Pages(pages))
            {
                if (_keptRoots.TryGetValue(page, out var roots) &&
                    (page.childItems.Count != roots.Length || roots.Any(root => !page.childItems.Contains(root)))) return false;
            }

            return true;
        }

        // Only empty pages leave, so the cell does not have to be read again.
        public void WriteLayout(LayoutDescriptor layout) => CellTags.WriteLayout(_cell, layout,
            contentsFollow: !_housing && _keptPages != null && BasicCellHandler.Instance.KeepPages(_cell, _keptPages));

        public void SelectFirst(MachineryTabs pages) => pages.Select(0);

        public void ReturnPages(MachineryTabs original)
        {
            _keptPages = null;
            for (var index = 0; index < original.count; index++)
            {
                var element = original.GetPage(index);
                if (element == null || element.IsRenderingChildOf(original)) continue;
                element.SetRenderingParent(original);
                element.handler.rectTransform.anchoredPosition = UnityEngine.Vector2.zero;
            }

            original.Validate();
        }

        public void Release(MachineryTabs pages)
        {
            if (pages.handler == null) return;
            if (ReferenceEquals(_panel.content, pages)) throw new InvalidOperationException("Current pages cannot be released.");
            var current = Current;
            for (var index = 0; index < pages.count; index++)
            {
                var element = pages.GetPage(index);
                if (element == null) continue;
                // Pages that moved to the attached container are not part of this tree any more.
                if (!element.IsRenderingChildOf(pages))
                {
                    if (!element.IsRenderingChildOf(current))
                        throw new InvalidOperationException("A kept page is attached nowhere; it would be lost.");
                    continue;
                }

                if (pages.GetTabInventory(index) is not GameGridInventory page || page.childItems.Count != 0 ||
                    page.parents.Count != 0)
                    throw new InvalidOperationException("Only detached empty pages can be released.");
            }

            // A failed native Detach can leave an empty rendering child after clearing panel.content.
            if (((PixelElement)pages).IsRenderingChildOf(_panel)) ((PixelElement)pages).RemoveRenderingParent(_panel);
            if (((PixelElement)pages).IsRenderingChildOf(_panel))
                throw new InvalidOperationException("Attached page rendering cannot be released.");
            UnityEngine.Object.Destroy(pages.handler.gameObject);
        }
    }
}
