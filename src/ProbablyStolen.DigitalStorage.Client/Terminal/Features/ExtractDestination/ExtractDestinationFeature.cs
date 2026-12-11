using System;
using System.Collections.Generic;
using ProbablyStolen.DigitalStorage.Api.Client;
using ProbablyStolen.DigitalStorage.Client.Terminal.Host;
using ProbablyStolen.DigitalStorage.Client.Terminal.Widgets;

namespace ProbablyStolen.DigitalStorage.Client.Terminal.Features.ExtractDestination;

/// <summary>The preferred destination for left-click extraction from the storage terminal.</summary>
public enum ExtractionPreference
{
    /// <summary>The warehouse first, then the back counter.</summary>
    WarehouseFirst = 0,

    /// <summary>The back counter first, then the warehouse.</summary>
    CounterFirst = 1
}

/// <summary>An inventory that can receive items from a terminal left click.</summary>
public enum ExtractionDestination
{
    /// <summary>The player's warehouse.</summary>
    Warehouse,

    /// <summary>The back counter of the store.</summary>
    Counter
}

/// <summary>The order in which the terminal tries inventories for each extracted item.</summary>
public static class ExtractionOrder
{
    private static readonly ExtractionDestination[] WarehouseFirst = { ExtractionDestination.Warehouse, ExtractionDestination.Counter };
    private static readonly ExtractionDestination[] CounterFirst = { ExtractionDestination.Counter, ExtractionDestination.Warehouse };

    /// <summary>Lists destinations in order. An unknown preference uses the warehouse first.</summary>
    public static IReadOnlyList<ExtractionDestination> For(ExtractionPreference preference) =>
        preference == ExtractionPreference.CounterFirst ? CounterFirst : WarehouseFirst;

    /// <summary>Switches the preferred destination between the warehouse and the back counter.</summary>
    public static ExtractionPreference Next(ExtractionPreference preference) =>
        preference == ExtractionPreference.CounterFirst ? ExtractionPreference.WarehouseFirst : ExtractionPreference.CounterFirst;
}

/// <summary>The storage terminal toolbar control for the extraction preference.</summary>
public static class ExtractDestinationFeature
{
    /// <summary>The toolbar action key for switching the extraction preference.</summary>
    public const string ActionId = "extract_destination";

    /// <summary>The tooltip key for the currently preferred inventory.</summary>
    public const string TooltipKey = "terminal_extract_destination_tip";

    /// <summary>Adds the destination switch to the storage view toolbar.</summary>
    /// <param name="registry">The registry that owns the terminal actions.</param>
    /// <param name="getValue">Reads the preference shared by all storage terminals.</param>
    /// <param name="setValue">Updates the shared preference.</param>
    /// <param name="placement">Optional placement on the storage view.</param>
    public static void Register(TerminalRegistry registry, Func<ExtractionPreference> getValue, Action<ExtractionPreference> setValue,
        UiActionPlacement? placement = null)
    {
        if (registry == null) throw new ArgumentNullException(nameof(registry));
        if (getValue == null) throw new ArgumentNullException(nameof(getValue));
        if (setValue == null) throw new ArgumentNullException(nameof(setValue));

        registry.AddAction(new UiDockAction(ActionId, 15, placement ?? UiActionPlacement.Rail(TerminalRailSide.Left),
            UiActionScope.View(TerminalRegistry.StorageTerminalName), _ => true, _ => Appearance(getValue()),
            _ => setValue(ExtractionOrder.Next(getValue()))));
    }

    /// <summary>Uses the preferred inventory's icon and tooltip on the destination switch.</summary>
    public static UiActionAppearance Appearance(ExtractionPreference preference) => preference == ExtractionPreference.CounterFirst
        ? new UiActionAppearance("button_extract_counter", TooltipKey, "terminal_extract_counter_first")
        : new UiActionAppearance("button_extract_warehouse", TooltipKey, "terminal_extract_warehouse_first");
}
