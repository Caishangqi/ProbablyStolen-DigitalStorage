using System;
using System.Linq;
using ProbablyStolen.DigitalStorage.Api.Client.Tooltips;
using ProbablyStolen.DigitalStorage.Client.Terminal.Features.CategoryTerminal;
using ProbablyStolen.DigitalStorage.Client.Terminal.Presentation;
using ProbablyStolen.DigitalStorage.Common.Domain.Terminal.Categories;
using ProbablyStolen.DigitalStorage.Platform.Client.Bus;
using ProbablyStolen.DigitalStorage.Platform.Client.Rules;
using ProbablyStolen.DigitalStorage.Platform.Localization;
using UnityEngine;

namespace ProbablyStolen.DigitalStorage.Platform.Client.Terminal.Features.CategoryTerminal;

/// <summary>The hover tooltip of a category row, in the lore style and border of the storage slots' hint panel.</summary>
internal sealed class CategoryColumnTooltip : IDisposable
{
    private readonly ModText _text;
    private readonly RuleText _rules;
    private readonly TooltipStyle _style;
    private ITooltip? _tooltip;
    private TerminalCategory? _shown;

    internal CategoryColumnTooltip(ModText text, int? borderRgb)
    {
        _text = text;
        _rules = new RuleText(text);
        _style = borderRgb.HasValue ? new TooltipStyle(TooltipStyleKind.Rgb, borderRgb, null, null) : TooltipStyle.Native;
    }

    /// <summary>Shows a category's tooltip at the pointer; the text is built again only when the category changes.</summary>
    internal void Show(TerminalCategory category, string displayName)
    {
        _tooltip ??= TerminalTooltipPresenter.Service?.CreateTooltip(this);
        if (_tooltip == null) return;
        if (!ReferenceEquals(category, _shown))
        {
            var panel = _tooltip.AddPanel(TooltipPanelDefinition.HintId, 0);
            panel.SetRichText(Render(category, displayName));
            panel.SetStyle(_style);
            _shown = category;
        }

        _tooltip.Show(Input.mousePosition);
    }

    internal void Hide()
    {
        _tooltip?.Hide();
        _shown = null;
    }

    public void Dispose()
    {
        _tooltip?.Dispose();
        _tooltip = null;
        _shown = null;
    }

    private RichTextBuilder Render(TerminalCategory category, string displayName)
    {
        var rules = category.Kind == TerminalCategoryKind.Custom && category.IsAvailable
            ? category.Rules.Select(_rules.Summary).ToArray()
            : Array.Empty<string>();
        return PanelTextRenderer.Lore(_text, CategoryTooltip.Build(category, displayName, rules));
    }
}
