using System.Runtime.CompilerServices;

namespace AutomationCore
{
    internal static class AutomationStacking
    {
        private static readonly ConditionalWeakTable<GameInventory, object> Stores = new();

        internal static void Register(GameInventory grid, bool hydro = false) => Stores.Add(grid, hydro);
        internal static bool IsRegisteredGrid(GameInventory grid) => Stores.TryGetValue(grid, out _);
        internal static bool IsSharedGrid(GameInventory grid) => Stores.TryGetValue(grid, out var hydro) && hydro is false;
    }
}
