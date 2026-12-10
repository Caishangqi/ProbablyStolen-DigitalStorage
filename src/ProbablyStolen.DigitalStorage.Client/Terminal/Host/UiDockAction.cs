using System;
using ProbablyStolen.DigitalStorage.Api.Client;
using ProbablyStolen.DigitalStorage.Api.Registries;
using ProbablyStolen.DigitalStorage.Client.Terminal.Widgets;

namespace ProbablyStolen.DigitalStorage.Client.Terminal.Host;

/// <summary>Immutable dock action descriptor. A null callback denotes an action-group trigger.</summary>
public sealed class UiDockAction
{
    /// <summary>Creates an action with a localized appearance and press callback.</summary>
    public UiDockAction(string id, int order, UiActionPlacement target, UiActionScope scope,
        Func<TerminalContext, bool> isVisible, Func<TerminalContext, UiActionAppearance> appearance,
        Action<TerminalContext> onPress)
        : this(id, order, target, scope, isVisible,
            context => (appearance(context), true), (context, _) => onPress(context), null)
    {
        if (appearance == null) throw new ArgumentNullException(nameof(appearance));
        if (onPress == null) throw new ArgumentNullException(nameof(onPress));
    }

    internal UiDockAction(string id, int order, UiActionPlacement target, UiActionScope scope,
        Func<TerminalContext, bool> isVisible, Func<TerminalContext, (UiActionAppearance Appearance, bool Enabled)?> project,
        Action<TerminalContext, bool>? onPress, UiActionGroupLayout? groupLayout = null)
    {
        Id = string.IsNullOrEmpty(id) ? throw new ArgumentException("An action id is required.", nameof(id)) : id;
        Order = order;
        Target = target ?? throw new ArgumentNullException(nameof(target));
        Scope = scope ?? throw new ArgumentNullException(nameof(scope));
        IsVisible = isVisible ?? throw new ArgumentNullException(nameof(isVisible));
        Project = project ?? throw new ArgumentNullException(nameof(project));
        OnPress = onPress;
        GroupLayout = groupLayout;
    }

    internal static UiDockAction Group(Identifier id, TerminalRailSide side, UiActionScope scope, int order,
        UiActionGroupLayout layout, Func<TerminalContext, bool> isVisible,
        Func<TerminalContext, (UiActionAppearance Appearance, bool Enabled)?> project)
    {
        if (!id.IsValid) throw new ArgumentException("A valid group identifier is required.", nameof(id));
        return new UiDockAction(id.ToString(), order, UiActionPlacement.Rail(side), scope, isVisible, project, null, layout);
    }

    /// <summary>Gets the unique action id.</summary>
    public string Id { get; }
    /// <summary>Gets the order within the placement.</summary>
    public int Order { get; }
    /// <summary>Gets the rail or group that contains the action.</summary>
    public UiActionPlacement Target { get; }
    /// <summary>Gets the views or screen the action applies to.</summary>
    public UiActionScope Scope { get; }
    internal Func<TerminalContext, bool> IsVisible { get; }
    internal Func<TerminalContext, (UiActionAppearance Appearance, bool Enabled)?> Project { get; }
    internal Action<TerminalContext, bool>? OnPress { get; }
    internal UiActionGroupLayout? GroupLayout { get; }
}
