using System.Linq;
using System;
using ProbablyStolen.DigitalStorage.Platform.Client;
using ProbablyStolen.DigitalStorage.Platform.Client.Bus;
using ProbablyStolen.DigitalStorage.Platform.Localization;
using ProbablyStolen.DigitalStorage.Platform.Logistics;

namespace ProbablyStolen.DigitalStorage.Platform.Content;

/// <summary>
/// The import bus: a 2 × 2 network machine with a module bay that takes universal modules and bus modules. Its
/// connection slots live in item tags; the native window is replaced by the bus window.
/// </summary>
internal sealed partial class ImportBusItem
{
    internal const string SpriteKey = "import_bus";
    internal const int Width = 2;
    internal const int Height = 2;
    internal const string NameKey = "import_bus_name";
    internal const string DescriptionKey = "import_bus_desc";
    private static readonly string[] ModuleTypes = { "MODULE_TYPE_UNIVERSAL", BusModuleFactory.ModuleType };
    private readonly ItemAppearance _appearance;
    private readonly MachineContentWindow _windows;
    private readonly ModText _text;
    private readonly ImportBusCoordinator _coordinator;
    private readonly Func<GameItem, ImportBusWindow> _createWindow;

    internal ImportBusItem(ItemAppearance appearance, MachineContentWindow windows, ModText text, ImportBusCoordinator coordinator,
        Func<GameItem, ImportBusWindow> createWindow)
    {
        (_appearance, _windows, _text, _coordinator, _createWindow) = (appearance, windows, text, coordinator, createWindow);
    }

    /// <summary>Counts the slot expansion modules in a bus's module bay; each raises the layout one stage.</summary>
    internal static int ModuleCount(GameItem bus)
    {
        var modules = MachineHelper.GetModuleInv(bus);
        return modules == null ? 0 : modules.childItems.Count(item => item?.identifier == BusModuleFactory.SlotExpansionId);
    }

    internal GameItem Create()
    {
        _appearance.EnsureReady(SpriteKey);
        var machine = ItemDirectory.CreateEmptyItem(ItemId);
        try
        {
            _appearance.Apply(machine, SpriteKey, Width, Height);
            machine.shortDescription = _text.Get(DescriptionKey);
            _windows.Attach(machine, moduleTypes: ModuleTypes);
            _coordinator.Attach(machine);
            // The native window keeps the module bay; the bus window borrows it on its module page.
            _createWindow(machine).Attach(machine);
            return machine;
        }
        catch
        {
            _coordinator.Detach(machine);
            machine.Destroy();
            throw;
        }
    }
}
