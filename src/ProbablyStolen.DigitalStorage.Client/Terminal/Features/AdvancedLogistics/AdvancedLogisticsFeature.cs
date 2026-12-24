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
    /// <summary>Checks whether the current page has a single rule that can use quantity settings.</summary>
    bool CanEditQuantities(TerminalContext context);

    /// <summary>Opens the quantity settings of the selected or edited rule.</summary>
    void OpenQuantityRules(TerminalContext context);
}

/// <summary>
/// Adds a quantity rules button to the right dock of the slot and rule pages, and a back button to the quantity page.
/// </summary>
public static class AdvancedLogisticsFeature
{
    /// <summary>The quantity rules button id.</summary>
    public const string ActionId = "io_bus.quantity_rules";

    /// <summary>The quantity rules shortcut on the slot page.</summary>
    public const string SlotActionId = ActionId + ".selected";

    /// <summary>The quantity rules button id on the fluid rule page.</summary>
    public const string FluidActionId = ActionId + ".fluid";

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
        AddAction(ActionId, IOBusTerminalFeature.RuleScreenId, 0);
        AddAction(FluidActionId, IOBusTerminalFeature.FluidRuleScreenId, 0);
        AddAction(SlotActionId, IOBusTerminalFeature.SlotScreenId, 5);
        ScreenBackButton.Register(registry, ScreenId, StorageTerminalFeature.RightDockTitleKey);

        void AddAction(string id, string screenId, int order) =>
            registry.AddAction(new UiDockAction(id, order, UiActionPlacement.Rail(TerminalRailSide.Right),
                UiActionScope.Screen(screenId), platform.CanEditQuantities, _ => appearance, platform.OpenQuantityRules));
    }
}
