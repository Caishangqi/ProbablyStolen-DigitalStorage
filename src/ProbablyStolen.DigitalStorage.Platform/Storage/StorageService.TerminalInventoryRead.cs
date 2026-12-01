using System;
using System.Collections.Generic;
using System.Linq;
using ProbablyStolen.DigitalStorage.Api.Stacks;
using ProbablyStolen.DigitalStorage.Client.Terminal.Presentation;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage;

namespace ProbablyStolen.DigitalStorage.Platform.Storage;

internal sealed partial class StorageService
{
    internal TerminalInventoryRead BeginTerminalRead(GameItem terminal) => new(this, terminal);

    internal sealed partial class TerminalInventoryRead
    {
        private readonly StorageService _service;
        private readonly GameItem _terminal;
        private readonly Dictionary<ItemKey, GameItem> _samples = new();
        private readonly Dictionary<ItemKey, TerminalEntry> _texts = new();
        private readonly List<CellRead> _cells = new();
        private Network _network;
        private GameInventory? _parent;
        private Dictionary<ItemKey, TerminalEntry>? _sourceTexts;
        private long _textRevision;

        internal TerminalInventoryRead(StorageService service, GameItem terminal)
        {
            _service = service;
            _terminal = terminal;
        }

        internal TerminalInventorySnapshot? Snapshot { get; private set; }

        internal GameItem? FindSample(ItemKey key) => !_disposed && _samples.TryGetValue(key, out var item) &&
            (item is not GameItemElement element || !element.IsDestroyed()) &&
            CellPages.OwnerOfPage(item.parentInventory) is { } cell && _mounted.ContainsKey(cell) && CellHealth.Get(cell).IsMountable
            ? item : null;

        internal GameItem? FindPreviewSample(ItemKey key) => _watching && FindSample(key) is { } root &&
            CellPages.OwnerOfPage(root.parentInventory) is { } cell && CellHealth.Get(cell).Status != CellHealthStatus.Protected
            ? root : null;

        internal IEnumerable<TerminalLoadProgress> Read()
        {
            _parent = _terminal.parentInventory;
            _network = _service.Connect(_terminal);
            var sourceTexts = _sourceTexts = _service._entryTexts;
            _textRevision = _service._entryTextRevision;
            yield return new TerminalLoadProgress(TerminalLoadStage.Connect);
            var unavailable = _network.StorageUnavailable;
            var count = _network.Cells.Count;
            for (var index = 0; index < count; index++)
            {
                var cell = _network.Cells[index];
                var read = new CellRead(cell);
                _cells.Add(read);
                using (var steps = read.Read().GetEnumerator())
                {
                    while (read.IsCurrent() && steps.MoveNext())
                        yield return new TerminalLoadProgress(TerminalLoadStage.Cells, index, count);
                }
                if (!read.IsCurrent()) yield break;
                var contributions = new Dictionary<ItemKey, Contribution>();
                if (read.Usage == null || read.Footprint == null) unavailable = true;
                else
                {
                    unavailable |= read.Protected;
                    foreach (var _ in ReadContributions(read, contributions))
                        yield return new TerminalLoadProgress(TerminalLoadStage.Cells, index, count);
                    if (!read.IsCurrent()) yield break;
                }
                TrackCell(read, contributions);
                yield return new TerminalLoadProgress(TerminalLoadStage.Cells, index + 1, count);
            }

            var entries = new List<TerminalEntry>(_contributors.Count);
            foreach (var key in _contributors.Keys)
            {
                var total = Total(key);
                _samples.Add(key, total.Sample);
                if (!sourceTexts.TryGetValue(key, out var text)) text = _service.ReadEntryText(key, total.Sample);
                _texts.Add(key, text);
                entries.Add(EntryWithCounts(key, total.Pieces, total.Units));
                yield return new TerminalLoadProgress(TerminalLoadStage.Entries, entries.Count, _contributors.Count);
            }
            Snapshot = new TerminalInventorySnapshot(_network.Online, entries, unavailable);
        }

        // A network signal may have come from another component. Do not inspect pages until this network changes.
        internal bool HasNetworkChanged()
        {
            if (_network.Cells == null) return false; // The Connect stage has not captured a baseline yet.
            if (SaveManager.IsDecoding || !ReferenceEquals(_parent, _terminal.parentInventory)) return true;
            var current = _service.Connect(_terminal);
            if (current.Online != _network.Online || current.StorageUnavailable != _network.StorageUnavailable ||
                current.Grid.ControllerCount != _network.Grid.ControllerCount || current.Cells.Count != _network.Cells.Count)
                return true;
            if (current.Grid.ControllerCount == 1 &&
                !ReferenceEquals(current.Snapshot.FindController(current.Grid), _network.Snapshot.FindController(_network.Grid)))
                return true;
            for (var i = 0; i < current.Cells.Count; i++)
                if (!ReferenceEquals(current.Cells[i], _network.Cells[i])) return true;
            return false;
        }

        // No callback is run between this fence and publishing. The full footprint catches changes that emit no event.
        internal bool TryPublish()
        {
            if (_disposed || _watching || Snapshot == null || _service._entryTextRevision != _textRevision ||
                HasNetworkChanged()) return false;
            foreach (var read in _cells)
            {
                if (!read.IsCurrent() || read.Footprint?.Matches(read.Cell) == false ||
                    read.InvalidLayout && CellPages.IsComplete(read.Cell)) return false;
            }
            foreach (var read in _cells) read.Publish();
            _cells.Clear();
            if (_network.Online && ReferenceEquals(_sourceTexts, _service._entryTexts))
                _service._entryTexts = new Dictionary<ItemKey, TerminalEntry>(_texts);
            _sourceTexts = null;
            CellPages.InventoryChanged += MarkDirty;
            _watching = true;
            return true;
        }

        private TerminalEntry EntryWithCounts(ItemKey key, long pieces, long units)
        {
            var text = _texts[key];
            return new TerminalEntry(key, pieces, text.DisplayName, text.SpriteKey, text.SpriteWidth,
                text.SpriteHeight, document: text.Document, totalUnits: units);
        }

        private static IEnumerable<int> ReadContributions(CellRead read, Dictionary<ItemKey, Contribution> contributions,
            IReadOnlyDictionary<ItemKey, Contribution>? previousContributions = null)
        {
            var footprint = read.Footprint!;
            var usage = read.Usage!;
            for (var page = 0; page < footprint.PageCount; page++)
            {
                var view = read.Pages[page];
                if (!view.IsProtected)
                {
                    for (var index = 0; index < footprint.RootCount(page); index++)
                    {
                        if (!read.IsCurrent()) yield break;
                        var root = footprint.Root(page, index);
                        if (!footprint.RootMatches(page, index, root))
                            throw new InvalidOperationException("A stored root changed during the read.");
                        var key = RootType(view, root) ?? throw new InvalidOperationException("A stored root has no readable type.");
                        if (contributions.TryGetValue(key, out var previous))
                        {
                            var total = previous.Add(1, root.unitCount);
                            contributions[key] = previousContributions?.TryGetValue(key, out var kept) == true &&
                                ReferenceEquals(root, kept.Sample) ? new Contribution(total.Pieces, total.Units, root) : total;
                        }
                        else contributions.Add(key, new Contribution(1, root.unitCount, root));
                        yield return 0;
                    }
                }
                yield return 0;
            }
            if (!read.IsCurrent()) yield break;
            if (contributions.Count != usage.TypeCount)
                throw new InvalidOperationException("Stored types do not match their recorded usage.");
            foreach (var pair in contributions)
            {
                if (!read.IsCurrent()) yield break;
                var expected = usage.Get(pair.Key);
                if (expected.Pieces != pair.Value.Pieces || expected.Units != pair.Value.Units)
                    throw new InvalidOperationException("Stored counts do not match their recorded usage.");
                yield return 0;
            }
        }

        private sealed class CellRead
        {
            private readonly long _version;
            private readonly long _mutationVersion;
            private readonly CellHealthStatus _health;
            private CellView? _newView;
            private bool _changedFootprint;

            internal CellRead(GameItem cell)
            {
                Cell = cell;
                _health = CellHealth.Get(cell).Status;
                _version = CellInventoryCache.Version(cell);
                _mutationVersion = CellInventoryCache.MutationVersion(cell);
            }

            internal GameItem Cell { get; }
            internal bool InvalidLayout { get; private set; }
            internal bool Protected { get; private set; }
            internal IReadOnlyList<PageView> Pages { get; private set; } = Array.Empty<PageView>();
            internal CellUsage? Usage { get; private set; }
            internal CellInventoryCache.Footprint? Footprint { get; private set; }

            // A warm entry can predate our captured version while its deferred identity check is still queued.
            internal bool IsCurrent() => CellInventoryCache.Version(Cell) == _version &&
                CellInventoryCache.MutationVersion(Cell) == _mutationVersion && !StoredItemChanges.HasPendingCheck(Cell) &&
                CellHealth.Get(Cell).Status == _health;

            internal IEnumerable<int> Read(bool verifyContents = false)
            {
                if (!BasicCellHandler.IsCell(Cell) || SaveManager.IsDecoding || CellPages.Tabs(Cell) is not { } tabs ||
                    !CellHealth.Get(Cell).IsMountable) yield break;
                var footprint = CellInventoryCache.KeptFootprint(Cell, out var pages, out var usage);
                if (verifyContents) footprint = null;
                if (footprint != null)
                {
                    foreach (var match in footprint.MatchPages(Cell))
                    {
                        if (!match)
                        {
                            _changedFootprint = true;
                            footprint = null;
                            break;
                        }
                        yield return 0;
                    }
                }
                var warm = footprint != null;
                if (!warm)
                {
                    if (!CellTags.TryReadLayout(Cell, out var layout))
                    {
                        InvalidLayout = true;
                        yield break;
                    }
                    foreach (var issue in CellPages.CheckLinks(Cell, tabs, layout!))
                    {
                        if (issue != null)
                        {
                            InvalidLayout = true;
                            yield break;
                        }
                        yield return 0;
                    }
                    footprint = new CellInventoryCache.Footprint(Cell);
                    foreach (var _ in CellPages.ReadContentSteps(Cell, StoredRootKeys.Identify,
                                 (readPages, readUsage) => { pages = readPages; usage = readUsage; }, footprint))
                        yield return 0;
                }
                var writeState = _health is CellHealthStatus.Protected or CellHealthStatus.ReadOnly
                    ? CellWriteState.ExtractOnly : CellWriteState.Writable;
                var view = CellPages.ViewOf(Cell, pages, usage, writeState, recordProtection: false);
                if (!warm) _newView = view;
                Footprint = footprint;
                Pages = view.Pages;
                Usage = view.Usage;
                Protected = view.Pages.Any(page => page.IsProtected);
            }

            internal void Publish()
            {
                if (Protected && _health == CellHealthStatus.Available)
                    CellHealth.Set(Cell, new CellHealthState(CellHealthStatus.Protected));
                if (_newView != null && Footprint != null)
                {
                    CellInventoryCache.RememberValidated(Cell, _newView, Footprint);
                    if (_changedFootprint) CellPages.QueueInventoryChange(Cell);
                }
            }
        }
    }
}
