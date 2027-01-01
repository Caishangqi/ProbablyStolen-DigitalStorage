using System;
using System.Collections.Generic;
using System.Linq;
using ProbablyStolen.DigitalStorage.Client.Terminal.Features.Stacking;
using ProbablyStolen.DigitalStorage.Client.Terminal.Presentation;
using ProbablyStolen.DigitalStorage.Client.Tooltips;
using ProbablyStolen.DigitalStorage.Common.Domain.Terminal.Stacking;
using ProbablyStolen.DigitalStorage.Platform.Client.Rendering;
using ProbablyStolen.DigitalStorage.Platform.Client.Terminal.Features.StorageTerminal;
using ProbablyStolen.DigitalStorage.Platform.Client.Terminal.Widgets;
using UnityEngine;

namespace ProbablyStolen.DigitalStorage.Platform.Client.Terminal.Features.Stacking;

/// <summary>
/// Manages the global rows and the saved item rules, and preserves both lists' state while an item's editor is open.
/// </summary>
internal sealed class StackingRulesScreen : SubScreen
{
    private const float Gap = 4f;
    private const float ColorInputWidth = 84f;
    private const float ToggleWidth = 72f;
    private const float ModeWidth = 96f;
    // Both lists keep this many rows of height whatever they hold, so the page does not resize as rules come and go.
    private const int VisibleRows = 4;

    private readonly StackingRulesEditor _editor;
    private readonly StorageTerminalServices _storage;
    private readonly IStackingPlatform _platform;
    private PopupDropdown? _dropdown;
    private readonly List<UiButton> _globalBulk = new();
    private readonly List<UiButton> _itemBulk = new();
    private UiListView<string, StackingGlobalRule>? _globals;
    private UiListView<string, StackingItemRule>? _items;
    private UiText? _globalCount;
    private UiText? _itemCount;
    private UiInput? _globalSearch;
    private UiRegion? _marker;
    private UiRegion? _status;
    private StackingItemNames? _names;
    private HashSet<string>? _visibleFieldIds;
    private string _query = string.Empty;
    private string _globalQuery = string.Empty;
    private bool _filterItems;
    private bool _filterGlobals;
    private readonly (float Items, float Globals)? _returnScroll;

    internal StackingRulesScreen(TerminalWindowHost window, StorageTerminalServices storage, IStackingPlatform platform)
        : base(window)
    {
        _storage = storage ?? throw new ArgumentNullException(nameof(storage));
        _platform = platform ?? throw new ArgumentNullException(nameof(platform));
        var data = window.CurrentContext?.FeatureData ?? throw new InvalidOperationException("The window is not open.");
        _editor = new StackingRulesEditor(StackingProjector.StoreOf(data), () => window.StoragePipeline.Invalidate());
    }

    private StackingRulesScreen(StackingRulesScreen previous) : base(previous.Window)
    {
        (_editor, _storage, _platform) = (previous._editor, previous._storage, previous._platform);
        (_query, _globalQuery) = (previous._query, previous._globalQuery);
        _returnScroll = (previous._items?.ScrollOffset ?? 0f, previous._globals?.ScrollOffset ?? 0f);
    }

    /// <inheritdoc />
    public override string ScreenId => StackingFeature.RulesScreenId;


    internal override bool FitsContentHeight => true;

    // Stacking pages keep the original width; only the slot grids follow the slot size setting.
    private static float BodyWidth => TerminalWindowMetrics.GetGridWidth(ProbablyStolen.DigitalStorage.Api.Client.UiMetricsSnapshot.Default) + 36f;

    protected override bool BuildContent(UiComposition builder)
    {
        var text = Window.Text;
        _dropdown ??= new PopupDropdown(Window.CustomWindow, text, _storage.Search.MatchesText);
        builder.CurrentContainer.gameObject.AddComponent<TerminalInventoryRefreshHandler>().Initialize(Tick);

        _names = new StackingItemNames(Window, _storage);
        if (!_editor.IsEditable)
        {
            TerminalControls.Wrap(builder.AddWarning(text.Get("stacking_config_unreadable")), BodyWidth);
            return true;
        }

        MachinerySection.BeginPanel(builder, text.Get("stacking_display_title"), BodyWidth);
        _marker = UiRegion.Add(builder, this, "stacking_marker", BuildMarker);
        var advanced = builder.AddToggle(text.Get("stacking_advanced"), _editor.Config.Advanced, on =>
        {
            Edit(() => _editor.SetAdvanced(on));
            // A refused save has to put the switch back.
            if (_editor.Config.Advanced != on) RefreshContent();
        });
        TerminalTooltipPresenter.SetText(advanced, text.Get("stacking_advanced_tip"));
        builder.End();
        BuildGlobals(builder);
        BuildItems(builder);
        _status = UiRegion.Add(builder, this, "stacking_status", region =>
        {
            var label = region.AddLabel(Window.Text.Get(_editor.LastError ?? "stacking_saved_immediately"));
            StackingPageText.Muted(label);
            TerminalControls.Wrap(label, BodyWidth);
        });
        ShowRules();
        return true;
    }

    public override bool HandleBack()
    {
        if (_dropdown?.IsOpen != true) return false;
        _dropdown.Close();
        return true;
    }

    internal override void OnCovered() => _dropdown?.Close();

    internal override bool HasTransientInteraction => _dropdown?.IsOpen == true;

    internal override SubScreen CreateReturnPage() => new StackingRulesScreen(this);

    internal override void FitPrepared()
    {
        if (_returnScroll is not { } offsets) return;
        _items?.ScrollBackTo(offsets.Items);
        _globals?.ScrollBackTo(offsets.Globals);
    }

    internal override void Dispose()
    {
        _dropdown?.Close();
        _dropdown = null;
        base.Dispose();
    }

    /// <summary>
    /// Shows the saved configuration. Both lists are bound again after any change, since an item row tells whether its
    /// rule overrides a global row and the other way round.
    /// </summary>
    private void ShowRules()
    {
        var config = _editor.Config;
        _visibleFieldIds = config.Advanced ? null : new HashSet<string>(StackingRulesEditor.GlobalMenuOptions(config,
            _storage.StoredKeys(), includeHidden: false).Select(option => option.Field.Id), StringComparer.Ordinal);
        // The bulk actions apply to every saved rule, so the counts stay the totals while searching.
        _globalCount?.SetText(CountText(config.Globals.Count));
        _itemCount?.SetText(CountText(config.Items.Count));
        foreach (var button in _globalBulk) button.Button.interactable = config.Globals.Count > 0;
        foreach (var button in _itemBulk) button.Button.interactable = config.Items.Count > 0;
        ShowGlobals();
        ShowItems();
        _status?.Request();
    }

    private void ShowGlobals()
    {
        if (_globals == null) return;
        _filterGlobals = false;
        var globals = _editor.Config.Globals;
        _globals.EmptyNote!.SetText(Window.Text.Get(_globalQuery.Trim().Length != 0 ? "stacking_rule_search_empty" : "stacking_globals_empty"));
        _globals.SetItems(StackingRulesEditor.FindRows(globals.Select(row => row.Rule).ToArray(), _globalQuery, FieldName,
            _storage.Search.MatchesText, showsIdentifier: ShowsIdentifier).Select(row => globals[row]).ToArray());
    }

    private void ShowItems()
    {
        if (_items == null || _names is not { } names) return;
        _filterItems = false;
        _items.EmptyNote!.SetText(Window.Text.Get(_query.Trim().Length != 0 ? "stacking_item_search_empty" : "stacking_items_empty"));
        _items.SetItems(StackingRulesEditor.FindItems(_editor.Config, _query, names.Of, _storage.Search.MatchesText));
    }

    private string CountText(int count) => Window.Text.Get("stacking_item_rule_count", count);

    /// <summary>The mark color: a #RGB or #RRGGBB input, a preview of the tinted mark, and preset swatches.</summary>
    private void BuildMarker(UiComposition builder)
    {
        var text = Window.Text;
        var config = _editor.Config;
        builder.AddLabel(text.Get("stacking_marker_color"));
        builder.BeginRow(Gap, TextAnchor.MiddleLeft);
        RuleCardWidgets.FixWidth(builder.CurrentContainer.gameObject, BodyWidth);
        var colorInput = builder.AddInput(text.Get("stacking_marker_placeholder"), config.Marker.Format(),
            SetMarker);
        RuleCardWidgets.SetSize(colorInput, ColorInputWidth, RuleCardWidgets.ControlHeight);
        TerminalTooltipPresenter.SetText(colorInput, text.Get("stacking_marker_color_tip"));
        var overlay = Window.ButtonIcons.Overlay(MixedGroupDecorator.OverlayKey);
        if (overlay != null)
        {
            var artwork = builder.AddArtwork(overlay, RuleCardWidgets.ControlHeight, RuleCardWidgets.ControlHeight);
            if (artwork.Image != null) artwork.Image.color = RgbTint.Of(config.Marker.Rgb);
        }

        ColorSwatches.AddPresets(builder, config.Marker.Rgb, RuleCardWidgets.ControlHeight, marker => RgbTint.Of(marker.Rgb),
            color => SetMarker(color.Format()));
        builder.End();
    }

    // Drawn again even when the text was refused, which puts the saved color back.
    private void SetMarker(string value)
    {
        Edit(() => _editor.SetMarkerColor(value));
        _marker?.Request();
    }

    /// <summary>
    /// The global rows: a search, one card per field with its switch, mode and delete, then the bulk actions.
    /// </summary>
    private void BuildGlobals(UiComposition builder)
    {
        var text = Window.Text;
        MachinerySection.BeginPanel(builder, text.Get("stacking_global_rules"), BodyWidth, string.Empty, out _globalCount);
        _globalSearch = AddSearch(builder, "stacking_rule_search", _globalQuery,
            typed => (_globalQuery, _filterGlobals) = (typed, true));
        _globals = new UiListView<string, StackingGlobalRule>(builder, BodyWidth, Gap, VisibleRows, StackingPageText.EmptyNote,
            row => row.FieldId, parent => new GlobalRow(this, parent));
        builder.BeginRow(Gap, TextAnchor.MiddleLeft);
        RuleCardWidgets.FixWidth(builder.CurrentContainer.gameObject, BodyWidth);
        AddBulk(builder, _globalBulk, "stacking_all_on", () => _editor.SetAllGlobalsEnabled(true));
        AddBulk(builder, _globalBulk, "stacking_all_off", () => _editor.SetAllGlobalsEnabled(false));
        AddBulk(builder, _globalBulk, "stacking_all_delete", () => _editor.RemoveAllGlobals());
        builder.AddFlexibleSpace();
        UiButton? add = null;
        add = UiIconButton.AddIcon(builder, Window.ButtonIcons, ButtonIcons.Add, false,
            () => OpenGlobalPicker(add!), RuleCardWidgets.ControlHeight);
        TerminalTooltipPresenter.SetButtonText(add, text.Get("stacking_global_add"));
        builder.End();
        builder.End();
    }

    /// <summary>The item rules: a search, one card per item with its switch, edit and delete, then the bulk actions.</summary>
    private void BuildItems(UiComposition builder)
    {
        var text = Window.Text;
        MachinerySection.BeginPanel(builder, text.Get("stacking_item_rules"), BodyWidth, string.Empty, out _itemCount);
        AddSearch(builder, "stacking_item_search", _query, typed => (_query, _filterItems) = (typed, true));
        _items = new UiListView<string, StackingItemRule>(builder, BodyWidth, Gap, VisibleRows, StackingPageText.EmptyNote,
            item => item.ItemId, parent => new ItemRow(this, parent));
        builder.BeginRow(Gap, TextAnchor.MiddleLeft);
        RuleCardWidgets.FixWidth(builder.CurrentContainer.gameObject, BodyWidth);
        AddBulk(builder, _itemBulk, "stacking_all_on", () => _editor.SetAllEnabled(true));
        AddBulk(builder, _itemBulk, "stacking_all_off", () => _editor.SetAllEnabled(false));
        AddBulk(builder, _itemBulk, "stacking_all_delete", () => _editor.RemoveAll());
        builder.AddFlexibleSpace();
        UiButton? add = null;
        add = UiIconButton.AddIcon(builder, Window.ButtonIcons, ButtonIcons.Add, false,
            () => OpenItemPicker(add!), RuleCardWidgets.ControlHeight);
        TerminalTooltipPresenter.SetButtonText(add, text.Get("stacking_item_add"));
        builder.End();
        builder.End();
    }

    // The list follows on a later frame, once it is not pressed.
    private UiInput AddSearch(UiComposition builder, string placeholderKey, string query, Action<string> typed)
    {
        var search = builder.AddInput(Window.Text.Get(placeholderKey), query, onTyping: value =>
        {
            if (Window.IsTopScreen(this)) typed(value ?? string.Empty);
        });
        SearchInputs.Attach(search, Window.Text, placeholderKey + "_tip", _storage.Search, syntax: false);
        RuleCardWidgets.SetSize(search, BodyWidth, RuleCardWidgets.ControlHeight);
        return search;
    }

    /// <summary>Lists the attributes of every stored item that have no global row yet; choosing one adds it as ignore.</summary>
    private void OpenGlobalPicker(UiButton anchor)
    {
        if (_dropdown == null || !((ITerminalViewHost)Window).IsCurrentSession()) return;
        if (_dropdown.IsOpenFor(anchor))
        {
            _dropdown.Close();
            return;
        }

        var text = Window.Text;
        var config = _editor.Config;
        var options = StackingRulesEditor.GlobalMenuOptions(config, _storage.StoredKeys(), config.Advanced)
            .Where(option => config.FindGlobal(option.Field.Id) == null).ToArray();
        var absence = text.Get("stacking_field_absent");
        var hidden = text.Get("stacking_field_hidden");
        var names = options.Select(option => StackingPageText.FieldName(text, option.Field.Id)).ToArray();
        var details = options.Select((option, index) => (Title: TooltipLiteralText.ForRichText(names[index]),
            Description: TooltipLiteralText.ForRichText(StackingPageText.Description(text, option.Field)),
            Absence: option.AbsentFromInventory ? absence : option.Hidden ? hidden : null)).ToArray();
        var labels = details.Select((detail, index) =>
            new DropdownOption(detail.Title, detail.Absence ?? detail.Description, names[index])).ToArray();
        // The search is cleared so the new row, appended last, is not filtered out.
        _dropdown.Open(anchor, labels, -1, choice => AddGlobal(options[choice].Field.Id),
            settings: new PopupDropdownSettings(searchPlaceholder: text.Get("stacking_search"),
                searchHintKey: "stacking_rule_search_tip"), hover: new PopupOptionTooltip(details));
    }

    private void AddGlobal(string fieldId)
    {
        var added = false;
        Edit(() =>
        {
            added = _editor.AddGlobal(fieldId);
            if (!added) return;
            _globalQuery = string.Empty;
            _globalSearch?.Input.SetTextWithoutNotify(string.Empty);
        });
        if (added) _globals?.ScrollTo(fieldId);
    }

    private void AddBulk(UiComposition builder, List<UiButton> buttons, string labelKey, Action edit) =>
        buttons.Add(builder.AddPointerButton(Window.Text.Get(labelKey), () => Edit(edit)));

    private bool ShowsIdentifier(string fieldId) => _visibleFieldIds == null ||
        !fieldId.StartsWith(StackingFieldCatalog.FeaturePrefix, StringComparison.Ordinal) || _visibleFieldIds.Contains(fieldId);

    private string FieldName(string fieldId) => ShowsIdentifier(fieldId)
        ? StackingPageText.FieldName(Window.Text, fieldId)
        : Window.Text.Get("stacking_field_hidden");

    /// <summary>Lists the stored items by name; choosing one opens its rule, or a new empty draft.</summary>
    private void OpenItemPicker(UiButton anchor)
    {
        if (_dropdown == null || _names == null || !Window.IsTopScreen(this) || !((ITerminalViewHost)Window).IsCurrentSession()) return;
        if (_dropdown.IsOpenFor(anchor))
        {
            _dropdown.Close();
            return;
        }

        // Items may have been stored since the page was opened.
        var names = _names = new StackingItemNames(Window, _storage);
        var config = _editor.Config;
        var items = StackingRulesEditor.StoredItems(_storage.StoredKeys())
            .OrderBy(id => names.Of(id), StringComparer.CurrentCulture).ThenBy(id => id, StringComparer.Ordinal).ToArray();
        var existing = Window.Text.Get("stacking_item_has_rule");
        var labels = items.Select(id => new DropdownOption(TooltipLiteralText.ForRichText(names.Of(id)),
            config.Find(id) != null ? existing : TooltipLiteralText.ForRichText(id), names.Of(id) + " " + id)).ToArray();
        _dropdown.Open(anchor, labels, -1, choice => OpenEditor(items[choice]),
            settings: new PopupDropdownSettings(searchPlaceholder: Window.Text.Get("stacking_item_search"),
                searchHintKey: "stacking_item_search_tip"));
    }

    private void OpenEditor(string itemId)
    {
        if (!Window.IsTopScreen(this) || !((ITerminalViewHost)Window).IsCurrentSession()) return;
        _dropdown?.Close();
        if (_platform.CreateItemEditor(Window, itemId) is SubScreen editor) Window.PushScreen(editor);
    }

    private void Edit(Action edit)
    {
        if (!Window.IsTopScreen(this)) return;
        edit();
        if (_editor.IsEditable) Update("stacking_rules", ShowRules);
        else RefreshContent();
    }

    private void Tick()
    {
        _dropdown?.CloseOnOutsidePress();
        if (!Window.IsTopScreen(this)) return;
        if (_filterItems && _items != null && !Window.IsContentPress(_items.Rect)) Update("stacking_items", ShowItems);
        if (_filterGlobals && _globals != null && !Window.IsContentPress(_globals.Rect) && _dropdown?.IsAnchoredIn(_globals.Rect) != true)
            Update("stacking_globals", ShowGlobals);
    }

    /// <summary>The card of one global rule: field, switch, mode and delete button.</summary>
    private sealed class GlobalRow : IUiListRow<StackingGlobalRule>
    {
        private readonly StackingRulesScreen _page;
        private readonly UiText _name;
        private readonly UiButton _switch;
        private readonly UiButton _mode;
        private StackingGlobalRule? _rule;

        internal GlobalRow(StackingRulesScreen page, RectTransform parent)
        {
            _page = page;
            var text = page.Window.Text;
            var builder = new UiComposition(page.CustomWindow, parent);
            RuleCardWidgets.BeginCard(builder, Gap, 0f);
            Rect = builder.CurrentContainer;
            _name = builder.AddLabel(string.Empty);
            RuleCardWidgets.Ellipsis(_name);
            _switch = builder.AddPointerButton(text.Get("stacking_item_on"),
                () => { if (_rule is { } rule) page.Edit(() => page._editor.SetGlobalEnabled(rule.FieldId, !rule.Enabled)); });
            RuleCardWidgets.SetSize(_switch, ToggleWidth, RuleCardWidgets.ControlHeight);
            TerminalTooltipPresenter.SetButtonText(_switch, text.Get("stacking_global_switch_tip"));
            _mode = PopupDropdown.AddField(builder, string.Empty, ModeWidth, OpenModes);
            var delete = UiIconButton.AddIcon(builder, page.Window.ButtonIcons, "button_delete", false,
                () => { if (_rule is { } rule) page.Edit(() => page._editor.RemoveGlobal(rule.FieldId)); }, RuleCardWidgets.ControlHeight);
            TerminalTooltipPresenter.SetButtonText(delete, text.Get("stacking_global_delete_tip"));
            builder.End();
        }

        public RectTransform Rect { get; }

        public void SetWidth(float width)
        {
            RuleCardWidgets.FixWidth(Rect.gameObject, width);
            RuleCardWidgets.FixWidth(_name.Root, width - 2 * RuleCardWidgets.CardPadding - ToggleWidth - ModeWidth -
                RuleCardWidgets.ControlHeight - 3 * Gap);
        }

        public void Bind(StackingGlobalRule rule)
        {
            _rule = rule;
            var text = _page.Window.Text;
            var name = TooltipLiteralText.ForRichText(_page.FieldName(rule.FieldId));
            var description = _page.ShowsIdentifier(rule.FieldId) && StackingFieldCatalog.Find(rule.FieldId) is { } attribute
                ? StackingPageText.Description(text, attribute) : string.Empty;
            var overrides = rule.Enabled ? _page._editor.Config.CountOverrides(rule.FieldId) : 0;
            var overridden = overrides > 0 ? text.Get("stacking_global_overridden_by", overrides) : string.Empty;
            _name.SetText(name);
            TerminalTooltipPresenter.SetText(_name, string.Join("\n",
                new[] { name, TooltipLiteralText.ForRichText(description), overridden }.Where(line => line.Length > 0)));
            _switch.Text!.text = text.Get(rule.Enabled ? "stacking_item_on" : "stacking_item_off");
            _mode.Text!.text = text.Get(StackingPageText.ModeKey(rule.Mode));
        }

        public void Unbind() => _rule = null;

        private void OpenModes()
        {
            if (_rule is not { } rule || _page._dropdown is not { } dropdown || !_page.Window.IsTopScreen(_page) ||
                !((ITerminalViewHost)_page.Window).IsCurrentSession()) return;
            if (dropdown.IsOpenFor(_mode)) dropdown.Close();
            else StackingPageText.OpenModes(dropdown, _mode, _page.Window.Text, rule.Mode,
                mode => _page.Edit(() => _page._editor.SetGlobalMode(rule.FieldId, mode)));
        }
    }

    /// <summary>The card of one item rule: item name, switch, edit and delete buttons.</summary>
    private sealed class ItemRow : IUiListRow<StackingItemRule>
    {
        private readonly StackingRulesScreen _page;
        private readonly UiText _name;
        private readonly Color _nameColor;
        private readonly UiButton _switch;
        private StackingItemRule? _item;

        internal ItemRow(StackingRulesScreen page, RectTransform parent)
        {
            _page = page;
            var text = page.Window.Text;
            var icons = page.Window.ButtonIcons;
            var builder = new UiComposition(page.CustomWindow, parent);
            RuleCardWidgets.BeginCard(builder, Gap, 0f);
            Rect = builder.CurrentContainer;
            _name = builder.AddLabel(string.Empty);
            _nameColor = _name.Text.color;
            RuleCardWidgets.Ellipsis(_name);
            _switch = builder.AddPointerButton(text.Get("stacking_item_on"),
                () => { if (_item is { } item) page.Edit(() => page._editor.SetItemEnabled(item.ItemId, !item.Enabled)); });
            RuleCardWidgets.SetSize(_switch, ToggleWidth, RuleCardWidgets.ControlHeight);
            TerminalTooltipPresenter.SetButtonText(_switch, text.Get("stacking_item_switch_tip"));
            var edit = UiIconButton.AddIcon(builder, icons, "button_edit", false,
                () => { if (_item is { } item) page.OpenEditor(item.ItemId); }, RuleCardWidgets.ControlHeight);
            TerminalTooltipPresenter.SetButtonText(edit, text.Get("stacking_item_edit_tip"));
            var delete = UiIconButton.AddIcon(builder, icons, "button_delete", false,
                () => { if (_item is { } item) page.Edit(() => page._editor.RemoveItem(item.ItemId)); }, RuleCardWidgets.ControlHeight);
            TerminalTooltipPresenter.SetButtonText(delete, text.Get("stacking_item_delete_tip"));
            builder.End();
        }

        public RectTransform Rect { get; }

        public void SetWidth(float width)
        {
            RuleCardWidgets.FixWidth(Rect.gameObject, width);
            RuleCardWidgets.FixWidth(_name.Root, width - 2 * RuleCardWidgets.CardPadding - ToggleWidth -
                2 * (RuleCardWidgets.ControlHeight + Gap) - Gap);
        }

        public void Bind(StackingItemRule item)
        {
            _item = item;
            var text = _page.Window.Text;
            var names = _page._names!;
            var config = _page._editor.Config;
            var overrides = item.Enabled ? item.Rules.Count(row => config.OverriddenGlobal(row) != null) : 0;
            var lore = TooltipLiteralText.ForRichText(item.ItemId);
            if (!names.IsStored(item.ItemId)) lore += "\n" + text.Get("stacking_item_absent");
            if (overrides > 0) lore += "\n" + text.Get("stacking_item_overrides", overrides);
            _name.SetText(TooltipLiteralText.ForRichText(names.Of(item.ItemId)));
            _name.Text.color = overrides > 0 ? StackingPageText.OverrideText : _nameColor;
            TerminalTooltipPresenter.SetText(_name, lore);
            _switch.Text!.text = text.Get(item.Enabled ? "stacking_item_on" : "stacking_item_off");
        }

        public void Unbind() => _item = null;
    }
}
