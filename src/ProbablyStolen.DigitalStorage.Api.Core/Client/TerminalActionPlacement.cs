using System;
using ProbablyStolen.DigitalStorage.Api.Registries;

namespace ProbablyStolen.DigitalStorage.Api.Client;

/// <summary>Places an action directly on a rail or in a registered group.</summary>
public sealed class TerminalActionPlacement
{
    private TerminalActionPlacement(TerminalRailSide? side, Identifier? groupId) => (Side, GroupId) = (side, groupId);

    /// <summary>Gets the side for a direct rail action.</summary>
    public TerminalRailSide? Side { get; }

    /// <summary>Gets the group id for a member. The member inherits the group's side.</summary>
    public Identifier? GroupId { get; }

    /// <summary>Places an action on a rail.</summary>
    public static TerminalActionPlacement Rail(TerminalRailSide side)
    {
        if (side is not (TerminalRailSide.Left or TerminalRailSide.Right)) throw new ArgumentOutOfRangeException(nameof(side));
        return new TerminalActionPlacement(side, null);
    }

    /// <summary>Places an action in a named group, including one owned by another mod.</summary>
    public static TerminalActionPlacement Group(Identifier groupId)
    {
        if (!groupId.IsValid) throw new ArgumentException("A valid group identifier is required.", nameof(groupId));
        return new TerminalActionPlacement(null, groupId);
    }
}
