using System;
using ProbablyStolen.DigitalStorage.Client.Terminal.Features.CategoryTerminal;
using ProbablyStolen.DigitalStorage.Client.Tooltips;
using ProbablyStolen.DigitalStorage.Common.Domain.Terminal.Categories;
using ProbablyStolen.DigitalStorage.Platform.Client.Terminal.Widgets;
using UnityEngine;
using UnityEngine.UI;

namespace ProbablyStolen.DigitalStorage.Platform.Client.Terminal.Features.CategoryTerminal;

/// <summary>
/// Lists the player's categories: the color bar, a name field (saved when the field is left), the rule count, and
/// buttons to edit or delete each one, with a button that adds a category with a default name and color to the list.
/// Every change is saved at once.
/// </summary>
internal sealed class CategoryConfigScreen : SubScreen
{
    private const float CountWidth = 72f;
    private readonly CategoryConfigEditor _editor;
    private ScrollRect? _scroll;

    internal CategoryConfigScreen(TerminalWindowHost window) : base(window)
    {
        var data = window.CurrentContext?.FeatureData ?? throw new InvalidOperationException("The window is not open.");
        _editor = new CategoryConfigEditor(new CategoryConfigStore(data, window.WriteDiagnostic));
    }

    public override string ScreenId => CategoryTerminalFeature.ConfigScreenId;

    internal override bool FitsContent => true;

    protected override bool BuildContent(CustomUIBuilder builder)
    {
        var text = Window.Text;
        var config = _editor.Config;
        var editable = _editor.IsEditable;
        var categories = config?.Categories ?? Array.Empty<TerminalCategory>();
        CategoryPageLayout.BeginBox(builder, text.Get("category_config_title"),
            text.Get("category_config_count", categories.Count, TerminalCategoryConfig.MaxCategories));
        if (!editable) builder.AddWarning(text.Get("category_config_unreadable"));
        else if (_editor.DroppedRules > 0) builder.AddWarning(text.Get("category_config_rules_dropped"));

        var width = CategoryPageLayout.BeginList(builder, categories.Count, out _scroll);
        foreach (var category in categories) BuildRow(builder, category, width, editable);
        if (categories.Count == 0)
        {
            builder.AddLabel(text.Get("category_config_empty"));
            RuleCardWidgets.FixWidth(builder.Last.root, width);
            CategoryPageLayout.Muted(builder.Last);
        }

        builder.End();
        builder.End();

        builder.BeginRow(CategoryPageLayout.Gap, TextAnchor.MiddleLeft);
        RuleCardWidgets.FixWidth(builder.CurrentContainer.gameObject, CategoryPageLayout.BodyWidth);
        builder.AddFlexibleSpace();
        var add = TerminalButtonView.AddIcon(builder, Window.ButtonIcons, ButtonIcons.Add, false, Add, RuleCardWidgets.ControlHeight);
        CategoryPageLayout.Enable(add, editable && config!.CanAdd);
        TerminalTooltipPresenter.SetButtonText(add, text.Get(editable && !config!.CanAdd ? "category_config_limit" : "category_config_add_tip"));
        builder.End();
        builder.End();
        CategoryPageLayout.Status(builder, text, _editor.MessageKey, "category_config_saved_immediately");
        return true;
    }

    /// <summary>Shows the categories as the pages above left them.</summary>
    internal override void OnRevealed() => Edit(() => true);

    private void BuildRow(CustomUIBuilder builder, TerminalCategory category, float width, bool editable)
    {
        var text = Window.Text;
        var id = category.Id;
        RuleCardWidgets.BeginCard(builder, CategoryPageLayout.Gap, width);
        if (CategoryStripe.ColorOf(category) is { } color)
            CategoryStripe.Add(builder.CurrentContainer.gameObject, color, 1f, RuleCardWidgets.CardPadding);
        var buttons = 2 * (RuleCardWidgets.ControlHeight + CategoryPageLayout.Gap);
        builder.AddInput(text.Get("category_name_placeholder"), category.Name ?? string.Empty,
            name => Edit(() => _editor.Rename(id, name)));
        RuleCardWidgets.SetSize(builder.Last, width - 2 * RuleCardWidgets.CardPadding - CountWidth - buttons - CategoryPageLayout.Gap,
            RuleCardWidgets.ControlHeight);
        InputEllipsis.Attach(builder.Last);
        SearchInputs.AttachClear(builder.Last, focus: true);
        CategoryPageLayout.Enable(builder.Last, editable);
        builder.AddLabel(text.Get("category_rule_count", category.Rules.Count));
        RuleCardWidgets.FixWidth(builder.Last.root, CountWidth);
        CategoryPageLayout.Muted(builder.Last);
        var edit = TerminalButtonView.AddIcon(builder, Window.ButtonIcons, "button_edit", false, () => Open(id),
            RuleCardWidgets.ControlHeight);
        CategoryPageLayout.Enable(edit, editable);
        TerminalTooltipPresenter.SetButtonText(edit, text.Get("category_edit_tip"));
        var delete = TerminalButtonView.AddIcon(builder, Window.ButtonIcons, "button_delete", false,
            () => Edit(() => _editor.Remove(id)), RuleCardWidgets.ControlHeight);
        CategoryPageLayout.Enable(delete, editable);
        TerminalTooltipPresenter.SetButtonText(delete, text.Get("category_delete_tip"));
        builder.End();
    }

    private void Add() =>
        Edit(() => _editor.Add(number => Window.Text.Get(CategoryConfigEditor.DefaultNameKey, number)) != null);

    private void Open(string id)
    {
        if (!((ITerminalViewHost)Window).IsCurrentSession() || _editor.Find(id) == null) return;
        Window.PushScreen(new CategoryEditScreen(Window, _editor, id));
    }

    private void Edit(Func<bool> edit)
    {
        var offset = CategoryPageLayout.Offset(_scroll);
        edit();
        RefreshContent();
        Window.FitSubScreenContent(this);
        CategoryPageLayout.RestoreScroll(_scroll, offset);
    }
}
