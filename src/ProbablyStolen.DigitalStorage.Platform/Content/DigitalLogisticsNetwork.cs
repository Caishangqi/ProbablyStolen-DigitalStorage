using System;
using System.Collections.Generic;
using ProbablyStolen.DigitalStorage.Common.Domain.Commerce;
using ProbablyStolen.DigitalStorage.Platform.Diagnostics;
using ProbablyStolen.DigitalStorage.Platform.Localization;
using ProbablyStolen.DigitalStorage.Platform.Storage;

namespace ProbablyStolen.DigitalStorage.Platform.Content;

/// <summary>
/// The logistics card in the digital storage tab of Wild's network. Its first upgrade grants an import bus, an export
/// bus and both bus modules; the second grants a network bridge. From then on the data scientist also stocks what an
/// upgrade granted. An upgrade bought in an older version does not grant goods added to it since.
/// </summary>
internal sealed class DigitalLogisticsNetwork
{
    // Saves record purchases by these ids; renaming one forgets the purchase.
    internal const string StarterId = "digital_storage.DIGITAL_LOGISTICS_STARTER";
    internal const string AdvancedId = "digital_storage.DIGITAL_LOGISTICS_ADVANCED";
    internal const int StarterCost = 898;
    internal const int AdvancedCost = 998;
    private const string Card = "DigitalLogistics";
    private readonly string _modId;
    private readonly ModText _text;
    private readonly StorageGoods _goods;
    private readonly CategoryLog _log;

    internal DigitalLogisticsNetwork(string modId, ModText text, StorageGoods goods, CategoryLog log)
    {
        _modId = modId ?? throw new ArgumentNullException(nameof(modId));
        _text = text ?? throw new ArgumentNullException(nameof(text));
        _goods = goods ?? throw new ArgumentNullException(nameof(goods));
        _log = log ?? throw new ArgumentNullException(nameof(log));
    }

    internal static bool IsStarterUnlocked() => ModHelper.IsNetworkUpgradeUnlocked(StarterId);

    internal static bool IsAdvancedUnlocked() => ModHelper.IsNetworkUpgradeUnlocked(AdvancedId);

    /// <summary>Registers the logistics upgrades in a tab after the storage upgrades it depends on.</summary>
    internal void Register(string tab, string prerequisite)
    {
        try
        {
            ModHelper.AddNetworkUpgrade(_modId, StarterId, StarterCost, Card,
                () => _text.Get("network_digital_logistics_starter_title"),
                () => _text.Get("network_digital_logistics_starter_desc"),
                () => Grant(DigitalStorageOffers.LogisticsStock()), tab: tab, iconKey: NetworkSprites.IconKey(_modId, NetworkSprites.LogisticsSheet, 1),
                prerequisites: new[] { prerequisite },
                subtitleLabel: () => _text.Get("network_card_digital_logistics"));
            ModHelper.AddNetworkUpgrade(_modId, AdvancedId, AdvancedCost, Card,
                () => _text.Get("network_digital_logistics_advanced_title"),
                () => _text.Get("network_digital_logistics_advanced_desc"),
                () => Grant(DigitalStorageOffers.LogisticsAdvancedStock()), tab: tab,
                iconKey: NetworkSprites.IconKey(_modId, NetworkSprites.LogisticsSheet, 2),
                prerequisites: new[] { StarterId },
                subtitleLabel: () => _text.Get("network_card_digital_logistics"));
        }
        catch (Exception error)
        {
            _log.Error("network_logistics_failed", $"the logistics upgrades could not be registered ({error.GetType().Name}: {error.Message}).");
        }
    }

    private void Grant(IReadOnlyList<StorageOffer> offers)
    {
        try
        {
            foreach (var offer in offers) StorageGoods.Grant(_goods.Create(offer));
        }
        catch (Exception error)
        {
            _log.Error("network_reward_failed", $"the logistics network reward was not fully granted ({error.GetType().Name}: {error.Message}).");
        }
    }
}
