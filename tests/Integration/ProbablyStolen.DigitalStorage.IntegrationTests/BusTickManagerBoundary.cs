using System;
using System.Collections.Generic;
using ProbablyStolen.DigitalStorage.Api.Integration;
using ProbablyStolen.DigitalStorage.Common.Domain.Machines.Bus;
using ProbablyStolen.DigitalStorage.Platform.Integration;

// Native inventory discovery is replaced by in-memory lookups. Target keys and eligibility use production code.
namespace ProbablyStolen.DigitalStorage.Platform.Logistics
{
    internal sealed class LiveInventoryRegistry
    {
        private readonly Dictionary<int, GameItem> _owners = new();

        internal LiveInventoryRegistry(Func<int> frame, NativeInventorySources? sources) { }

        internal Dictionary<BusTargetKey, GameInventory> Targets { get; } = new();
        internal Action<BusTargetKey>? Resolving { get; set; }
        internal void Invalidate() { }
        internal void ResetSession()
        {
            Targets.Clear();
            _owners.Clear();
        }

        internal void RegisterDecodedTree(GameItem? root)
        {
            if (root != null) _owners.Add(root.GetUniqueID(), root);
        }

        internal void RegisterInventory(GameInventory? grid) { }
        internal int CountNamedOwnerless(string identifier, IOBusKind kind) => throw new InvalidOperationException("unexpected named inventory scan");
        internal BusTargetKey GetOrAssignSessionKey(GameInventory grid) => throw new InvalidOperationException("unexpected session key");
        internal bool TryResolveSession(string? token, long id, out GameInventory? grid, out BusTargetLoss loss) =>
            throw new InvalidOperationException("unexpected session key");

        internal bool TryFindItem(int id, out GameItem? owner) => _owners.TryGetValue(id, out owner);

        internal bool TryResolveNamed(string? identifier, IOBusKind kind, out GameInventory? grid, out BusTargetLoss loss)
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
    internal class ImportInventorySource : INativeInventorySource
    {
        protected GameInventory Inventory { get; }

        internal ImportInventorySource(GameInventory inventory) => Inventory = inventory;

        public bool IsImportInventory(GameInventory inventory) => ReferenceEquals(Inventory, inventory);
        public NativeSourceTransfer GetTransfer(GameItem root, bool automated) => NativeSourceTransfer.NoMatch;
        public int? GetImportStock(GameInventory inventory, string itemId) => null;
        public IDisposable? Reserve(GameItem root) => null;
        public GameItem? CreateUnit(GameItem root) => null;
    }

    internal sealed class ExportInventorySource : ImportInventorySource, INativeExportInventorySource
    {
        internal ExportInventorySource(GameInventory inventory) : base(inventory) { }

        public bool IsExportInventory(GameInventory inventory) => ReferenceEquals(Inventory, inventory);
    }
}

namespace ProbablyStolen.DigitalStorage.Platform.Content
{
    internal static class BusModuleFactory
    {
        internal static int SlotExpansionCount(GameItem bus) => 0;
    }
}
