namespace ProbablyStolen.DigitalStorage.Platform.Compatibility;

/// <summary>The feature each patch group serves; one group per feature.</summary>
public enum GameFeature
{
    /// <summary>Rebuilds storage cell pages while a save decodes.</summary>
    CellPageRestore,

    /// <summary>Leaves items in frozen cells out of the store's item scans while code simulates the store.</summary>
    StoredScanFilter,

    /// <summary>Runs the store's night pass as a simulation and marks its start and end.</summary>
    StoredNightPass,

    /// <summary>Keeps liquids in storage from cooling and reacting.</summary>
    StoredLiquid,

    /// <summary>Fluid cells: reads and writes native liquid containers and internal buckets.</summary>
    FluidStorage,

    /// <summary>Notices changes other code makes to stored items and undoes those made while this mod reads them.</summary>
    StoredItemChanges,

    /// <summary>Notices enum-keyed tag changes, which the game makes through generic members, on stored items.</summary>
    StoredEnumTagChanges,

    /// <summary>Notices unit count changes on stored items.</summary>
    StoredAmountChanges,

    /// <summary>Module bay expansion stages on storage machines.</summary>
    ModuleBayExpansion,

    /// <summary>Opens the terminal's storage window.</summary>
    TerminalOpen,

    /// <summary>Stores a single dragged item dropped onto a terminal.</summary>
    TerminalSingleDrop,

    /// <summary>Stores a selected group dropped onto a terminal.</summary>
    TerminalGroupDrop,

    /// <summary>Closes the partition editor with its window or cell; the editor is offered only while it is active.</summary>
    PartitionEditorClose,

    /// <summary>Keeps the wheel over a sample window from changing the held quantity.</summary>
    TerminalSampleWheel,

    /// <summary>Spreads a group dropped onto one bay over its sibling bays.</summary>
    MachineBayGroupDrop,

    /// <summary>Prefers the first free bay among ties in registered machine grids.</summary>
    ForwardFill,

    /// <summary>Releases native machine pages after native window stack removal.</summary>
    NativeMachinePages,

    /// <summary>Includes the displayed workbench module bay in native box selection.</summary>
    WorkbenchModuleBand,

    /// <summary>The back key closes mod windows in focus order.</summary>
    WindowBack,

    /// <summary>Forgets remembered window positions of destroyed items.</summary>
    WindowPositionForget,

    /// <summary>Effective values in type-limit module tooltips.</summary>
    TypeLimitTooltip,

    /// <summary>Module highlight in the workbench while a module is pressed.</summary>
    WorkbenchModuleHighlight,

    /// <summary>Refreshes mod text after a language change.</summary>
    LocaleRefresh,

    /// <summary>Localizes the settings window and its integration switches.</summary>
    ModConfigWindow,

    /// <summary>Localizes this mod's Mods screen row.</summary>
    ModMenuLocalization,

    /// <summary>Localizes this mod's native item source label in tooltips.</summary>
    ModSourceTooltip,

    /// <summary>Tints native grid highlights with an import bus slot color.</summary>
    HighlightTint,

    /// <summary>Marks native hopper windows, at which buses and nightly stored item changes run.</summary>
    HopperWindowEvents,

    /// <summary>Settles network energy once per night pass; without it every machine cycle callback settles.</summary>
    EnergyNightCycle,

    /// <summary>Reports controller battery charge changes; without it charging is seen at the next funnel or night.</summary>
    ControllerChargeSignal,

    /// <summary>Tracks newly decoded item trees and constructed inventories for import bus target recovery.</summary>
    BusTargetDiscovery,

    /// <summary>Offers native overflow remainders to linked import bus slots.</summary>
    ImportBusOverflow,

    /// <summary>Writes each cell's contents record before the game encodes a save slot or a transit snapshot.</summary>
    CellContentsRecord,

    /// <summary>Replaces the native energy lines of machines whose tooltip reads grid power.</summary>
    GridPowerTooltip,

    /// <summary>Excludes stored items from the native valuation shown on cell tooltips.</summary>
    CellTooltipValuation,

    /// <summary>Prevents native box selection from starting inside marked UI panels.</summary>
    NativeMarqueeStart,

    /// <summary>Queues bus slots after silent in-place unit count changes in linked inventories.</summary>
    BusUnitCountChanges,

    /// <summary>
    /// Leaves items in frozen cells out of the hidden stash items the night pass reads; without it a bridge in the
    /// stash does not connect.
    /// </summary>
    HiddenStashScanFilter,

    /// <summary>Names the native menu entry that unlinks a network bridge.</summary>
    NetworkBridgeMenuLabel
}
