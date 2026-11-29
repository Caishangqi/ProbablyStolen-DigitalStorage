using System;
using ProbablyStolen.DigitalStorage.Client.Terminal.Features.Modules;
using ProbablyStolen.DigitalStorage.Client.Terminal.Features.StorageTerminal;
using ProbablyStolen.DigitalStorage.Client.Terminal.Host;
using ProbablyStolen.DigitalStorage.Client.Terminal.Widgets;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage.Partition;

namespace ProbablyStolen.DigitalStorage.Client.Terminal.Features.ImportBus;

/// <summary>What the import bus window provides to its registry.</summary>
public interface IImportBusTerminalPlatform
{
    /// <summary>Creates the overview for a window.</summary>
    object CreateView(object window);

    /// <summary>Creates the module page for a window.</summary>
    ITerminalScreen CreateModulesScreen(object window);

    /// <summary>Gets the list mode of the slot being edited, or null when it cannot be changed.</summary>
    PartitionMode? ReadMode(TerminalContext context);

    /// <summary>Switches the list mode of the slot being edited.</summary>
    void ToggleMode(TerminalContext context);

    /// <summary>Opens a new global rule for the slot being edited.</summary>
    void AddGlobalRule(TerminalContext context);

    /// <summary>Gets the overview's slot actions.</summary>
    ISlotDockActions Overview { get; }

    /// <summary>Gets the item list's rule actions on the configuration page.</summary>
    ISlotDockActions List { get; }
}

/// <summary>
/// The import bus window's registry: the overview with the module button on the left and slot actions on the right,
/// the configuration page with its list mode and global rule buttons on the left and rule actions on the right, and
/// the rule page. Every page returns through the back button on the left dock.
/// </summary>
public static class ImportBusTerminalFeature
{
    /// <summary>The name of the overview.</summary>
    public const string TerminalName = "import_bus";

    /// <summary>The configuration page id.</summary>
    public const string SlotScreenId = "import_bus.slot";

    /// <summary>The rule page id.</summary>
    public const string RuleScreenId = "import_bus.rule";

    /// <summary>The list mode button id on the configuration page.</summary>
    public const string ModeActionId = "import_bus.mode";

    /// <summary>The add-global-rule button id on the configuration page.</summary>
    public const string AddGlobalActionId = "import_bus.add_global";

    /// <summary>The id prefix of the overview's slot buttons.</summary>
    public const string OverviewActionPrefix = "import_bus.overview";

    /// <summary>The id prefix of the item list's rule buttons.</summary>
    public const string ListActionPrefix = "import_bus.list";

    /// <summary>Creates and freezes the registry of one import bus window.</summary>
    public static TerminalRegistry CreateRegistry(IConfigManager config, Action<string> diagnostic, IImportBusTerminalPlatform platform)
    {
        if (config == null) throw new ArgumentNullException(nameof(config));
        if (diagnostic == null) throw new ArgumentNullException(nameof(diagnostic));
        if (platform == null) throw new ArgumentNullException(nameof(platform));

        var registry = new TerminalRegistry(config, diagnostic, TerminalName);
        registry.AddDock(DockSide.Left, StorageTerminalFeature.LeftDockTitleKey);
        registry.AddDock(DockSide.Right, StorageTerminalFeature.RightDockTitleKey);
        registry.AddTerminal(new TerminalDefinition(TerminalName, 0, "import_bus_name", _ => true, platform.CreateView));
        ModulesFeature.Register(registry, platform.CreateModulesScreen);
        SlotDockActions.Register(registry, OverviewActionPrefix, ActionScope.View(TerminalName), platform.Overview, offersClearLink: true);

        var slotPage = ActionScope.Screen(SlotScreenId);
        registry.AddAction(new TerminalAction(ModeActionId, 1, DockSide.Left, ActionPlacement.Rail, slotPage,
            context => platform.ReadMode(context).HasValue,
            context => new ButtonAppearance(platform.ReadMode(context) == PartitionMode.Blacklist ? "button_blacklist" : "button_whitelist",
                "bus_mode_button", platform.ReadMode(context) == PartitionMode.Blacklist ? "bus_mode_blacklist" : "bus_mode_whitelist"),
            platform.ToggleMode));
        var addGlobal = new ButtonAppearance("button_add_global", "bus_add_global_tip");
        registry.AddAction(new TerminalAction(AddGlobalActionId, 2, DockSide.Left, ActionPlacement.Rail, slotPage,
            context => platform.ReadMode(context).HasValue, _ => addGlobal, platform.AddGlobalRule));
        SlotDockActions.Register(registry, ListActionPrefix, slotPage, platform.List, offersClearLink: false);

        ScreenBackButton.Register(registry, ModulesFeature.ScreenId, StorageTerminalFeature.RightDockTitleKey);
        ScreenBackButton.Register(registry, SlotScreenId, StorageTerminalFeature.RightDockTitleKey);
        ScreenBackButton.Register(registry, RuleScreenId, StorageTerminalFeature.RightDockTitleKey);
        registry.Freeze();
        return registry;
    }
}
