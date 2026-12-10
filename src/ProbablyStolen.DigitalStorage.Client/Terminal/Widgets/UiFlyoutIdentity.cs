using ProbablyStolen.DigitalStorage.Api.Client;

namespace ProbablyStolen.DigitalStorage.Client.Terminal.Widgets;

/// <summary>Identifies one opening of a flyout, including successive openings of the same trigger.</summary>
public sealed class UiFlyoutIdentity
{
    internal UiFlyoutIdentity(TerminalRailSide side, string triggerId) => (Side, TriggerId) = (side, triggerId);

    /// <summary>Gets the side hosting the flyout trigger.</summary>
    public TerminalRailSide Side { get; }

    /// <summary>Gets the action or view chooser that opened the flyout.</summary>
    public string TriggerId { get; }
}
