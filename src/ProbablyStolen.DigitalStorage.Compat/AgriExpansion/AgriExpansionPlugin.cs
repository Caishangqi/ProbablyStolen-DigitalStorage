using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using ProbablyStolen.DigitalStorage.Api;
using ProbablyStolen.DigitalStorage.Api.Content;
using ProbablyStolen.DigitalStorage.Api.Integration;
using ProbablyStolen.DigitalStorage.Api.Registries;
using ProbablyStolen.DigitalStorage.Api.Storage;

namespace ProbablyStolen.DigitalStorage.Compat.AgriExpansion;

/// <summary>Keeps Agri Expansion's machines, terminals and load-time repairs away from items in frozen cells.</summary>
[IntegrationPlugin]
public sealed class AgriExpansionPlugin : IntegrationPlugin
{
    private const string ModId = "agri_expansion";

    /// <inheritdoc />
    public override string PluginUid => "digital_storage:agri_expansion";
    /// <inheritdoc />
    public override string RequiredModId => ModId;
    /// <inheritdoc />
    public override IReadOnlyCollection<string> VerifiedVersions => Array.Empty<string>();
    /// <inheritdoc />
    public override string SettingSectionKey => "integration_agri_expansion_section";
    /// <inheritdoc />
    public override string SettingLabelKey => "integration_agri_expansion_label";
    /// <inheritdoc />
    public override string SettingTooltipKey => "integration_agri_expansion_tooltip";

    /// <inheritdoc />
    public override bool CanEnableByDefault() => true;

    /// <inheritdoc />
    public override void RegisterContent(IContentRegistrationBatch batch)
    {
        var scopes = DeferredRegister<StoredScanScope>.Create(batch.Registries, DigitalStorageRegistries.StoredScanScope, ModId);
        // Morning machine runs.
        Simulation(scopes, "sewing_machine_morning", "AgriExpansion.AgriSewingMachine.Morning", () => AccessTools.Method("AgriExpansion.AgriSewingMachine:Morning", Type.EmptyTypes));
        Simulation(scopes, "wardrobe_morning", "AgriExpansion.AgriWardrobe.Morning", () => AccessTools.Method("AgriExpansion.AgriWardrobe:Morning", Type.EmptyTypes));
        // Delivery and trade terminals look for their machines.
        Simulation(scopes, "delivery_one_second", "AgriExpansion.AgriDelivery.OneSecond", () => AccessTools.Method("AgriExpansion.AgriDelivery:OneSecond", Type.EmptyTypes));
        Simulation(scopes, "delivery_machine_view_refresh", "AgriExpansion.AgriDeliveryMachine+View.Refresh", () => AccessTools.Method("AgriExpansion.AgriDeliveryMachine+View:Refresh", Type.EmptyTypes));
        Simulation(scopes, "trade_first_terminal", "AgriExpansion.AgriTrade.FirstTerminal", () => AccessTools.Method("AgriExpansion.AgriTrade:FirstTerminal", Type.EmptyTypes));
        // Farm machine lookups and footprint refreshes.
        Simulation(scopes, "eleanor_story_farms", "AgriExpansion.AgriEleanorStory.Farms", () => AccessTools.Method("AgriExpansion.AgriEleanorStory:Farms", Type.EmptyTypes));
        Simulation(scopes, "industry_farms", "AgriExpansion.AgriIndustry.Farms", () => AccessTools.Method("AgriExpansion.AgriIndustry:Farms", Type.EmptyTypes));
        Simulation(scopes, "farm_access_refresh", "AgriExpansion.AgriFarmAccess.RefreshLoaded", () => AccessTools.Method("AgriExpansion.AgriFarmAccess:RefreshLoaded", Type.EmptyTypes));
        Simulation(scopes, "farm_footprint_refresh", "AgriExpansion.AgriFarmFootprint.RefreshAll", () => AccessTools.Method("AgriExpansion.AgriFarmFootprint:RefreshAll", Type.EmptyTypes));
        // Load-time repairs reshape items or place them again with the inventory's add rule relaxed. Cell pages are
        // inventories too, and a stored item reshaped or moved there breaks the page's single footprint.
        Simulation(scopes, "wardrobe_resize", "AgriExpansion.AgriWardrobe.ResizeLoaded", () => AccessTools.Method("AgriExpansion.AgriWardrobe:ResizeLoaded", Type.EmptyTypes));
        Simulation(scopes, "super_placement_repair", "AgriExpansion.AgriSuperPlacement.RepairLoaded", () => AccessTools.Method("AgriExpansion.AgriSuperPlacement:RepairLoaded", Type.EmptyTypes));
        Simulation(scopes, "perfume_bottle_shapes", "AgriExpansion.AgriPerfumeItems.RestoreBottleShapes", () => AccessTools.Method("AgriExpansion.AgriPerfumeItems:RestoreBottleShapes", Type.EmptyTypes));
        Simulation(scopes, "wine_bottle_shapes", "AgriExpansion.AgriWineItems.RestoreBottleShapes", () => AccessTools.Method("AgriExpansion.AgriWineItems:RestoreBottleShapes", Type.EmptyTypes));
        Simulation(scopes, "wine_keg_shapes", "AgriExpansion.AgriWineItems.RestoreKegShapes", () => AccessTools.Method("AgriExpansion.AgriWineItems:RestoreKegShapes", Type.EmptyTypes));
        Simulation(scopes, "next_items_restore", "AgriExpansion.AgriNextItems.RestoreAll", () => AccessTools.Method("AgriExpansion.AgriNextItems:RestoreAll", Type.EmptyTypes));
        Simulation(scopes, "seed_propagation_prepare", "AgriExpansion.AgriSeedPropagation.PrepareLoaded", () => AccessTools.Method("AgriExpansion.AgriSeedPropagation:PrepareLoaded", Type.EmptyTypes));
        Simulation(scopes, "native_genes_upgrade", "AgriExpansion.AgriNativeGenes.UpgradeExistingSeeds", () => AccessTools.Method("AgriExpansion.AgriNativeGenes:UpgradeExistingSeeds", Type.EmptyTypes));
        Simulation(scopes, "crop_handbook_restore", "AgriExpansion.AgriCropHandbook.RestoreBooks", () => AccessTools.Method("AgriExpansion.AgriCropHandbook:RestoreBooks", Type.EmptyTypes));
        // Periodic growth boost update.
        Simulation(scopes, "growth_boost_tick", "AgriExpansion.AgriItems.TickGrowthBoost", () => AccessTools.Method("AgriExpansion.AgriItems:TickGrowthBoost", Type.EmptyTypes));
    }

    private static void Simulation(DeferredRegister<StoredScanScope> scopes, string id, string target, Func<MethodBase?> resolve) =>
        scopes.Register(id, () => new StoredScanScope(target, resolve, StoredScanKind.Simulation));
}
