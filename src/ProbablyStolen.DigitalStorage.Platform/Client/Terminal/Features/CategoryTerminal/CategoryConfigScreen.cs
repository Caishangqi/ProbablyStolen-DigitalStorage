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
    // The list keeps this height whatever it holds, so the page does not resize as categories come and go.
    private const int VisibleRows = 6;
    private readonly CategoryConfigEditor _editor;
    private UiListView<string, TerminalCategory>? _list;
    private UiText? _count;
    private UiButton? _add;
    private UiRegion? _status;
    private int _droppedRules;
    private readonly float? _returnScroll;

    internal CategoryConfigScreen(TerminalWindowHost window) : base(window)
    {
        var data = window.CurrentContext?.FeatureData ?? throw new InvalidOperationException("The window is not open.");
        _editor = new CategoryConfigEditor(new CategoryConfigStore(data, window.WriteDiagnostic));
    }

    private CategoryConfigScreen(CategoryConfigScreen previous) : base(previous.Window)
    {
        _editor = previous._editor;
        _returnScroll = previous._list?.ScrollOffset;
    }

    public override string ScreenId => CategoryTerminalFeature.ConfigScreenId;

    internal override bool FitsContentHeight => true;

    protected override bool BuildContent(UiComposition builder)
    {
        var text = Window.Text;
        var editable = _editor.IsEditable;
        _droppedRules = _editor.DroppedRules;
        MachinerySection.BeginPanel(builder, text.Get("category_config_title"), CategoryPageLayout.BodyWidth, string.Empty, out _count);
        if (!editable) TerminalControls.Wrap(builder.AddWarning(text.Get("category_config_unreadable")), CategoryPageLayout.BodyWidth);
        else if (_droppedRules > 0) TerminalControls.Wrap(builder.AddWarning(text.Get("category_config_rules_dropped")), CategoryPageLayout.BodyWidth);

        _list = new UiListView<string, TerminalCategory>(builder, CategoryPageLayout.BodyWidth, CategoryPageLayout.Gap, VisibleRows,
            (note, width) =>
            {
                RuleCardWidgets.FixWidth(note.Root, width);
                CategoryPageLayout.Muted(note);
            }, category => category.Id, parent => new Row(this, parent, editable));
        _list.EmptyNote!.SetText(text.Get("category_config_empty"));

        builder.BeginRow(CategoryPageLayout.Gap, TextAnchor.MiddleLeft);
        RuleCardWidgets.FixWidth(builder.CurrentContainer.gameObject, CategoryPageLayout.BodyWidth);
        builder.AddFlexibleSpace();
        _add = UiIconButton.AddIcon(builder, Window.ButtonIcons, ButtonIcons.Add, false, Add, RuleCardWidgets.ControlHeight);
        builder.End();
        builder.End();
        _status = UiRegion.Add(builder, this, "category_status",
            region => CategoryPageLayout.Status(region, Window.Text, _editor.MessageKey, "category_config_saved_immediately"));
        ShowCategories();
        return true;
    }

    private void ShowCategories()
    {
        var text = Window.Text;
        var config = _editor.Config;
        var categories = config?.Categories ?? Array.Empty<TerminalCategory>();
        _count?.SetText(text.Get("category_config_count", categories.Count, TerminalCategoryConfig.MaxCategories));
        _list?.SetItems(categories);
        if (_add == null) return;
        CategoryPageLayout.Enable(_add, config?.CanAdd == true);
        TerminalTooltipPresenter.SetButtonText(_add, text.Get(config?.CanAdd == false ? "category_config_limit" : "category_config_add_tip"));
    }

    internal override SubScreen CreateReturnPage() => new CategoryConfigScreen(this);

    internal override void FitPrepared()
    {
        if (_returnScroll is { } offset) _list?.ScrollBackTo(offset);
    }

    private void Add()
    {
        string? added = null;
        Edit(() => added = _editor.Add(number => Window.Text.Get(CategoryConfigEditor.DefaultNameKey, number)));
        if (added != null) _list?.ScrollTo(added);
    }

    private void Open(string id)
    {
        if (!((ITerminalViewHost)Window).IsCurrentSession() || _editor.Find(id) == null) return;
        Window.PushScreen(new CategoryEditScreen(Window, _editor, id));
    }

    private void Edit(Action edit)
    {
        if (!Window.IsTopScreen(this)) return;
        var editable = _editor.IsEditable;
        edit();
        Update("category_list", ShowCategories);
        _status?.Request();
        // The warning above the list belongs to the stored text.
        if (_editor.IsEditable != editable || _editor.DroppedRules != _droppedRules) RefreshContent();
    }

    /// <summary>The card of one category: color bar, name, rule count, edit and delete buttons.</summary>
    private sealed class Row : IUiListRow<TerminalCategory>
    {
        private readonly CategoryConfigScreen _page;
        private readonly Image _stripe;
        private readonly UiInput _name;
        private readonly UiText _count;
        private string? _id;

        internal Row(CategoryConfigScreen page, RectTransform parent, bool editable)
        {
            _page = page;
            var text = page.Window.Text;
            var icons = page.Window.ButtonIcons;
            var builder = new UiComposition(page.CustomWindow, parent);
            RuleCardWidgets.BeginCard(builder, CategoryPageLayout.Gap, 0f);
            Rect = builder.CurrentContainer;
            _stripe = CategoryStripe.Add(Rect.gameObject, Color.white, 1f, RuleCardWidgets.CardPadding);
            _name = builder.AddInput(text.Get("category_name_placeholder"), string.Empty,
                name => { if (_id is { } id) page.Edit(() => page._editor.Rename(id, name)); });
            InputEllipsis.Attach(_name);
            SearchInputs.AttachClear(_name, focus: true);
            CategoryPageLayout.Enable(_name, editable);
            _count = builder.AddLabel(string.Empty);
            RuleCardWidgets.FixWidth(_count.Root, CountWidth);
            CategoryPageLayout.Muted(_count);
            var edit = UiIconButton.AddIcon(builder, icons, "button_edit", false,
                () => { if (_id is { } id) page.Open(id); }, RuleCardWidgets.ControlHeight);
            CategoryPageLayout.Enable(edit, editable);
            TerminalTooltipPresenter.SetButtonText(edit, text.Get("category_edit_tip"));
            var delete = UiIconButton.AddIcon(builder, icons, "button_delete", false,
                () => { if (_id is { } id) page.Edit(() => page._editor.Remove(id)); }, RuleCardWidgets.ControlHeight);
            CategoryPageLayout.Enable(delete, editable);
            TerminalTooltipPresenter.SetButtonText(delete, text.Get("category_delete_tip"));
            builder.End();
        }

        public RectTransform Rect { get; }

        public void SetWidth(float width)
        {
            RuleCardWidgets.FixWidth(Rect.gameObject, width);
            var buttons = 2 * (RuleCardWidgets.ControlHeight + CategoryPageLayout.Gap);
            RuleCardWidgets.SetSize(_name, width - 2 * RuleCardWidgets.CardPadding - CountWidth - buttons - CategoryPageLayout.Gap,
                RuleCardWidgets.ControlHeight);
        }

        public void Bind(TerminalCategory category)
        {
            _id = category.Id;
            var color = CategoryStripe.ColorOf(category);
            _stripe.gameObject.SetActive(color != null);
            if (color is { } shown) _stripe.color = shown;
            if (!_name.Input.isFocused) _name.Input.SetTextWithoutNotify(category.Name ?? string.Empty);
            _count.SetText(_page.Window.Text.Get("category_rule_count", category.Rules.Count));
        }

        public void Unbind() => _id = null;
    }
}
