using System;
using ProbablyStolen.DigitalStorage.Api.Client;
using ProbablyStolen.DigitalStorage.Api.Registries;
using ProbablyStolen.DigitalStorage.Client.Terminal.Widgets;

namespace ProbablyStolen.DigitalStorage.Client.Terminal.Host;

internal sealed class RegisteredActionGroup
{
    internal RegisteredActionGroup(Identifier id, TerminalRailSide side, TerminalActionScope scope, int order,
        TerminalActionGroupLayout layout, Func<TerminalContext, bool> isVisible, Func<TerminalContext, ButtonAppearance> appearance)
    {
        if (!id.IsValid) throw new ArgumentException("A valid group identifier is required.", nameof(id));
        Id = id;
        Side = side;
        Scope = scope;
        Order = order;
        Layout = layout;
        IsVisible = isVisible;
        Appearance = appearance;
    }

    internal Identifier Id { get; }
    internal TerminalRailSide Side { get; }
    internal TerminalActionScope Scope { get; }
    internal int Order { get; }
    internal TerminalActionGroupLayout Layout { get; }
    internal Func<TerminalContext, bool> IsVisible { get; }
    internal Func<TerminalContext, ButtonAppearance> Appearance { get; }
}
