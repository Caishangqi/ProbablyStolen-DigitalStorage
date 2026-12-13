using System;
using System.Linq;
using ProbablyStolen.DigitalStorage.Api.Client;
using ProbablyStolen.DigitalStorage.Api.Stacks;
using ProbablyStolen.DigitalStorage.Client.Terminal.Host;
using ProbablyStolen.DigitalStorage.Client.Terminal.Presentation;
using ProbablyStolen.DigitalStorage.Client.Terminal.Widgets;

namespace ProbablyStolen.DigitalStorage.Client.Terminal.Features.VisibleKeyTypes;

/// <summary>
/// The left rail button of the visible types page. It shows only on windows that hold a selection with more than one
/// allowed type, so a player without fluid storage never sees it.
/// </summary>
public static class KeyTypeSelectionButton
{
    /// <summary>The rail action identifier.</summary>
    public const string ActionId = "key_type_selection";

    /// <summary>The rail button icon.</summary>
    public const string IconKey = "button_visible_types";

    /// <summary>The rail button tooltip; its argument names the shown types.</summary>
    public const string TooltipKey = "terminal_button_key_types_tip";

    /// <summary>Gets the label key of one type.</summary>
    public static string LabelKey(KeyType type) =>
        "key_type_" + (type ?? throw new ArgumentNullException(nameof(type))).Id;

    /// <summary>Gets the key naming a set of shown types, such as <c>key_types_items_fluids</c>.</summary>
    public static string ShownKey(KeyTypeSelection selection) =>
        "key_types_" + string.Join("_", (selection ?? throw new ArgumentNullException(nameof(selection)))
            .EnabledSet().Select(type => type.Id));

    /// <summary>Gets the selection of the context's window, or null when the window has none.</summary>
    public static KeyTypeSelection? SelectionOf(TerminalContext context) =>
        (context ?? throw new ArgumentNullException(nameof(context))).Window is IKeyTypeSelectionHost host
            ? host.GetKeyTypeSelection()
            : null;

    internal static UiDockAction Create(int order, Func<object, ITerminalScreen> createScreen) =>
        new(ActionId, order, UiActionPlacement.Rail(TerminalRailSide.Left), UiActionScope.AllViews,
            context => SelectionOf(context)?.Enabled().Count > 1,
            context => SelectionOf(context) is { } selection
                ? (new UiActionAppearance(IconKey, TooltipKey, ShownKey(selection)), true)
                : null,
            (context, alternate) =>
            {
                if (alternate) SelectionOf(context)?.Cycle();
                else context.Commands.PushScreen(createScreen(context.Window));
            });
}
