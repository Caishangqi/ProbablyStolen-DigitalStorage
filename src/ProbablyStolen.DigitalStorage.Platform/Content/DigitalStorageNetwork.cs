using System;
using ProbablyStolen.DigitalStorage.Common.Domain.Commerce;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage.Upgrades;
using ProbablyStolen.DigitalStorage.Platform.Localization;
using ProbablyStolen.DigitalStorage.Platform.Storage;
using ProbablyStolen.DigitalStorage.Platform.Diagnostics;

namespace ProbablyStolen.DigitalStorage.Platform.Content;

/// <summary>
/// The digital storage tab of Wild's network. The first upgrade grants a working starter network and brings the data
/// scientist; the second grants the workbench and modules; the third grants an IO Port and unlocks the highest vendor stock.
/// The fluid operations card opens fluid storage with its first upgrade; its other two are shown but cannot be bought.
/// </summary>
internal sealed class DigitalStorageNetwork : IDisposable
{
    // Saves record purchases by these ids; renaming one forgets the purchase.
    internal const string StarterId = "digital_storage.DIGITAL_STORAGE_STARTER";
    internal const string AdvancedId = "digital_storage.DIGITAL_STORAGE_ADVANCED";
    internal const string ExpertId = "digital_storage.DIGITAL_STORAGE_EXPERT";
    internal const string FluidBasicId = "digital_storage.FLUID_STORAGE_BASIC";
    internal const string FluidPlannedSecondId = "digital_storage.FLUID_STORAGE_PLANNED_2";
    internal const string FluidPlannedThirdId = "digital_storage.FLUID_STORAGE_PLANNED_3";
    internal const int StarterCost = 598;
    internal const int AdvancedCost = 998;
    internal const int ExpertCost = 1398;
    internal const int FluidBasicCost = 798;
    private const string Tab = "digital_storage";
    private const string Card = "DigitalStorage";
    private const string FluidCard = "DigitalFluid";
    private const string StarterBatteryId = "energy_credit";
    private readonly string _modId;
    private readonly ModText _text;
    private readonly StorageGoods _goods;
    private readonly CategoryLog _log;
    private readonly DigitalLogisticsNetwork _logistics;
    private readonly ManualDistribution _manual;
    private bool _enabled;

    internal DigitalStorageNetwork(string modId, ModText text, StorageGoods goods, CategoryLog log, DigitalLogisticsNetwork logistics,
        ManualDistribution manual)
    {
        _modId = modId ?? throw new ArgumentNullException(nameof(modId));
        _text = text ?? throw new ArgumentNullException(nameof(text));
        _goods = goods ?? throw new ArgumentNullException(nameof(goods));
        _log = log ?? throw new ArgumentNullException(nameof(log));
        _logistics = logistics ?? throw new ArgumentNullException(nameof(logistics));
        _manual = manual;
    }

    internal static bool IsStarterUnlocked() => ModHelper.IsNetworkUpgradeUnlocked(StarterId);

    internal static bool IsAdvancedUnlocked() => ModHelper.IsNetworkUpgradeUnlocked(AdvancedId);

    internal static bool IsExpertUnlocked() => ModHelper.IsNetworkUpgradeUnlocked(ExpertId);

    internal static bool IsFluidBasicUnlocked() => ModHelper.IsNetworkUpgradeUnlocked(FluidBasicId);

    /// <summary>
    /// Registers the upgrades for every run. <c>NetworkUpgrade.RegisterModUpgrade</c> reads <c>PlayerStore.Instance</c>,
    /// whose getter constructs the store, and that constructor throws while mods load in the main menu. Registration
    /// therefore waits for a run: <c>OnGameLoadedInit</c> fires before the save is decoded and missing upgrades are
    /// added, and <c>OnNewGameStarted</c> fires after the new run's upgrade list exists, which registration extends.
    /// </summary>
    internal void Enable()
    {
        if (_enabled) return;
        _enabled = true;
        ModHelper.SetNetworkTabLabel(Tab, () => _text.Get("network_tab_digital_storage"));
        ModHook.OnGameLoadedInit += Register;
        ModHook.OnGameLoadedLate += SyncCosts;
        ModHook.OnNewGameStarted += OnNewGameStarted;
        if (PlayerStore.HasInstance) Register();
    }

    public void Dispose()
    {
        if (!_enabled) return;
        _enabled = false;
        ModHook.OnGameLoadedInit -= Register;
        ModHook.OnGameLoadedLate -= SyncCosts;
        ModHook.OnNewGameStarted -= OnNewGameStarted;
        ModHelper.RemoveNetworkUpgrades(_modId);
        ModHelper.SetNetworkTabLabel(Tab, null);
    }

    private void OnNewGameStarted(string scenario) => Register();

    /// <summary>
    /// A save keeps each unlocked upgrade by ID. Locked, non-repeatable upgrades take the current registered price.
    /// </summary>
    private void SyncCosts()
    {
        try
        {
            SyncCost(StarterId, StarterCost);
            SyncCost(AdvancedId, AdvancedCost);
            SyncCost(ExpertId, ExpertCost);
            SyncCost(FluidBasicId, FluidBasicCost);
            SyncCost(DigitalLogisticsNetwork.StarterId, DigitalLogisticsNetwork.StarterCost);
            SyncCost(DigitalLogisticsNetwork.AdvancedId, DigitalLogisticsNetwork.AdvancedCost);
        }
        catch (Exception error)
        {
            _log.Error("network_upgrade_prices_failed", $"network upgrade prices were not updated ({error.GetType().Name}: {error.Message}).");
        }
    }

    private void SyncCost(string id, int cost)
    {
        var upgrade = ModHelper.GetNetworkUpgrade(id);
        if (upgrade == null || upgrade.IsUnlocked() || upgrade.cost == cost) return;
        _log.Info("network_upgrade_price", $"network upgrade {id} price updated from {upgrade.cost} to {cost}.");
        upgrade.cost = cost;
    }

    /// <summary>
    /// Registers the three storage upgrades, then the logistics card and the fluid card, so they sit to the right of
    /// the storage card in that order; repeated registration replaces their definitions.
    /// </summary>
    private void Register()
    {
        if (!PlayerStore.HasInstance) return;
        try
        {
            ModHelper.AddNetworkUpgrade(_modId, StarterId, StarterCost, Card,
                () => _text.Get("network_digital_storage_starter_title"),
                () => _text.Get("network_digital_storage_starter_desc"),
                GrantStarter, tab: Tab, iconKey: NetworkSprites.IconKey(_modId, NetworkSprites.DigitalSheet, 1),
                subtitleLabel: () => _text.Get("network_card_digital_storage"));
            ModHelper.AddNetworkUpgrade(_modId, AdvancedId, AdvancedCost, Card,
                () => _text.Get("network_digital_storage_advanced_title"),
                () => _text.Get("network_digital_storage_advanced_desc"),
                GrantAdvanced, tab: Tab, iconKey: NetworkSprites.IconKey(_modId, NetworkSprites.DigitalSheet, 2),
                prerequisites: new[] { StarterId },
                subtitleLabel: () => _text.Get("network_card_digital_storage"));
            ModHelper.AddNetworkUpgrade(_modId, ExpertId, ExpertCost, Card,
                () => _text.Get("network_digital_storage_expert_title"),
                () => _text.Get("network_digital_storage_expert_desc"),
                GrantExpert, tab: Tab, iconKey: NetworkSprites.IconKey(_modId, NetworkSprites.DigitalSheet, 3),
                prerequisites: new[] { AdvancedId },
                subtitleLabel: () => _text.Get("network_card_digital_storage"));
            _logistics.Register(Tab, StarterId);
            RegisterFluids();
        }
        catch (Exception error)
        {
            _log.Error("network_upgrades_failed", $"the network upgrades could not be registered ({error.GetType().Name}: {error.Message}).");
        }
    }

    /// <summary>
    /// The first fluid upgrade gives an empty 1k fluid cell. The other two are placeholders that list themselves as a
    /// prerequisite: the game sells an upgrade only once all of its prerequisites are unlocked, so neither can be bought
    /// and no save records a purchase. The card places each upgrade after its first prerequisite on the same card.
    /// </summary>
    private void RegisterFluids()
    {
        ModHelper.AddNetworkUpgrade(_modId, FluidBasicId, FluidBasicCost, FluidCard,
            () => _text.Get("network_fluid_basic_title"),
            () => _text.Get("network_fluid_basic_desc"),
            GrantFluidBasic, tab: Tab, iconKey: NetworkSprites.IconKey(_modId, NetworkSprites.FluidSheet, 1),
            prerequisites: new[] { StarterId },
            subtitleLabel: () => _text.Get("network_card_fluid"));
        RegisterPlanned(FluidPlannedSecondId, FluidBasicId, 2);
        RegisterPlanned(FluidPlannedThirdId, FluidPlannedSecondId, 3);
    }

    private void RegisterPlanned(string id, string previous, int icon) =>
        ModHelper.AddNetworkUpgrade(_modId, id, 0, FluidCard,
            () => _text.Get("network_fluid_planned_title"),
            () => _text.Get("network_fluid_planned_desc"),
            () => { }, tab: Tab, iconKey: NetworkSprites.IconKey(_modId, NetworkSprites.FluidSheet, icon),
            prerequisites: new[] { previous, id },
            subtitleLabel: () => _text.Get("network_card_fluid"));

    /// <summary>A controller, drive, terminal, a battery for the controller and an empty 1k cell.</summary>
    private void GrantStarter()
    {
        _manual.GrantStarter();
        Grant("starter", () =>
        {
            StorageGoods.Grant(DirectoryMaster.Item(ControllerItem.ItemId));
            StorageGoods.Grant(DirectoryMaster.Item(DriveItem.ItemId));
            StorageGoods.Grant(DirectoryMaster.Item(TerminalItem.ItemId));
            StorageGoods.Grant(DirectoryMaster.Item(StarterBatteryId));
            StorageGoods.Grant(DirectoryMaster.Item(StorageTier.All[0].CellId));
        });
    }

    /// <summary>
    /// A cell workbench, an equal distribution module, a stack display module, a category terminal module and a common
    /// type limit module.
    /// </summary>
    private void GrantAdvanced() => Grant("advanced", () =>
    {
        StorageGoods.Grant(DirectoryMaster.Item(CellWorkbenchItem.ItemId));
        StorageGoods.Grant(_goods.Create(StorageOffer.EqualDistribution));
        StorageGoods.Grant(_goods.Create(StorageOffer.StackDisplay));
        StorageGoods.Grant(_goods.Create(StorageOffer.CategoryTerminal));
        StorageGoods.Grant(_goods.Create(StorageOffer.TypeLimit(ModuleQuality.Common)));
    });

    /// <summary>An empty 1k fluid cell.</summary>
    private void GrantFluidBasic() => Grant("fluid", () =>
    {
        StorageGoods.Grant(DirectoryMaster.Item(CellFamily.Fluids.CellId(StorageTier.All[0])));
    });

    private void GrantExpert() => Grant("expert", () =>
    {
        StorageGoods.Grant(_goods.Create(StorageOffer.IoPort));
    });

    private void Grant(string name, Action grant)
    {
        try
        {
            grant();
        }
        catch (Exception error)
        {
            _log.Error("network_reward_failed", $"the {name} network reward was not fully granted ({error.GetType().Name}: {error.Message}).");
        }
    }
}
