using ProbablyStolen.DigitalStorage.Common.Domain.Storage.Fluids;

namespace ProbablyStolen.DigitalStorage.Platform.Native
{
    internal static class NativeLiquid
    {
        internal static FluidMixture Read(GameItem item) => item.TestLiquid;
        internal static bool HasUnknownLiquid(GameItem item) => item.TestUnknownLiquid;
        internal static long Capacity(GameItem item) => item.TestLiquidCapacity;
        internal static bool SetCapacity(GameItem item, long amount)
        {
            item.TestLiquidCapacity = amount;
            return true;
        }
        internal static bool Write(GameItem item, FluidMixture next)
        {
            item.TestLiquid = next;
            item.AfterTestLiquidWrite?.Invoke();
            return true;
        }
    }
}

namespace ProbablyStolen.DigitalStorage.Platform.Content
{
    internal static class FluidBucketItem
    {
        internal const string ItemId = "digital_storage.fluid_bucket";
    }
}

internal static class DirectoryMaster
{
    internal static System.Collections.Generic.Dictionary<string, System.Func<GameItem>> ItemFactories { get; } = new();
    internal static System.Func<T> GetFactory<T>(string id) where T : class =>
        ItemFactories.TryGetValue(id, out var factory) ? (factory as System.Func<T>)! : null!;
    internal static System.Func<string, GameItem>? CreateItem { get; set; }
    internal static GameItem Item(string id) =>
        (CreateItem ?? throw new System.InvalidOperationException("unexpected item creation"))(id);
}
