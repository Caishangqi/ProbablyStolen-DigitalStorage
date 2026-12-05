using System;
using System.Collections.Generic;
using ProbablyStolen.DigitalStorage.Client.Machines.Bus;
using ProbablyStolen.DigitalStorage.Common.Domain.Terminal.Categories;

namespace ProbablyStolen.DigitalStorage.Client.Terminal.Features.CategoryTerminal;

/// <summary>
/// The hover tooltip of a category row in the order of native lore: name, details, warnings, then the controls under
/// their heading.
/// </summary>
public static class CategoryTooltip
{
    /// <summary>The line holding the category's name.</summary>
    public const string NameKey = "category_tooltip_name";

    /// <summary>The kind line of a built-in category.</summary>
    public const string BuiltInKey = "category_tooltip_builtin";

    /// <summary>The kind line of a custom category.</summary>
    public const string CustomKey = "category_tooltip_custom";

    /// <summary>A line holding one rule of a custom category in words.</summary>
    public const string RuleKey = "category_tooltip_rule";

    /// <summary>The warning of a custom category without rules.</summary>
    public const string NoRulesKey = "category_tooltip_no_rules";

    /// <summary>The warning of a category whose rules cannot be read.</summary>
    public const string UnavailableKey = "category_tooltip_unavailable";

    /// <summary>The heading above the control hints.</summary>
    public const string ControlsKey = "terminal_hint_title";

    /// <summary>The control hints, one per line.</summary>
    public static readonly IReadOnlyList<string> HintKeys = new[]
    {
        "category_hint_left", "category_hint_right", "category_hint_drag", "category_hint_right_drag",
        "category_hint_double_right"
    };

    /// <summary>Builds the lines of one category.</summary>
    /// <param name="category">The category.</param>
    /// <param name="displayName">The shown name: the native type name or the player's name.</param>
    /// <param name="ruleSummaries">The rules of a custom category in words; empty when it has none or cannot be read.</param>
    public static IReadOnlyList<PanelText> Build(TerminalCategory category, string displayName,
        IReadOnlyList<string> ruleSummaries)
    {
        if (category == null) throw new ArgumentNullException(nameof(category));
        if (ruleSummaries == null) throw new ArgumentNullException(nameof(ruleSummaries));
        var lines = new List<PanelText>
        {
            new(PanelTone.Title, NameKey, displayName ?? string.Empty),
            new(category.Kind == TerminalCategoryKind.BuiltIn ? BuiltInKey : CustomKey)
        };
        if (!category.IsAvailable) lines.Add(new PanelText(PanelTone.Warning, UnavailableKey));
        else if (category.Kind == TerminalCategoryKind.Custom)
        {
            foreach (var rule in ruleSummaries) lines.Add(new PanelText(RuleKey, rule).Indent());
            if (ruleSummaries.Count == 0) lines.Add(new PanelText(PanelTone.Warning, NoRulesKey));
        }

        lines.Add(new PanelText(PanelTone.Muted, ControlsKey));
        foreach (var key in HintKeys) lines.Add(new PanelText(PanelTone.Hint, key));
        return lines;
    }
}
