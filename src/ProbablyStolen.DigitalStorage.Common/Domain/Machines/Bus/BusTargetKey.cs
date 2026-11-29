using System;
using System.Globalization;

namespace ProbablyStolen.DigitalStorage.Common.Domain.Machines.Bus;

/// <summary>Shop-level grids a bus may target.</summary>
public enum StoreGrid
{
    /// <summary>The main shop floor grid.</summary>
    Main,
    /// <summary>The back counter grid.</summary>
    Back,
    /// <summary>The showcase grid.</summary>
    Showcase,
}

/// <summary>
/// Persistent key of a bus target grid: either a shop-level grid, or the n-th grid inside an item identified by its
/// saved unique id. Grids are not saved by reference, so the key is resolved again whenever it is used.
/// </summary>
public readonly struct BusTargetKey : IEquatable<BusTargetKey>
{
    private BusTargetKey(StoreGrid? store, int uniqueId, int gridOrdinal)
    {
        StoreGrid = store;
        UniqueId = uniqueId;
        GridOrdinal = gridOrdinal;
    }

    /// <summary>Gets the shop grid, or null for an item grid.</summary>
    public StoreGrid? StoreGrid { get; }

    /// <summary>Gets the owning item's unique id; zero for a shop grid.</summary>
    public int UniqueId { get; }

    /// <summary>Gets the pre-order index among the item's own grids; zero for a shop grid.</summary>
    public int GridOrdinal { get; }

    /// <summary>Creates a key for a shop-level grid.</summary>
    public static BusTargetKey Store(StoreGrid grid)
    {
        if (!Enum.IsDefined(typeof(StoreGrid), grid)) throw new ArgumentOutOfRangeException(nameof(grid));
        return new BusTargetKey(grid, 0, 0);
    }

    /// <summary>Creates a key for a grid inside an item; fixed native objects with non-positive ids are not targets.</summary>
    public static BusTargetKey Item(int uniqueId, int gridOrdinal)
    {
        if (uniqueId <= 0) throw new ArgumentOutOfRangeException(nameof(uniqueId));
        if (gridOrdinal < 0) throw new ArgumentOutOfRangeException(nameof(gridOrdinal));
        return new BusTargetKey(null, uniqueId, gridOrdinal);
    }

    /// <summary>Returns <c>store:main|back|showcase</c> or <c>item:&lt;id&gt;:&lt;ordinal&gt;</c>.</summary>
    public string ToText() => StoreGrid switch
    {
        Bus.StoreGrid.Main => "store:main",
        Bus.StoreGrid.Back => "store:back",
        Bus.StoreGrid.Showcase => "store:showcase",
        _ => string.Format(CultureInfo.InvariantCulture, "item:{0}:{1}", UniqueId, GridOrdinal),
    };

    /// <summary>Parses the exact text produced by <see cref="ToText"/>.</summary>
    public static bool TryParse(string? text, out BusTargetKey key)
    {
        key = default;
        switch (text)
        {
            case null:
                return false;
            case "store:main":
                key = Store(Bus.StoreGrid.Main);
                return true;
            case "store:back":
                key = Store(Bus.StoreGrid.Back);
                return true;
            case "store:showcase":
                key = Store(Bus.StoreGrid.Showcase);
                return true;
        }

        var parts = text.Split(':');
        if (parts.Length != 3 || parts[0] != "item" || !TryStrictInt(parts[1], out var id) ||
            !TryStrictInt(parts[2], out var ordinal) || id <= 0 || ordinal < 0) return false;
        key = new BusTargetKey(null, id, ordinal);
        return true;
    }

    // Rejects signs, spaces and leading zeros so that every accepted text round-trips unchanged.
    private static bool TryStrictInt(string text, out int value)
    {
        value = 0;
        if (text.Length == 0 || (text.Length > 1 && text[0] == '0')) return false;
        foreach (var ch in text)
            if (ch < '0' || ch > '9') return false;
        return int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out value);
    }

    /// <inheritdoc />
    public bool Equals(BusTargetKey other) => StoreGrid == other.StoreGrid && UniqueId == other.UniqueId && GridOrdinal == other.GridOrdinal;

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is BusTargetKey other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode() => ((StoreGrid.HasValue ? (int)StoreGrid.Value + 1 : 0) * 397 ^ UniqueId) * 397 ^ GridOrdinal;

    /// <inheritdoc />
    public override string ToString() => ToText();

    /// <summary>Compares two keys.</summary>
    public static bool operator ==(BusTargetKey left, BusTargetKey right) => left.Equals(right);

    /// <summary>Compares two keys.</summary>
    public static bool operator !=(BusTargetKey left, BusTargetKey right) => !left.Equals(right);
}
