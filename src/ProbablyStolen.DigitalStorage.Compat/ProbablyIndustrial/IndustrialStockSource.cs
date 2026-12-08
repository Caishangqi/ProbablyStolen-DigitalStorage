using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using ProbablyStolen.DigitalStorage.Api.Integration;

namespace ProbablyStolen.DigitalStorage.Compat.ProbablyIndustrial;

internal sealed class IndustrialStockSource : INativeStockOfferSource, INativeExportInventorySource
{
    private static readonly HashSet<GameItem> Reservations = new();
    [ThreadStatic] private static OfferQuery? _offerQuery;
    private readonly Type _stockGrid;
    private readonly Type _manualStock;
    private readonly Type? _feedGrid;
    private readonly Func<GameInventory, bool>? _isInput;
    private readonly Func<GameInventory, bool> _region;
    private readonly Func<GameInventory, bool> _pickup;
    private readonly Func<GameItem, GameItem> _create;
    private readonly Func<GameItem, bool> _held;
    private readonly Func<GameItem, bool> _protectedItem;
    private readonly Func<GameItem, bool> _offer;
    private readonly Func<GameInventory, GameItem, bool> _canExpel;
    private readonly ConditionalWeakTable<GameInventory, GameGridInventory[]> _ports;

    internal IndustrialStockSource(Type stockGrid, Type manualStock, Func<GameInventory, bool> region, Func<GameInventory, bool> pickup,
        Func<GameItem, GameItem> create, Func<GameItem, bool> held, Func<GameItem, bool> protectedItem,
        Func<GameItem, bool> offer, Func<GameInventory, GameItem, bool> canExpel,
        ConditionalWeakTable<GameInventory, GameGridInventory[]> ports, Type? feedGrid, Func<GameInventory, bool>? isInput)
    {
        _stockGrid = stockGrid;
        _manualStock = manualStock;
        _feedGrid = feedGrid;
        _isInput = isInput;
        _region = region;
        _pickup = pickup;
        _create = create;
        _held = held;
        _protectedItem = protectedItem;
        _offer = offer;
        _canExpel = canExpel;
        _ports = ports;
    }

    public bool IsImportInventory(GameInventory inventory)
    {
        var type = inventory.GetType();
        return (type == _stockGrid || type == _manualStock) ? _pickup(inventory) : IsExportInventory(inventory);
    }

    public bool IsExportInventory(GameInventory inventory) => inventory.GetType() == _feedGrid && _isInput?.Invoke(inventory) == true;

    public NativeSourceTransfer GetTransfer(GameItem root, bool automated)
    {
        var grid = root.parentInventory;
        if (grid == null) return NativeSourceTransfer.NoMatch;
        if (_ports.TryGetValue(grid, out _))
        {
            // Offers debit through SharedStock.Withdraw from the native removal callback. A plain published root
            // has no backing debit, but must still respect the port's protection for intakes and held items.
            if (root.unitCount != 1 || HopperHelper.IsIntake(root) || !_canExpel(grid, root) ||
                (_protectedItem(root) && (automated || !_held(root)))) return NativeSourceTransfer.Refused;
            return NativeSourceTransfer.Whole;
        }
        if (!_region(grid)) return NativeSourceTransfer.NoMatch;
        if ((automated && _held(root)) || Reservations.Contains(root) || (_pickup(grid) && HasHeldOffer(grid, root.identifier)))
            return NativeSourceTransfer.Refused;
        return root.unitCount == 1 ? NativeSourceTransfer.Whole : NativeSourceTransfer.Singles;
    }

    public int? GetImportStock(GameInventory inventory, string itemId)
    {
        if (!_ports.TryGetValue(inventory, out var stocks)) return _region(inventory) ? Count(inventory, itemId, skipOffers: false) : null;
        var units = Count(inventory, itemId, skipOffers: true);
        foreach (var stock in stocks) units = checked(units + Count(stock, itemId, skipOffers: false));
        return units;
    }

    public bool TryReadOffer(GameItem item, out INativeStockOffer? offer)
    {
        offer = null;
        if (!_offer(item)) return true;
        if (item.parentInventory is not { } port || !_ports.TryGetValue(port, out var stocks)) return false;
        var previous = _offerQuery;
        var query = new OfferQuery(item, port);
        _offerQuery = query;
        try
        {
            if (!_canExpel(port, item) || query.Result == null || !query.Result.IsLinked ||
                Array.IndexOf(stocks, query.Result.BackingInventory) < 0) return false;
            offer = query.Result;
            return true;
        }
        finally { _offerQuery = previous; }
    }

    // Harmony injects fields with shared types. The query exists only around the selected port's CanExpel call.
    internal static void ObserveOffer(GameItem __0, bool __result, GameGridInventory ___port, GameGridInventory ___stock,
        Dictionary<GameItem, GameItem> ___offers, ConditionalWeakTable<GameItem, GameItem> ___returned)
    {
        var query = _offerQuery;
        if (query == null || !__result || !ReferenceEquals(query.Item, __0) || !ReferenceEquals(query.Port, ___port) ||
            !___offers.TryGetValue(__0, out var backing)) return;
        query.Result = new StockOffer(__0, backing, ___stock, ___offers, ___returned);
    }

    public IDisposable? Reserve(GameItem root) => Reservations.Add(root) ? new Reservation(root) : null;

    public GameItem? CreateUnit(GameItem root)
    {
        if (root.unitCount <= 1 || root.parentInventory == null || !_region(root.parentInventory)) return null;
        var unit = _create(root);
        if (unit != null && !ReferenceEquals(root, unit) && unit.parentInventory == null)
        {
            // SharedStock.Publish copies the same values when materializing a single from a backing pile.
            unit.unitBaseValue = root.unitBaseValue;
            unit.unitValue = root.unitValue;
        }
        return unit;
    }

    internal static void Reserved(GameItem __0, ref bool __result) => __result |= Reservations.Contains(__0);

    private bool HasHeldOffer(GameInventory stock, string itemId)
    {
        if (ItemMouseDragHandler.current?.GetCurrentItem() == null && ItemMultiSelectHandler.current?.IsGroupDragging != true)
            return false;
        foreach (var port in _ports)
        {
            if (Array.IndexOf(port.Value, stock) < 0) continue;
            foreach (var root in port.Key.childItems)
                if (root != null && root.identifier == itemId && _offer(root) && _held(root)) return true;
        }
        return false;
    }

    private int Count(GameInventory inventory, string itemId, bool skipOffers)
    {
        var total = 0;
        foreach (var item in inventory.childItems)
            if (item != null && ReferenceEquals(item.parentInventory, inventory) && item.identifier == itemId &&
                item.unitCount > 0 && (!skipOffers || !_offer(item))) total = checked(total + item.unitCount);
        return total;
    }

    private sealed class OfferQuery
    {
        internal OfferQuery(GameItem item, GameInventory port) => (Item, Port) = (item, port);
        internal GameItem Item { get; }
        internal GameInventory Port { get; }
        internal StockOffer? Result { get; set; }
    }

    private sealed class StockOffer : INativeStockOffer
    {
        private readonly GameItem _item;
        private readonly Dictionary<GameItem, GameItem> _offers;
        private readonly ConditionalWeakTable<GameItem, GameItem> _returned;

        internal StockOffer(GameItem item, GameItem backing, GameInventory stock, Dictionary<GameItem, GameItem> offers,
            ConditionalWeakTable<GameItem, GameItem> returned) =>
            (_item, BackingRoot, BackingInventory, _offers, _returned) = (item, backing, stock, offers, returned);

        public GameItem BackingRoot { get; }
        public GameInventory BackingInventory { get; }
        public bool IsLinked => _offers.TryGetValue(_item, out var backing) && ReferenceEquals(backing, BackingRoot);
        public bool WasWithdrawn => !_offers.ContainsKey(_item) && _returned.TryGetValue(_item, out var backing) &&
            ReferenceEquals(backing, BackingRoot);
    }

    private sealed class Reservation : IDisposable
    {
        private readonly GameItem _root;
        internal Reservation(GameItem root) => _root = root;
        public void Dispose() => Reservations.Remove(_root);
    }
}
