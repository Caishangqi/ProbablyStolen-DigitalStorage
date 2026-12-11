using ProbablyStolen.DigitalStorage.Api.Client;
using System;
using ProbablyStolen.DigitalStorage.Client.Terminal.Features.StorageTerminal;
using ProbablyStolen.DigitalStorage.Client.Terminal.Host;
using ProbablyStolen.DigitalStorage.Client.Terminal.Widgets;

namespace ProbablyStolen.DigitalStorage.Client.Terminal.Features.Priority;

/// <summary>Registers the storage host's priority control and page navigation.</summary>
public static class PriorityFeature
{
    /// <summary>The host priority control key.</summary>
    public const string ActionId = "priority";

    /// <summary>The host priority page key.</summary>
    public const string ScreenId = "priority";

    /// <summary>The page's back action key.</summary>
    public const string BackActionId = ScreenId + ScreenBackButton.IdSuffix;

    /// <param name="registry">The registry that owns the control.</param>
    /// <param name="openPriority">Opens the host's priority page.</param>
    public static void Register(TerminalRegistry registry, Action<TerminalContext> openPriority)
    {
        if (registry == null) throw new ArgumentNullException(nameof(registry));
        if (openPriority == null) throw new ArgumentNullException(nameof(openPriority));
        var appearance = new UiActionAppearance("button_priority", "priority_configure");
        registry.AddAction(new UiDockAction(ActionId, 1, UiActionPlacement.Rail(TerminalRailSide.Left), UiActionScope.AllViews,
            _ => true, _ => appearance, openPriority));
        ScreenBackButton.Register(registry, ScreenId, StorageTerminalFeature.RightDockTitleKey);
    }
}
