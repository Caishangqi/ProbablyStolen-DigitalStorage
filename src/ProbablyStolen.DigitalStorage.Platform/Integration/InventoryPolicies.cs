using System;
using System.Collections.Generic;
using System.Linq;
using ProbablyStolen.DigitalStorage.Api.Integration;
using ProbablyStolen.DigitalStorage.Api.Registries;

namespace ProbablyStolen.DigitalStorage.Platform.Integration;

internal sealed class InventoryPolicies
{
    private IReadOnlyList<KeyValuePair<Identifier, InventoryScope>> _scopes = Array.Empty<KeyValuePair<Identifier, InventoryScope>>();
    private IReadOnlyRegistry<InventoryTargetPolicy>? _targets;
    private IReadOnlyRegistry<InventoryTransferPolicy>? _transfers;
    private IReadOnlyRegistry<InventoryLedger>? _ledgers;
    private IReadOnlyRegistry<InventoryContainer>? _containers;
    private readonly Dictionary<Identifier, Activation> _active = new();
    private readonly HashSet<string> _failed = new(StringComparer.Ordinal);
    private Action<string, string, string?>? _fault;

    internal void Bind(Action<string, string, string?> fault) => _fault = fault;

    internal event Action? Changed;
    internal long Revision { get; private set; }
    internal long Run { get; private set; }

    internal void Freeze(IReadOnlyList<KeyValuePair<Identifier, InventoryScope>> scopes,
        IReadOnlyRegistry<InventoryTargetPolicy>? targets = null, IReadOnlyRegistry<InventoryTransferPolicy>? transfers = null,
        IReadOnlyRegistry<InventoryLedger>? ledgers = null, IReadOnlyRegistry<InventoryContainer>? containers = null)
    {
        _scopes = scopes;
        _active.Clear();
        (_targets, _transfers, _ledgers, _containers) = (targets, transfers, ledgers, containers);
        NotifyChanged();
    }

    internal void AdvanceRun()
    {
        Run++;
        _active.Clear();
        NotifyChanged();
    }

    internal void Activate(string pluginId, Func<bool> available)
    {
        if (_targets == null || _transfers == null || _ledgers == null || _containers == null) return;
        var pending = new Dictionary<Identifier, Activation>();
        var run = Run;
        var revision = Revision;
        foreach (var (key, scope) in _scopes)
        {
            if (scope.PluginUid != pluginId || !_targets.TryGetValue(key, out var target)) continue;
            var transfer = _transfers.TryGetValue(key, out var transferPolicy) ?
                transferPolicy.Create() ?? throw new InvalidOperationException("Inventory transfer factory returned null.") : null;
            var ledger = _ledgers.TryGetValue(key, out var ledgerDefinition) ?
                ledgerDefinition.Create() ?? throw new InvalidOperationException("Inventory ledger factory returned null.") : null;
            var container = _containers.TryGetValue(key, out var containerDefinition) ?
                containerDefinition.Create() ?? throw new InvalidOperationException("Inventory container factory returned null.") : null;
            var policy = target.Create() ?? throw new InvalidOperationException("Inventory target factory returned null.");
            if (run != Run || revision != Revision || !available()) return;
            pending.Add(key, new Activation(pluginId, policy, transfer, ledger, container, available));
        }
        if (pending.Count == 0) return;
        foreach (var entry in pending) _active.Add(entry.Key, entry.Value);
        NotifyChanged();
    }

    internal void Withdraw(string pluginId)
    {
        if (Remove(pluginId)) NotifyChanged();
    }

    private bool Remove(string pluginId)
    {
        var keys = _active.Where(pair => pair.Value.PluginId == pluginId).Select(pair => pair.Key).ToArray();
        foreach (var key in keys) _active.Remove(key);
        return keys.Length > 0;
    }

    /// <summary>A failed integration cannot start again before the game restarts.</summary>
    internal void Fail(string pluginId)
    {
        if (Remove(pluginId) | _failed.Add(pluginId)) NotifyChanged();
    }

    internal Match Classify(GameInventory? inventory, InventoryUse use)
    {
        var revision = Revision;
        var run = Run;
        var native = new Match(null, InventoryTargetDecision.Native, default, run, revision);
        if (inventory == null || _scopes.Count == 0) return native;
        var type = inventory.GetType().FullName;
        var owner = inventory.GetParentItem()?.identifier;
        InventoryScope? matched = null;
        Identifier id = default;
        foreach (var (key, scope) in _scopes)
        {
            if (!scope.InventoryTypeNames.Contains(type, StringComparer.Ordinal) &&
                !scope.OwningItemIds.Contains(owner, StringComparer.Ordinal)) continue;
            if (matched != null) return native.Deny();
            (id, matched) = (key, scope);
        }
        if (matched == null) return native;
        if (!_active.TryGetValue(id, out var activation)) return native.Deny();
        var match = new Match(activation, InventoryTargetDecision.Denied, default, run, revision);
        try
        {
            if (!IsCurrent(match)) return match;
            var decision = activation.Target.Classify(inventory, use);
            if (!IsCurrent(match)) return match;
            if (decision == InventoryTargetDecision.Native) return match.WithDecision(decision);
            if (decision != InventoryTargetDecision.Managed || use != InventoryUse.BusExport &&
                (activation.Transfer == null && activation.Container == null || matched.RequiresLedger && activation.Ledger == null)) return match;
            return match.WithDecision(decision);
        }
        catch (Exception error)
        {
            Fault(match, "inventory_target_policy_failed", error);
            return match;
        }
    }

    internal Match Inspect(GameItem item, bool automated, bool keepContainer = false)
    {
        var inventory = item.parentInventory;
        var match = Classify(inventory, automated ? InventoryUse.BusImport : InventoryUse.TerminalStore);
        if (match.Decision == InventoryTargetDecision.Denied) return match;
        if (!keepContainer && FindContainer(item) is { } owner) return InspectContainer(item, item, owner, automated);
        if (automated && IsFailedContainer(item)) return match.Deny();
        if (match.Decision != InventoryTargetDecision.Managed) return match;
        if (match.Registration!.Container != null && inventory?.GetParentItem() is { } container)
            return InspectContainer(item, container, match.Registration, automated);
        try
        {
            if (!IsCurrent(match) || !ReferenceEquals(inventory, item.parentInventory)) return match.Deny();
            var transfer = match.Policy!.GetTransfer(item, automated);
            if (!IsCurrent(match) || !ReferenceEquals(inventory, item.parentInventory)) return match.Deny();
            if (transfer is InventoryTransferMode.Whole or InventoryTransferMode.Singles or InventoryTransferMode.Refused)
                return match.WithTransfer(transfer);
            Fault(match, "inventory_transfer_mode_invalid");
        }
        catch (Exception error) { Fault(match, "inventory_transfer_policy_failed", error); }
        return match.Deny();
    }

    internal GameItem? StockOf(GameItem item) =>
        FindContainer(item) is { } activation ? InspectContainer(item, item, activation, automated: false).Stock : null;

    internal bool IsContainer(GameItem item) => FindContainer(item) != null;

    /// <summary>
    /// After a failure during play, buses leave these containers in place so that they don't move whole containers
    /// into the network unasked. The player can still store one by hand.
    /// </summary>
    internal bool IsFailedContainer(GameItem item)
    {
        foreach (var (key, scope) in _scopes)
            if (_failed.Contains(scope.PluginUid) && _containers?.TryGetValue(key, out _) == true &&
                scope.OwningItemIds.Contains(item.identifier, StringComparer.Ordinal)) return true;
        return false;
    }

    private Activation? FindContainer(GameItem item)
    {
        foreach (var (key, scope) in _scopes)
            if (_active.TryGetValue(key, out var activation) && activation.Container != null &&
                scope.OwningItemIds.Contains(item.identifier, StringComparer.Ordinal)) return activation;
        return null;
    }

    private Match InspectContainer(GameItem item, GameItem container, Activation activation, bool automated)
    {
        var match = new Match(activation, InventoryTargetDecision.Managed, InventoryTransferMode.Refused, Run, Revision);
        if (!IsCurrent(match)) return match.Deny();
        try
        {
            var stock = activation.Container!.GetStock(container);
            if (!IsCurrent(match)) return match.Deny();
            // The container's inventory can also hold parts that belong to it, such as a hopper link.
            if (stock == null || stock.unitCount <= 0 || !ReferenceEquals(item, container) && !ReferenceEquals(item, stock) ||
                automated && (IsHeld(container) || IsHeld(stock))) return match;
            return match.WithContents(container, stock);
        }
        catch (Exception error)
        {
            Fault(match, "inventory_container_failed", error);
            return match.Deny();
        }
    }

    private static bool IsHeld(GameItem item) =>
        ItemMouseDragHandler.current is { IsDraggingItem: true } drag && ReferenceEquals(drag.GetCurrentItem(), item) ||
        ItemMultiSelectHandler.current?.IsGroupDraggingItem(item) == true;

    internal bool IsCurrent(Match match) => match.Run == Run && match.Revision == Revision &&
        (match.Registration == null || match.Registration.Available());

    internal void Fault(Match match, string reason, Exception? error = null)
    {
        if (match.Registration is not { } activation || match.Run != Run || !_active.Values.Contains(activation)) return;
        Fail(activation.PluginId);
        _fault?.Invoke(activation.PluginId, reason, error?.GetType().Name);
    }

    private void NotifyChanged()
    {
        Revision++;
        Changed?.Invoke();
    }

    internal sealed class Activation
    {
        internal Activation(string pluginId, IInventoryTargetPolicy target, IInventoryTransferPolicy? transfer,
            IInventoryLedger? ledger, IInventoryContainer? container, Func<bool> available) =>
            (PluginId, Target, Transfer, Ledger, Container, Available) = (pluginId, target, transfer, ledger, container, available);
        internal string PluginId { get; }
        internal IInventoryTargetPolicy Target { get; }
        internal IInventoryTransferPolicy? Transfer { get; }
        internal IInventoryLedger? Ledger { get; }
        internal IInventoryContainer? Container { get; }
        internal Func<bool> Available { get; }
    }

    internal readonly struct Match
    {
        private readonly InventoryTransferMode _transfer;

        internal Match(Activation? registration, InventoryTargetDecision decision, InventoryTransferMode transfer, long run, long revision,
            GameItem? container = null, GameItem? stock = null) =>
            (Registration, Decision, _transfer, Run, Revision, Container, Stock) = (registration, decision, transfer, run, revision, container, stock);

        internal Activation? Registration { get; }
        internal IInventoryTransferPolicy? Policy => Registration?.Transfer;
        internal IInventoryLedger? Ledger => Registration?.Ledger;
        internal InventoryTargetDecision Decision { get; }

        internal GameItem? Container { get; }

        internal GameItem? Stock { get; }
        internal long Run { get; }
        internal long Revision { get; }
        internal InventoryTransferMode Transfer => Decision == InventoryTargetDecision.Native ? InventoryTransferMode.Whole : _transfer;
        internal bool Claimed => Decision != InventoryTargetDecision.Native;
        internal Match WithDecision(InventoryTargetDecision decision) => new(Registration, decision, _transfer, Run, Revision);
        internal Match WithTransfer(InventoryTransferMode transfer) => new(Registration, Decision, transfer, Run, Revision);
        internal Match WithContents(GameItem container, GameItem stock) =>
            new(Registration, Decision, InventoryTransferMode.Singles, Run, Revision, container, stock);
        internal Match Deny() => new(Registration, InventoryTargetDecision.Denied, InventoryTransferMode.Refused, Run, Revision);
    }
}
