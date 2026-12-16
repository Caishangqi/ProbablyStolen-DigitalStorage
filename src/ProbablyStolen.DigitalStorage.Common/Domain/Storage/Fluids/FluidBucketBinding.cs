using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace ProbablyStolen.DigitalStorage.Common.Domain.Storage.Fluids;

/// <summary>
/// Which locked pages hold the buckets of each filled rule slot, in order, and the page of the one spare bucket kept for
/// the next bucket a slot needs. Stored as <c>slot:page,page;...|spare</c>. Pages are native page indices and must be
/// checked against the restored pages before use.
/// </summary>
public sealed class FluidBucketBinding : IEquatable<FluidBucketBinding>
{
    /// <summary>The longest text accepted.</summary>
    public const int MaxTextLength = 32 * 1024;

    private static readonly IReadOnlyList<int> NoPages = Array.Empty<int>();

    /// <summary>A cell with no buckets.</summary>
    public static readonly FluidBucketBinding None = new(new SortedDictionary<int, IReadOnlyList<int>>(), null);

    private readonly SortedDictionary<int, IReadOnlyList<int>> _pages;

    private FluidBucketBinding(SortedDictionary<int, IReadOnlyList<int>> pages, int? sparePage)
    {
        _pages = pages;
        SparePage = sparePage;
    }

    /// <summary>Gets the bucket pages of each filled slot, by slot id; every list holds at least one page.</summary>
    public IReadOnlyDictionary<int, IReadOnlyList<int>> SlotPages => _pages;

    /// <summary>Gets the page of the spare bucket, or null when none is kept.</summary>
    public int? SparePage { get; }

    /// <summary>Gets every bucket page, filled slots first.</summary>
    public IEnumerable<int> AllPages
    {
        get
        {
            var pages = _pages.Values.SelectMany(each => each);
            return SparePage is { } spare ? pages.Concat(new[] { spare }) : pages;
        }
    }

    /// <summary>Gets the pages of a slot's buckets in order; empty when the slot has none.</summary>
    public IReadOnlyList<int> PagesOf(int slotId) => _pages.TryGetValue(slotId, out var pages) ? pages : NoPages;

    /// <summary>Gets this binding with the spare bucket added as the last bucket of <paramref name="slotId"/>.</summary>
    public FluidBucketBinding BindSpare(int slotId)
    {
        if (SparePage is not { } spare) throw new InvalidOperationException("No spare bucket is kept.");
        return new FluidBucketBinding(Appended(slotId, spare), null);
    }

    /// <summary>Gets this binding with a new bucket page added as the last bucket of <paramref name="slotId"/>.</summary>
    public FluidBucketBinding Bind(int slotId, int page)
    {
        if (AllPages.Contains(page)) throw new InvalidOperationException("The page already holds a bucket.");
        return new FluidBucketBinding(Appended(slotId, page), SparePage);
    }

    /// <summary>
    /// Gets this binding after the slot's last bucket emptied: it becomes the spare when none is kept, otherwise its page
    /// is returned through <paramref name="freedPage"/> for removal.
    /// </summary>
    public FluidBucketBinding Release(int slotId, out int? freedPage)
    {
        if (!_pages.TryGetValue(slotId, out var slotPages)) throw new InvalidOperationException("The slot has no bucket.");
        var page = slotPages[slotPages.Count - 1];
        var pages = new SortedDictionary<int, IReadOnlyList<int>>(_pages);
        if (slotPages.Count == 1) pages.Remove(slotId);
        else pages[slotId] = slotPages.Take(slotPages.Count - 1).ToArray();
        if (SparePage == null)
        {
            freedPage = null;
            return new FluidBucketBinding(pages, page);
        }

        freedPage = page;
        return new FluidBucketBinding(pages, SparePage);
    }

    /// <summary>Gets this binding with every page above <paramref name="removedPage"/> moved down one.</summary>
    public FluidBucketBinding AfterPageRemoved(int removedPage)
    {
        if (AllPages.Contains(removedPage)) throw new InvalidOperationException("A bound page cannot be removed.");
        int Shift(int page) => page > removedPage ? page - 1 : page;
        var pages = new SortedDictionary<int, IReadOnlyList<int>>();
        foreach (var (slot, slotPages) in _pages) pages[slot] = slotPages.Select(Shift).ToArray();
        return new FluidBucketBinding(pages, SparePage is { } spare ? Shift(spare) : null);
    }

    /// <summary>Formats the binding.</summary>
    public string Format()
    {
        if (!TryFormat(out var text)) throw new InvalidOperationException("Fluid bindings exceed the codec bounds.");
        return text!;
    }

    /// <summary>Formats only bindings that fit the persisted bounds.</summary>
    public bool TryFormat(out string? text)
    {
        text = null;
        if (_pages.Count > FluidPartitionCodec.MaxSlotLines || AllPages.Any(page => page < 1 || page >= LayoutDescriptor.MaxPages) ||
            _pages.Keys.Any(slot => slot < 0)) return false;
        var builder = new StringBuilder();
        foreach (var (slot, pages) in _pages)
        {
            if (builder.Length > 0) builder.Append(';');
            builder.Append(slot.ToString(CultureInfo.InvariantCulture)).Append(':')
                .Append(string.Join(",", pages.Select(page => page.ToString(CultureInfo.InvariantCulture))));
        }

        builder.Append('|');
        if (SparePage is { } spare) builder.Append(spare.ToString(CultureInfo.InvariantCulture));
        if (builder.Length > MaxTextLength) return false;
        text = builder.ToString();
        return true;
    }

    /// <summary>Strictly parses binding text; pages must be positive and distinct, because page 0 is the anchor.</summary>
    public static bool TryParse(string? text, out FluidBucketBinding? binding)
    {
        binding = null;
        if (text == null || text.Length > MaxTextLength) return false;
        var parts = text.Split('|');
        if (parts.Length != 2) return false;
        var pages = new SortedDictionary<int, IReadOnlyList<int>>();
        var used = new HashSet<int>();
        if (parts[0].Length > 0)
        {
            foreach (var entry in parts[0].Split(';'))
            {
                var pair = entry.Split(':');
                if (pair.Length != 2 || !TryNumber(pair[0], 0, out var slot) || pages.Count == FluidPartitionCodec.MaxSlotLines ||
                    pages.ContainsKey(slot)) return false;
                var slotPages = new List<int>();
                foreach (var each in pair[1].Split(','))
                {
                    if (!TryNumber(each, 1, out var page) || page >= LayoutDescriptor.MaxPages || !used.Add(page)) return false;
                    slotPages.Add(page);
                }

                pages[slot] = slotPages.ToArray();
            }
        }

        int? spare = null;
        if (parts[1].Length > 0)
        {
            if (!TryNumber(parts[1], 1, out var sparePage) || sparePage >= LayoutDescriptor.MaxPages || !used.Add(sparePage)) return false;
            spare = sparePage;
        }

        binding = new FluidBucketBinding(pages, spare);
        return true;
    }

    private SortedDictionary<int, IReadOnlyList<int>> Appended(int slotId, int page) =>
        new(_pages) { [slotId] = PagesOf(slotId).Concat(new[] { page }).ToArray() };

    private static bool TryNumber(string text, int minimum, out int value) =>
        int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out value) && value >= minimum &&
        value.ToString(CultureInfo.InvariantCulture) == text;

    /// <inheritdoc />
    public bool Equals(FluidBucketBinding? other) => other != null && SparePage == other.SparePage &&
        _pages.Count == other._pages.Count &&
        _pages.All(entry => other._pages.TryGetValue(entry.Key, out var pages) && pages.SequenceEqual(entry.Value));

    /// <inheritdoc />
    public override bool Equals(object? obj) => Equals(obj as FluidBucketBinding);

    /// <inheritdoc />
    public override int GetHashCode() => Format().GetHashCode();
}
