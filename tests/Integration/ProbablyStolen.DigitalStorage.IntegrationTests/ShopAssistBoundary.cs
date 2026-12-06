using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;

namespace ShopAssist;

internal sealed class FullGame
{
    internal PlayerStore Store = null!;
    internal EmporiumEntry Entry = null!;
    internal StoreClient Client = null!;
    internal readonly List<Stock> Items = new();
    internal readonly Dictionary<long, GameItem> Native = new();
    private readonly List<Stock> safeCandidates = new();
    private readonly StockingFeedback placementFailures = new();
    private int placementCursor = 0;
    internal int Revision { get; set; }
    internal bool PlacementPending { get; private set; }
    internal bool AutoFillBudget { get; set; }
    internal static PlayerStore? CurrentStore => PlayerStore.Instance;
    internal SaleRules Rules => new(Items, Client.useClientBudget ? Client.GetBudget() : null);
    internal List<Stock> Physical => safeCandidates;
    internal int Cursor => placementCursor;
    internal List<Stock> Refusals => placementFailures.Refusals;
    internal readonly List<GameItem> Notified = new();
    private readonly Dictionary<GameItem, long> _keys = new();
    internal int StockReads { get; set; }

    internal bool PlaceOne(bool auto, bool budgetRun)
    {
        var closure = new PlacementClosure();
        var root = new GameItem("fixture");
        var tries = 0;
        var deadline = 0L;
        KeepLocals(ref closure, ref root, ref tries, ref deadline);
        throw new NotSupportedException();
    }

    private static void KeepLocals(ref PlacementClosure closure, ref GameItem root, ref int tries, ref long deadline) { }

    internal sealed class PlacementClosure
    {
        public Stock stock = new();
    }

    private string NoStockReason(bool fill) => "empty";
    private bool PreparePlacement(bool immediate) => true;
    private void Notify(GameItem item, bool subtree) => Notified.Add(item);
    private string? ReadinessIssue(bool auto) => null;
    private int PlacementAmount(Stock row, GameItem item, SlotMarker slot, bool fill) => 1;
    private bool BlockedByStockingPolicy(Stock row, SaleRules rules) => rules.IsRisky(row);
    private void ResetInventory() => placementCursor = 0;

    private Stock ReadStock(GameItem item, bool prices)
    {
        StockReads++;
        if (!_keys.TryGetValue(item, out var key)) _keys[item] = key = _keys.Count + 1L;
        var parent = item.parentInventory?.GetParentItem();
        if (parent != null && !_keys.ContainsKey(parent)) _keys[parent] = _keys.Count + 1L;
        var pin = false;
        var forbidden = false;
        ItemProtection.Read(item, item.identifier, out pin, out forbidden);
        return new Stock
        {
            Key = key,
            Parent = parent == null ? 0 : _keys[parent],
            Id = item.identifier,
            ParentPage = parent == null ? -1 : 0,
            ParentSourceConfirmation = parent?.identifier ?? "",
            VariantId = item.name,
            Owned = item.Owned,
            InStock = false,
            OnCounter = item.parentInventory == Entry.backInvinvElement,
            Quantity = item.unitCount,
            Price = prices ? item.NegotiatedValue : -1,
            DemandFailed = item.IsTag("UNKNOWN"),
            PositionFixed = pin,
            DoNotSell = forbidden,
            Interested = !item.IsTag("UNWANTED"),
            Risky = item.IsTag("RISK"),
            HighlightOnly = item.IsTag("HIGHLIGHT")
        };
    }

    private static bool SamePlacementFacts(Stock first, Stock second, bool price) =>
        first.Key == second.Key && first.Id == second.Id && first.VariantId == second.VariantId && first.Quantity == second.Quantity &&
        first.PositionFixed == second.PositionFixed && first.DoNotSell == second.DoNotSell && (!price || first.Price == second.Price);

    private static int CountOccupiedCells(GridShape shape) => shape.width * shape.height;

    internal Stock PhysicalRow(GameItem item)
    {
        var row = ReadStock(item, true);
        Items.Add(row);
        Native.Add(row.Key, item);
        return row;
    }
}

internal sealed class Mod
{
    internal static string? Status = null;
    internal static void CancelPlacementRun() { }
    internal static void StartManualStocking() { }
    internal static void Place(bool auto) { }
    internal void OnUpdate() { }
}


internal static class StockingButton
{
    internal static void Click() { }
}

internal static class Settings
{
    internal static Options Current = new();
}

internal sealed class Options
{
    internal StockingPriority StockingOrder { get; set; }
    internal bool AutoPlace { get; set; } = true;
    internal bool BudgetFilter { get; set; } = true;
    internal Dictionary<string, int> Reserves { get; } = new(StringComparer.Ordinal);
}

internal enum StockingPriority { LowestPrice, Largest, HighestPrice }
internal enum SaleBlock { None, Unavailable, Forbidden, Reserved }

internal sealed class Stock
{
    internal long Key;
    internal long Parent;
    internal int ParentPage;
    internal string ParentSourceConfirmation = "";
    internal string Id = "";
    public string Name = "";
    internal string VariantId = "";
    internal bool Owned;
    internal bool InStock;
    internal bool OnCounter;
    internal int Quantity;
    internal long Price;
    internal int OccupiedCells = -1;
    internal bool DemandFailed;
    internal bool HighlightOnly;
    internal bool PositionFixed;
    internal bool DoNotSell;
    internal bool Interested;
    internal bool Risky;
    internal string ProtectionId => string.IsNullOrEmpty(VariantId) ? Id : VariantId;
}

internal sealed class SaleRules
{
    private readonly ILookup<long, Stock> _children;
    private readonly Dictionary<string, int> _available;
    internal readonly long RemainingBudget;

    internal SaleRules(IReadOnlyList<Stock> items, long? budget)
    {
        _children = items.Where(item => item.Parent != 0).ToLookup(item => item.Parent);
        _available = items.Where(item => item.Owned && item.InStock).SelectMany(item => Keys(item).Select(key => (key, item.Quantity)))
            .GroupBy(entry => entry.key).ToDictionary(group => group.Key, group => group.Sum(entry => entry.Quantity));
        RemainingBudget = budget == null ? long.MaxValue : Math.Max(0, budget.Value -
            items.Where(row => row.OnCounter && row.Owned && row.Interested).Sum(row => row.Price * row.Quantity));
    }

    internal bool IsRisky(Stock row) => Descendants(row.Key).Any(child => child.Risky) || row.Risky;

    internal SaleBlock Check(Stock row, Options options, bool allowContainerContents, bool checkPrice, bool checkDemand)
    {
        if (!row.Owned || !row.InStock || (checkDemand && !row.Interested)) return SaleBlock.Unavailable;
        if (row.PositionFixed || row.DoNotSell || Descendants(row.Key).Any(child => child.PositionFixed || child.DoNotSell))
            return SaleBlock.Forbidden;
        if (MaxRemovable(row, options) == 0) return SaleBlock.Reserved;
        var contents = Descendants(row.Key).ToArray();
        if (contents.Length > 0 && contents.Prepend(row).SelectMany(item => Keys(item).Select(key => (key, item.Quantity)))
            .GroupBy(entry => entry.key).Any(group => Available(group.Key) - group.Sum(entry => entry.Quantity) < options.Reserves.GetValueOrDefault(group.Key)))
            return SaleBlock.Reserved;
        return SaleBlock.None;
    }

    internal int MaxRemovable(Stock row, Options options)
    {
        return Math.Clamp(Keys(row).Min(key => Available(key) - options.Reserves.GetValueOrDefault(key)), 0, row.Quantity);
    }

    private int Available(string key) => _available.GetValueOrDefault(key);

    private static IEnumerable<string> Keys(Stock row) => row.Id == row.ProtectionId ? new[] { row.Id } : new[] { row.Id, row.ProtectionId };

    private IEnumerable<Stock> Descendants(long key) => _children[key].SelectMany(item => Descendants(item.Key).Prepend(item));

    internal static void SortCandidates(List<Stock> rows, StockingPriority order) => rows.Sort((left, right) =>
    {
        var cmp = order == StockingPriority.Largest ? right.OccupiedCells.CompareTo(left.OccupiedCells) : 0;
        if (cmp == 0) cmp = order == StockingPriority.HighestPrice ? right.Price.CompareTo(left.Price) : left.Price.CompareTo(right.Price);
        if (cmp == 0) cmp = string.CompareOrdinal(left.Id, right.Id);
        return cmp == 0 ? left.Key.CompareTo(right.Key) : cmp;
    });
}

internal static class SupplyContainers
{
    private static PlayerStore? owner;
    internal static SupplyContainerBook Book { get; set; } = new();
    internal static string? Error { get; set; }
    internal static SaleBlock Check(FullGame game, Stock row, SaleRules? rules, SupplyContainerBook? book, Options? options) =>
        owner == game.Store ? SaleBlock.None : SaleBlock.Unavailable;

    internal static void SetOwner(PlayerStore? store) => owner = store;
}

internal sealed class SupplyContainerBook
{
    internal bool Contains(GameItem item) => item.IsTag("REGISTERED");
}

internal static class ItemProtection
{
    internal static string? Error = null;
    internal static bool Active => Error == null;
    internal static void Read(GameItem item, string id, out bool positionFixed, out bool doNotSell) =>
        (positionFixed, doNotSell) = (ItemPinHelper.IsPinned(item), item.IsTag("FORBIDDEN"));
}

internal sealed class StockingFeedback
{
    internal readonly List<Stock> Refusals = new();
    internal string Format(bool fill, Func<Stock, SaleBlock, string>? detail) => "blocked";
    internal void Add(SaleBlock reason, Stock item, string detail) => Refusals.Add(item);
    internal static string RuleDetail(Stock row, SaleBlock reason, SaleRules rules, Options options) => reason.ToString();
    internal static string Name(Stock row) => row.Id;
}

internal static class ShopAssistIlFixture
{
    internal static IEnumerable<KeyValuePair<OpCode, object>> Calls(MethodBase caller)
    {
        return caller.Name switch
        {
            "StartManualStocking" => Repeat(typeof(Mod), "Place", 1),
            "Place" => Repeat(typeof(FullGame), "PlaceOne", 1),
            "OnUpdate" => Repeat(typeof(Mod), "Place", 2).Concat(Repeat(typeof(Mod), "StartManualStocking", 1)),
            "Click" => Repeat(typeof(Mod), "StartManualStocking", 1),
            "PlaceOne" => Repeat(typeof(FullGame), "PreparePlacement", 1).Concat(Repeat(typeof(SaleRules), "SortCandidates", 1))
                .Concat(Repeat(typeof(FullGame), "get_Rules", 5)).Concat(Repeat(typeof(FullGame), "PlacementAmount", 1))
                .Concat(Repeat(typeof(SupplyContainers), "Check", 1)).Concat(Repeat(typeof(FullGame), "Notify", 2)),
            "ReadStock" => Repeat(typeof(ItemProtection), "Read", 1),
            "Check" => Repeat(typeof(SupplyContainerBook), "Contains", 2),
            _ => Array.Empty<KeyValuePair<OpCode, object>>()
        };
    }

    private static IEnumerable<KeyValuePair<OpCode, object>> Repeat(Type owner, string name, int count) =>
        Enumerable.Repeat(new KeyValuePair<OpCode, object>(OpCodes.Call, HarmonyLib.AccessTools.Method(owner, name)), count);
}

internal static class L
{
    internal static string F(FormattableString value) => value.ToString();
}
