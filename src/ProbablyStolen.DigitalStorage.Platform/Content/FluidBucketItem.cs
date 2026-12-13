using System;
using ProbablyStolen.DigitalStorage.Api.Stacks;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage.Fluids;
using ProbablyStolen.DigitalStorage.Platform.Localization;

namespace ProbablyStolen.DigitalStorage.Platform.Content;

/// <summary>
/// The native liquid container that holds one rule slot's liquid on a locked page of a fluid cell. Its liquid tags are
/// the only record of the stored amount. Players never handle it: the terminal reads and writes it on their behalf.
/// </summary>
internal sealed class FluidBucketItem
{
    internal const string ItemId = "digital_storage.fluid_bucket";
    internal const string NameKey = "item_fluid_bucket_name";
    internal const string DescriptionKey = "item_fluid_bucket_desc";
    // The bottled water container: transparent, so the liquid colour shows if the pages are displayed.
    private const string SpriteAtlas = "Items/water_container3";
    private const string SpritePath = "normal";
    private readonly ModText _text;

    internal FluidBucketItem(ModText text)
    {
        _text = text ?? throw new ArgumentNullException(nameof(text));
    }

    internal GameItem Create()
    {
        var item = ItemDirectory.CreateEmptyItem(ItemId);
        try
        {
            item.SetSpriteAndShape(SpriteAtlas, SpritePath);
            item.SetName(_text.Get(NameKey));
            item.shortDescription = _text.Get(DescriptionKey);
            WaterHelper.InitLiquidContainerItem(item, checked((int)(FluidBucketCapacity.Initial / FluidKeys.Millilitre)), 0,
                isTransparentContainer: true);
            Seal(item);
            return item;
        }
        catch
        {
            item.Destroy();
            throw;
        }
    }

    /// <summary>
    /// Replaces the delegates the native container setup installs. Native checks combine these with AND across both
    /// items, so a false here stops the bucket being picked up, poured from or poured into, even on displayed pages.
    /// </summary>
    internal static void Seal(GameItem item)
    {
        item.maySelectSlotItemFunc = (_, _, _) => false;
        item.canSelectSlotItemFunc = (_, _, _) => false;
        item.mayThisTargetItemFunc = (_, _) => false;
        item.canThisTargetItemFunc = (_, _) => false;
        item.mayItemTargetThisFunc = (_, _) => false;
        item.canItemTargetThisFunc = (_, _) => false;
        item.mayStackItemFunc = (_, _) => false;
        item.maxSlotAmountItemFunc = (_, _, _) => 1;
    }
}
