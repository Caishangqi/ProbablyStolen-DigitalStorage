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
    private readonly float? _returnScroll;

    internal CategoryConfigScreen(TerminalWindowHost window) : base(window)
    {
        var data = window.CurrentContext?.FeatureData ?? throw new InvalidOperationException("The window is not open.");
        _editor = new CategoryConfigEditor(new CategoryConfigStore(data, window.WriteDiagnostic));
    }

    private CategoryConfigScreen(CategoryConfigScreen previous) : base(previous.Window)
    {
        _editor = previous._editor;
        _returnScroll = ListScroll.Offset(previous._scroll);
    }

    public override string ScreenId => CategoryTerminalFeature.ConfigScreenId;

    internal override bool FitsContentHeight => true;

    protected override bool BuildContent(UiComposition builder)
    {
        var text = Window.Text;
        var config = _editor.Config;
        var editable = _editor.IsEditable;
        var categories = config?.Categories ?? Array.Empty<TerminalCategory>();
        CategoryPageLayout.BeginBox(builder, text.Get("category_config_title"),
            text.Get("category_config_count", categories.Count, TerminalCategoryConfig.MaxCategories));
        if (!editable) TerminalControls.Wrap(builder.AddWarning(text.Get("category_config_unreadable")), CategoryPageLayout.BodyWidth);
        else if (_editor.DroppedRules > 0) TerminalControls.Wrap(builder.AddWarning(text.Get("category_config_rules_dropped")), CategoryPageLayout.BodyWidth);

        var width = CategoryPageLayout.BeginList(builder, categories.Count, out _scroll);
        foreach (var category in categories) BuildRow(builder, category, width, editable);
        if (categories.Count == 0)
        {
            var emptyLabel = builder.AddLabel(text.Get("category_config_empty"));
            RuleCardWidgets.FixWidth(emptyLabel.Root, width);
            CategoryPageLayout.Muted(emptyLabel);
        }

        builder.End();
        builder.End();

        builder.BeginRow(CategoryPageLayout.Gap, TextAnchor.MiddleLeft);
        RuleCardWidgets.FixWidth(builder.CurrentContainer.gameObject, CategoryPageLayout.BodyWidth);
        builder.AddFlexibleSpace();
        var add = UiIconButton.AddIcon(builder, Window.ButtonIcons, ButtonIcons.Add, false, Add, RuleCardWidgets.ControlHeight);
        CategoryPageLayout.Enable(add, editable && config!.CanAdd);
        TerminalTooltipPresenter.SetButtonText(add, text.Get(editable && !config!.CanAdd ? "category_config_limit" : "category_config_add_tip"));
        builder.End();
        builder.End();
        CategoryPageLayout.Status(builder, text, _editor.MessageKey, "category_config_saved_immediately");
        return true;
    }

    internal override SubScreen CreateReturnPage() => new CategoryConfigScreen(this);

    internal override void FitPrepared()
    {
        if (_returnScroll is { } offset) ListScroll.Restore(_scroll, offset);
    }

    private void BuildRow(UiComposition builder, TerminalCategory category, float width, bool editable)
    {
        var text = Window.Text;
        var id = category.Id;
        RuleCardWidgets.BeginCard(builder, CategoryPageLayout.Gap, width);
        if (CategoryStripe.ColorOf(category) is { } color)
            CategoryStripe.Add(builder.CurrentContainer.gameObject, color, 1f, RuleCardWidgets.CardPadding);
        var buttons = 2 * (RuleCardWidgets.ControlHeight + CategoryPageLayout.Gap);
        var nameInput = builder.AddInput(text.Get("category_name_placeholder"), category.Name ?? string.Empty,
            name => Edit(() => _editor.Rename(id, name)));
        RuleCardWidgets.SetSize(nameInput, width - 2 * RuleCardWidgets.CardPadding - CountWidth - buttons - CategoryPageLayout.Gap,
            RuleCardWidgets.ControlHeight);
        InputEllipsis.Attach(nameInput);
        SearchInputs.AttachClear(nameInput, focus: true);
        CategoryPageLayout.Enable(nameInput, editable);
        var countLabel = builder.AddLabel(text.Get("category_rule_count", category.Rules.Count));
        RuleCardWidgets.FixWidth(countLabel.Root, CountWidth);
        CategoryPageLayout.Muted(countLabel);
        var edit = UiIconButton.AddIcon(builder, Window.ButtonIcons, "button_edit", false, () => Open(id),
            RuleCardWidgets.ControlHeight);
        CategoryPageLayout.Enable(edit, editable);
        TerminalTooltipPresenter.SetButtonText(edit, text.Get("category_edit_tip"));
        var delete = UiIconButton.AddIcon(builder, Window.ButtonIcons, "button_delete", false,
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
        if (!Window.IsTopScreen(this)) return;
        edit();
        RefreshContent();
    }
}
