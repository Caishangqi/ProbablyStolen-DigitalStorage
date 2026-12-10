using System;
using ProbablyStolen.DigitalStorage.Api.Registries;

namespace ProbablyStolen.DigitalStorage.Api.Client;

/// <summary>A named group whose rail button opens its visible member actions.</summary>
public sealed class UiActionGroupDefinition
{
    /// <summary>The built-in group on the storage view, available as a placement target.</summary>
    public static readonly Identifier MoreFunctionsId = Identifier.Parse("digital_storage:more_functions");

    /// <summary>Creates a terminal action group.</summary>
    /// <param name="side">The group's rail.</param>
    /// <param name="scope">The group's view or subpage scope.</param>
    /// <param name="order">The group's sort order alongside actions within the same rail scope. Equal orders sort by id.</param>
    /// <param name="getState">Supplies the group trigger state. A hidden or disabled group blocks presses on its members.</param>
    /// <param name="requiredModuleId">Optional exact native item identifier of a module required in the current terminal.</param>
    /// <param name="layout">The preferred layout and opening direction of the group panel.</param>
    public UiActionGroupDefinition(TerminalRailSide side, UiActionScope scope, int order,
        Func<UiActionContext, UiActionState> getState, string? requiredModuleId = null,
        UiActionGroupLayout layout = UiActionGroupLayout.Default)
    {
        if (side is not (TerminalRailSide.Left or TerminalRailSide.Right)) throw new ArgumentOutOfRangeException(nameof(side));
        if (layout is not (UiActionGroupLayout.Default or UiActionGroupLayout.OutwardVerticalFirst or
            UiActionGroupLayout.InwardHorizontalFirst)) throw new ArgumentOutOfRangeException(nameof(layout));
        Side = side;
        Layout = layout;
        Scope = scope ?? throw new ArgumentNullException(nameof(scope));
        Order = order;
        GetState = getState ?? throw new ArgumentNullException(nameof(getState));
        RequiredModuleId = requiredModuleId == null || !string.IsNullOrWhiteSpace(requiredModuleId) ? requiredModuleId
            : throw new ArgumentException("A required module must have an item identifier.", nameof(requiredModuleId));
    }

    /// <summary>Gets the group's rail.</summary>
    public TerminalRailSide Side { get; }

    /// <summary>Gets the preferred layout and opening direction of the group panel.</summary>
    public UiActionGroupLayout Layout { get; }

    /// <summary>Gets the group's view or subpage scope.</summary>
    public UiActionScope Scope { get; }

    /// <summary>Gets the group's rail order.</summary>
    public int Order { get; }

    /// <summary>Gets the group trigger state projection callback.</summary>
    public Func<UiActionContext, UiActionState> GetState { get; }

    /// <summary>Gets the optional module item identifier.</summary>
    public string? RequiredModuleId { get; }
}
