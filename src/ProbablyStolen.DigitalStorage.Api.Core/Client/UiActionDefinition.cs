using System;

namespace ProbablyStolen.DigitalStorage.Api.Client;

/// <summary>An action registered under a namespaced id by a content owner.</summary>
public sealed class UiActionDefinition
{
    /// <summary>Creates a terminal action.</summary>
    /// <param name="placement">The action's rail or group.</param>
    /// <param name="scope">The action's view or subpage scope, intersected with its group's scope if applicable.</param>
    /// <param name="order">The sort order within the scope on a rail, or within a group. Equal orders sort by id.</param>
    /// <param name="getState">Supplies visibility, enabled state, icon and display-ready tooltip. Re-evaluated before a press.</param>
    /// <param name="onPress">Called on the main thread while the action is still eligible.</param>
    /// <param name="requiredModuleId">Optional exact native item identifier of a module required in the current terminal.</param>
    public UiActionDefinition(UiActionPlacement placement, UiActionScope scope, int order,
        Func<UiActionContext, UiActionState> getState, Action<UiActionContext> onPress,
        string? requiredModuleId = null)
    {
        Placement = placement ?? throw new ArgumentNullException(nameof(placement));
        Scope = scope ?? throw new ArgumentNullException(nameof(scope));
        Order = order;
        GetState = getState ?? throw new ArgumentNullException(nameof(getState));
        OnPress = onPress ?? throw new ArgumentNullException(nameof(onPress));
        RequiredModuleId = requiredModuleId == null || !string.IsNullOrWhiteSpace(requiredModuleId) ? requiredModuleId
            : throw new ArgumentException("A required module must have an item identifier.", nameof(requiredModuleId));
    }

    /// <summary>Gets the rail or group.</summary>
    public UiActionPlacement Placement { get; }

    /// <summary>Gets the view or subpage scope.</summary>
    public UiActionScope Scope { get; }

    /// <summary>Gets the sort order.</summary>
    public int Order { get; }

    /// <summary>Gets the state projection callback.</summary>
    public Func<UiActionContext, UiActionState> GetState { get; }

    /// <summary>Gets the action callback.</summary>
    public Action<UiActionContext> OnPress { get; }

    /// <summary>Gets the optional module item identifier.</summary>
    public string? RequiredModuleId { get; }
}
