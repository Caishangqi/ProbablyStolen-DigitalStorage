using System;
using ProbablyStolen.DigitalStorage.Common.Domain.Commerce;
using ProbablyStolen.DigitalStorage.Platform.Diagnostics;
using ProbablyStolen.DigitalStorage.Platform.Localization;
using ProbablyStolen.DigitalStorage.Platform.Storage;

namespace ProbablyStolen.DigitalStorage.Platform.Content;

/// <summary>
/// The logistics card in the digital storage tab of Wild's network. Its first upgrade grants an import bus, an export
/// bus and a slot expansion module, and from then on the data scientist also stocks all three. Buying it earlier does
/// not grant the export bus afterwards.
/// </summary>
internal sealed class DigitalLogisticsNetwork
{
    // Saves record purchases by this id; renaming it forgets the purchase.
    internal const string StarterId = "digital_storage.DIGITAL_LOGISTICS_STARTER";
    internal const int StarterCost = 898;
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

    /// <summary>Registers the logistics upgrades in a tab after the storage upgrades it depends on.</summary>
    internal void Register(string tab, string prerequisite)
    {
        try
        {
            ModHelper.AddNetworkUpgrade(_modId, StarterId, StarterCost, Card,
                () => _text.Get("network_digital_logistics_starter_title"),
                () => _text.Get("network_digital_logistics_starter_desc"),
                GrantStarter, tab: tab, iconKey: NetworkSprites.IconKey(_modId, NetworkSprites.LogisticsSheet, 1),
                prerequisites: new[] { prerequisite },
                subtitleLabel: () => _text.Get("network_card_digital_logistics"));
        }
        catch (Exception error)
        {
            _log.Error("network_logistics_failed", $"the logistics upgrade could not be registered ({error.GetType().Name}: {error.Message}).");
        }
    }

    private void GrantStarter()
    {
        try
        {
            foreach (var offer in DigitalStorageOffers.LogisticsStock()) StorageGoods.Grant(_goods.Create(offer));
        }
        catch (Exception error)
        {
            _log.Error("network_reward_failed", $"the logistics network reward was not fully granted ({error.GetType().Name}: {error.Message}).");
        }
    }
}
