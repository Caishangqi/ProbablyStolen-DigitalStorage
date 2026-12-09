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

/// <summary>Connects Probably Industrial's native stock and furnace feed grid to digital storage.</summary>
[IntegrationPlugin]
public sealed class ProbablyIndustrialPlugin : IntegrationPlugin, IIntegrationVersionPolicy
{
    private const string ModId = "taotie.probably_industrial";
    private const string ScopePath = "stock";
    private Func<IndustrialInventoryRules>? _bindRules;
    private const string StaticBaselineVersion = "0.1.174";

    /// <inheritdoc />
    public override string PluginUid => "digital_storage:probably_industrial";

    /// <inheritdoc />
    public override string RequiredModId => ModId;

    /// <inheritdoc />
    public override IReadOnlyCollection<string> VerifiedVersions => Array.Empty<string>();

    /// <inheritdoc />
    public override bool CanEnableByDefault() => true;

    /// <inheritdoc />
    public override string SettingSectionKey => "integration_industrial_section";

    /// <inheritdoc />
    public override string SettingLabelKey => "integration_industrial_label";

    /// <inheritdoc />
    public override string SettingTooltipKey => "integration_industrial_tooltip";

    bool IIntegrationVersionPolicy.SupportsVersion(string version) => true;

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
        if (registration.DetectedModVersion != StaticBaselineVersion)
            registration.Log.Warning("industrial_version_unverified",
                $"This Probably Industrial version differs from the static compatibility baseline ({StaticBaselineVersion}).");

        try
        {
            var stockGrid = AccessTools.TypeByName("ProbablyIndustrial.RobotUnloader+StockGrid");
            var manualStock = AccessTools.TypeByName("ProbablyIndustrial.ChainFurnace+ManualStock");
            var region = Bind<Func<GameInventory, bool>>(AccessTools.Method("ProbablyIndustrial.FurnaceStacks:IsRegion"), typeof(bool), typeof(GameInventory));
            var pickup = Bind<Func<GameInventory, bool>>(AccessTools.Method("ProbablyIndustrial.FurnaceStacks:IsPickup"), typeof(bool), typeof(GameInventory));
            var create = Bind<Func<GameItem, GameItem>>(AccessTools.Method("ProbablyIndustrial.FurnaceStacks:CreateUnit"), typeof(GameItem), typeof(GameItem));
            var held = Bind<Func<GameItem, bool>>(AccessTools.Method("ProbablyIndustrial.ChainFurnace:IsHeld"), typeof(bool), typeof(GameItem));
            var protectedItem = Bind<Func<GameItem, bool>>(AccessTools.Method("ProbablyIndustrial.ChainFurnace:IsProtectedExportItem"), typeof(bool), typeof(GameItem));
            var offer = Bind<Func<GameItem, bool>>(AccessTools.Method("ProbablyIndustrial.SharedStock:IsOffer"), typeof(bool), typeof(GameItem));
            var expel = Bind<Func<GameInventory, GameItem, bool>>(AccessTools.Method("ProbablyIndustrial.SharedStock:CanExpel"), typeof(bool), typeof(GameInventory), typeof(GameItem));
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
                region == null || pickup == null || create == null || held == null || protectedItem == null ||
                offer == null || expel == null || !Exact(reserve, true, typeof(bool), typeof(GameItem)) ||
                !Exact(withdraw, false, typeof(void), typeof(GameItem)) || !Exact(canWithdraw, false, typeof(bool), typeof(GameItem)) ||
                !IsField(offerLinks, typeof(Dictionary<GameItem, GameItem>), canWithdraw) ||
                !IsField(returnedOffers, typeof(ConditionalWeakTable<GameItem, GameItem>), canWithdraw) ||
                !IsField(stock, typeof(GameGridInventory), canWithdraw) || !IsField(port, typeof(GameGridInventory), canWithdraw) ||
                portOwners is not { IsStatic: true } || portOwners.FieldType != typeof(ConditionalWeakTable<GameInventory, GameGridInventory[]>) ||
                portOwners.GetValue(null) is not ConditionalWeakTable<GameInventory, GameGridInventory[]>)
            {
                ((IPatchBindingRegistration)registration).FailBinding("industrial_stock_signature_mismatch");
                return;
            }

            var (feedGrid, input) = ProbeFeedGrid(registration.Log);
            _bindRules = () => new IndustrialInventoryRules(stockGrid, manualStock, region, pickup, create, held,
                protectedItem, offer, expel, (ConditionalWeakTable<GameInventory, GameGridInventory[]>)portOwners.GetValue(null)!, feedGrid, input);
            registration.Patch(reserve, postfix: AccessTools.DeclaredMethod(typeof(IndustrialInventoryRules), nameof(IndustrialInventoryRules.Reserved)));
            registration.Patch(canWithdraw, postfix: AccessTools.DeclaredMethod(typeof(IndustrialInventoryRules), nameof(IndustrialInventoryRules.ObserveOffer)));
        }
        catch (Exception error)
        {
            registration.Log.Warning("industrial_stock_probe_failed", $"Probably Industrial stock member probing failed ({error.GetType().Name}).");
            ((IPatchBindingRegistration)registration).FailBinding("industrial_stock_signature_mismatch");
        }
    }

    private static (Type? Grid, Func<GameInventory, bool>? IsInput) ProbeFeedGrid(IIntegrationLog log)
    {
        try
        {
            var grid = AccessTools.TypeByName("ProbablyIndustrial.ChainFurnace+FeedGrid");
            if (grid == null) return default;
            if (grid.IsSealed && grid.BaseType == typeof(GameGridInventory))
            {
                var input = Bind<Func<GameInventory, bool>>(
                    AccessTools.Method("ProbablyIndustrial.FurnaceStacks:IsInput"), typeof(bool), typeof(GameInventory));
                if (input != null) return (grid, input);
            }
        }
        catch (Exception error)
        {
            log.Warning("industrial_feed_grid_unavailable", $"Probably Industrial furnace feed grid probing failed ({error.GetType().Name}).");
            return default;
        }

        log.Warning("industrial_feed_grid_unavailable", "Probably Industrial furnace feed grid members do not match the expected signatures.");
        return default;
    }

    private static bool IsField(FieldInfo? field, Type type, MethodInfo? owner) =>
        field != null && !field.IsStatic && field.DeclaringType == owner?.DeclaringType && field.FieldType == type;

    private static T? Bind<T>(MethodInfo? method, Type result, params Type[] parameters) where T : Delegate =>
        Exact(method, true, result, parameters) ? (T)method!.CreateDelegate(typeof(T)) : null;

    private static bool Exact(MethodInfo? method, bool isStatic, Type result, params Type[] parameters) =>
        method != null && method.IsStatic == isStatic && !method.ContainsGenericParameters && method.ReturnType == result &&
        method.GetParameters().Select(parameter => parameter.ParameterType).SequenceEqual(parameters);
}
