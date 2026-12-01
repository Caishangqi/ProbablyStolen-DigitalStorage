using System;
using System.Collections.Generic;
using System.Linq;
using ProbablyStolen.DigitalStorage.Api.Stacks;
using ProbablyStolen.DigitalStorage.Client.Terminal.Presentation;

namespace ProbablyStolen.DigitalStorage.Platform.Storage;

internal sealed partial class StorageService
{
    internal sealed partial class TerminalInventoryRead : IDisposable
    {
        private readonly Dictionary<GameItem, int> _mounted = new();
        private readonly List<Dictionary<ItemKey, Contribution>> _contributions = new();
        private readonly List<(GameItem Cell, bool Protected)> _membership = new();
        private readonly Dictionary<ItemKey, SortedDictionary<int, Contribution>> _contributors = new();
        private HashSet<int> _dirty = new();
        private bool _watching;
        private bool _disposed;

        internal readonly struct Change
        {
            internal Change(TerminalEntry entry, bool sampleChanged) => (Entry, SampleChanged) = (entry, sampleChanged);
            internal TerminalEntry Entry { get; }
            internal bool SampleChanged { get; }
        }

        private readonly struct Contribution
        {
            internal Contribution(long pieces, long units, GameItem sample) => (Pieces, Units, Sample) = (pieces, units, sample);
            internal long Pieces { get; }
            internal long Units { get; }
            internal GameItem Sample { get; }
            internal Contribution Add(long pieces, long units) => new(checked(Pieces + pieces), checked(Units + units), Sample);
        }

        private void TrackCell(CellRead read, Dictionary<ItemKey, Contribution> contributions)
        {
            var index = _contributions.Count;
            _mounted.Add(read.Cell, index);
            _membership.Add((read.Cell, read.Protected));
            _contributions.Add(contributions);
            foreach (var pair in contributions) SetContribution(index, pair.Key, pair.Value);
        }

        private void SetContribution(int index, ItemKey key, Contribution contribution)
        {
            if (!_contributors.TryGetValue(key, out var cells))
                _contributors.Add(key, cells = new SortedDictionary<int, Contribution>());
            cells[index] = contribution;
        }

        private Contribution Total(ItemKey key)
        {
            if (!_contributors.TryGetValue(key, out var cells)) return default;
            using var contributions = cells.Values.GetEnumerator();
            if (!contributions.MoveNext()) return default;
            var total = contributions.Current;
            while (contributions.MoveNext()) total = total.Add(contributions.Current.Pieces, contributions.Current.Units);
            return total;
        }

        private void MarkDirty(GameItem cell)
        {
            if (_mounted.TryGetValue(cell, out var index)) _dirty.Add(index);
        }

        // Called at a frame boundary, never during a native callback. A separate batch preserves marks made during a read.
        internal bool TryDrain(out IReadOnlyList<Change> changes)
        {
            changes = Array.Empty<Change>();
            if (!_watching || _disposed || SaveManager.IsDecoding ||
                !ReferenceEquals(_parent, _terminal.parentInventory) || _service._entryTextRevision != _textRevision) return false;
            if (_dirty.Count == 0 || _dirty.Any(index => StoredItemChanges.HasPendingCheck(_membership[index].Cell))) return true;
            var batch = _dirty;
            _dirty = new HashSet<int>();
            var reads = new List<(int Index, CellRead Read, Dictionary<ItemKey, Contribution> Contributions)>();
            foreach (var index in batch)
            {
                var previous = _membership[index];
                var baseline = _contributions[index];
                var read = new CellRead(previous.Cell);
                foreach (var _ in read.Read(verifyContents: true)) { }
                if (_disposed || read.Usage == null || read.Footprint == null || read.Protected != previous.Protected) return false;
                var contributions = new Dictionary<ItemKey, Contribution>();
                foreach (var _ in ReadContributions(read, contributions, baseline)) { }
                reads.Add((index, read, contributions));
            }

            if (_disposed) return false;
            if (_dirty.Count != 0 || reads.Any(staged => !staged.Read.IsCurrent()))
            {
                _dirty.UnionWith(batch);
                return true;
            }
            if (_disposed || SaveManager.IsDecoding || !ReferenceEquals(_parent, _terminal.parentInventory) ||
                _service._entryTextRevision != _textRevision) return false;
            var before = new Dictionary<ItemKey, Contribution>();
            foreach (var (index, _, contributions) in reads)
            {
                foreach (var key in _contributions[index].Keys)
                    if (!before.ContainsKey(key)) before.Add(key, Total(key));
                foreach (var key in contributions.Keys)
                    if (!before.ContainsKey(key)) before.Add(key, Total(key));
            }
            foreach (var (index, _, contributions) in reads)
            {
                foreach (var key in _contributions[index].Keys)
                {
                    var cells = _contributors[key];
                    cells.Remove(index);
                    if (cells.Count == 0) _contributors.Remove(key);
                }
                foreach (var pair in contributions) SetContribution(index, pair.Key, pair.Value);
                _contributions[index] = contributions;
            }
            var updates = new List<Change>();
            foreach (var pair in before)
            {
                var after = Total(pair.Key);
                var sampleChanged = !ReferenceEquals(pair.Value.Sample, after.Sample);
                if (pair.Value.Pieces == after.Pieces && pair.Value.Units == after.Units && !sampleChanged) continue;
                if (after.Pieces == 0)
                {
                    _samples.Remove(pair.Key);
                    updates.Add(new Change(_texts[pair.Key].WithAmount(0), sampleChanged));
                    _texts.Remove(pair.Key);
                    _service._anomalyChecked.Remove(pair.Key);
                }
                else
                {
                    _samples[pair.Key] = after.Sample;
                    if (sampleChanged) _texts[pair.Key] = _service.ReadEntryText(pair.Key, after.Sample);
                    updates.Add(new Change(EntryWithCounts(pair.Key, after.Pieces, after.Units), sampleChanged));
                }
            }
            changes = updates;
            return true;
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            if (_watching) CellPages.InventoryChanged -= MarkDirty;
            _watching = false;
            _dirty.Clear();
            _samples.Clear();
            _contributors.Clear();
            _contributions.Clear();
            _membership.Clear();
            _mounted.Clear();
            _cells.Clear();
            _texts.Clear();
            _sourceTexts = null;
            Snapshot = null;
        }
    }
}
