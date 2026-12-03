using System;

namespace ProbablyStolen.DigitalStorage.Api.Client;

/// <summary>An action registered under a namespaced id by a content owner.</summary>
public sealed class TerminalActionDefinition
{
    /// <summary>Creates a terminal action.</summary>
    /// <param name="placement">The action's rail or group.</param>
    /// <param name="scope">The action's view or subpage scope, intersected with its group's scope if applicable.</param>
    /// <param name="order">The sort order within the scope on a rail, or within a group. Equal orders sort by id.</param>
    /// <param name="appearance">Supplies the current icon and display-ready tooltip. Evaluated again after a press.</param>
    /// <param name="onPress">Called on the main thread while the action is still eligible.</param>
    /// <param name="isVisible">Additional visibility predicate, evaluated during drawing and before a press.</param>
    /// <param name="requiredModuleId">Optional exact native item identifier of a module required in the current terminal.</param>
    public TerminalActionDefinition(TerminalActionPlacement placement, TerminalActionScope scope, int order,
        Func<TerminalActionContext, TerminalActionAppearance> appearance, Action<TerminalActionContext> onPress,
        Func<TerminalActionContext, bool>? isVisible = null, string? requiredModuleId = null)
    {
        Placement = placement ?? throw new ArgumentNullException(nameof(placement));
        Scope = scope ?? throw new ArgumentNullException(nameof(scope));
        Order = order;
        Appearance = appearance ?? throw new ArgumentNullException(nameof(appearance));
        OnPress = onPress ?? throw new ArgumentNullException(nameof(onPress));
        IsVisible = isVisible;
        RequiredModuleId = requiredModuleId == null || !string.IsNullOrWhiteSpace(requiredModuleId) ? requiredModuleId
            : throw new ArgumentException("A required module must have an item identifier.", nameof(requiredModuleId));
    }

    /// <summary>Gets the rail or group.</summary>
    public TerminalActionPlacement Placement { get; }

    /// <summary>Gets the view or subpage scope.</summary>
    public TerminalActionScope Scope { get; }

    /// <summary>Gets the sort order.</summary>
    public int Order { get; }

    /// <summary>Gets the appearance callback.</summary>
    public Func<TerminalActionContext, TerminalActionAppearance> Appearance { get; }

    /// <summary>Gets the action callback.</summary>
    public Action<TerminalActionContext> OnPress { get; }

    /// <summary>Gets the optional additional visibility callback.</summary>
    public Func<TerminalActionContext, bool>? IsVisible { get; }

    /// <summary>Gets the optional module item identifier.</summary>
    public string? RequiredModuleId { get; }
}
