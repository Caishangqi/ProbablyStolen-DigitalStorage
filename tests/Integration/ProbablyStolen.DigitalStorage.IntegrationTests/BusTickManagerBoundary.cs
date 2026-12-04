using System;
using System.Collections.Generic;
using ProbablyStolen.DigitalStorage.Common.Domain.Machines.Bus;

// Native target discovery is replaced by an in-memory map. The bus transfer strategies are source-linked.
namespace ProbablyStolen.DigitalStorage.Platform.Logistics
{
    internal sealed class BusTargetResolver
    {
        internal Dictionary<BusTargetKey, GameInventory> Targets { get; } = new();
        internal Action<BusTargetKey>? Resolving { get; set; }
        internal void Invalidate() { }
        internal void ResetSession() => Targets.Clear();
        internal void RegisterDecodedTree(GameItem root) => throw new InvalidOperationException("unexpected discovery");
        internal void RegisterInventory(GameInventory grid) => throw new InvalidOperationException("unexpected discovery");
        internal bool CanResolve(BusTargetKey key, bool allowSourceInventory = false) => Targets.ContainsKey(key);

        internal bool TryResolve(BusTargetKey key, out GameInventory? grid, out BusTargetLoss loss, bool allowSourceInventory = false)
        {
            Resolving?.Invoke(key);
            loss = BusTargetLoss.None;
            if (Targets.TryGetValue(key, out grid)) return true;
            loss = BusTargetLoss.InventoryMissing;
            return false;
        }
    }

    internal static class LiveInventoryRegistry
    {
        internal static bool IsAlive(GameInventory? target) => target?.Alive == true;
        internal static bool IsItemAlive(GameItem item) => item.unitCount > 0 && item is not GameItemElement { Destroyed: true };
    }
}

namespace ProbablyStolen.DigitalStorage.Platform.Content
{
    internal static class BusModuleFactory
    {
        internal static int SlotExpansionCount(GameItem bus) => 0;
    }
}
