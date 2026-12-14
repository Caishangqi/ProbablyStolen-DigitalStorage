using System;
using ProbablyStolen.DigitalStorage.Client.Terminal.Features.CategoryTerminal;
using ProbablyStolen.DigitalStorage.Client.Terminal.Features.Stacking;
using ProbablyStolen.DigitalStorage.Common.Domain.Commerce;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage.Upgrades;
using ProbablyStolen.DigitalStorage.Platform.Storage;

namespace ProbablyStolen.DigitalStorage.Platform.Content;

/// <summary>Creates the native items behind storage offers and places them through the game's own paths.</summary>
internal sealed class StorageGoods
{
    private readonly CellModuleFactory _modules;

    internal StorageGoods(CellModuleFactory modules)
    {
        _modules = modules ?? throw new ArgumentNullException(nameof(modules));
    }

    /// <summary>Puts one offer on the front counter for the current customer to sell; false when it is not placed.</summary>
    internal bool OfferOnCounter(StorageOffer offer)
    {
        var counter = EmporiumEntry.Instance != null ? EmporiumEntry.Instance.frontInvinvElement : null;
        // Checked first so a full counter does not cost a freshly rolled module.
        if (counter != null && !counter.CanTakeAnything()) return false;
        var item = Create(offer);
        return item != null && PlayerStore.Instance.TryAddDirectSellingItemToTable(item);
    }

    /// <summary>
    /// Gives the player an owned item through the Wild network reward path, which the vanilla upgrades also use:
    /// the back room first, then the other store inventories. The game destroys an item no inventory can hold.
    /// </summary>
    internal static void Grant(GameItem? item)
    {
        if (item == null) return;
        ModHelper.SetItemOwnerShip(item, true);
        GraphUtils.EmporiumTryAdd(EmporiumEntry.Instance.backInvinvElement, item);
    }

    internal static bool GrantManual()
    {
        var target = EmporiumEntry.Instance.backInvinvElement;
        var item = DirectoryMaster.Item(StorageManualItem.ItemId) ??
            throw new InvalidOperationException("The manual factory did not create an item.");
        ModHelper.SetItemOwnerShip(item, true);
        GraphUtils.EmporiumTryAdd(target, item);
        return item.parentInventory != null && (item is not GameItemElement element || !element.IsDestroyed());
    }

    /// <summary>Creates the item for <paramref name="offer"/>; null when the item is not registered.</summary>
    internal GameItem? Create(StorageOffer offer)
    {
        if (offer == null) throw new ArgumentNullException(nameof(offer));
        return offer.Good switch
        {
            StorageGood.Terminal => DirectoryMaster.Item(TerminalItem.ItemId),
            StorageGood.FluidHousing => DirectoryMaster.Item(FluidCellHousing.ItemId),
            StorageGood.Housing => DirectoryMaster.Item(MaterialItem.ItemId),
            StorageGood.Component => DirectoryMaster.Item(offer.Tier!.ComponentId),
            StorageGood.EqualDistributionModule => DirectoryMaster.Item(CellUpgradeInventory.EqualDistributionId),
            StorageGood.StackDisplayModule => DirectoryMaster.Item(StackingModule.ModuleId),
            StorageGood.CategoryTerminalModule => DirectoryMaster.Item(CategoryTerminalModule.ModuleId),
            StorageGood.TypeLimitModule => CreateTypeLimit(offer.Quality),
            StorageGood.IoPort => DirectoryMaster.Item(IoPortItem.ItemId),
            StorageGood.ImportBus => DirectoryMaster.Item(IOBusDefinition.ImportItemId),
            StorageGood.ExportBus => DirectoryMaster.Item(IOBusDefinition.ExportItemId),
            StorageGood.SlotExpansionModule => DirectoryMaster.Item(BusModuleFactory.SlotExpansionId),
            StorageGood.AdvancedLogisticsModule => DirectoryMaster.Item(BusModuleFactory.AdvancedLogisticsId),
            _ => throw new ArgumentOutOfRangeException(nameof(offer), offer.Good, "Unknown storage good.")
        };
    }

    private GameItem? CreateTypeLimit(ModuleQuality quality)
    {
        var module = DirectoryMaster.Item(CellUpgradeInventory.TypeLimitId);
        if (module == null) return null;
        try
        {
            _modules.Roll(module, TypeLimitRolls.Roll(quality, NativeRandom.Instance));
            return module;
        }
        catch
        {
            module.Destroy();
            throw;
        }
    }
}
