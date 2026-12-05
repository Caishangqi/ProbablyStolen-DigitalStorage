using System;
using ProbablyStolen.DigitalStorage.Api.Client;
using ProbablyStolen.DigitalStorage.Client.Terminal.Widgets;

namespace ProbablyStolen.DigitalStorage.Client.Terminal.Host;

/// <summary>A button in the registry with where and when it shows.</summary>
public sealed class RegisteredButton
{
    internal RegisteredButton(TerminalButton button, int order, TerminalActionPlacement target, TerminalActionScope scope,
        Func<TerminalContext, bool> isVisible)
    {
        Button = button;
        Order = order;
        Target = target;
        Scope = scope;
        IsVisible = isVisible;
    }

    /// <summary>Gets the button.</summary>
    public TerminalButton Button { get; }

    /// <summary>Gets the sort order within its group; ties sort by id.</summary>
    public int Order { get; }

    /// <summary>Gets the side of a rail button; null for a group member.</summary>
    public TerminalRailSide? Side => Target.Side;

    /// <summary>Gets the rail or group that contains the button.</summary>
    public TerminalActionPlacement Target { get; }

    /// <summary>Gets the views or sub-screen it applies to.</summary>
    public TerminalActionScope Scope { get; }

    /// <summary>Gets whether it shows in a context.</summary>
    public Func<TerminalContext, bool> IsVisible { get; }
}
