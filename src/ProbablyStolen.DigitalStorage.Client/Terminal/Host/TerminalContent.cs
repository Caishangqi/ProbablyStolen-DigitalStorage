using System;
using System.Linq;
using ProbablyStolen.DigitalStorage.Api.Client;
using ProbablyStolen.DigitalStorage.Api.Registries;
using ProbablyStolen.DigitalStorage.Client.Terminal.Widgets;

namespace ProbablyStolen.DigitalStorage.Client.Terminal.Host;

internal static class TerminalContent
{
    internal static void AddGroup(TerminalRegistry registry, Identifier id, TerminalActionGroupDefinition definition,
        Func<string, bool> ownerIsRunning, ButtonAppearance? fixedAppearance = null)
    {
        registry.AddActionGroup(new RegisteredActionGroup(id, (DockSide)definition.Side, ActionScope.From(definition.Scope),
            definition.Order, definition.Layout, context => ownerIsRunning(id.Namespace) && HasModule(context, definition.RequiredModuleId),
            context => fixedAppearance ?? Appearance(definition.Appearance(context.ActionContext))));
    }

    internal static void AddAction(TerminalRegistry registry, Identifier id, TerminalActionDefinition definition,
        Func<string, bool> ownerIsRunning)
    {
        registry.AddContentAction(new TerminalAction(id.ToString(), definition.Order, definition.Placement, ActionScope.From(definition.Scope),
            context => ownerIsRunning(id.Namespace) && HasModule(context, definition.RequiredModuleId) &&
                (definition.IsVisible?.Invoke(context.ActionContext) ?? true),
            context => Appearance(definition.Appearance(context.ActionContext)),
            context => definition.OnPress(context.ActionContext)));
    }

    private static bool HasModule(TerminalContext context, string? moduleId) =>
        moduleId == null || context.InstalledModules.Contains(moduleId, StringComparer.Ordinal);

    private static ButtonAppearance Appearance(TerminalActionAppearance appearance)
    {
        if (appearance == null) throw new InvalidOperationException("Missing terminal action appearance.");
        var icon = appearance.Icon switch
        {
            TerminalActionIcon.Functions => "button_functions",
            TerminalActionIcon.Settings => "button_display_settings",
            TerminalActionIcon.Add => "button_add",
            TerminalActionIcon.Edit => "button_edit",
            TerminalActionIcon.ToggleOff => "button_keep_open_off",
            TerminalActionIcon.ToggleOn => "button_keep_open_on",
            _ => "button_placeholder"
        };
        return ButtonAppearance.WithLiteralTooltip(icon, appearance.Tooltip);
    }
}
