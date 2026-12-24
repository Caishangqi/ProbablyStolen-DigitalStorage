using System;
using System.Collections.Generic;
using System.Linq;
using ProbablyStolen.DigitalStorage.Api.Integration;
using ProbablyStolen.DigitalStorage.Common.Domain.Machines.Bus;

// Native inventory discovery is replaced by in-memory lookups. Target keys and eligibility use production code.
namespace ProbablyStolen.DigitalStorage.Platform.Logistics
{
    internal sealed class LiveInventoryRegistry
    {
        private readonly Dictionary<int, GameItem> _owners = new();

        internal LiveInventoryRegistry(Func<int> frame) { }

        internal Dictionary<BusTargetKey, GameInventory> Targets { get; } = new();
        internal Dictionary<int, GameItem> ShopOwners { get; } = new();
        internal Action<BusTargetKey>? Resolving { get; set; }
        internal void Invalidate() { }
        internal void ResetSession()
        {
            Targets.Clear();
            ShopOwners.Clear();
            _owners.Clear();
        }

        internal void RegisterDecodedTree(GameItem? root)
        {
            if (root != null) _owners[root.GetUniqueID()] = root;
        }

        internal void RegisterInventory(GameInventory? grid) { }
        internal Func<string, int>? NamedOwnerless { get; set; }
        internal int CountNamedOwnerless(string identifier) =>
            (NamedOwnerless ?? throw new InvalidOperationException("unexpected named inventory scan"))(identifier);
        internal BusTargetKey GetOrAssignSessionKey(GameInventory grid) => throw new InvalidOperationException("unexpected session key");
        internal bool TryResolveSession(string? token, long id, out GameInventory? grid, out BusTargetLoss loss) =>
            throw new InvalidOperationException("unexpected session key");

        internal bool TryFindItem(int id, out GameItem? owner) =>
            ShopOwners.TryGetValue(id, out owner) || _owners.TryGetValue(id, out owner);

        internal bool TryResolveNamed(string? identifier, out GameInventory? grid, out BusTargetLoss loss)
        {
            var key = BusTargetKey.NamedInventory(identifier!);
            Resolving?.Invoke(key);
            var found = Targets.TryGetValue(key, out grid);
            loss = found ? BusTargetLoss.None : BusTargetLoss.InventoryMissing;
            return found;
        }

        internal static bool IsAlive(GameInventory? target) => target?.Alive == true;
        internal static bool IsItemAlive(GameItem item) => item.unitCount > 0 && item is not GameItemElement { Destroyed: true };
    }
}

namespace ProbablyStolen.DigitalStorage.IntegrationTests
{
    internal sealed class InventoryTarget : IInventoryTargetPolicy, IInventoryTransferPolicy
    {
        private readonly GameInventory _inventory;
        private readonly InventoryUse _use;

        internal InventoryTarget(GameInventory inventory, InventoryUse use) => (_inventory, _use) = (inventory, use);

        public InventoryTargetDecision Classify(GameInventory inventory, InventoryUse use) => !ReferenceEquals(inventory, _inventory)
            ? InventoryTargetDecision.Native : use == _use ? InventoryTargetDecision.Managed : InventoryTargetDecision.Denied;
        public InventoryTransferMode GetTransfer(GameItem root, bool automated) => InventoryTransferMode.Whole;
        public IDisposable? Reserve(GameItem root) => null;
        public GameItem? CreateUnit(GameItem root) => null;
    }
}

namespace ProbablyStolen.DigitalStorage.Platform.Content
{
    internal static class BusModuleFactory
    {
        internal const string SlotExpansionId = "digital_storage.module_slot_expansion";

        internal static int SlotExpansionCount(GameItem bus) =>
            bus.ModuleInventory?.childItems.Count(item => item.identifier == SlotExpansionId) ?? 0;
    }
}
