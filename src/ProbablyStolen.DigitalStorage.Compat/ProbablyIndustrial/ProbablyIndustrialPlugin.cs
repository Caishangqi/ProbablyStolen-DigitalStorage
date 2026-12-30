using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using ProbablyStolen.DigitalStorage.Api;
using ProbablyStolen.DigitalStorage.Api.Content;
using ProbablyStolen.DigitalStorage.Api.Integration;
using ProbablyStolen.DigitalStorage.Api.Registries;

namespace ProbablyStolen.DigitalStorage.Compat.ProbablyIndustrial;

/// <summary>Connects Probably Industrial's native stock and machine input grids to digital storage.</summary>
[IntegrationPlugin]
public sealed class ProbablyIndustrialPlugin : IntegrationPlugin
{
    private const string ModId = "taotie.probably_industrial";
    private const string ScopePath = "stock";
    private Func<IndustrialInventoryRules>? _bindRules;

    /// <inheritdoc />
    public override string PluginUid => "digital_storage:probably_industrial";

    /// <inheritdoc />
    public override string RequiredModId => ModId;

    /// <inheritdoc />
    public override IReadOnlyCollection<string> VerifiedVersions { get; } = Array.AsReadOnly(new[] { "0.1.272" });

    /// <inheritdoc />
    public override string SettingSectionKey => "integration_industrial_section";

    /// <inheritdoc />
    public override string SettingLabelKey => "integration_industrial_label";

    /// <inheritdoc />
    public override string SettingTooltipKey => "integration_industrial_tooltip";

    /// <inheritdoc />
    public override void RegisterContent(IContentRegistrationBatch batch)
    {
        DeferredRegister<InventoryScope>.Create(batch.Registries, DigitalStorageRegistries.InventoryScope, ModId)
            .Register(ScopePath, () => new InventoryScope(PluginUid, owningItemIds: new[]
            {
                ModId + ".chain_furnace", ModId + ".robot_unloader"
            }, requiresLedger: true));
        DeferredRegister<InventoryTargetPolicy>.Create(batch.Registries, DigitalStorageRegistries.InventoryTargetPolicy, ModId)
            .Register(ScopePath, () => new InventoryTargetPolicy(CreateRules));
        DeferredRegister<InventoryTransferPolicy>.Create(batch.Registries, DigitalStorageRegistries.InventoryTransferPolicy, ModId)
            .Register(ScopePath, () => new InventoryTransferPolicy(CreateRules));
        DeferredRegister<InventoryLedger>.Create(batch.Registries, DigitalStorageRegistries.InventoryLedger, ModId)
            .Register(ScopePath, () => new InventoryLedger(CreateRules));
    }

    private IndustrialInventoryRules CreateRules() => (_bindRules ?? throw new InvalidOperationException("Industrial stock members are unavailable."))();

    /// <inheritdoc />
    public override void Register(IIntegrationRegistration registration)
    {
        _bindRules = null;
        var stockGrid = AccessTools.TypeByName("ProbablyIndustrial.RobotUnloader+StockGrid");
        var manualStock = AccessTools.TypeByName("ProbablyIndustrial.ChainFurnace+ManualStock");
        var feedGrid = AccessTools.TypeByName("ProbablyIndustrial.ChainFurnace+FeedGrid");
        var input = MemberBinding.Bind<Func<GameInventory, bool>>(AccessTools.Method("ProbablyIndustrial.FurnaceStacks:IsInput"), typeof(bool), typeof(GameInventory));
        var region = MemberBinding.Bind<Func<GameInventory, bool>>(AccessTools.Method("ProbablyIndustrial.FurnaceStacks:IsRegion"), typeof(bool), typeof(GameInventory));
        var pickup = MemberBinding.Bind<Func<GameInventory, bool>>(AccessTools.Method("ProbablyIndustrial.FurnaceStacks:IsPickup"), typeof(bool), typeof(GameInventory));
        var create = MemberBinding.Bind<Func<GameItem, GameItem>>(AccessTools.Method("ProbablyIndustrial.FurnaceStacks:CreateUnit"), typeof(GameItem), typeof(GameItem));
        var held = MemberBinding.Bind<Func<GameItem, bool>>(AccessTools.Method("ProbablyIndustrial.ChainFurnace:IsHeld"), typeof(bool), typeof(GameItem));
        var protectedItem = MemberBinding.Bind<Func<GameItem, bool>>(AccessTools.Method("ProbablyIndustrial.ChainFurnace:IsProtectedExportItem"), typeof(bool), typeof(GameItem));
        var offer = MemberBinding.Bind<Func<GameItem, bool>>(AccessTools.Method("ProbablyIndustrial.SharedStock:IsOffer"), typeof(bool), typeof(GameItem));
        var expel = MemberBinding.Bind<Func<GameInventory, GameItem, bool>>(AccessTools.Method("ProbablyIndustrial.SharedStock:CanExpel"), typeof(bool), typeof(GameInventory), typeof(GameItem));
        var reserve = AccessTools.Method("ProbablyIndustrial.FurnaceTerminalBridge:Reserved");
        var withdraw = AccessTools.Method("ProbablyIndustrial.SharedStock:Withdraw");
        var canWithdraw = AccessTools.Method("ProbablyIndustrial.SharedStock:CanWithdraw");
        var offerLinks = AccessTools.Field("ProbablyIndustrial.SharedStock:offers");
        var returnedOffers = AccessTools.Field("ProbablyIndustrial.SharedStock:returned");
        var stock = AccessTools.Field("ProbablyIndustrial.SharedStock:stock");
        var port = AccessTools.Field("ProbablyIndustrial.SharedStock:port");
        var portOwners = AccessTools.Field("ProbablyIndustrial.ChainFurnace:portOwners");
        if (stockGrid?.BaseType != typeof(GameGridInventory) || !stockGrid.IsSealed ||
            manualStock?.BaseType != typeof(GameGridInventory) || !manualStock.IsSealed ||
            input == null || region == null || pickup == null || create == null || held == null || protectedItem == null ||
            offer == null || expel == null || !MemberBinding.Matches(reserve, true, typeof(bool), typeof(GameItem)) ||
            !MemberBinding.Matches(withdraw, false, typeof(void), typeof(GameItem)) || !MemberBinding.Matches(canWithdraw, false, typeof(bool), typeof(GameItem)) ||
            !IsField(offerLinks, typeof(Dictionary<GameItem, GameItem>), canWithdraw) ||
            !IsField(returnedOffers, typeof(ConditionalWeakTable<GameItem, GameItem>), canWithdraw) ||
            !IsField(stock, typeof(GameGridInventory), canWithdraw) || !IsField(port, typeof(GameGridInventory), canWithdraw) ||
            portOwners is not { IsStatic: true } || portOwners.FieldType != typeof(ConditionalWeakTable<GameInventory, GameGridInventory[]>) ||
            portOwners.GetValue(null) is not ConditionalWeakTable<GameInventory, GameGridInventory[]>)
        {
            registration.Fail("industrial_stock_signature_mismatch");
            return;
        }

        // Only taking items back out of the main feed grid depends on this type; bus export uses the input registration.
        if (feedGrid?.BaseType != typeof(GameGridInventory) || !feedGrid.IsSealed)
        {
            feedGrid = null;
            registration.Log.Warning("industrial_feed_grid_unavailable",
                "The Probably Industrial furnace feed grid type is unavailable; importing from it is disabled.");
        }

        _bindRules = () => new IndustrialInventoryRules(stockGrid, manualStock, region, pickup, create, held,
            protectedItem, offer, expel, (ConditionalWeakTable<GameInventory, GameGridInventory[]>)portOwners.GetValue(null)!, feedGrid, input);
        registration.Patch(reserve, postfix: AccessTools.DeclaredMethod(typeof(IndustrialInventoryRules), nameof(IndustrialInventoryRules.Reserved)));
        registration.Patch(canWithdraw, postfix: AccessTools.DeclaredMethod(typeof(IndustrialInventoryRules), nameof(IndustrialInventoryRules.ObserveOffer)));
    }

    private static bool IsField(FieldInfo? field, Type type, MethodInfo? owner) =>
        field != null && !field.IsStatic && field.DeclaringType == owner?.DeclaringType && field.FieldType == type;
}
