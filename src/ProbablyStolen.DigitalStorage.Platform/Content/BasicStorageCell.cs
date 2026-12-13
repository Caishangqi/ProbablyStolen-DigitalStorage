using System;
using ProbablyStolen.DigitalStorage.Common.Domain.Recipes;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage;
using ProbablyStolen.DigitalStorage.Platform.Client;
using ProbablyStolen.DigitalStorage.Platform.Localization;
using ProbablyStolen.DigitalStorage.Platform.NativeContent;
using ProbablyStolen.DigitalStorage.Platform.Storage;
using ProbablyStolen.DigitalStorage.Platform.Diagnostics;

namespace ProbablyStolen.DigitalStorage.Platform.Content;

internal sealed class BasicStorageCell
{
    internal const string ItemId = "digital_storage.item_storage_cell_1k";
    internal const string SpriteKey = "item_storage_cell_1k";
    internal const int Width = 1;
    internal const int Height = 2;
    internal const string NameKey = "item_storage_cell_1k_name";
    internal const string DescriptionKey = "item_storage_cell_1k_desc";
    private readonly CellFamily _family;
    private readonly ModText _text;
    private readonly ItemAppearance _appearance;
    private readonly StorageCellDisassemblyRecipe _recipe;
    private readonly CategoryLog _log;
    private readonly Func<bool> _showPages;
    private readonly Action<GameItem> _contentChanged;

    internal BasicStorageCell(CellFamily family, ModText text, ItemAppearance appearance,
        StorageCellDisassemblyRecipe recipe, CategoryLog log, Func<bool> showPages,
        Action<GameItem> contentChanged)
    {
        _family = family ?? throw new ArgumentNullException(nameof(family));
        _showPages = showPages ?? throw new ArgumentNullException(nameof(showPages));
        _contentChanged = contentChanged ?? throw new ArgumentNullException(nameof(contentChanged));
        _text = text;
        _appearance = appearance;
        _recipe = recipe;
        _log = log;
    }

    internal CellFamily Family => _family;

    /// <summary>Gets the sprite of a family's housing, or of its cell when <paramref name="tier"/> is given.</summary>
    internal static string SpriteOf(CellFamily family, StorageTier? tier)
    {
        var fluid = ReferenceEquals(family, CellFamily.Fluids);
        if (tier == null) return fluid ? FluidCellHousing.SpriteKey : "item_cell_housing";
        return (fluid ? "item_fluid_storage_cell_" : "item_storage_cell_") + tier.Name;
    }

    internal GameItem Create(StorageTier tier, Func<GameItem> createComponent) =>
        CreateHost(true, createComponent ?? throw new ArgumentNullException(nameof(createComponent)), tier);

    internal GameItem CreateHost(bool assembled, Func<GameItem>? createComponent = null, StorageTier? tier = null)
    {
        if (assembled && tier == null) throw new ArgumentNullException(nameof(tier));
        var spriteKey = SpriteOf(_family, assembled ? tier : null);
        _appearance.EnsureReady(spriteKey);
        var item = ItemDirectory.CreateEmptyItem(assembled ? _family.CellId(tier!) : _family.HousingId);
        try
        {
            _appearance.Apply(item, spriteKey, Width, Height);
            var content = new CellContentWindow(item, _family, _recipe, _appearance, _text, _log, _showPages, _contentChanged);
            // Without the schema tag a new cell reads as schema 1 until the network or a load migrates it, and the
            // workbench refuses it meanwhile.
            CellTags.WriteNew(item);
            if (ReferenceEquals(_family, CellFamily.Fluids)) FluidCellTags.WriteNew(item);
            var initializeSample = assembled && !SaveManager.IsDecoding;
            item.onSlotAddItemFunc += (_, _, _) =>
            {
                if (!initializeSample || SaveManager.IsDecoding)
                {
                    return;
                }

                // DirectoryMaster removes factory children. Seed only a fresh sample after placement.
                initializeSample = false;
                if (content.Slot.childItem != null)
                {
                    return;
                }

                GameItem? component = null;
                try
                {
                    component = createComponent!();
                    GeneralHelper.SetItemOwned(component, GeneralHelper.IsItemOwned(item));
                    if (!content.Slot.UncheckedAccept(component))
                    {
                        throw new InvalidOperationException("The new storage cell could not receive its component.");
                    }
                }
                catch (Exception error)
                {
                    // Only a newly allocated default component can be released here.
                    if (component != null && component.parentInventory == null)
                    {
                        component.Destroy();
                    }

                    _log.Error("cell_sample_failed", $"new cell sample initialization failed ({error.GetType().Name}). The host is retained.");
                }
            };

            return item;
        }
        catch
        {
            item.Destroy();
            throw;
        }
    }
}
