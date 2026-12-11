using ProbablyStolen.DigitalStorage.Api.Client;
using System;
using ProbablyStolen.DigitalStorage.Client.Terminal.Features.IOBus;
using ProbablyStolen.DigitalStorage.Client.Terminal.Features.StorageTerminal;
using ProbablyStolen.DigitalStorage.Client.Terminal.Host;
using ProbablyStolen.DigitalStorage.Client.Terminal.Widgets;

namespace ProbablyStolen.DigitalStorage.Client.Terminal.Features.AdvancedLogistics;

/// <summary>What a bus window provides to the quantity rules button.</summary>
public interface IAdvancedLogisticsPlatform
{
    /// <summary>
    /// Gets whether the page on top edits an item rule whose quantity limits can be changed: the module is installed
    /// and the bus configuration is writable. Global rules carry no limits.
    /// </summary>
    bool CanEditQuantities(TerminalContext context);

    /// <summary>Opens the quantity rules page of the item rule on top.</summary>
    void OpenQuantityRules(TerminalContext context);
}

/// <summary>
/// The advanced logistics module's part of a bus window: a quantity rules button on the right dock of an item rule's
/// page, and the back button of the quantity rules page.
/// </summary>
public static class AdvancedLogisticsFeature
{
    /// <summary>The quantity rules button id.</summary>
    public const string ActionId = "io_bus.quantity_rules";

    /// <summary>The screen id of the quantity rules page.</summary>
    public const string ScreenId = "io_bus.quantity_rules";

    /// <summary>The id of the quantity rules page's back button.</summary>
    public const string BackActionId = ScreenId + ScreenBackButton.IdSuffix;

    /// <summary>The icon of the quantity rules button.</summary>
    public const string IconKey = "button_bus_quantity_rules";

    /// <summary>Registers the button and the page's back button.</summary>
    public static void Register(TerminalRegistry registry, IAdvancedLogisticsPlatform platform)
    {
        if (registry == null) throw new ArgumentNullException(nameof(registry));
        if (platform == null) throw new ArgumentNullException(nameof(platform));
        var appearance = new UiActionAppearance(IconKey, "bus_quantity_rules_tip");
        registry.AddAction(new UiDockAction(ActionId, 0, UiActionPlacement.Rail(TerminalRailSide.Right),
            UiActionScope.Screen(IOBusTerminalFeature.RuleScreenId), platform.CanEditQuantities, _ => appearance,
            platform.OpenQuantityRules));
        ScreenBackButton.Register(registry, ScreenId, StorageTerminalFeature.RightDockTitleKey);
    }
}
