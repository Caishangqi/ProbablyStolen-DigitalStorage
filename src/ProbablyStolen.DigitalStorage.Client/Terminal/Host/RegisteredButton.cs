using System;
using ProbablyStolen.DigitalStorage.Api.Client;
using ProbablyStolen.DigitalStorage.Client.Terminal.Widgets;

namespace ProbablyStolen.DigitalStorage.Client.Terminal.Host;

/// <summary>A button in the registry with where and when it shows.</summary>
public sealed class RegisteredButton
{
    internal RegisteredButton(TerminalButton button, int order, TerminalActionPlacement target, ActionScope scope,
        Func<TerminalContext, bool> isVisible, bool isPicker)
    {
        Button = button;
        Order = order;
        Target = target;
        Scope = scope;
        IsVisible = isVisible;
        IsPicker = isPicker;
    }

    /// <summary>Gets the button.</summary>
    public TerminalButton Button { get; }

    /// <summary>Gets the sort order within its group; ties sort by id.</summary>
    public int Order { get; }

    /// <summary>Gets the side of a rail or legacy picker button.</summary>
    public DockSide? Side => (DockSide?)Target.Side;

    /// <summary>Gets the rail or group that contains the button.</summary>
    public TerminalActionPlacement Target { get; }

    /// <summary>Gets the legacy rail or picker placement. Named group members use <see cref="Target"/>.</summary>
    public ActionPlacement? Placement => Side == null ? null : IsPicker ? ActionPlacement.Picker : ActionPlacement.Rail;

    internal bool IsPicker { get; }

    /// <summary>Gets the views or sub-screen it applies to.</summary>
    public ActionScope Scope { get; }

    /// <summary>Gets whether it shows in a context.</summary>
    public Func<TerminalContext, bool> IsVisible { get; }
}
