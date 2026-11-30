using System;
using System.Globalization;
using System.Text;

namespace ProbablyStolen.DigitalStorage.Common.Domain.Machines.Bus;

/// <summary>Shop-level inventories on <c>EmporiumEntry</c> that a bus may target.</summary>
public enum StoreGrid
{
    /// <summary>The main shop floor grid.</summary>
    Main,

    /// <summary>The back counter grid.</summary>
    Back,

    /// <summary>The showcase grid.</summary>
    Showcase,

    /// <summary>The hidden stash grid.</summary>
    Hidden,

    /// <summary>The hireling inventory grid.</summary>
    Hireling,

    /// <summary>The after-hour ground grid.</summary>
    AfterhourGround,

    /// <summary>The after-hour left pocket slot.</summary>
    AfterhourLeft,

    /// <summary>The after-hour backpack equip slot.</summary>
    AfterhourBackpack,

    /// <summary>The after-hour right pocket slot.</summary>
    AfterhourRight,
}

/// <summary>
/// Key of a bus target inventory: a shop-level grid, the n-th grid inside a persistent item or fixed native fixture,
/// a named ownerless inventory, or an anonymous ownerless inventory bound to one loaded game session.
/// </summary>
public readonly struct BusTargetKey : IEquatable<BusTargetKey>
{
    private const int SessionTokenLength = 16;
    private static readonly UTF8Encoding Utf8 = new(false, true);

    private BusTargetKey(BusTargetKind kind, StoreGrid? store, int uniqueId, int gridOrdinal, string? inventoryId,
        string? sessionToken, long runtimeId)
    {
        Kind = kind;
        StoreGrid = store;
        UniqueId = uniqueId;
        GridOrdinal = gridOrdinal;
        InventoryId = inventoryId;
        SessionToken = sessionToken;
        RuntimeId = runtimeId;
    }

    /// <summary>Gets how the target inventory is located.</summary>
    public BusTargetKind Kind { get; }

    /// <summary>Gets the shop grid when <see cref="Kind"/> is <see cref="BusTargetKind.Store"/>; otherwise null.</summary>
    public StoreGrid? StoreGrid { get; }

    /// <summary>Gets the owning item's unique id for item or fixture keys; otherwise zero.</summary>
    public int UniqueId { get; }

    /// <summary>Gets the pre-order index among the owner's own grids for item or fixture keys; otherwise zero.</summary>
    public int GridOrdinal { get; }

    /// <summary>Gets the non-empty inventory identifier when <see cref="Kind"/> is <see cref="BusTargetKind.NamedInventory"/>.</summary>
    public string? InventoryId { get; }

    /// <summary>Gets the 16-hex session token when <see cref="Kind"/> is <see cref="BusTargetKind.SessionInventory"/>.</summary>
    public string? SessionToken { get; }

    /// <summary>Gets the positive session runtime id when <see cref="Kind"/> is <see cref="BusTargetKind.SessionInventory"/>.</summary>
    public long RuntimeId { get; }

    /// <summary>Creates a key for a shop-level inventory.</summary>
    public static BusTargetKey Store(StoreGrid grid)
    {
        if (!Enum.IsDefined(typeof(StoreGrid), grid)) throw new ArgumentOutOfRangeException(nameof(grid));
        return new BusTargetKey(BusTargetKind.Store, grid, 0, 0, null, null, 0);
    }

    /// <summary>Creates a key for a grid inside a persistent item with a positive unique id.</summary>
    public static BusTargetKey Item(int uniqueId, int gridOrdinal)
    {
        if (uniqueId <= 0) throw new ArgumentOutOfRangeException(nameof(uniqueId));
        if (gridOrdinal < 0) throw new ArgumentOutOfRangeException(nameof(gridOrdinal));
        return new BusTargetKey(BusTargetKind.Item, null, uniqueId, gridOrdinal, null, null, 0);
    }

    /// <summary>Creates a key for a grid inside a fixed native fixture with a negative unique id.</summary>
    public static BusTargetKey Fixture(int uniqueId, int gridOrdinal)
    {
        if (uniqueId >= 0 || uniqueId == int.MinValue) throw new ArgumentOutOfRangeException(nameof(uniqueId));
        if (gridOrdinal < 0) throw new ArgumentOutOfRangeException(nameof(gridOrdinal));
        return new BusTargetKey(BusTargetKind.Fixture, null, uniqueId, gridOrdinal, null, null, 0);
    }

    /// <summary>Creates a key for an ownerless inventory with a unique non-empty <c>GameInventory.identifier</c>.</summary>
    public static BusTargetKey NamedInventory(string inventoryId)
    {
        if (string.IsNullOrWhiteSpace(inventoryId)) throw new ArgumentException("Inventory identifier cannot be blank.", nameof(inventoryId));
        return new BusTargetKey(BusTargetKind.NamedInventory, null, 0, 0, inventoryId, null, 0);
    }

    /// <summary>Creates a key for an anonymous ownerless inventory valid only in the given session.</summary>
    public static BusTargetKey SessionInventory(string sessionToken, long runtimeId)
    {
        if (!IsValidSessionToken(sessionToken)) throw new ArgumentException("Session token must be 16 lowercase hex digits.", nameof(sessionToken));
        if (runtimeId <= 0) throw new ArgumentOutOfRangeException(nameof(runtimeId));
        return new BusTargetKey(BusTargetKind.SessionInventory, null, 0, 0, null, sessionToken, runtimeId);
    }

    /// <summary>Encodes this key as canonical wire text.</summary>
    public string ToText() => Kind switch
    {
        BusTargetKind.Store when StoreGrid.HasValue => StoreToText(StoreGrid.Value),
        BusTargetKind.Item when UniqueId > 0 && GridOrdinal >= 0 =>
            string.Format(CultureInfo.InvariantCulture, "item:{0}:{1}", UniqueId, GridOrdinal),
        BusTargetKind.Fixture when UniqueId < 0 && UniqueId != int.MinValue && GridOrdinal >= 0 =>
            string.Format(CultureInfo.InvariantCulture, "fixture:{0}:{1}", UniqueId, GridOrdinal),
        BusTargetKind.NamedInventory when !string.IsNullOrWhiteSpace(InventoryId) =>
            "inv:" + EncodeBase64Url(InventoryId!),
        BusTargetKind.SessionInventory when SessionToken != null && RuntimeId > 0 =>
            string.Format(CultureInfo.InvariantCulture, "session:{0}:{1}", SessionToken, RuntimeId),
        _ => throw new InvalidOperationException("Uninitialized BusTargetKey cannot be encoded."),
    };

    /// <summary>Parses canonical v2 wire text produced by <see cref="ToText"/>.</summary>
    public static bool TryParse(string? text, out BusTargetKey key)
    {
        key = default;
        if (text == null) return false;
        if (TryParseStore(text, out var storeGrid))
        {
            key = Store(storeGrid);
            return true;
        }

        var parts = text.Split(':');
        switch (parts[0])
        {
            case "item":
                if (parts.Length != 3 || !TryStrictPositiveInt(parts[1], out var itemId) ||
                    !TryStrictNonNegativeInt(parts[2], out var itemOrd)) return false;
                key = Item(itemId, itemOrd);
                return true;

            case "fixture":
                if (parts.Length != 3 || !TryStrictNegativeInt(parts[1], out var fixtureId) ||
                    !TryStrictNonNegativeInt(parts[2], out var fixtureOrd)) return false;
                key = Fixture(fixtureId, fixtureOrd);
                return true;

            case "inv":
                if (parts.Length != 2 || !TryDecodeBase64Url(parts[1], out var invId) ||
                    string.IsNullOrWhiteSpace(invId)) return false;
                key = NamedInventory(invId);
                return true;

            case "session":
                if (parts.Length != 3 || !IsValidSessionToken(parts[1]) ||
                    !TryStrictPositiveLong(parts[2], out var runtimeId)) return false;
                key = SessionInventory(parts[1], runtimeId);
                return true;

            default:
                return false;
        }
    }

    /// <summary>Parses legacy v1 target text (<c>store:main|back|showcase</c> or <c>item:&lt;id&gt;:&lt;ordinal&gt;</c>).</summary>
    public static bool TryParseLegacyV1(string? text, out BusTargetKey key)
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
        if (parts.Length != 3 || parts[0] != "item" || !TryStrictPositiveInt(parts[1], out var id) ||
            !TryStrictNonNegativeInt(parts[2], out var ordinal)) return false;
        key = Item(id, ordinal);
        return true;
    }

    private static string StoreToText(StoreGrid grid) => grid switch
    {
        Bus.StoreGrid.Main => "store:main",
        Bus.StoreGrid.Back => "store:back",
        Bus.StoreGrid.Showcase => "store:showcase",
        Bus.StoreGrid.Hidden => "store:hidden",
        Bus.StoreGrid.Hireling => "store:hireling",
        Bus.StoreGrid.AfterhourGround => "store:afterhour_ground",
        Bus.StoreGrid.AfterhourLeft => "store:afterhour_left",
        Bus.StoreGrid.AfterhourBackpack => "store:afterhour_backpack",
        Bus.StoreGrid.AfterhourRight => "store:afterhour_right",
        _ => throw new ArgumentOutOfRangeException(nameof(grid)),
    };

    private static bool TryParseStore(string text, out StoreGrid grid)
    {
        switch (text)
        {
            case "store:main":
                grid = Bus.StoreGrid.Main;
                return true;
            case "store:back":
                grid = Bus.StoreGrid.Back;
                return true;
            case "store:showcase":
                grid = Bus.StoreGrid.Showcase;
                return true;
            case "store:hidden":
                grid = Bus.StoreGrid.Hidden;
                return true;
            case "store:hireling":
                grid = Bus.StoreGrid.Hireling;
                return true;
            case "store:afterhour_ground":
                grid = Bus.StoreGrid.AfterhourGround;
                return true;
            case "store:afterhour_left":
                grid = Bus.StoreGrid.AfterhourLeft;
                return true;
            case "store:afterhour_backpack":
                grid = Bus.StoreGrid.AfterhourBackpack;
                return true;
            case "store:afterhour_right":
                grid = Bus.StoreGrid.AfterhourRight;
                return true;
            default:
                grid = default;
                return false;
        }
    }

    // Rejects signs, spaces and leading zeros so that every accepted text round-trips unchanged.
    private static bool TryStrictNonNegativeInt(string text, out int value)
    {
        value = 0;
        if (text.Length == 0 || (text.Length > 1 && text[0] == '0')) return false;
        foreach (var ch in text)
            if (ch < '0' || ch > '9') return false;
        return int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out value);
    }

    private static bool TryStrictPositiveInt(string text, out int value) =>
        TryStrictNonNegativeInt(text, out value) && value > 0;

    private static bool TryStrictNegativeInt(string text, out int value)
    {
        value = 0;
        if (text.Length < 2 || text[0] != '-') return false;
        if (!TryStrictPositiveInt(text.Substring(1), out var magnitude)) return false;
        value = -magnitude;
        return true;
    }

    private static bool TryStrictPositiveLong(string text, out long value)
    {
        value = 0;
        if (text.Length == 0 || text[0] == '0') return false;
        foreach (var ch in text)
            if (ch < '0' || ch > '9') return false;
        return long.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out value) && value > 0;
    }

    private static bool IsValidSessionToken(string? token)
    {
        if (token == null || token.Length != SessionTokenLength) return false;
        foreach (var ch in token)
            if (!((ch >= '0' && ch <= '9') || (ch >= 'a' && ch <= 'f'))) return false;
        return true;
    }

    private static string EncodeBase64Url(string value) =>
        Convert.ToBase64String(Utf8.GetBytes(value)).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private static bool TryDecodeBase64Url(string token, out string value)
    {
        value = string.Empty;
        if (token.Length == 0 || token.Length % 4 == 1) return false;
        foreach (var ch in token)
        {
            var valid = (ch >= 'A' && ch <= 'Z') || (ch >= 'a' && ch <= 'z') || (ch >= '0' && ch <= '9') || ch == '-' || ch == '_';
            if (!valid) return false;
        }

        var padded = token.Replace('-', '+').Replace('_', '/');
        var pad = (4 - padded.Length % 4) % 4;
        if (pad > 0) padded += new string('=', pad);
        try
        {
            var decoded = Utf8.GetString(Convert.FromBase64String(padded));
            if (!string.Equals(EncodeBase64Url(decoded), token, StringComparison.Ordinal)) return false;
            value = decoded;
            return true;
        }
        catch (Exception error) when (error is FormatException or DecoderFallbackException)
        {
            return false;
        }
    }

    /// <inheritdoc />
    public bool Equals(BusTargetKey other) =>
        Kind == other.Kind &&
        StoreGrid == other.StoreGrid &&
        UniqueId == other.UniqueId &&
        GridOrdinal == other.GridOrdinal &&
        string.Equals(InventoryId, other.InventoryId, StringComparison.Ordinal) &&
        string.Equals(SessionToken, other.SessionToken, StringComparison.Ordinal) &&
        RuntimeId == other.RuntimeId;

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is BusTargetKey other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(Kind);
        hash.Add(StoreGrid);
        hash.Add(UniqueId);
        hash.Add(GridOrdinal);
        hash.Add(InventoryId, StringComparer.Ordinal);
        hash.Add(SessionToken, StringComparer.Ordinal);
        hash.Add(RuntimeId);
        return hash.ToHashCode();
    }

    /// <inheritdoc />
    public override string ToString() => StoreGrid == null && Kind == BusTargetKind.Store ? string.Empty : ToText();

    /// <summary>Compares two keys.</summary>
    public static bool operator ==(BusTargetKey left, BusTargetKey right) => left.Equals(right);

    /// <summary>Compares two keys.</summary>
    public static bool operator !=(BusTargetKey left, BusTargetKey right) => !left.Equals(right);
}
