using System;
using System.Collections.Generic;
using System.Linq;
using ProbablyStolen.DigitalStorage.Api.Stacks;
using ProbablyStolen.DigitalStorage.Client.Terminal.Presentation;
using ProbablyStolen.DigitalStorage.Common.Diagnostics;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage;

namespace ProbablyStolen.DigitalStorage.Platform.Storage;

internal sealed partial class StorageService
{
    internal SupplierStorage BeginTerminalRead(GameItem terminal) => new(this, terminal);

    /// <summary>
    /// The storage a terminal window shows: the cells of the terminal's network, mounted over their loaded contents.
    /// The first load loads cells a few roots per step and sums their usage per type; later, <see cref="TryDrain"/>
    /// sums again only the cells whose version moved and reports the types whose totals changed. A sample root per
    /// type gives the window its name, picture and tooltip.
    /// </summary>
    internal sealed class SupplierStorage : IDisposable
    {
        private readonly StorageService _service;
        private readonly GameItem _terminal;
        private readonly List<Mount> _mounts = new();
        private readonly Dictionary<GameItem, int> _mounted = new();
        private readonly Dictionary<ItemKey, Total> _totals = new();
        private readonly Dictionary<ItemKey, GameItem> _samples = new();
        private readonly Dictionary<ItemKey, TerminalEntry> _texts = new();
        private readonly Dictionary<Key, TerminalEntry> _sourced = new();
        private long[] _sourceRevisions = Array.Empty<long>();
        private Network _network;
        private GameInventory? _parent;
        private Dictionary<ItemKey, TerminalEntry>? _sourceTexts;
        private long _textRevision;
        private bool _unavailable;
        private bool _committed;
        private bool _disposed;

        internal SupplierStorage(StorageService service, GameItem terminal)
        {
            _service = service;
            _terminal = terminal;
        }

        internal readonly struct Change
        {
            internal Change(TerminalEntry entry, bool sampleChanged) => (Entry, SampleChanged) = (entry, sampleChanged);
            internal TerminalEntry Entry { get; }
            internal bool SampleChanged { get; }
        }

        internal TerminalInventorySnapshot? Snapshot { get; private set; }

        /// <summary>The cells of the first load and the page reads they needed.</summary>
        internal LoadReport Report { get; private set; }

        internal readonly struct LoadReport
        {
            internal LoadReport(int cells, int cellsRead, CellReadProfile.Sample reads) =>
                (Cells, CellsRead, Reads) = (cells, cellsRead, reads);

            internal int Cells { get; }
            /// <summary>Cells whose contents were not loaded yet and were read from their pages.</summary>
            internal int CellsRead { get; }
            internal CellReadProfile.Sample Reads { get; }
        }

        internal GameItem? FindSample(ItemKey key) =>
            !_disposed && _samples.TryGetValue(key, out var item) && IsSample(item, key) ? item : null;

        internal GameItem? FindPreviewSample(ItemKey key) => _committed ? FindSample(key) : null;

        /// <summary>
        /// Mounts the terminal's network and loads each cell that is not loaded yet, then builds one entry per type.
        /// A cell that changes while it is loaded step by step is loaded again at once, as any other use would.
        /// </summary>
        internal IEnumerable<TerminalLoadProgress> Load()
        {
            _parent = _terminal.parentInventory;
            _network = _service.Connect(_terminal);
            _sourceTexts = _service._entryTexts;
            _textRevision = _service._entryTextRevision;
            yield return new TerminalLoadProgress(TerminalLoadStage.Connect);
            _unavailable = _network.StorageUnavailable;
            var cells = _network.Cells;
            var count = cells.Count;
            var failed = false;
            var cellsRead = 0;
            var reads = new CellReadProfile.Sample();
            for (var index = 0; index < count; index++)
            {
                var cell = cells[index];
                if (_service._entrySources.Any(source => source.OwnsCell(cell)))
                {
                    yield return new TerminalLoadProgress(TerminalLoadStage.Cells, index + 1, count);
                    continue;
                }
                if (!BasicCellHandler.Instance.IsLoaded(cell))
                {
                    cellsRead++;
                    if (CanLoadInSteps(cell))
                    {
                        using var steps = BasicCellHandler.Instance.LoadSteps(cell).GetEnumerator();
                        while (!_disposed)
                        {
                            var before = CellReadProfile.Take();
                            var stepped = TryStep(steps);
                            reads += CellReadProfile.Take() - before;
                            if (!stepped) break;
                            yield return new TerminalLoadProgress(TerminalLoadStage.Cells, index, count);
                        }
                    }
                }
                if (_disposed) yield break;
                var beforeMount = CellReadProfile.Take();
                failed |= !MountCell(cell);
                reads += CellReadProfile.Take() - beforeMount;
                Report = new LoadReport(count, cellsRead, reads);
                yield return new TerminalLoadProgress(TerminalLoadStage.Cells, index + 1, count);
            }
            // A cell that failed to load is now recorded as unavailable, so the network no longer lists it.
            if (failed) _network = _service.Connect(_terminal);

            var entries = new List<TerminalEntry>(_totals.Count);
            foreach (var pair in _totals)
            {
                if (_disposed) yield break;
                if (Sample(pair.Key) is not { } sample)
                {
                    _service._diagnostics.Once(_terminal, LogVerbosity.Error, "terminal_sample_missing",
                        "One stored type could not be represented because no verified sample root was found.",
                        () => new[] { LogField.Of("reason", "sample_root_unavailable") });
                    continue;
                }
                _samples.Add(pair.Key, sample);
                if (!_sourceTexts.TryGetValue(pair.Key, out var text)) text = _service.ReadEntryText(pair.Key, sample);
                _texts.Add(pair.Key, text);
                entries.Add(EntryWithCounts(pair.Key, pair.Value));
                yield return new TerminalLoadProgress(TerminalLoadStage.Entries, entries.Count, _totals.Count);
            }
            if (_disposed) yield break;
            _sourceRevisions = _service._entrySources.Select(source => source.Revision).ToArray();
            foreach (var source in _service._entrySources)
            {
                foreach (var entry in source.Read(_terminal))
                {
                    _sourced[entry.Key] = entry;
                    entries.Add(entry);
                }
            }
            Snapshot = new TerminalInventorySnapshot(_network.Online, entries, _unavailable,
                TerminalOfflineReason.KeyOf(_network.Status));
        }

        // A network signal may have come from another component. Do not inspect pages until this network changes.
        internal bool HasNetworkChanged()
        {
            if (_network.Cells == null) return false; // The Connect stage has not captured a baseline yet.
            if (SaveManager.IsDecoding || !ReferenceEquals(_parent, _terminal.parentInventory)) return true;
            var current = _service.Connect(_terminal);
            if (current.Status != _network.Status || current.StorageUnavailable != _network.StorageUnavailable ||
                current.Grid.ControllerCount != _network.Grid.ControllerCount || current.Cells.Count != _network.Cells.Count)
                return true;
            if (current.Grid.ControllerCount == 1 &&
                !ReferenceEquals(current.Snapshot.FindController(current.Grid), _network.Snapshot.FindController(_network.Grid)))
                return true;
            for (var i = 0; i < current.Cells.Count; i++)
                if (!ReferenceEquals(current.Cells[i], _network.Cells[i])) return true;
            return false;
        }

        /// <summary>
        /// Makes the loaded entries the window's baseline. Changes made since the load are reported by the next
        /// <see cref="TryDrain"/>; only a changed network or language makes the load obsolete.
        /// </summary>
        internal bool TryCommit()
        {
            if (_disposed || _committed || Snapshot == null || _service._entryTextRevision != _textRevision ||
                HasNetworkChanged()) return false;
            if (_network.Online && ReferenceEquals(_sourceTexts, _service._entryTexts))
                _service._entryTexts = new Dictionary<ItemKey, TerminalEntry>(_texts);
            _sourceTexts = null;
            _committed = true;
            return true;
        }

        /// <summary>
        /// Sums again the cells whose version moved since they were last summed and returns the types whose totals or
        /// sample changed, each with its absolute counts. Returns false when the window must load again: the cell or
        /// network can no longer be read as it was mounted.
        /// </summary>
        internal bool TryDrain(out IReadOnlyList<Change> changes)
        {
            changes = Array.Empty<Change>();
            if (!_committed || _disposed || SaveManager.IsDecoding ||
                !ReferenceEquals(_parent, _terminal.parentInventory) || _service._entryTextRevision != _textRevision) return false;
            var updates = new List<Change>();
            if (_service._entrySources.Count != _sourceRevisions.Length) return false;
            for (var index = 0; index < _sourceRevisions.Length; index++)
                if (_service._entrySources[index].Revision != _sourceRevisions[index])
                {
                    DrainSources(updates);
                    break;
                }
            var changed = new List<int>();
            for (var index = 0; index < _mounts.Count; index++)
                if (BasicCellHandler.Instance.Version(_mounts[index].Cell) != _mounts[index].Version) changed.Add(index);
            if (changed.Count == 0)
            {
                changes = updates;
                return true;
            }

            var before = new Dictionary<ItemKey, Total>();
            foreach (var index in changed)
            {
                var mount = _mounts[index];
                if (_service.ReadCell(mount.Cell) is not { } inventory || IsProtected(inventory.View) != mount.Protected)
                    return false;
                var contributions = Contributions(inventory.View.Usage);
                foreach (var key in mount.Contributions.Keys.Concat(contributions.Keys))
                    if (!before.ContainsKey(key)) before.Add(key, _totals.TryGetValue(key, out var total) ? total : default);
                foreach (var pair in mount.Contributions) Subtract(pair.Key, pair.Value);
                foreach (var pair in contributions) Add(pair.Key, pair.Value);
                _mounts[index] = new Mount(mount.Cell, BasicCellHandler.Instance.Version(mount.Cell), mount.Protected, contributions);
            }

            foreach (var pair in before)
            {
                var key = pair.Key;
                var after = _totals.TryGetValue(key, out var total) ? total : default;
                _samples.TryGetValue(key, out var previous);
                if (after.Pieces == 0)
                {
                    if (previous == null || !_texts.TryGetValue(key, out var text)) continue;
                    _samples.Remove(key);
                    _texts.Remove(key);
                    _service._anomalyChecked.Remove(key);
                    updates.Add(new Change(text.WithAmount(0), sampleChanged: true));
                    continue;
                }
                var sample = previous != null && IsSample(previous, key) ? previous : Sample(key);
                if (sample == null) return false;
                var sampleChanged = !ReferenceEquals(previous, sample);
                if (!sampleChanged && pair.Value.Pieces == after.Pieces && pair.Value.Units == after.Units) continue;
                _samples[key] = sample;
                if (sampleChanged || !_texts.ContainsKey(key)) _texts[key] = _service.ReadEntryText(key, sample);
                updates.Add(new Change(EntryWithCounts(key, after), sampleChanged));
            }
            changes = updates;
            return true;
        }

        private void DrainSources(List<Change> updates)
        {
            _sourceRevisions = _service._entrySources.Select(source => source.Revision).ToArray();
            var current = _service._entrySources.SelectMany(source => source.Read(_terminal)).ToDictionary(entry => entry.Key);
            foreach (var pair in _sourced.ToArray())
            {
                if (current.ContainsKey(pair.Key)) continue;
                _sourced.Remove(pair.Key);
                updates.Add(new Change(pair.Value.WithAmount(0), sampleChanged: true));
            }
            foreach (var pair in current)
            {
                _sourced.TryGetValue(pair.Key, out var previous);
                var renamed = previous == null || previous.DisplayName != pair.Value.DisplayName ||
                    previous.SpriteKey != pair.Value.SpriteKey ||
                    !previous.Document.Equals(pair.Value.Document);
                if (!renamed && previous!.Amount == pair.Value.Amount) continue;
                _sourced[pair.Key] = pair.Value;
                updates.Add(new Change(pair.Value, sampleChanged: renamed));
            }
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _mounts.Clear();
            _mounted.Clear();
            _totals.Clear();
            _samples.Clear();
            _texts.Clear();
            _sourced.Clear();
            _sourceTexts = null;
            Snapshot = null;
        }

        private static bool CanLoadInSteps(GameItem cell) => BasicCellHandler.Instance.IsCell(cell) && !SaveManager.IsDecoding &&
            CellHealth.Get(cell).IsMountable && CellTags.TryReadLayout(cell, out _);

        // A failed step leaves the cell unloaded; mounting it then loads it at once and reports why it is unavailable.
        private static bool TryStep(IEnumerator<int> steps)
        {
            try { return steps.MoveNext(); }
            catch (Exception error) when (error is InvalidOperationException or ArgumentException) { return false; }
        }

        private bool MountCell(GameItem cell)
        {
            if (_service.ReadCell(cell) is not { } inventory)
            {
                if (CellHealth.Get(cell).Status != CellHealthStatus.Protected) _unavailable = true;
                return false;
            }
            var isProtected = IsProtected(inventory.View);
            var contributions = Contributions(inventory.View.Usage);
            _mounted.Add(cell, _mounts.Count);
            _mounts.Add(new Mount(cell, BasicCellHandler.Instance.Version(cell), isProtected, contributions));
            foreach (var pair in contributions) Add(pair.Key, pair.Value);
            return true;
        }

        private static bool IsProtected(CellView view) => view.Pages.Any(page => page.IsProtected);

        private static Dictionary<ItemKey, Total> Contributions(CellUsage usage) =>
            usage.Types.ToDictionary(pair => pair.Key, pair => new Total(pair.Value.Pieces, pair.Value.Units));

        private void Add(ItemKey key, Total amount) =>
            _totals[key] = _totals.TryGetValue(key, out var total) ? total.Plus(amount) : amount;

        private void Subtract(ItemKey key, Total amount)
        {
            var left = _totals[key].Minus(amount);
            if (left.Pieces == 0) _totals.Remove(key);
            else _totals[key] = left;
        }

        // The first mounted cell that holds the type gives its sample, so the sample stays put while that cell does.
        private GameItem? Sample(ItemKey key)
        {
            foreach (var mount in _mounts)
                if (mount.Contributions.ContainsKey(key) && BasicCellHandler.Instance.FindSample(mount.Cell, key) is { } root)
                    return root;
            return null;
        }

        private bool IsSample(GameItem item, ItemKey key) =>
            !(item is GameItemElement element && element.IsDestroyed()) &&
            CellPages.OwnerOfPage(item.parentInventory) is { } cell && _mounted.TryGetValue(cell, out var index) &&
            _mounts[index].Contributions.ContainsKey(key) && CellHealth.Get(cell).IsMountable;

        private TerminalEntry EntryWithCounts(ItemKey key, Total total)
        {
            var text = _texts[key];
            return new TerminalEntry(key, total.Pieces, text.DisplayName, text.SpriteKey, text.SpriteWidth,
                text.SpriteHeight, document: text.Document, totalUnits: total.Units);
        }

        private readonly struct Mount
        {
            internal Mount(GameItem cell, long version, bool isProtected, Dictionary<ItemKey, Total> contributions) =>
                (Cell, Version, Protected, Contributions) = (cell, version, isProtected, contributions);

            internal GameItem Cell { get; }
            internal long Version { get; }
            internal bool Protected { get; }
            internal Dictionary<ItemKey, Total> Contributions { get; }
        }

        private readonly struct Total
        {
            internal Total(long pieces, long units) => (Pieces, Units) = (pieces, units);
            internal long Pieces { get; }
            internal long Units { get; }
            internal Total Plus(Total other) => new(checked(Pieces + other.Pieces), checked(Units + other.Units));
            internal Total Minus(Total other) => new(checked(Pieces - other.Pieces), checked(Units - other.Units));
        }
    }
}
