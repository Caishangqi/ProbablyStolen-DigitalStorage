using System;
using System.Collections.Generic;
using System.Linq;
using ProbablyStolen.DigitalStorage.Api.Stacks;
using ProbablyStolen.DigitalStorage.Client.Terminal.Features.CategoryTerminal;
using ProbablyStolen.DigitalStorage.Client.Terminal.Presentation;
using ProbablyStolen.DigitalStorage.Client.Workbench;
using ProbablyStolen.DigitalStorage.Client.Interaction.Drag;
using ProbablyStolen.DigitalStorage.Common.Domain.Items;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage.Partition;
using ProbablyStolen.DigitalStorage.Common.Domain.Terminal.Categories;
using ProbablyStolen.DigitalStorage.Common.Domain.Terminal.Stacking;
using ProbablyStolen.DigitalStorage.Platform.Client.Drag;
using ProbablyStolen.DigitalStorage.Platform.Client.Rules;
using ProbablyStolen.DigitalStorage.Platform.Client.Terminal.Widgets;
using ProbablyStolen.DigitalStorage.Platform.Storage;
using UnityEngine;
using UnityEngine.UI;

namespace ProbablyStolen.DigitalStorage.Platform.Client.Terminal.Features.CategoryTerminal;

/// <summary>
/// One category on one page: its name and color, then the conditions of one rule card, edited in place. An item belongs
/// to the category when any card matches, so further cards are alternatives: tabs switch between them once there are
/// two. A card is saved whenever it is valid; a new card joins the category the first time it becomes valid, and one
/// left invalid is not kept. An item dropped on the page becomes the sample: its details can be copied as conditions
/// and its attributes shown. Items come from native containers such as the backpack, or from another open terminal,
/// since this page covers its own terminal's grid; either way the item stays where it was. The sample lasts while the
/// page is open and is not saved, as a detailed item identity could outgrow the categories' stored text.
/// </summary>
internal sealed class CategoryEditScreen : SubScreen, IRuleDetailHost, ITerminalSampleSink
{
    private const float FieldLabelWidth = 64f;
    private const float ColorInputWidth = 76f;
    private const float TabWidth = 72f;
    private const string SampleHintKey = "category_rule_sample_hint";
    private readonly CategoryConfigEditor _editor;
    private readonly string _categoryId;
    private readonly RuleDetailPanel _panel;
    private readonly ItemPictureCapture _pictures;
    private RuleDraft? _rule;
    private PartitionRule? _stored;
    private bool _new;
    private PopupDropdown? _dropdown;
    private SampleDropHandler? _drops;
    private ItemKey? _sampleKey;
    private ItemAttributeSet? _sample;
    private ItemPicture? _picture;
    private string? _noticeKey;
    private bool _rendering;
    private bool _covered;
    private IDisposable? _sinkRegistration;
    private bool _sinkHovering;
    private GameItem? _hoverItem;
    private bool _hoverAccepted;
    private float? _returnScroll;

    internal CategoryEditScreen(TerminalWindowHost window, CategoryConfigEditor editor, string categoryId) : base(window)
    {
        _editor = editor ?? throw new ArgumentNullException(nameof(editor));
        _categoryId = categoryId ?? throw new ArgumentNullException(nameof(categoryId));
        // Pictures come only from items dropped on the page, never from stored entries.
        _pictures = new ItemPictureCapture(new PictureSourceChain<GameItem>(_ => null), window.WriteWarning, "category_rule");
        _panel = new RuleDetailPanel(new RuleText(window.Text), window.ButtonIcons, _pictures, this);
    }

    public override string ScreenId => CategoryTerminalFeature.EditScreenId;

    internal override float MinimumContentWidth => 468f;
    internal override bool FitsContentHeight => true;

    protected override bool BuildContent(UiComposition builder)
    {
        var category = _editor.Find(_categoryId);
        if (category == null) return false;
        var text = Window.Text;
        var editable = _editor.IsEditable;
        if (!SelectCard(category)) return false;
        _rendering = true;
        try
        {
            _dropdown = new PopupDropdown(Window.CustomWindow, text,
                (label, query) => label.IndexOf(query, StringComparison.CurrentCultureIgnoreCase) >= 0);
            CategoryPageLayout.BeginBox(builder, TooltipLiteral(category.Name ?? _categoryId),
                text.Get("category_rule_count", category.Rules.Count));
            BuildName(builder, category, editable);
            BuildColor(builder, category, editable);
            builder.End();
            CategoryPageLayout.BeginBox(builder, text.Get("category_cards_title"));
            BuildCards(builder, category, editable);
            _panel.Build(builder, _rule!, _sample, _sampleKey, _picture, CategoryPageLayout.BodyWidth, StoredKeys);
            WatchDrags();
            builder.End();
            CategoryPageLayout.Status(builder, text, _noticeKey ?? _editor.MessageKey, SampleHintKey);
        }
        finally
        {
            _rendering = false;
        }

        _drops = builder.CurrentContainer.gameObject.AddComponent<SampleDropHandler>();
        _drops.Initialize(Window.CustomWindow, Window.InputShield, OnSample, SampleTargetAt, report: Window.WriteWarning,
            activePage: () => Window.IsTopScreen(this));
        return true;
    }

    /// <summary>Takes items dragged out of another terminal while this page is shown and over its window.</summary>
    public bool Accepts(PointerPoint point) => SampleTargetAt(new Vector2(point.X, point.Y)) != null &&
        SampleDropHandler.IsPointerOverWindow(Window.CustomWindow, Window.InputShield, new Vector2(point.X, point.Y));

    public void Hover(PointerPoint point, IReadOnlyList<ItemKey> samples)
    {
        _sinkHovering = true;
        UiItemGrid.SetDropHighlight(_panel.SampleHighlight, samples.Count > 0 && FallbackItemKey.HasIdentifier(samples[0])
            ? TerminalDropHighlight.Hover
            : TerminalDropHighlight.Rejected);
    }

    public void ClearHover()
    {
        _sinkHovering = false;
        UiItemGrid.SetDropHighlight(_panel.SampleHighlight, TerminalDropHighlight.Hidden);
    }

    public Action? PrepareCommit(PointerPoint point, IReadOnlyList<TerminalRuleSample> samples, ItemPicture? representative)
    {
        if (samples.Count == 0 || SampleTargetAt(new Vector2(point.X, point.Y)) == null) return null;
        var sample = samples[0];
        var rule = _rule;
        return () =>
        {
            if (!ReferenceEquals(TerminalSampleSinks.Find<ITerminalSampleSink>(point), this) || !ReferenceEquals(_rule, rule)) return;
            UseSample(sample.Key, sample.Picture);
        };
    }

    RuleDraft? IRuleDetailHost.Detail => _rule;

    bool IRuleDetailHost.IsActive => _editor.IsEditable && _editor.Find(_categoryId) != null;

    bool IRuleDetailHost.IsRendering => _rendering || !Window.IsTopScreen(this);

    CustomUIWindow? IRuleDetailHost.Window => Window.CustomWindow;

    PopupDropdown? IRuleDetailHost.Dropdown => _dropdown;

    void IRuleDetailHost.Save()
    {
        if (_rule == null || _stored == null || !Window.IsTopScreen(this) || !_editor.IsEditable || _rule.Validate() != null) return;
        var edited = _rule.Complete();
        if (!_new && PartitionRuleCodec.Encode(new[] { edited }) == PartitionRuleCodec.Encode(new[] { _stored })) return;
        _noticeKey = null;
        if (!_editor.SaveRule(_categoryId, edited)) return;
        _new = false;
        _stored = edited;
    }

    void IRuleDetailHost.Refresh() => Redraw();

    void IRuleDetailHost.Rerender() => Redraw();

    Action IRuleDetailHost.CaptureGeometry() => Window.CaptureGeometry();

    void IRuleDetailHost.WarnRedraw(string warning) => Window.WriteWarning(warning);

    void IRuleDetailHost.FitContent() => Window.FitSubScreenContent(this);

    public override bool HandleBack()
    {
        if (_dropdown?.IsOpen != true) return false;
        _dropdown.Close();
        return true;
    }

    internal override void OnCovered()
    {
        _covered = true;
        _dropdown?.Close();
    }

    internal override bool HasTransientInteraction => _dropdown?.IsOpen == true || _sinkHovering || _drops?.HasNativeRelease == true ||
        (_panel.SampleHighlight != null && _panel.SampleHighlight.enabled && ItemMouseDragHandler.current?.IsDraggingItem == true);

    internal override bool CanReveal => _editor.Find(_categoryId) != null;

    internal override SubScreen CreateReturnPage()
    {
        var page = new CategoryEditScreen(Window, _editor, _categoryId)
        {
            _rule = _rule?.Copy(),
            _stored = _stored,
            _new = _new,
            _sample = _sample,
            _sampleKey = _sampleKey,
            _picture = _picture,
            _noticeKey = _noticeKey,
            _returnScroll = _panel.ScrollOffset
        };
        page._panel.ShowSample = _panel.ShowSample;
        return page;
    }

    internal override void FitPrepared()
    {
        if (_returnScroll is { } offset) _panel.RestoreScroll(offset);
    }

    internal override void Publish() => _sinkRegistration ??= TerminalSampleSinks.Register(this);

    internal override void Dispose()
    {
        _dropdown?.Close();
        _dropdown = null;
        _rule = null;
        if (_drops != null) UnityEngine.Object.Destroy(_drops);
        _drops = null;
        _sinkRegistration?.Dispose();
        _sinkRegistration = null;
        _hoverItem = null;
        base.Dispose();
    }

    /// <summary>
    /// Keeps the card being edited while the category still has it, and otherwise opens the first card, or a new one
    /// when the category has none, so conditions can be added at once. Returns false when no card can be shown.
    /// </summary>
    private bool SelectCard(TerminalCategory category)
    {
        if (_rule != null && _stored != null && (_new || category.Rules.Any(rule => rule.RuleId == _stored.RuleId))) return true;
        if (category.Rules.Count > 0) Open(category.Rules[0], isNew: false);
        else if (_editor.NewRule(_categoryId) is { } rule) Open(rule, isNew: true);
        else return false;
        return true;
    }

    private void Open(PartitionRule rule, bool isNew)
    {
        _stored = rule;
        _new = isNew;
        _rule = new RuleDraft(rule, _sample);
    }

    /// <summary>The name field, saved when it is left; a right click clears it for a new name.</summary>
    private void BuildName(UiComposition builder, TerminalCategory category, bool editable)
    {
        var text = Window.Text;
        BeginField(builder, text.Get("category_name_label"));
        var nameInput = builder.AddInput(text.Get("category_name_placeholder"), category.Name ?? string.Empty, name =>
        {
            if (_rendering || !Window.IsTopScreen(this)) return;
            _noticeKey = null;
            _editor.Rename(_categoryId, name);
            Redraw();
        });
        RuleCardWidgets.SetSize(nameInput, CategoryPageLayout.BodyWidth - FieldLabelWidth - CategoryPageLayout.Gap,
            RuleCardWidgets.ControlHeight);
        InputEllipsis.Attach(nameInput);
        SearchInputs.AttachClear(nameInput, focus: true);
        CategoryPageLayout.Enable(nameInput, editable);
        builder.End();
    }

    /// <summary>The color of the category's bar: a #RGB or #RRGGBB input, a preview and the preset swatches.</summary>
    private void BuildColor(UiComposition builder, TerminalCategory category, bool editable)
    {
        var text = Window.Text;
        var current = new StackingMarker(category.Color ?? StackingMarker.Default.Rgb);
        BeginField(builder, text.Get("category_color_label"));
        var colorInput = builder.AddInput(text.Get("stacking_marker_placeholder"), current.Format(), value =>
        {
            if (_rendering || !Window.IsTopScreen(this)) return;
            _noticeKey = null;
            _editor.SetColor(_categoryId, value);
            Redraw();
        });
        RuleCardWidgets.SetSize(colorInput, ColorInputWidth, RuleCardWidgets.ControlHeight);
        SearchInputs.AttachClear(colorInput, focus: true);
        TerminalTooltipPresenter.SetText(colorInput, text.Get("category_color_tip"));
        CategoryPageLayout.Enable(colorInput, editable);
        ColorSwatches.AddPreview(builder, CategoryStripe.FromRgb(current.Rgb), RuleCardWidgets.ControlHeight);
        if (editable)
        {
            ColorSwatches.AddPresets(builder, current.Rgb, RuleCardWidgets.ControlHeight,
                preset => CategoryStripe.FromRgb(preset.Rgb), preset =>
                {
                    _noticeKey = null;
                    _editor.SetColor(_categoryId, preset.Format());
                    Redraw();
                });
        }

        builder.End();
    }

    private static void BeginField(UiComposition builder, string label)
    {
        builder.BeginRow(CategoryPageLayout.Gap, TextAnchor.MiddleLeft);
        RuleCardWidgets.FixWidth(builder.CurrentContainer.gameObject, CategoryPageLayout.BodyWidth);
        var fieldLabel = builder.AddLabel(label);
        RuleCardWidgets.FixWidth(fieldLabel.Root, FieldLabelWidth);
        RuleCardWidgets.Ellipsis(fieldLabel);
        EllipsisHint.Attach(fieldLabel, label);
    }

    /// <summary>
    /// The card tabs, shown once there is more than one card, then the buttons that add an alternative card and delete
    /// the one shown.
    /// </summary>
    private void BuildCards(UiComposition builder, TerminalCategory category, bool editable)
    {
        var text = Window.Text;
        var cards = category.Rules.ToList();
        if (_new && _stored != null) cards.Add(_stored);
        var width = CategoryPageLayout.BodyWidth;
        if (cards.Count > 1)
        {
            var columns = Mathf.Max(1, Mathf.FloorToInt((width + CategoryPageLayout.Gap) / (TabWidth + CategoryPageLayout.Gap)));
            for (var start = 0; start < cards.Count; start += columns)
            {
                builder.BeginRow(CategoryPageLayout.Gap, TextAnchor.MiddleLeft);
                RuleCardWidgets.FixWidth(builder.CurrentContainer.gameObject, width);
                for (var index = start; index < Math.Min(cards.Count, start + columns); index++)
                {
                    var card = cards[index];
                    var label = TooltipLiteral(card.Name ?? text.Get("category_rule_tab", index + 1));
                    var button = builder.AddPointerButton(label, () => Switch(card));
                    RuleCardWidgets.SetSize(button, TabWidth, RuleCardWidgets.ControlHeight);
                    RuleCardWidgets.Ellipsis(button);
                    TabChoice.Style(button, card.RuleId == _stored?.RuleId);
                    TerminalTooltipPresenter.SetButtonText(button, label);
                }

                builder.End();
            }
        }

        var canAdd = editable && !_new && category.Rules.Count < TerminalCategoryConfig.MaxRulesPerCategory;
        builder.BeginRow(CategoryPageLayout.Gap, TextAnchor.MiddleLeft);
        RuleCardWidgets.FixWidth(builder.CurrentContainer.gameObject, width);
        var hint = builder.AddLabel(text.Get("category_edit_hint"));
        RuleCardWidgets.FixWidth(hint.Root, width - 2 * (RuleCardWidgets.ControlHeight + CategoryPageLayout.Gap));
        RuleCardWidgets.Ellipsis(hint);
        EllipsisHint.Attach(hint, text.Get("category_edit_hint"));
        CategoryPageLayout.Muted(hint);
        var add = UiIconButton.AddIcon(builder, Window.ButtonIcons, ButtonIcons.Add, false, AddCard, RuleCardWidgets.ControlHeight);
        CategoryPageLayout.Enable(add, canAdd);
        TerminalTooltipPresenter.SetButtonText(add, text.Get(editable && !_new && !canAdd ? "category_config_limit"
            : _new ? "category_rule_add_unfinished" : "category_rule_add_tip"));
        var delete = UiIconButton.AddIcon(builder, Window.ButtonIcons, "button_delete", false, DeleteCard,
            RuleCardWidgets.ControlHeight);
        CategoryPageLayout.Enable(delete, editable && (!_new || category.Rules.Count > 0));
        TerminalTooltipPresenter.SetButtonText(delete, text.Get("category_rule_delete_tip"));
        builder.End();
    }

    private void Switch(PartitionRule card)
    {
        if (card.RuleId == _stored?.RuleId || _editor.Find(_categoryId) is not { } category) return;
        // A new card left without a valid condition was never saved, so leaving it drops it.
        var saved = category.Rules.FirstOrDefault(rule => rule.RuleId == card.RuleId);
        if (saved == null) return;
        Open(saved, isNew: false);
        _noticeKey = null;
        Redraw();
    }

    private void AddCard()
    {
        if (_new || _editor.NewRule(_categoryId) is not { } rule)
        {
            Redraw();
            return;
        }

        Open(rule, isNew: true);
        _noticeKey = null;
        Redraw();
    }

    private void DeleteCard()
    {
        if (_stored == null) return;
        _noticeKey = null;
        if (!_new) _editor.RemoveRule(_categoryId, _stored.RuleId);
        _rule = null;
        Redraw();
    }

    // Read when the field list opens, so a page left open offers what is stored at that moment.
    private IReadOnlyList<ItemKey> StoredKeys() =>
        Window is TerminalWindow terminal ? terminal.Storage.StoredKeys() : Array.Empty<ItemKey>();

    // The whole page takes samples while it is the shown, editable page.
    private SampleDropTarget? SampleTargetAt(Vector2 pointer) =>
        _covered || !Window.IsTopScreen(this) || _rule == null || _stored == null || !((IRuleDetailHost)this).IsActive
            ? null
            : new SampleDropTarget(this, _stored, 0);

    private void OnSample(GameItem item, Vector2 point, Func<bool> stillValid)
    {
        if (_rule == null || SampleTargetAt(point) == null) return;
        var key = Identify(item);
        var picture = key == null ? null : _pictures.Capture(item);
        if (!stillValid()) return;
        UseSample(key, picture);
    }

    private static ItemKey? Identify(GameItem item) =>
        StorageService.Identify(item);

    // Items whose attributes cannot be read, such as other mods' items, are refused with a message and change nothing.
    private void UseSample(ItemKey? key, ItemPicture? picture)
    {
        if (_rule == null) return;
        if (key == null || CanonicalAttributeSource.Instance.Read(key) is not { } sample)
        {
            _noticeKey = "partition_sample_unsupported";
            Redraw();
            return;
        }

        _sampleKey = key;
        _sample = sample;
        _picture = picture;
        _rule.UseSample(sample);
        _panel.ShowSample = true;
        _noticeKey = null;
        Redraw();
    }

    /// <summary>
    /// Outlines only the rule picture, the slot a sample fills, while an item is dragged over this window: green when
    /// it can be a sample, red when it cannot. A drag from another terminal sets the outline through the sink.
    /// </summary>
    private void WatchDrags()
    {
        if (_panel.SampleHighlight is not { } highlight) return;
        highlight.gameObject.AddComponent<TerminalInventoryRefreshHandler>().Initialize(TickDrop,
            hidden: () => UiItemGrid.SetDropHighlight(highlight, TerminalDropHighlight.Hidden));
    }

    private void TickDrop()
    {
        if (_sinkHovering) return;
        var state = TerminalDropHighlight.Hidden;
        if (ItemMouseDragHandler.current is { IsDraggingItem: true } drag && SampleTargetAt(Input.mousePosition) != null &&
            SampleDropHandler.IsPointerOverWindow(Window.CustomWindow, Window.InputShield))
            state = Acceptable(drag.GetCurrentItem()) ? TerminalDropHighlight.Hover : TerminalDropHighlight.Rejected;
        UiItemGrid.SetDropHighlight(_panel.SampleHighlight, state);
    }

    // Identifying an item reads its whole state, so the answer is kept while the same item is held.
    private bool Acceptable(GameItem? item)
    {
        if (!ReferenceEquals(item, _hoverItem))
        {
            _hoverItem = item;
            _hoverAccepted = item != null && Identify(item) is { } key && CanonicalAttributeSource.Instance.Read(key) != null;
        }

        return _hoverAccepted;
    }

    private void Redraw() => RefreshContent();

    // Player text shown as-is, never as rich text tags.
    private static string TooltipLiteral(string value) =>
        ProbablyStolen.DigitalStorage.Client.Tooltips.TooltipLiteralText.ForRichText(value);
}
