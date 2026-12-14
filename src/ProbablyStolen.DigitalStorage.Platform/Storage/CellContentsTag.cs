using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using ProbablyStolen.DigitalStorage.Api.Stacks;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage;
using ProbablyStolen.DigitalStorage.Platform.Background;
using ProbablyStolen.DigitalStorage.Platform.Diagnostics;

namespace ProbablyStolen.DigitalStorage.Platform.Storage;

/// <summary>
/// Keeps on each cell item a <see cref="CellContentsRecord"/> of what its pages held when the game was saved, so the
/// first read of a cell after a load takes the type of an unchanged root from the record instead of reading the item.
/// <para>
/// The record is only a hint, read once per load of the game and used only until the cell's contents first load. A
/// root counts only when its page, place and plain fields still match and no change to it was noticed since the save
/// was decoded; a native page change outside this mod's moves, or a root whose live type did not match, drops the
/// whole hint. Moves always check the live item, so a wrong hint can show a wrong entry until a move finds it, never
/// move an item as the wrong type.
/// </para>
/// <para>
/// The record is written before the game builds its save, for the cells loaded or changed in this game: from the
/// types kept for their roots (<see cref="StoredRootKeys"/>), leaving out roots without one. A cell left with no
/// such root loses its record. Cells nothing happened to keep theirs. The tag lives in the native item state, like
/// the layout.
/// </para>
/// <para>
/// Reading a record is plain text work, so after a game loads the records of its cells are read on background
/// workers (<see cref="Preparse"/>). A cell's first read takes that result only when its record text is still the one
/// that was read, and reads the record itself otherwise.
/// </para>
/// </summary>
public static class CellContentsTag
{
    internal const string Tag = "digital_storage.contents";

    // Cells whose record may need writing at the next save: loaded, or with a change noticed, in this game.
    private static readonly HashSet<GameItem> Tracked = new();
    // The cell version a cell's record is known to describe. No entry: the record may be behind the cell.
    private static ConditionalWeakTable<GameItem, Stamp> _current = new();
    private static ConditionalWeakTable<GameItem, Hint> _hints = new();
    private static ConditionalWeakTable<GameItem, object> _changedRoots = new();
    private static ConditionalWeakTable<GameItem, Preparsed> _preparsed = new();
    private static readonly BackgroundLane PreparseLane = new();
    private static BackgroundBatch? _preparse;

    /// <summary>Gets a root's type from its cell's record, when the record still describes the root.</summary>
    internal static bool TryIdentify(GameItem root, GameGridInventory page, out ItemKey key)
    {
        key = null!;
        if (CellPages.OwnerOfPage(page) is not { } cell || BasicCellHandler.Instance.TryGetContents(cell, out _, out _))
            return false;
        if (!_hints.TryGetValue(cell, out var hint))
        {
            var parse = CellReadProfile.Mark();
            hint = _hints.GetValue(cell, Parse);
            CellReadProfile.AddParse(parse);
        }
        if (hint.Pages == null || hint.Version != BasicCellHandler.Instance.Version(cell)) return false;
        if (_changedRoots.TryGetValue(root, out _) || !hint.Pages.TryGetValue(page, out var pageIndex) ||
            !hint.Roots!.TryGetValue((pageIndex, root.modifiedShape.minX, root.modifiedShape.minY), out var record) ||
            !Matches(record, hint.Types![record.Type], root))
        {
            hint.Misses++;
            return false;
        }
        key = hint.Types[record.Type];
        return true;
    }

    /// <summary>
    /// Called when a cell's contents finish loading; the hint is used up. A load that found every root in the record
    /// leaves the record standing; any other load has it written again at the next save.
    /// </summary>
    internal static void Loaded(GameItem cell)
    {
        Tracked.Add(cell);
        if (CellPages.HasExcludedRoots(cell)) _current.Remove(cell);
        else if (_hints.TryGetValue(cell, out var hint) && hint.Pages != null && hint.Misses == 0 &&
                 hint.Version == BasicCellHandler.Instance.Version(cell))
            MarkCurrent(cell, hint.Version);
        DiscardHint(cell);
    }

    /// <summary>
    /// Records that a stored root changed or left its page, so the hint no longer vouches for it and its cell's record
    /// is written again at the next save. Roots placed while a save is decoded are the saved state itself.
    /// </summary>
    internal static void RootChanged(GameItem? root)
    {
        if (root == null || SaveManager.IsDecoding) return;
        _changedRoots.Remove(root);
        _changedRoots.Add(root, root);
        if (CellPages.OwnerOfPage(root.parentInventory) is { } cell) Behind(cell);
    }

    /// <summary>
    /// Drops a cell's hint for the rest of this game: its pages changed outside this mod's moves, or a root's live
    /// type did not match what was kept for it. Its record is written again, or removed, at the next save.
    /// </summary>
    internal static void Distrust(GameItem cell)
    {
        if (SaveManager.IsDecoding) return;
        DiscardHint(cell);
        Behind(cell);
    }

    // A partial read can retire a hint in memory before a storage operation opts into saving a new one.
    internal static void DiscardHint(GameItem cell) => SetHint(cell, Hint.None);

    /// <summary>
    /// Brings the records of the tracked cells up to date; called before the game builds its save, which must go on
    /// whatever happens here. A cell whose record cannot be written loses it rather than keep one that may be wrong.
    /// </summary>
    public static void BeforeSave()
    {
        var failures = 0;
        foreach (var cell in Tracked.ToArray())
        {
            try
            {
                if (cell is GameItemElement element && element.IsDestroyed())
                {
                    Tracked.Remove(cell);
                    continue;
                }
                if (CellTags.Classify(cell) != SchemaGate.Current) continue;
                var version = BasicCellHandler.Instance.Version(cell);
                if (_current.TryGetValue(cell, out var stamp) && stamp.Version == version) continue;
                var text = Build(cell);
                if (text != null) cell.ModifyTag(Tag, state => state.Enable().SetString(text));
                else if (cell.IsTag(Tag)) cell.DisableTag(Tag);
                MarkCurrent(cell, version);
            }
            catch (Exception error) when (error is not OutOfMemoryException && error is not StackOverflowException)
            {
                failures++;
                try { if (cell.IsTag(Tag)) cell.DisableTag(Tag); }
                catch (Exception again) when (again is not OutOfMemoryException && again is not StackOverflowException) { }
            }
        }
        if (failures > 0)
            PlatformLogs.Current?.Storage.Warning("cell_contents_record_failed",
                $"cell contents records could not be written; those cells are read in full after a load. cells={failures}");
    }

    /// <summary>
    /// Reads the records of these cells on background workers; called once a game has loaded and its cells were
    /// checked. Only the record texts are taken here, on the main thread. A cell read before its record is done reads
    /// the record itself, as it does when the workers are refused.
    /// </summary>
    internal static void Preparse(IEnumerable<GameItem> cells, string modId,
        Func<string, Action<CancellationToken>, bool> schedule)
    {
        _preparse?.Dispose();
        _preparse = null;
        _preparsed = new ConditionalWeakTable<GameItem, Preparsed>();
        var jobs = new List<Preparsed>();
        foreach (var cell in cells)
        {
            if (!cell.IsTag(Tag) || cell.GetTagReadonly(Tag).GetString() is not { Length: > 0 } text) continue;
            var job = new Preparsed(text);
            _preparsed.Add(cell, job);
            jobs.Add(job);
        }
        if (jobs.Count == 0) return;

        var chunks = BackgroundBatch.ChunksFor(jobs.Count, 1, Environment.ProcessorCount);
        _preparse = BackgroundBatch.TryStart(PreparseLane, chunks, (chunk, check) =>
        {
            var (start, end) = BackgroundBatch.Range(chunk, chunks, jobs.Count);
            for (var index = start; index < end; index++)
            {
                check();
                jobs[index].Run();
            }
        }, Stopwatch.GetTimestamp(), Stopwatch.Frequency, modId, schedule);
        PlatformLogs.Current?.Storage.Verbose("cell_contents_preparse",
            $"records={jobs.Count} chunks={chunks} submitted={_preparse != null}");
        if (_preparse == null) _preparsed = new ConditionalWeakTable<GameItem, Preparsed>();
    }

    /// <summary>Forgets every cell; called when a game is left or the mod stops.</summary>
    internal static void Clear()
    {
        _preparse?.Dispose();
        _preparse = null;
        _preparsed = new ConditionalWeakTable<GameItem, Preparsed>();
        Tracked.Clear();
        _current = new ConditionalWeakTable<GameItem, Stamp>();
        _hints = new ConditionalWeakTable<GameItem, Hint>();
        _changedRoots = new ConditionalWeakTable<GameItem, object>();
    }

    private static void Behind(GameItem cell)
    {
        Tracked.Add(cell);
        _current.Remove(cell);
    }

    private static void MarkCurrent(GameItem cell, long version)
    {
        _current.Remove(cell);
        _current.Add(cell, new Stamp(version));
    }

    private static void SetHint(GameItem cell, Hint hint)
    {
        _hints.Remove(cell);
        _hints.Add(cell, hint);
    }

    // The record of the cell's live roots whose type is kept; roots without one are left out and read after a load.
    private static string? Build(GameItem cell)
    {
        if (!CellTags.TryReadLayout(cell, out var layout)) return null;
        var types = new List<ItemKey>();
        var typeIndex = new Dictionary<ItemKey, int>();
        var roots = new List<RootRecord>();
        var pages = CellPages.Pages(cell);
        if (pages.Count != layout!.Pages.Count) return null;
        for (var page = 0; page < pages.Count; page++)
        {
            foreach (var root in pages[page].childItems)
            {
                if (root == null || root.unitCount <= 0 || !StoredRootKeys.TryGetKept(root, out var key) ||
                    !CellContentsRecord.CanRecord(key)) continue;
                if (!typeIndex.TryGetValue(key, out var type))
                {
                    type = types.Count;
                    types.Add(key);
                    typeIndex.Add(key, type);
                }
                roots.Add(new RootRecord(page, root.modifiedShape.minX, root.modifiedShape.minY, type, root.unitCount,
                    root.itemFeatures?.Count ?? -1, StableHash.Of(root.shortDescription), StableHash.Of(root.flavorText),
                    root.uniqueId));
            }
        }
        return roots.Count == 0 ? null : new CellContentsRecord(StableHash.Of(layout.Format()), types, roots).Format();
    }

    private static bool Matches(RootRecord record, ItemKey type, GameItem root) =>
        string.Equals(type.Identifier, root.identifier, StringComparison.Ordinal) && record.Units == root.unitCount &&
        record.Features == (root.itemFeatures?.Count ?? -1) && record.Description == StableHash.Of(root.shortDescription) &&
        record.Flavor == StableHash.Of(root.flavorText) && (record.UniqueId == 0 || record.UniqueId == root.uniqueId);

    // Reads the cell's record. A record for another layout, or one that cannot be parsed, is no record.
    private static Hint Parse(GameItem cell)
    {
        try
        {
            if (!cell.IsTag(Tag)) return Hint.None;
            var text = cell.GetTagReadonly(Tag).GetString();
            CellContentsRecord? record;
            if (_preparsed.TryGetValue(cell, out var preparsed) && preparsed.TryGet(text, out record))
                CellReadProfile.AddPreparsed();
            else if (!CellContentsRecord.TryParse(text, out record)) record = null;
            _preparsed.Remove(cell);
            if (record == null || !CellTags.TryReadLayout(cell, out var layout) ||
                record.LayoutHash != StableHash.Of(layout!.Format()))
                return Hint.None;
            var pages = CellPages.Pages(cell);
            if (pages.Count != layout.Pages.Count) return Hint.None;
            var pageIndex = new Dictionary<GameGridInventory, int>();
            for (var index = 0; index < pages.Count; index++) pageIndex[pages[index]] = index;
            var roots = new Dictionary<(int, int, int), RootRecord>();
            foreach (var root in record.Roots)
            {
                if (root.Page >= pages.Count) return Hint.None;
                roots.Add((root.Page, root.X, root.Y), root);
            }
            return new Hint(BasicCellHandler.Instance.Version(cell), pageIndex, roots, record.Types);
        }
        catch (Exception error) when (error is InvalidOperationException or ArgumentException)
        {
            return Hint.None;
        }
    }

    // One record text read on a worker. The result is published once, after the record is built.
    private sealed class Preparsed
    {
        private static readonly object Unreadable = new();
        private readonly string _text;
        private object? _result;

        internal Preparsed(string text) => _text = text;

        internal void Run() =>
            Volatile.Write(ref _result, CellContentsRecord.TryParse(_text, out var record) ? record : Unreadable);

        // Gets the result for this text, once the worker is done; a null record means the text could not be read.
        internal bool TryGet(string? text, out CellContentsRecord? record)
        {
            record = null;
            var result = Volatile.Read(ref _result);
            if (result == null || !string.Equals(text, _text, StringComparison.Ordinal)) return false;
            record = result as CellContentsRecord;
            return true;
        }
    }

    private sealed class Stamp
    {
        internal Stamp(long version) => Version = version;
        internal long Version { get; }
    }

    private sealed class Hint
    {
        internal static readonly Hint None = new(0, null, null, null);

        internal Hint(long version, Dictionary<GameGridInventory, int>? pages,
            Dictionary<(int, int, int), RootRecord>? roots, IReadOnlyList<ItemKey>? types)
        {
            Version = version;
            Pages = pages;
            Roots = roots;
            Types = types;
        }

        internal long Version { get; }
        internal Dictionary<GameGridInventory, int>? Pages { get; }
        internal Dictionary<(int, int, int), RootRecord>? Roots { get; }
        internal IReadOnlyList<ItemKey>? Types { get; }
        internal int Misses;
    }
}
