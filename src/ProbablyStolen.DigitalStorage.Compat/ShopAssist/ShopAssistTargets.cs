using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;

namespace ProbablyStolen.DigitalStorage.Compat.ShopAssist;

internal sealed class ShopAssistTargets
{
    internal const string ModId = "loyce_shop_assist";

    internal readonly MethodInfo PlaceOne, Prepare, Notify, Sort, ReadStock, SameFacts, Cells, Check, MaxRemovable,
        Policy, Ready, CurrentStore, Revision, Pending, SetPending, Fill, Auto, Order, BudgetFilter, SupplyBook,
        Registered, ProtectionActive, ProtectionRead, Reset, Cancel, BeginManual, PhysicalRules, AddFailure, RuleDetail;
    internal readonly FieldInfo Items, Native, Candidates, Cursor, Store, Entry, Client, CurrentOptions, Remaining,
        SupplyOwner, SupplyError, ProtectionError, Key, Parent, ParentPage, ParentConfirmation, Id, Owned, InStock, OnCounter, Quantity,
        Price, Occupied, DemandFailed, HighlightOnly, Status, ProtectionFixed, ProtectionForbidden, Failures;
    internal readonly ConstructorInfo NewRules;
    internal readonly object SourceUnavailable, None, Largest;
    internal readonly Type Rows;

    internal ShopAssistTargets()
    {
        var game = AccessTools.TypeByName("ShopAssist.FullGame");
        var mod = AccessTools.TypeByName("ShopAssist.Mod");
        var stock = AccessTools.TypeByName("ShopAssist.Stock");
        var options = AccessTools.TypeByName("ShopAssist.Options");
        var settings = AccessTools.TypeByName("ShopAssist.Settings");
        var rules = AccessTools.TypeByName("ShopAssist.SaleRules");
        var priority = AccessTools.TypeByName("ShopAssist.StockingPriority");
        var block = AccessTools.TypeByName("ShopAssist.SaleBlock");
        var supply = AccessTools.TypeByName("ShopAssist.SupplyContainers");
        var book = AccessTools.TypeByName("ShopAssist.SupplyContainerBook");
        var protection = AccessTools.TypeByName("ShopAssist.ItemProtection");
        var button = AccessTools.TypeByName("ShopAssist.StockingButton");
        var feedback = AccessTools.TypeByName("ShopAssist.StockingFeedback");
        if (game == null || new[] { mod, stock, options, settings, rules, priority, block, supply, book, protection, button, feedback }
                .Any(type => type == null || type.Assembly != game.Assembly) || !block!.IsEnum || !priority!.IsEnum ||
                !stock!.IsClass || stock.IsAbstract || !rules!.IsClass || rules.IsAbstract)
            throw new InvalidOperationException("the stocking types do not belong to the same mod assembly");

        Rows = typeof(List<>).MakeGenericType(stock);
        var rowList = typeof(IReadOnlyList<>).MakeGenericType(stock);
        NewRules = AccessTools.Constructor(AccessTools.TypeByName("ShopAssist.SaleRules"), new[] { rowList, typeof(long?) })!;
        if (NewRules == null || NewRules.DeclaringType != rules || NewRules.IsStatic ||
            !ShopAssistMemberShape.Parameters(NewRules, rowList, typeof(long?)))
            throw new InvalidOperationException("the sale rules projection constructor changed");

        PlaceOne = Method(AccessTools.GetDeclaredMethods(AccessTools.TypeByName("ShopAssist.FullGame")), "PlaceOne", game,
            false, typeof(bool), typeof(bool), typeof(bool));
        Prepare = Expect(AccessTools.Method("ShopAssist.FullGame:PreparePlacement"), game, false, typeof(bool), typeof(bool));
        Notify = Expect(AccessTools.Method("ShopAssist.FullGame:Notify"), game, false, typeof(void), typeof(GameItem), typeof(bool));
        ReadStock = Expect(AccessTools.Method("ShopAssist.FullGame:ReadStock"), game, false, stock, typeof(GameItem), typeof(bool));
        SameFacts = Expect(AccessTools.Method("ShopAssist.FullGame:SamePlacementFacts"), game, true, typeof(bool), stock, stock, typeof(bool));
        Cells = Expect(AccessTools.Method("ShopAssist.FullGame:CountOccupiedCells"), game, true, typeof(int), typeof(GridShape));
        Ready = Expect(AccessTools.Method("ShopAssist.FullGame:ReadinessIssue"), game, false, typeof(string), typeof(bool));
        CurrentStore = Expect(AccessTools.Method("ShopAssist.FullGame:get_CurrentStore"), game, true, typeof(PlayerStore));
        Revision = Expect(AccessTools.Method("ShopAssist.FullGame:get_Revision"), game, false, typeof(int));
        Pending = Expect(AccessTools.Method("ShopAssist.FullGame:get_PlacementPending"), game, false, typeof(bool));
        SetPending = Expect(AccessTools.Method("ShopAssist.FullGame:set_PlacementPending"), game, false, typeof(void), typeof(bool));
        Fill = Expect(AccessTools.Method("ShopAssist.FullGame:get_AutoFillBudget"), game, false, typeof(bool));
        Reset = Expect(AccessTools.Method("ShopAssist.FullGame:ResetInventory"), game, false, typeof(void));
        Cancel = Expect(AccessTools.Method("ShopAssist.Mod:CancelPlacementRun"), mod!, true, typeof(void));
        Auto = Expect(AccessTools.Method("ShopAssist.Options:get_AutoPlace"), options!, false, typeof(bool));
        Order = Expect(AccessTools.Method("ShopAssist.Options:get_StockingOrder"), options!, false, priority);
        BudgetFilter = Expect(AccessTools.Method("ShopAssist.Options:get_BudgetFilter"), options!, false, typeof(bool));
        Sort = Expect(AccessTools.Method("ShopAssist.SaleRules:SortCandidates"), rules, true, typeof(void), Rows, priority);
        Check = Expect(AccessTools.Method("ShopAssist.SaleRules:Check"), rules, false, block, stock, options!, typeof(bool), typeof(bool), typeof(bool));
        MaxRemovable = Expect(AccessTools.Method("ShopAssist.SaleRules:MaxRemovable"), rules, false, typeof(int), stock, options!);
        Policy = Expect(AccessTools.Method("ShopAssist.FullGame:BlockedByStockingPolicy"), game, false, typeof(bool), stock, rules);
        SupplyBook = Expect(AccessTools.Method("ShopAssist.SupplyContainers:get_Book"), supply!, true, book!);
        Registered = Expect(AccessTools.Method("ShopAssist.SupplyContainerBook:Contains"), book!, false, typeof(bool), typeof(GameItem));
        ProtectionActive = Expect(AccessTools.Method("ShopAssist.ItemProtection:get_Active"), protection!, true, typeof(bool));
        ProtectionRead = Expect(AccessTools.Method("ShopAssist.ItemProtection:Read"), protection!, true, typeof(void), typeof(GameItem),
            typeof(string), typeof(bool).MakeByRefType(), typeof(bool).MakeByRefType());
        if (ProtectionRead.GetParameters().Skip(2).Any(parameter => !parameter.IsOut))
            throw new InvalidOperationException("the item protection output parameters changed");

        Items = Expect(AccessTools.Field("ShopAssist.FullGame:Items"), game, false, Rows);
        Native = Expect(AccessTools.Field("ShopAssist.FullGame:Native"), game, false, typeof(Dictionary<long, GameItem>));
        Candidates = Expect(AccessTools.Field("ShopAssist.FullGame:safeCandidates"), game, false, Rows);
        Cursor = Expect(AccessTools.Field("ShopAssist.FullGame:placementCursor"), game, false, typeof(int));
        Store = Expect(AccessTools.Field("ShopAssist.FullGame:Store"), game, false, typeof(PlayerStore));
        Entry = Expect(AccessTools.Field("ShopAssist.FullGame:Entry"), game, false, typeof(EmporiumEntry));
        Client = Expect(AccessTools.Field("ShopAssist.FullGame:Client"), game, false, typeof(StoreClient));
        CurrentOptions = Expect(AccessTools.Field("ShopAssist.Settings:Current"), settings!, true, options!);
        Remaining = Expect(AccessTools.Field("ShopAssist.SaleRules:RemainingBudget"), rules, false, typeof(long));
        SupplyOwner = Expect(AccessTools.Field("ShopAssist.SupplyContainers:owner"), supply!, true, typeof(PlayerStore));
        SupplyError = Expect(AccessTools.Field("ShopAssist.SupplyContainers:<Error>k__BackingField"), supply!, true, typeof(string));
        ProtectionError = Expect(AccessTools.Field("ShopAssist.ItemProtection:Error"), protection!, true, typeof(string));
        Key = Expect(AccessTools.Field("ShopAssist.Stock:Key"), stock, false, typeof(long));
        Parent = Expect(AccessTools.Field("ShopAssist.Stock:Parent"), stock, false, typeof(long), true);
        ParentPage = Expect(AccessTools.Field("ShopAssist.Stock:ParentPage"), stock, false, typeof(int), true);
        ParentConfirmation = Expect(AccessTools.Field("ShopAssist.Stock:ParentSourceConfirmation"), stock, false, typeof(string), true);
        Id = Expect(AccessTools.Field("ShopAssist.Stock:Id"), stock, false, typeof(string));
        Owned = Expect(AccessTools.Field("ShopAssist.Stock:Owned"), stock, false, typeof(bool));
        InStock = Expect(AccessTools.Field("ShopAssist.Stock:InStock"), stock, false, typeof(bool), true);
        OnCounter = Expect(AccessTools.Field("ShopAssist.Stock:OnCounter"), stock, false, typeof(bool), true);
        Quantity = Expect(AccessTools.Field("ShopAssist.Stock:Quantity"), stock, false, typeof(int));
        Price = Expect(AccessTools.Field("ShopAssist.Stock:Price"), stock, false, typeof(long));
        Occupied = Expect(AccessTools.Field("ShopAssist.Stock:OccupiedCells"), stock, false, typeof(int), true);
        DemandFailed = Expect(AccessTools.Field("ShopAssist.Stock:DemandFailed"), stock, false, typeof(bool));
        ProtectionFixed = Expect(AccessTools.Field("ShopAssist.Stock:PositionFixed"), stock, false, typeof(bool));
        ProtectionForbidden = Expect(AccessTools.Field("ShopAssist.Stock:DoNotSell"), stock, false, typeof(bool));
        HighlightOnly = Expect(AccessTools.Field("ShopAssist.Stock:HighlightOnly"), stock, false, typeof(bool));
        Status = Expect(AccessTools.Field("ShopAssist.Mod:Status"), mod!, true, typeof(string), true);
        SourceUnavailable = Enum.Parse(block, "Unavailable");
        None = Enum.Parse(block, "None");
        Largest = Enum.Parse(priority, "Largest");
        Failures = Expect(AccessTools.Field("ShopAssist.FullGame:placementFailures"), game, false, feedback!);
        AddFailure = Expect(AccessTools.Method("ShopAssist.StockingFeedback:Add", new[] { block, stock, typeof(string) }),
            feedback!, false, typeof(void), block, stock, typeof(string));
        RuleDetail = Expect(AccessTools.Method("ShopAssist.StockingFeedback:RuleDetail"), feedback!, true, typeof(string),
            stock, block, rules, options!);
        BeginManual = Expect(AccessTools.Method("ShopAssist.Mod:StartManualStocking"), mod!, true, typeof(void));
        var place = Expect(AccessTools.Method("ShopAssist.Mod:Place"), mod!, true, typeof(void), typeof(bool));
        var update = Expect(AccessTools.Method("ShopAssist.Mod:OnUpdate"), mod!, false, typeof(void));
        var click = Expect(AccessTools.Method("ShopAssist.StockingButton:Click"), button!, true, typeof(void));
        PhysicalRules = Expect(AccessTools.Method("ShopAssist.FullGame:get_Rules"), game, false, rules);
        var supplyCheck = Expect(AccessTools.Method("ShopAssist.SupplyContainers:Check"), supply!, true, block, game, stock, rules, book!, options!);
        var amount = Expect(AccessTools.Method("ShopAssist.FullGame:PlacementAmount"), game, false, typeof(int), stock,
            typeof(GameItem), typeof(SlotMarker), typeof(bool));
        var placeCalls = PatchProcessor.ReadMethodBody(PlaceOne).ToArray();
        if (!Calls(BeginManual, place, 1) || !Calls(place, PlaceOne, 1) || !Calls(update, BeginManual, 1) ||
            !Calls(update, place, 2) || !Calls(click, BeginManual, 1) || !Calls(placeCalls, Prepare, 1) ||
            !Calls(placeCalls, Sort, 1) || !Calls(placeCalls, PhysicalRules, 5) || !Calls(placeCalls, amount, 1) ||
            !Calls(placeCalls, supplyCheck, 1) || !Calls(placeCalls, Notify, 2) ||
            !Calls(ReadStock, ProtectionRead, 1) || !Calls(supplyCheck, Registered, 2))
            throw new InvalidOperationException("the stocking caller, pricing or protection chain changed");
    }

    private static bool Calls(MethodInfo caller, MethodInfo target, int count) => Calls(PatchProcessor.ReadMethodBody(caller), target, count);

    private static bool Calls(IEnumerable<KeyValuePair<OpCode, object>> code, MethodInfo target, int count)
    {
        var calls = code.Where(instruction => (instruction.Key == OpCodes.Call || instruction.Key == OpCodes.Callvirt) &&
            instruction.Value is MethodInfo method && method.Name == target.Name && method.DeclaringType == target.DeclaringType).ToArray();
        return calls.Length == count && calls.All(call => Equals(call.Value, target));
    }

    private static FieldInfo Expect(FieldInfo? member, Type owner, bool isStatic, Type type, bool writable = false) =>
        ShopAssistMemberShape.Field(member, owner, isStatic, type, writable) ? member! :
        throw new InvalidOperationException($"incompatible stocking field on {owner.Name}");

    private static MethodInfo Expect(MethodInfo? member, Type owner, bool isStatic, Type returns, params Type[] parameters) =>
        ShopAssistMemberShape.Method(member, owner, isStatic, returns, parameters) ? member! :
        throw new InvalidOperationException($"incompatible stocking method on {owner.Name}");

    private static MethodInfo Method(List<MethodInfo> members, string name, Type owner, bool isStatic, Type returns,
        params Type[] parameters) => ShopAssistMemberShape.Unique(members.ToArray(), name, owner, isStatic, returns, parameters) ??
        throw new InvalidOperationException($"missing or ambiguous stocking method {name}");
}
