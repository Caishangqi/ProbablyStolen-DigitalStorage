using System;
using System.Linq;
using ProbablyStolen.DigitalStorage.Api.Client;
using ProbablyStolen.DigitalStorage.Api.Registries;
using ProbablyStolen.DigitalStorage.Client.Terminal.Widgets;

namespace ProbablyStolen.DigitalStorage.Client.Terminal.Host;

internal static class UiActionProjection
{
    internal static void AddGroup(TerminalRegistry registry, Identifier id, UiActionGroupDefinition definition,
        Func<string, bool> ownerIsRunning, UiActionAppearance? fixedAppearance = null)
    {
        registry.AddAction(UiDockAction.Group(id, definition.Side, definition.Scope,
            definition.Order, definition.Layout, context => ownerIsRunning(id.Namespace) && HasModule(context, definition.RequiredModuleId),
            context => Project(definition.GetState(context.ActionContext), fixedAppearance)));
    }

    internal static void AddAction(TerminalRegistry registry, Identifier id, UiActionDefinition definition,
        Func<string, bool> ownerIsRunning)
    {
        registry.AddContentAction(new UiDockAction(id.ToString(), definition.Order, definition.Placement, definition.Scope,
            context => ownerIsRunning(id.Namespace) && HasModule(context, definition.RequiredModuleId),
            context => Project(definition.GetState(context.ActionContext)),
            (context, _) => definition.OnPress(context.ActionContext)));
    }

    private static bool HasModule(TerminalContext context, string? moduleId) =>
        moduleId == null || context.InstalledModules.Contains(moduleId, StringComparer.Ordinal);

    private static (UiActionAppearance Appearance, bool Enabled)? Project(UiActionState state, UiActionAppearance? fixedAppearance = null)
    {
        if (state == null) throw new InvalidOperationException("Missing UI action state.");
        if (!state.Visible) return null;
        if (fixedAppearance != null) return (fixedAppearance, state.Enabled);
        var icon = state.Icon switch
        {
            UiActionIcon.Functions => "button_functions",
            UiActionIcon.Settings => "button_display_settings",
            UiActionIcon.Add => "button_add",
            UiActionIcon.Edit => "button_edit",
            UiActionIcon.ToggleOff => "button_keep_open_off",
            UiActionIcon.ToggleOn => "button_keep_open_on",
            _ => "button_placeholder"
        };
        return (UiActionAppearance.WithLiteralTooltip(icon, state.Tooltip), state.Enabled);
    }
}
