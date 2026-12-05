using System;
using ProbablyStolen.DigitalStorage.Api.Client;
using ProbablyStolen.DigitalStorage.Client.Terminal.Host;
using ProbablyStolen.DigitalStorage.Client.Terminal.Widgets;

namespace ProbablyStolen.DigitalStorage.Client.Terminal.Features.KeepOpen;

/// <summary>Registers the persistent storage terminal keep-open control and its final-close guard.</summary>
public static class KeepOpenFeature
{
    /// <summary>The rail action identifier.</summary>
    public const string ActionId = "keep_open";

    /// <summary>The stable final-close guard identifier.</summary>
    public const string GuardId = "terminal_keep_open";

    /// <summary>Registers the window-level control and guard.</summary>
    public static void Register(TerminalRegistry registry, Func<bool> getValue, Action<bool> setValue,
        TerminalActionPlacement? storagePlacement = null)
    {
        if (registry == null) throw new ArgumentNullException(nameof(registry));
        if (getValue == null) throw new ArgumentNullException(nameof(getValue));
        if (setValue == null) throw new ArgumentNullException(nameof(setValue));

        var rail = TerminalActionPlacement.Rail(TerminalRailSide.Left);
        ButtonAppearance Appearance(TerminalContext context)
        {
            var keepOpen = getValue();
            return new ButtonAppearance(keepOpen ? "button_keep_open_on" : "button_keep_open_off",
                "terminal_keep_open_tip", keepOpen ? "terminal_keep_open_enabled" : "terminal_keep_open_disabled");
        }

        void Toggle(TerminalContext context) => setValue(!getValue());

        registry.AddFinalBackGuard(GuardId, () => !getValue());
        if (storagePlacement == null)
        {
            registry.AddAction(new TerminalAction(ActionId, 20, rail, TerminalActionScope.AllViews, _ => true, Appearance, Toggle));
        }
        else
        {
            // The views derived from the storage view inherit its group, so only the others get the rail button.
            var storageScope = TerminalActionScope.View(TerminalRegistry.StorageTerminalName);
            registry.AddAction(new TerminalAction(ActionId, 20, storagePlacement, storageScope,
                _ => true, Appearance, Toggle));
            registry.AddAction(new TerminalAction(ActionId + ".rail", 20, rail, TerminalActionScope.AllViews,
                context => !registry.CoversView(storageScope, context.CurrentTerminal), Appearance, Toggle));
        }
    }
}
