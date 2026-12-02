using System.Collections.Generic;
using System.Runtime.CompilerServices;

namespace ProbablyStolen.DigitalStorage.Api.Storage;

// A retired page can still be held by another mod. Mark the object, not its current parent or lock flags.
internal static class CellPageIdentity
{
    private static readonly object Marker = new();
    private static readonly ConditionalWeakTable<GameGridInventory, object> Pages = new();

    internal static void Mark(GameGridInventory page) => Pages.Add(page, Marker);

    internal static bool IsPage(GameInventory? inventory) =>
        inventory is GameGridInventory page && Pages.TryGetValue(page, out _);

    internal static bool IsAtOrUnderPage(GameInventory? inventory) => HasAncestor(inventory, IsPage);

    internal static bool IsAtOrUnder(GameInventory? inventory, GameInventory ancestor) =>
        HasAncestor(inventory, candidate => ReferenceEquals(candidate, ancestor));

    private static bool HasAncestor(GameInventory? inventory, System.Predicate<GameInventory> matches)
    {
        if (inventory == null) return false;
        if (matches(inventory)) return true;

        // The native GetParentItem search does not track cycles. Walk the parent graph by reference instead.
        var visited = new HashSet<GraphNodeStorage>(NodeIdentity.Instance) { inventory };
        var pending = new Stack<GraphNodeStorage>();
        pending.Push(inventory);
        while (pending.Count != 0)
        {
            var node = pending.Pop();
            foreach (var parent in node.parents)
            {
                if (parent == null || !visited.Add(parent)) continue;
                if (parent is GameInventory ancestor && matches(ancestor)) return true;
                pending.Push(parent);
            }
        }
        return false;
    }

    private sealed class NodeIdentity : IEqualityComparer<GraphNodeStorage>
    {
        internal static readonly NodeIdentity Instance = new();

        public bool Equals(GraphNodeStorage? x, GraphNodeStorage? y) => ReferenceEquals(x, y);

        public int GetHashCode(GraphNodeStorage obj) => RuntimeHelpers.GetHashCode(obj);
    }
}
