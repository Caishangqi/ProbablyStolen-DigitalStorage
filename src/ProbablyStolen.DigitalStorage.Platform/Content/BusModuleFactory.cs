using System;
using System.Linq;
using ProbablyStolen.DigitalStorage.Platform.Logistics;

namespace ProbablyStolen.DigitalStorage.Platform.Content;

/// <summary>
/// Creates slot modules: 2 × 2 modules that add slots to this mod's devices. Each slot expansion module raises a
/// device that accepts it by one stage of its own slot layout; both buses use it for connection slots.
/// </summary>
internal sealed class BusModuleFactory
{
    /// <summary>
    /// The module type of slot modules, accepted by every device with a slot layout. Saved modules carry this value,
    /// so it must not change.
    /// </summary>
    internal const string ModuleType = "digital_storage.bus_module";

    /// <summary>The slot expansion module item id.</summary>
    internal const string SlotExpansionId = "digital_storage.module_slot_expansion";

    internal const string SlotExpansionSprite = "module_slot_expansion";
    internal const string SlotExpansionNameKey = "module_slot_expansion_name";
    internal const string SlotExpansionDescriptionKey = "module_slot_expansion_desc";
    /// <summary>The advanced logistics module, which lets a bus's item rules carry quantity limits.</summary>
    internal const string AdvancedLogisticsId = AdvancedLogisticsPolicyProvider.ModuleId;

    internal const string AdvancedLogisticsSprite = "module_advanced_logistics";
    internal const string AdvancedLogisticsNameKey = "module_advanced_logistics_name";
    internal const string AdvancedLogisticsDescriptionKey = "module_advanced_logistics_desc";
    internal const int Width = 2;
    internal const int Height = 2;
    private readonly ItemAppearance _appearance;

    internal BusModuleFactory(ItemAppearance appearance) =>
        _appearance = appearance ?? throw new ArgumentNullException(nameof(appearance));

    /// <summary>Counts the slot expansion modules in a device's module bay; each raises its layout one stage.</summary>
    internal static int SlotExpansionCount(GameItem device)
    {
        var modules = MachineHelper.GetModuleInv(device);
        return modules == null ? 0 : modules.childItems.Count(item => item?.identifier == SlotExpansionId);
    }

    /// <summary>Creates a slot expansion module.</summary>
    internal GameItem CreateSlotExpansion() => Create(SlotExpansionId, SlotExpansionSprite);

    /// <summary>Creates an advanced logistics module.</summary>
    internal GameItem CreateAdvancedLogistics() => Create(AdvancedLogisticsId, AdvancedLogisticsSprite);

    private GameItem Create(string itemId, string sprite)
    {
        _appearance.EnsureReady(sprite);
        var item = ItemDirectory.CreateEmptyItem(itemId);
        try
        {
            _appearance.Apply(item, sprite, Width, Height);
            ModuleHelper.InitModuleItem(item, ModuleType, isShipModule: false);
            item.mayStackItemFunc = (_, _) => false;
            item.maxSlotAmountItemFunc = (_, _, _) => 1;
            return item;
        }
        catch
        {
            item.Destroy();
            throw;
        }
    }
}
