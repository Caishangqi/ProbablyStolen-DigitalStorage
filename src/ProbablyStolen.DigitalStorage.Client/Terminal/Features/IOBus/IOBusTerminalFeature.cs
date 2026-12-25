using ProbablyStolen.DigitalStorage.Api.Client;
using System;
using ProbablyStolen.DigitalStorage.Client.Machines.Bus;
using ProbablyStolen.DigitalStorage.Client.Terminal.Features.Modules;
using ProbablyStolen.DigitalStorage.Client.Terminal.Features.StorageTerminal;
using ProbablyStolen.DigitalStorage.Client.Terminal.Host;
using ProbablyStolen.DigitalStorage.Client.Terminal.Widgets;
using ProbablyStolen.DigitalStorage.Common.Domain.Machines.Bus;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage.Partition;

namespace ProbablyStolen.DigitalStorage.Client.Terminal.Features.IOBus;

/// <summary>What a bus window provides to its registry.</summary>
public interface IIOBusTerminalPlatform
{
    /// <summary>Creates the overview for a window.</summary>
    object CreateView(object window);

    /// <summary>Creates the module page for a window.</summary>
    void OpenModules(TerminalContext context);

    /// <summary>Gets the list mode of the slot being edited, or null when it cannot be changed.</summary>
    PartitionMode? ReadMode(TerminalContext context);

    /// <summary>Switches the list mode of the slot being edited.</summary>
    void ToggleMode(TerminalContext context);

    /// <summary>
    /// Gets the switch of the slots selected on the overview, or of the slot open on its page; null when none can be
    /// changed.
    /// </summary>
    BusSlotSwitch? ReadSwitch(TerminalContext context);

    /// <summary>Turns the slots of <see cref="ReadSwitch"/> on or off.</summary>
    void PressSwitch(TerminalContext context);

    /// <summary>Gets the bus's scheduling mode, or null when it has none or cannot be changed.</summary>
    BusSchedulingMode? ReadScheduling(TerminalContext context);

    /// <summary>Moves the bus to the next scheduling mode.</summary>
    void CycleScheduling(TerminalContext context);

    /// <summary>Gets whether the slot being edited moves liquid, so new rules are fluid rules.</summary>
    bool EditsFluids(TerminalContext context);

    /// <summary>Opens a new global rule, or a new fluid rule, for the slot being edited.</summary>
    void AddRule(TerminalContext context);

    /// <summary>Gets the overview's slot actions.</summary>
    ISlotDockActions Overview { get; }

    /// <summary>Gets the item list's rule actions on the configuration page.</summary>
    ISlotDockActions List { get; }
}

/// <summary>
/// A bus window's registry: the overview with the module button on the left and slot actions on the right, the
/// configuration page with its new rule button on the left and rule actions on the right, and the rule page. An
/// import bus adds a list mode button to the configuration page. Both buses have a scheduling button on the overview.
/// The right dock of the overview and of the configuration page has the slot switch. Every page returns through the
/// back button on the left dock.
/// </summary>
public static class IOBusTerminalFeature
{
    /// <summary>The name of the overview.</summary>
    public const string TerminalName = "import_bus";

    /// <summary>The configuration page id.</summary>
    public const string SlotScreenId = "import_bus.slot";

    /// <summary>The rule page id.</summary>
    public const string RuleScreenId = "import_bus.rule";

    /// <summary>The fluid rule page id.</summary>
    public const string FluidRuleScreenId = "import_bus.fluid_rule";

    /// <summary>The list mode button id on the configuration page.</summary>
    public const string ModeActionId = "import_bus.mode";

    /// <summary>The add-global-rule button id on the configuration page.</summary>
    public const string AddGlobalActionId = "import_bus.add_global";

    /// <summary>The switch button id for the slots selected on the overview.</summary>
    public const string OverviewSwitchActionId = OverviewActionPrefix + ".switch";

    /// <summary>The switch button id on the configuration page.</summary>
    public const string SlotSwitchActionId = "import_bus.slot_switch";

    /// <summary>The scheduling button id on a bus overview.</summary>
    public const string SchedulingActionId = "io_bus.scheduling";

    /// <summary>The id prefix of the overview's slot buttons.</summary>
    public const string OverviewActionPrefix = "import_bus.overview";

    /// <summary>The id prefix of the item list's rule buttons.</summary>
    public const string ListActionPrefix = "import_bus.list";

    /// <summary>Creates and freezes the registry of one bus window.</summary>
    /// <param name="config">Bus view settings.</param>
    /// <param name="diagnostic">Receives registration errors.</param>
    /// <param name="platform">Handles bus actions.</param>
    /// <param name="kind">The direction of item movement.</param>
    /// <param name="extend">Registers module-provided actions.</param>
    public static TerminalRegistry CreateRegistry(IConfigManager config, Action<string> diagnostic, IIOBusTerminalPlatform platform,
        IOBusKind kind, Action<TerminalRegistry> extend)
    {
        if (!Enum.IsDefined(typeof(IOBusKind), kind)) throw new ArgumentOutOfRangeException(nameof(kind));
        if (config == null) throw new ArgumentNullException(nameof(config));
        if (diagnostic == null) throw new ArgumentNullException(nameof(diagnostic));
        if (platform == null) throw new ArgumentNullException(nameof(platform));
        if (extend == null) throw new ArgumentNullException(nameof(extend));

        var registry = new TerminalRegistry(config, diagnostic, TerminalName);
        registry.AddDock(TerminalRailSide.Left, StorageTerminalFeature.LeftDockTitleKey);
        registry.AddDock(TerminalRailSide.Right, StorageTerminalFeature.RightDockTitleKey);
        registry.AddTerminal(new TerminalDefinition(TerminalName, 0, kind == IOBusKind.Import ? "import_bus_name" : "export_bus_name",
            _ => true, platform.CreateView));
        ModulesFeature.Register(registry, platform.OpenModules);
        SlotDockActions.Register(registry, OverviewActionPrefix, UiActionScope.View(TerminalName), platform.Overview, offersClearLink: true);
        AddSwitch(OverviewSwitchActionId, 5, UiActionScope.View(TerminalName));

        registry.AddAction(new UiDockAction(SchedulingActionId, 1, UiActionPlacement.Rail(TerminalRailSide.Left),
            UiActionScope.View(TerminalName), context => platform.ReadScheduling(context).HasValue,
            context => SchedulingAppearance(platform.ReadScheduling(context) ?? BusSchedulingMode.Default, kind),
            platform.CycleScheduling));

        var slotPage = UiActionScope.Screen(SlotScreenId);
        if (kind == IOBusKind.Import)
            registry.AddAction(new UiDockAction(ModeActionId, 1, UiActionPlacement.Rail(TerminalRailSide.Left), slotPage,
                context => platform.ReadMode(context).HasValue,
                context => new UiActionAppearance(platform.ReadMode(context) == PartitionMode.Blacklist ? "button_blacklist" : "button_whitelist",
                    "bus_mode_button", platform.ReadMode(context) == PartitionMode.Blacklist ? "bus_mode_blacklist" : "bus_mode_whitelist"),
                platform.ToggleMode));
        var addGlobal = new UiActionAppearance("button_add_global", "bus_add_global_tip");
        var addFluid = new UiActionAppearance("button_add_global", "bus_add_fluid_rule_tip");
        registry.AddAction(new UiDockAction(AddGlobalActionId, 2, UiActionPlacement.Rail(TerminalRailSide.Left), slotPage,
            context => platform.ReadMode(context).HasValue, context => platform.EditsFluids(context) ? addFluid : addGlobal, platform.AddRule));
        SlotDockActions.Register(registry, ListActionPrefix, slotPage, platform.List, offersClearLink: false);
        // Above the rule buttons, which come and go with the selection.
        AddSwitch(SlotSwitchActionId, -10, slotPage);

        ScreenBackButton.Register(registry, SlotScreenId, StorageTerminalFeature.RightDockTitleKey);
        ScreenBackButton.Register(registry, RuleScreenId, StorageTerminalFeature.RightDockTitleKey);
        ScreenBackButton.Register(registry, FluidRuleScreenId, StorageTerminalFeature.RightDockTitleKey);
        extend(registry);
        registry.Freeze();
        return registry;

        void AddSwitch(string id, int order, UiActionScope scope) => registry.AddAction(new UiDockAction(id, order,
            UiActionPlacement.Rail(TerminalRailSide.Right), scope, context => platform.ReadSwitch(context).HasValue,
            context => platform.ReadSwitch(context).GetValueOrDefault().Appearance, platform.PressSwitch));
    }

    /// <summary>Gets the next scheduling mode in the button's cycle.</summary>
    public static BusSchedulingMode NextScheduling(BusSchedulingMode mode, IOBusKind kind = IOBusKind.Export) => mode switch
    {
        BusSchedulingMode.Default => BusSchedulingMode.RoundRobin,
        BusSchedulingMode.RoundRobin when kind == IOBusKind.Export => BusSchedulingMode.Random,
        _ => BusSchedulingMode.Default,
    };

    /// <summary>Uses the mode's icon and tooltip on the scheduling button.</summary>
    public static UiActionAppearance SchedulingAppearance(BusSchedulingMode mode, IOBusKind kind = IOBusKind.Export)
    {
        var (icon, name) = mode switch
        {
            BusSchedulingMode.RoundRobin => ("button_bus_schedule_round_robin", "bus_scheduling_round_robin"),
            BusSchedulingMode.Random => ("button_bus_schedule_random", "bus_scheduling_random"),
            _ => ("button_bus_schedule_sequential", "bus_scheduling_default"),
        };
        var description = kind == IOBusKind.Import ? "bus_import_scheduling" +
            (mode == BusSchedulingMode.RoundRobin ? "_round_robin_desc" : "_default_desc") : name + "_desc";
        return new UiActionAppearance(icon, "bus_scheduling_button", detailKeys: new[] { name, description });
    }
}
