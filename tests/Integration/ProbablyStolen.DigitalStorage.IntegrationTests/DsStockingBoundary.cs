using System;
using System.Collections.Generic;

// Only member shapes are used. The fixture never runs an upstream or native game method.
namespace DsStocking
{
    internal static class Stocker
    {
        internal sealed class Report { }
        internal sealed class Put { }
        internal sealed class Left { }
        internal sealed class Candidate
        {
            internal Found? F = null;
            internal int Units = 0;
            internal int MaxSellUnits = 0;
        }

        internal struct Origin { }

        internal static void RunAndNotify() => throw new NotSupportedException();

        internal static Report Run() => throw new NotSupportedException();

        internal static void AppendMerchantWaterCandidates(StoreClient client, HashSet<GameItem> bottles,
            List<Candidate> candidates, bool security, bool heat, bool markup, int markupPercent) => throw new NotSupportedException();

        internal static void ApplyReserves(List<Candidate> candidates, Dictionary<string, Left> lefts, bool variety,
            int evidencePercent, bool smartHeat, bool lowDensity) => throw new NotSupportedException();

        internal static Report RunBarter(StoreClient client, EmporiumEntry entry, GameGridInventory counter) =>
            throw new NotSupportedException();

        internal static Report RunBarter(object client, EmporiumEntry entry, GameGridInventory counter) =>
            throw new NotSupportedException();

        internal static Put PutUp(Candidate item, int units, GameGridInventory counter, StoreClient client, long allowance,
            out string failed, out long seen, out bool stop, out bool merged) => throw new NotSupportedException();

        internal static bool SendBack(GameItem item, bool whole, Origin from, GameGridInventory counter,
            Dictionary<GameItem, int> snapshot) => throw new NotSupportedException();

        internal static bool PutBack(GameItem item, Origin from, GameInventory counter) => throw new NotSupportedException();
    }

    internal static class WaterChain
    {
        internal struct BatchStats { }

        internal static string TryPrepare(StoreClient client, bool merchantOnly, List<Found> sources,
            out HashSet<GameItem> produced, out BatchStats stats) => throw new NotSupportedException();
    }

    internal static class StockerOverloads
    {
        internal sealed class Put { }
        internal sealed class Candidate { }

        internal static Put PutUp(Candidate item, int units, GameGridInventory counter, StoreClient client, long allowance,
            out string failed, out long seen, out bool stop) => throw new NotSupportedException();

        internal static Put PutUp(Candidate item, int units, GameGridInventory counter, StoreClient client, long allowance,
            out string failed, out long seen, out bool stop, out bool merged) => throw new NotSupportedException();

        internal static Put PutUp(Candidate item, int units, GameGridInventory counter, StoreClient client, long allowance,
            out string failed, out long seen, out bool stop, ref int changed) => throw new NotSupportedException();

        internal static Put PutUp(Candidate item, int units, GameGridInventory counter, StoreClient client, int allowance,
            out string failed, out long seen, out bool stop) => throw new NotSupportedException();
    }

    internal static class Sources
    {
        internal static List<Found> Collect() => throw new NotSupportedException();

        internal static List<GameItem> Collect(int change) => throw new NotSupportedException();

        internal static string MachineWorkingReason(GameItem renamedParameter) => throw new NotSupportedException();

        internal static bool MachineWorkingReason(GameInventory inventory) => throw new NotSupportedException();

        private sealed class PanelEntry
        {
            internal GameInventory Inv = null!;
            internal string SlotKey = "";
        }

        private static List<PanelEntry> CollectRowEntries(MachineryPanelRow row) =>
            row.children.ConvertAll(inventory => new PanelEntry { Inv = inventory });

        private static void WalkUiElement(PixelElement element, string role, string label, string tab, string sibling,
            bool inTabs, MachineryTabs tabs, List<PanelEntry> entries, HashSet<GameInventory> seen, int depth, bool intake)
        {
            if (element is StockingInventories wrapper)
                entries.AddRange(wrapper.Inventories.ConvertAll(inventory => new PanelEntry { Inv = inventory }));
        }

        private static void AssignSlotKeys(List<PanelEntry> entries)
        {
            foreach (var entry in entries) entry.SlotKey = "slot/" + entry.Inv.identifier;
        }

        internal static bool IsMachine(GameItem item) => item.IsTag("MACHINE");

        internal static bool IsBag(GameItem item) => false;
    }

    internal static class KeepRules
    {
        internal static bool HasWhitelist { get; set; }

        internal static bool ContainerWhitelisted(GameItem container) => container.IsTag("STOCKING_WHITELIST");

        internal static bool ContainerWhitelisted(long id) => throw new NotSupportedException();

        internal static int GetMachineBayOverride(GameItem container, string key) => container.IsTag("deny_" + key) ? 2 : 0;

        internal static bool ContainerKept(GameItem container) => container.identifier switch
        {
            "kept" => true,
            "keep_rule_error" => throw new InvalidOperationException(),
            _ => false
        };
    }

    internal sealed class Found
    {
        internal GameItem? Item = null;
        internal GameItem? Holder = null;
        internal string? Where = null;
        internal string? Block = null;
    }
}

public sealed class StoreClient
{
    internal bool isRequireVariety = false;
    internal bool useClientBudget = false;
    internal int Budget = 100;
    internal int GetBudget() => Budget;
    internal bool IsItemInVarietyList(GameItem item) => item.IsTag("SOLD_TAG");
}

internal sealed class StoreClientInstance
{
    private readonly StoreClient _client;

    internal StoreClientInstance(StoreClient client) => _client = client;

    internal StoreClient GetClientBlueprint() => _client;
}

internal sealed class StockingInventories : PixelElement
{
    internal List<GameInventory> Inventories { get; } = new();
}

internal static class ItemPinHelper
{
    internal static bool IsPinned(GameItem item) => item.IsTag("PINNED_TAG");
}

internal static class LockHelper
{
    internal static bool IsCurrentlyLocked(GameItem item) =>
        item.Owned && item.IsTag("LOCKED_CONTAINER_TAG") && item.IsTag("LOCK_STATUS");
}

internal static class ModHelper
{
    internal const string MOD_ID_TAG = "MOD_ID_TAG";
    internal static readonly Dictionary<string, object> Exposed = new();
    internal static T? Lookup<T>(string modId, string key) where T : class =>
        Exposed.TryGetValue(modId + ":" + key, out var service) ? service as T : null;

    internal static bool IsOutsideStore() => false;

    public static void MoveItemToAfterhours(GameItem item) => GraphUtils.TryAcceptAll(EmporiumEntry.Instance.afterhourInventory, item, -1);
}

internal static class DebrisHelper
{
    internal static bool IsDebris(GameItem item) => false;
}
