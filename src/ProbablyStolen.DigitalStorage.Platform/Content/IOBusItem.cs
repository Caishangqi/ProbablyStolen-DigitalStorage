using System;
using ProbablyStolen.DigitalStorage.Platform.Client;
using ProbablyStolen.DigitalStorage.Platform.Client.Bus;
using ProbablyStolen.DigitalStorage.Platform.Localization;
using ProbablyStolen.DigitalStorage.Platform.Logistics;

namespace ProbablyStolen.DigitalStorage.Platform.Content;

/// <summary>
/// A bus: a 2 × 2 network machine with a module bay that takes universal modules and bus modules. Its connection
/// slots live in item tags; the native window is replaced by the bus window.
/// </summary>
internal sealed class IOBusItem
{
    internal const int Width = 2;
    internal const int Height = 2;
    internal static readonly string[] ModuleTypes = { "MODULE_TYPE_UNIVERSAL", BusModuleFactory.ModuleType };
    private readonly ItemAppearance _appearance;
    private readonly MachineContentWindow _windows;
    private readonly ModText _text;
    private readonly BusTickManagerService _service;
    private readonly Func<GameItem, IOBusWindow> _createWindow;

    internal IOBusItem(IOBusDefinition definition, ItemAppearance appearance, MachineContentWindow windows, ModText text,
        BusTickManagerService service, Func<GameItem, IOBusWindow> createWindow)
    {
        Definition = definition ?? throw new ArgumentNullException(nameof(definition));
        (_appearance, _windows, _text, _service, _createWindow) = (appearance, windows, text, service, createWindow);
    }

    /// <summary>Gets the kind of bus this item creates.</summary>
    internal IOBusDefinition Definition { get; }

    internal GameItem Create()
    {
        _appearance.EnsureReady(Definition.SpriteKey);
        var machine = ItemDirectory.CreateEmptyItem(Definition.ItemId);
        try
        {
            _appearance.Apply(machine, Definition.SpriteKey, Width, Height);
            machine.shortDescription = _text.Get(Definition.DescriptionKey);
            _windows.Attach(machine, moduleTypes: ModuleTypes);
            _service.Attach(machine, Definition);
            // The native window keeps the module bay; the bus window borrows it on its module page.
            _createWindow(machine).Attach(machine);
            return machine;
        }
        catch
        {
            _service.Detach(machine);
            machine.Destroy();
            throw;
        }
    }
}
