using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using ProbablyStolen.DigitalStorage.Api.Stacks;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage;

namespace ProbablyStolen.DigitalStorage.Platform.Storage;

/// <summary>
/// The loaded contents of each cell: the type in every strip slot and the usage per type. A cell's pages are read
/// root by root once, the first time the cell is used; after that the contents are the record of what the cell holds,
/// and this mod's verified moves update them in place. Changes to stored items are checked before the contents are
/// used (<see cref="StoredItemChangePipeline"/>).
/// <para>
/// The native pages stay the saved form. Contents are dropped when the pages change in a way the contents did not
/// follow: a page callback outside this mod's own moves, a layout write other than appending a page, a stored root
/// whose type no longer matches its slot, or an operation whose moves were not all accounted for. The next use then
/// loads the cell again.
/// </para>
/// </summary>
internal static partial class BasicCellHandler
{
    private static readonly ConditionalWeakTable<GameItem, Contents> Loaded = new();
    private static readonly ConditionalWeakTable<GameItem, Counter> Versions = new();

    /// <summary>
    /// Gets a number that changes whenever the cell's contents, pages or settings may have changed, including by this
    /// mod's own moves. Contents or a view held across frames are still current only while it stays the same.
    /// </summary>
    internal static long Version(GameItem cell) => Versions.GetValue(cell, _ => new Counter()).Value;

    /// <summary>Records that the cell's contents, pages or settings changed.</summary>
    internal static void NoteChange(GameItem cell) => Versions.GetValue(cell, _ => new Counter()).Value++;

    /// <summary>
    /// Gets whether the cell's contents are loaded. Contents that missed an appended or removed page show it in the
    /// page count; they are dropped here, so the cell is read again.
    /// </summary>
    internal static bool IsLoaded(GameItem cell)
    {
        if (!Loaded.TryGetValue(cell, out var contents)) return false;
        if (CellPages.Tabs(cell)?.count == contents.Pages.Count) return true;
        Invalidate(cell);
        return false;
    }

    /// <summary>Gets the loaded contents of a cell.</summary>
    internal static bool TryGetContents(GameItem cell, out IReadOnlyList<PageView> pages, out CellUsage usage)
    {
        if (Loaded.TryGetValue(cell, out var contents))
        {
            pages = contents.Pages;
            usage = contents.Usage;
            return true;
        }
        pages = Array.Empty<PageView>();
        usage = null!;
        return false;
    }

    /// <summary>
    /// Gets a view over the cell's contents with its current settings, loading the contents first when needed.
    /// </summary>
    /// <exception cref="InvalidOperationException">The cell must be loaded and its pages cannot be read.</exception>
    internal static CellView LoadView(GameItem cell, CellWriteState writeState)
    {
        StoredItemChangePipeline.EnsureCurrent(cell);
        if (!IsLoaded(cell) || !Loaded.TryGetValue(cell, out var contents))
        {
            var view = CellPages.Read(cell, StoredRootKeys.Identify, writeState);
            contents = new Contents(view.Pages.ToArray(), view.Usage);
            Loaded.Add(cell, contents);
            TrackContents(cell, contents);
            return view;
        }
        var loadedView = CellPages.ViewOf(cell, contents.Pages, contents.Usage, writeState);
        TrackContents(cell, contents);
        return loadedView;
    }

    /// <summary>
    /// Loads a cell's contents a few roots per step, for callers that spread the work over frames. The result is kept
    /// only when the cell did not change while it was read; otherwise the cell stays unloaded and the next use loads
    /// it again. A cell loaded meanwhile by another use keeps that result.
    /// </summary>
    /// <exception cref="InvalidOperationException">The pages cannot be read.</exception>
    internal static IEnumerable<int> LoadSteps(GameItem cell, bool trackRecord = true)
    {
        StoredItemChangePipeline.EnsureCurrent(cell);
        if (Loaded.TryGetValue(cell, out _)) yield break;
        var version = Version(cell);
        IReadOnlyList<PageView>? pages = null;
        CellUsage? usage = null;
        HashSet<GameItem>? exclusions = null;
        foreach (var step in CellPages.ReadContentSteps(cell, StoredRootKeys.Identify,
                     (readPages, readUsage, excluded) => (pages, usage, exclusions) = (readPages, readUsage, excluded)))
        {
            if (Version(cell) != version) yield break;
            yield return step;
        }
        if (Version(cell) != version || pages == null || usage == null || exclusions == null || Loaded.TryGetValue(cell, out _))
            yield break;
        CellPages.ExcludeRoots(cell, exclusions);
        var contents = new Contents(pages.ToArray(), usage);
        Loaded.Add(cell, contents);
        if (trackRecord) TrackContents(cell, contents);
    }

    private static void TrackContents(GameItem cell, Contents contents)
    {
        // Reading a cold cell for its tooltip does not opt it into save-time record writes.
        if (contents.RecordTracked) return;
        CellContentsTag.Loaded(cell);
        contents.RecordTracked = true;
    }

    /// <summary>
    /// Gets whether a view still describes the cell's loaded contents, that is, the contents were not dropped since the
    /// view was made. A stale view must not plan further moves.
    /// </summary>
    internal static bool IsCurrent(GameItem cell, CellView view) =>
        Loaded.TryGetValue(cell, out var contents) && ReferenceEquals(contents.Usage, view.Usage);

    /// <summary>
    /// Keeps the pages an operation's view ended with, such as an appended page. A cell dropped during the operation
    /// stays dropped: the view no longer describes what the cell's pages hold.
    /// </summary>
    internal static void Keep(GameItem cell, CellView view)
    {
        if (Loaded.TryGetValue(cell, out var contents) && ReferenceEquals(contents.Usage, view.Usage))
            contents.Pages = view.Pages.ToArray();
    }

    /// <summary>Drops a cell's contents; the next use loads the cell again, reading only roots without a kept type.</summary>
    internal static void Invalidate(GameItem cell)
    {
        Loaded.Remove(cell);
        NoteChange(cell);
    }

    /// <summary>Takes the units a cell's contents count for a root now, with the contents they come from.</summary>
    internal static CountedUnits Count(GameItem cell, int units) =>
        new(units, Loaded.TryGetValue(cell, out var contents) ? contents.Usage : null);

    /// <summary>
    /// Gets whether a cell's contents still hold a count taken from them. A cell that is not loaded holds no count to
    /// correct; contents loaded or changed since then counted the root as it was at that time.
    /// </summary>
    internal static bool StillCounted(GameItem cell, CountedUnits counted) =>
        !Loaded.TryGetValue(cell, out var contents) ||
        ReferenceEquals(contents.Usage, counted.Usage) && contents.Usage.Revision == counted.Revision;

    /// <summary>
    /// Brings the slot of one stored root in a loaded cell up to date with the live root: its type and unit count move
    /// from what the slot recorded to what the root holds now, and nothing else in the contents is read again.
    /// </summary>
    /// <param name="cell">The cell.</param>
    /// <param name="root">A root of the cell that changed.</param>
    /// <param name="counted">The units the contents counted for the root, when its count changed since; otherwise
    /// null, and the count is taken as unchanged. The caller has checked it with <see cref="StillCounted"/>.</param>
    /// <returns><see cref="RootUpdate.Failed"/> when the slot cannot be updated safely; the caller drops the contents.</returns>
    internal static RootUpdate UpdateRoot(GameItem cell, GameItem root, CountedUnits? counted)
    {
        if (!Loaded.TryGetValue(cell, out var contents)) return RootUpdate.Unchanged;
        // A native removal drops the contents. A move by this mod changes the usage, so a count taken before it no
        // longer passes StillCounted.
        if (!ReferenceEquals(CellPages.CellOfStored(root, out var pageIndex), cell)) return RootUpdate.Unchanged;
        if (pageIndex < 0 || pageIndex >= contents.Pages.Count) return RootUpdate.Failed;
        var page = contents.Pages[pageIndex];
        if (page.Kind != PageKind.Strip || page.IsProtected) return RootUpdate.Failed;
        var slot = StripLayout.SlotIndexAt(page.Geometry, root.modifiedShape.minX, root.modifiedShape.minY);
        if (page.KeyAt(slot) is not { } oldKey) return RootUpdate.Failed;
        // The recorded area assumes the page's slot size; a root whose footprint changed no longer fits that record.
        if (!CellPages.SizeOf(root).Equals(page.Geometry.SlotSize)) return RootUpdate.Failed;
        var newUnits = root.unitCount;
        var oldUnits = counted?.Units ?? newUnits;
        if (newUnits <= 0 || oldUnits <= 0 || StoredRootKeys.Identify(root) is not { } newKey) return RootUpdate.Failed;
        if (oldKey.Equals(newKey) && oldUnits == newUnits) return RootUpdate.Unchanged;

        var size = page.Geometry.SlotSize;
        var oldArea = CellUsage.AreaOf(size, oldUnits);
        var recorded = contents.Usage.Get(oldKey);
        if (recorded.Units < oldUnits || recorded.AreaUnits < oldArea) return RootUpdate.Failed;
        // The type's only root carries all of its units.
        if (recorded.Pieces == 1 && recorded.Units != oldUnits) return RootUpdate.Failed;
        contents.Usage.Remove(oldKey, oldUnits, oldArea);
        contents.Usage.Add(newKey, newUnits, CellUsage.AreaOf(size, newUnits));
        page.Release(slot);
        page.Occupy(slot, newKey);
        contents.Samples = null;
        NoteChange(cell);
        return RootUpdate.Updated;
    }

    /// <summary>
    /// Drops a cell's contents and the kept type of every root on it (<see cref="StoredRootKeys"/>). For a cell with a
    /// root whose live type no longer matches its record: no type kept for the cell can be trusted.
    /// </summary>
    internal static void InvalidateWithRoots(GameItem cell)
    {
        StoredRootKeys.ForgetCell(cell);
        Loaded.Remove(cell);
        CellPages.QueueInventoryChange(cell);
    }

    /// <summary>
    /// Finds a stored root of a type in a loaded cell, using the slot types of its contents. Unslotted pages are read
    /// through the kept root types. Returns null when the cell is not loaded or holds no root of the type.
    /// </summary>
    internal static GameItem? FindSample(GameItem cell, ItemKey key)
    {
        if (!Loaded.TryGetValue(cell, out var contents) || !contents.Usage.Contains(key)) return null;
        var version = Version(cell);
        if (contents.Samples == null || contents.SamplesVersion != version)
        {
            contents.Samples = IndexSamples(cell, contents.Pages);
            contents.SamplesVersion = version;
        }
        if (!contents.Samples.TryGetValue(key, out var place)) return null;
        var root = RootAt(cell, contents.Pages, place.Page, place.Slot, place.Root);
        if (root == null) contents.Samples = null;
        return root;
    }

    private static Dictionary<ItemKey, (int Page, int Slot, GameItem? Root)> IndexSamples(GameItem cell,
        IReadOnlyList<PageView> pages)
    {
        var index = new Dictionary<ItemKey, (int, int, GameItem?)>();
        for (var page = 0; page < pages.Count; page++)
        {
            var view = pages[page];
            if (view.IsProtected || CellPages.PageAt(cell, page) is not { } nativePage) continue;
            if (view.Kind == PageKind.Strip)
            {
                for (var slot = 0; slot < view.Geometry.SlotCount; slot++)
                    if (view.KeyAt(slot) is { } key && !index.ContainsKey(key)) index.Add(key, (page, slot, null));
            }
            else
            {
                foreach (var root in nativePage.childItems)
                    if (!CellPages.IsExcludedRoot(cell, root) && StoredRootKeys.Identify(root) is { } key && !index.ContainsKey(key))
                        index.Add(key, (page, -1, root));
            }
        }
        return index;
    }

    private static GameItem? RootAt(GameItem cell, IReadOnlyList<PageView> pages, int page, int slot, GameItem? known)
    {
        var native = CellPages.PageAt(cell, page);
        if (native == null) return null;
        if (known != null)
            return ReferenceEquals(known.parentInventory, native) && !IsDestroyed(known) ? known : null;
        var (x, y) = StripLayout.SlotOrigin(pages[page].Geometry, slot);
        foreach (var root in native.childItems)
            if (root.modifiedShape.minX == x && root.modifiedShape.minY == y && !IsDestroyed(root)) return root;
        return null;
    }

    private static bool IsDestroyed(GameItem item) => item is GameItemElement element && element.IsDestroyed();

    /// <summary>The outcome of bringing one root's slot up to date.</summary>
    internal enum RootUpdate
    {
        /// <summary>The contents already matched the root, or do not hold it.</summary>
        Unchanged,

        /// <summary>The slot's type or the cell's totals changed.</summary>
        Updated,

        /// <summary>The slot could not be updated safely.</summary>
        Failed
    }

    private sealed class Counter
    {
        internal long Value;
    }

    private sealed class Contents
    {
        internal Contents(IReadOnlyList<PageView> pages, CellUsage usage) => (Pages, Usage) = (pages, usage);

        internal IReadOnlyList<PageView> Pages { get; set; }

        internal bool RecordTracked { get; set; }

        internal CellUsage Usage { get; }

        internal Dictionary<ItemKey, (int Page, int Slot, GameItem? Root)>? Samples { get; set; }

        internal long SamplesVersion { get; set; }
    }
}
