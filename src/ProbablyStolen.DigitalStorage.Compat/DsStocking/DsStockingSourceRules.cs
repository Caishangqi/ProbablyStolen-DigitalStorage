using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;

namespace ProbablyStolen.DigitalStorage.Compat.DsStocking;

internal sealed class DsStockingSourceRules
{
    private readonly MethodInfo? _hasWhitelist;
    private readonly MethodInfo? _containerWhitelisted;
    private readonly SlotRules? _slots;

    private DsStockingSourceRules(MethodInfo? hasWhitelist, MethodInfo? containerWhitelisted, SlotRules? slots) =>
        (_hasWhitelist, _containerWhitelisted, _slots) = (hasWhitelist, containerWhitelisted, slots);

    internal static string? Resolve(IReadOnlyList<MethodInfo> sources, IReadOnlyList<MethodInfo> keepRules,
        out DsStockingSourceRules? rules)
    {
        rules = null;
        const string hasName = "get_HasWhitelist";
        const string containerName = "ContainerWhitelisted";
        var has = DsStockingTargets.Exact(keepRules, hasName, typeof(bool));
        var whitelisted = DsStockingTargets.Exact(keepRules, containerName, typeof(bool), typeof(GameItem));
        if ((has == null || whitelisted == null) && (DsStockingTargets.HasMethod(keepRules, hasName) ||
            DsStockingTargets.HasMethod(keepRules, containerName))) return "the source whitelist is incompatible or ambiguous";

        const string overrideName = "GetMachineBayOverride";
        var slot = DsStockingTargets.Exact(keepRules, overrideName, typeof(int), typeof(GameItem), typeof(string));
        var slots = slot == null ? null : SlotRules.Resolve(sources, slot);
        if (slots == null && (DsStockingTargets.HasMethod(keepRules, overrideName) ||
            DsStockingTargets.HasMethod(sources, "AssignSlotKeys"))) return "the machine slot rules are incompatible or ambiguous";

        rules = new DsStockingSourceRules(has, whitelisted, slots);
        return null;
    }

    internal Scan BeginScan() => new(this);

    internal sealed class Scan
    {
        private readonly DsStockingSourceRules _rules;
        private readonly Dictionary<GameItem, bool> _whitelisted = new(DsStockingBridge.RootIdentity);
        private readonly Dictionary<GameItem, HashSet<GameInventory>> _forbidden = new(DsStockingBridge.RootIdentity);

        internal Scan(DsStockingSourceRules rules)
        {
            _rules = rules;
            RequiresWhitelist = rules._hasWhitelist?.Invoke(null, null) is true;
        }

        internal bool RequiresWhitelist { get; }

        internal bool IsWhitelisted(GameItem container)
        {
            if (!_whitelisted.TryGetValue(container, out var allowed))
            {
                allowed = _rules._containerWhitelisted?.Invoke(null, new object[] { container }) is true;
                _whitelisted.Add(container, allowed);
            }

            return allowed;
        }

        internal bool IsForbidden(GameItem container, GameInventory inventory)
        {
            if (_rules._slots == null) return false;
            if (!_forbidden.TryGetValue(container, out var inventories))
            {
                inventories = _rules._slots.ForbiddenInventories(container);
                _forbidden.Add(container, inventories);
            }

            return inventories.Contains(inventory);
        }
    }

    private sealed class SlotRules
    {
        private const int SlotForbidden = 2;
        private readonly MethodInfo _isMachine;
        private readonly MethodInfo _isBag;
        private readonly MethodInfo _collectRow;
        private readonly MethodInfo _walkElement;
        private readonly MethodInfo _assignKeys;
        private readonly MethodInfo _getOverride;
        private readonly FieldInfo _inventory;
        private readonly FieldInfo _key;

        private SlotRules(MethodInfo isMachine, MethodInfo isBag, MethodInfo collectRow, MethodInfo walkElement,
            MethodInfo assignKeys, MethodInfo getOverride, FieldInfo inventory, FieldInfo key)
        {
            _isMachine = isMachine;
            _isBag = isBag;
            _collectRow = collectRow;
            _walkElement = walkElement;
            _assignKeys = assignKeys;
            _getOverride = getOverride;
            _inventory = inventory;
            _key = key;
        }

        internal static SlotRules? Resolve(IReadOnlyList<MethodInfo> sources, MethodInfo getOverride)
        {
            var inventory = DsStockingTargets.SlotInventory();
            var key = DsStockingTargets.SlotKey();
            if (inventory is not { IsStatic: false, DeclaringType: { } entry } || inventory.FieldType != typeof(GameInventory) ||
                key is not { IsStatic: false } || key.DeclaringType != entry || key.FieldType != typeof(string)) return null;

            var entries = typeof(List<>).MakeGenericType(entry);
            var collectRow = DsStockingTargets.Exact(sources, "CollectRowEntries", entries, typeof(MachineryPanelRow));
            var walk = DsStockingTargets.Exact(sources, "WalkUiElement", typeof(void), typeof(PixelElement), typeof(string),
                typeof(string), typeof(string), typeof(string), typeof(bool), typeof(MachineryTabs), entries,
                typeof(HashSet<GameInventory>), typeof(int), typeof(bool));
            var keys = DsStockingTargets.Exact(sources, "AssignSlotKeys", typeof(void), entries);
            var machine = DsStockingTargets.Exact(sources, "IsMachine", typeof(bool), typeof(GameItem));
            var bag = DsStockingTargets.Exact(sources, "IsBag", typeof(bool), typeof(GameItem));
            return collectRow == null || walk == null || keys == null || machine == null || bag == null
                ? null : new SlotRules(machine, bag, collectRow, walk, keys, getOverride, inventory, key);
        }

        internal HashSet<GameInventory> ForbiddenInventories(GameItem container)
        {
            var forbidden = new HashSet<GameInventory>();
            var args = new object[] { container };
            if (container.contentWindow?.childElement is not { } element || _isMachine.Invoke(null, args) is not true ||
                _isBag.Invoke(null, args) is true) return forbidden;

            // Use the upstream inventory traversal and the same keys that its slot settings store.
            object entries;
            if (element is MachineryPanelRow row)
            {
                entries = _collectRow.Invoke(null, new object[] { row })!;
            }
            else
            {
                entries = Activator.CreateInstance(_collectRow.ReturnType)!;
                _walkElement.Invoke(null, new object?[] { element, "", "", "", "", false, null, entries,
                    new HashSet<GameInventory>(), 0, false });
            }

            _assignKeys.Invoke(null, new[] { entries });
            foreach (var entry in (IList)entries)
            {
                if (_inventory.GetValue(entry) is GameInventory inventory && _key.GetValue(entry) is string key &&
                    _getOverride.Invoke(null, new object[] { container, key }) is SlotForbidden) forbidden.Add(inventory);
            }

            return forbidden;
        }
    }
}
