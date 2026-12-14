using System;
using System.Collections.Generic;
using System.Linq;
using ProbablyStolen.DigitalStorage.Client.Terminal.Features.Stacking;
using ProbablyStolen.DigitalStorage.Client.Terminal.Presentation;
using ProbablyStolen.DigitalStorage.Client.Tooltips;
using ProbablyStolen.DigitalStorage.Common.Domain.Terminal.Stacking;
using ProbablyStolen.DigitalStorage.Platform.Client.Terminal.Features.StorageTerminal;
using ProbablyStolen.DigitalStorage.Platform.Client.Terminal.Widgets;
using UnityEngine;
using UnityEngine.UI;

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
    private static readonly StackingMode[] Modes = { StackingMode.Match, StackingMode.Ignore };
    private const float RowHeight = RuleCardWidgets.ControlHeight + 2 * RuleCardWidgets.CardPadding;

    private readonly StackingRulesEditor _editor;
    private readonly StorageTerminalServices _storage;
    private readonly IStackingPlatform _platform;
    private PopupDropdown? _dropdown;
    private RectTransform? _rowHost;
    private RectTransform? _rowList;
    private ScrollRect? _rowScroll;
    private RectTransform? _globalHost;
    private RectTransform? _globalList;
    private ScrollRect? _globalScroll;
    private StackingItemNames? _names;
    private HashSet<string>? _visibleFieldIds;
    private string _query = string.Empty;
    private string _globalQuery = string.Empty;
    private (float Rows, float Globals)? _pendingScroll;
    private bool _revealGlobal;
    private (UiInput Input, string Query)? _pendingQuery;
    private (UiInput Input, string Query)? _pendingGlobalQuery;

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
        (_query, _globalQuery) = (previous._pendingQuery?.Query ?? previous._query,
            previous._revealGlobal ? string.Empty : previous._pendingGlobalQuery?.Query ?? previous._globalQuery);
        _pendingScroll = (Offset(previous._rowScroll),
            previous._revealGlobal ? float.MaxValue : Offset(previous._globalScroll));
    }

    /// <inheritdoc />
    public override string ScreenId => StackingFeature.RulesScreenId;


    internal override float MinimumContentWidth => 468f;
    internal override bool FitsContentHeight => true;

    // Stacking pages keep the original width; only the slot grids follow the slot size setting.
    private static float BodyWidth => TerminalWindowMetrics.GetGridWidth(ProbablyStolen.DigitalStorage.Api.Client.UiMetricsSnapshot.Default) + 36f;

    protected override bool BuildContent(UiComposition builder)
    {
        var text = Window.Text;
        _dropdown ??= new PopupDropdown(Window.CustomWindow, text, _storage.Search.MatchesText);
        builder.CurrentContainer.gameObject.AddComponent<TerminalInventoryRefreshHandler>().Initialize(Tick);

        _rowHost = null;
        _rowScroll = null;
        _globalHost = null;
        _globalScroll = null;
        _names = new StackingItemNames(Window, _storage);
        if (!_editor.IsEditable)
        {
            builder.AddWarning(text.Get("stacking_config_unreadable"));
            return true;
        }

        var config = _editor.Config;
        MachinerySection.BeginPanel(builder, text.Get("stacking_display_title"), BodyWidth);
        BuildMarker(builder, config);
        var advanced = builder.AddToggle(text.Get("stacking_advanced"), config.Advanced, on => Edit(() => _editor.SetAdvanced(on)));
        TerminalTooltipPresenter.SetText(advanced, text.Get("stacking_advanced_tip"));
        builder.End();
        BuildGlobals(builder, config);
        BeginSection(builder, "stacking_item_rules", config.Items.Count);
        UiInput? searchField = null;
        searchField = builder.AddInput(text.Get("stacking_item_search"), _query, onTyping: typed =>
        {
            if (Window.IsTopScreen(this)) _pendingQuery = (searchField!, typed ?? string.Empty);
        });
        SearchInputs.Attach(searchField, text, "stacking_item_search_tip", _storage.Search, syntax: false);
        RuleCardWidgets.SetSize(searchField, BodyWidth, RuleCardWidgets.ControlHeight);
        builder.BeginColumn(Gap);
        _rowHost = builder.CurrentContainer;
        if (!RebuildRows(_query, opening: true)) return false;
        builder.End();
        BuildButtons(builder, config);
        builder.End();
        var label = builder.AddLabel(text.Get(_editor.LastError ?? "stacking_saved_immediately"));
        StackingPageText.Muted(label);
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
        if (_pendingScroll is not { } offsets) return;
        RestoreScroll(_rowScroll, offsets.Rows);
        RestoreScroll(_globalScroll, offsets.Globals);
    }

    internal override void Dispose()
    {
        _dropdown?.Close();
        _dropdown = null;
        _rowHost = null;
        _rowScroll = null;
        _globalHost = null;
        _globalScroll = null;
        base.Dispose();
    }

    /// <summary>The mark color: a #RGB or #RRGGBB input, a preview of the tinted mark, and preset swatches.</summary>
    private void BuildMarker(UiComposition builder, StackingConfig config)
    {
        var text = Window.Text;
        builder.AddLabel(text.Get("stacking_marker_color"));
        builder.BeginRow(Gap, TextAnchor.MiddleLeft);
        RuleCardWidgets.FixWidth(builder.CurrentContainer.gameObject, BodyWidth);
        var colorInput = builder.AddInput(text.Get("stacking_marker_placeholder"), config.Marker.Format(),
            value => Edit(() => _editor.SetMarkerColor(value)));
        RuleCardWidgets.SetSize(colorInput, ColorInputWidth, RuleCardWidgets.ControlHeight);
        TerminalTooltipPresenter.SetText(colorInput, text.Get("stacking_marker_color_tip"));
        var overlay = Window.ButtonIcons.Overlay(MixedGroupDecorator.OverlayKey);
        if (overlay != null)
        {
            var artwork = builder.AddArtwork(overlay, RuleCardWidgets.ControlHeight, RuleCardWidgets.ControlHeight);
            if (artwork.Image != null) artwork.Image.color = StackingPageText.Tint(config.Marker);
        }

        ColorSwatches.AddPresets(builder, config.Marker.Rgb, RuleCardWidgets.ControlHeight, StackingPageText.Tint,
            color => Edit(() => _editor.SetMarkerColor(color.Format())));
        builder.End();
    }

    /// <summary>
    /// The global rows: a search, one card per field with its switch, mode and delete, then the bulk actions.
    /// </summary>
    private void BuildGlobals(UiComposition builder, StackingConfig config)
    {
        var text = Window.Text;
        BeginSection(builder, "stacking_global_rules", config.Globals.Count);
        _visibleFieldIds = config.Advanced ? null : new HashSet<string>(StackingRulesEditor.GlobalMenuOptions(config,
            _storage.StoredKeys(), includeHidden: false).Select(option => option.Field.Id),
            StringComparer.Ordinal);
        UiInput? searchField = null;
        searchField = builder.AddInput(text.Get("stacking_rule_search"), _globalQuery, onTyping: typed =>
        {
            if (Window.IsTopScreen(this)) _pendingGlobalQuery = (searchField!, typed ?? string.Empty);
        });
        SearchInputs.Attach(searchField, text, "stacking_rule_search_tip", _storage.Search, syntax: false);
        RuleCardWidgets.SetSize(searchField, BodyWidth, RuleCardWidgets.ControlHeight);
        builder.BeginColumn(Gap);
        _globalHost = builder.CurrentContainer;
        if (!RebuildGlobals(_globalQuery, opening: true)) throw new InvalidOperationException("Global stacking rows are unavailable.");
        builder.End();

        var any = config.Globals.Count > 0;
        builder.BeginRow(Gap, TextAnchor.MiddleLeft);
        RuleCardWidgets.FixWidth(builder.CurrentContainer.gameObject, BodyWidth);
        AddBulk(builder, "stacking_all_on", any, () => _editor.SetAllGlobalsEnabled(true));
        AddBulk(builder, "stacking_all_off", any, () => _editor.SetAllGlobalsEnabled(false));
        AddBulk(builder, "stacking_all_delete", any, () => _editor.RemoveAllGlobals());
        builder.AddFlexibleSpace();
        UiButton? add = null;
        add = UiIconButton.AddIcon(builder, Window.ButtonIcons, ButtonIcons.Add, false,
            () => OpenGlobalPicker(add!), RuleCardWidgets.ControlHeight);
        TerminalTooltipPresenter.SetButtonText(add, text.Get("stacking_global_add"));
        builder.End();
        builder.End();
    }

    private bool RebuildGlobals(string query, bool opening = false)
    {
        if (_globalHost == null) return false;
        var previous = _globalList;
        var closePopup = previous != null && _dropdown?.IsAnchoredIn(previous) == true;
        var offset = Offset(_globalScroll);
        ScrollRect? scroll = null;
        var replaced = UiStaging.TryReplace(_globalHost, previous, "stacking_global_rows", candidate =>
        {
            var globals = _editor.Config.Globals;
            var rows = StackingRulesEditor.FindRows(globals.Select(row => row.Rule).ToArray(), query, FieldName,
                _storage.Search.MatchesText, showsIdentifier: ShowsIdentifier);
            var builder = new UiComposition(Window.CustomWindow, candidate);
            var rowWidth = BeginList(builder, rows.Count, out scroll);
            foreach (var row in rows) BuildGlobalRow(builder, globals[row], rowWidth);
            if (rows.Count == 0)
            {
                var emptyLabel = builder.AddLabel(Window.Text.Get(query.Trim().Length != 0 ? "stacking_rule_search_empty" : "stacking_globals_empty"));
                RuleCardWidgets.FixWidth(emptyLabel.Root, rowWidth);
                StackingPageText.Muted(emptyLabel);
            }
            builder.End();
            builder.End();
        }, () =>
        {
            if (!opening) Window.FitSubScreenContent(this);
            RestoreScroll(scroll, offset);
        }, candidate => (_globalList, _globalScroll, _globalQuery) = (candidate, scroll, query), Window.WriteWarning,
            opening ? null : Window.CaptureGeometry());
        if (replaced && closePopup) _dropdown?.Close();
        return replaced;
    }

    /// <summary>Opens a fixed-height list box with its scroll view; the caller closes both. Returns the row width.</summary>
    private static float BeginList(UiComposition builder, int count, out ScrollRect? scroll)
    {
        RuleCardWidgets.BeginListBox(builder, Gap, BodyWidth);
        var inner = BodyWidth - 2 * RuleCardWidgets.ListPadding;
        var view = builder.BeginScroll(VisibleRows * (RowHeight + Gap) - Gap);
        var width = RuleCardWidgets.ConfigureListScroll(view, inner, Gap, count > VisibleRows);
        scroll = view.Scroll;
        return width;
    }

    private void BuildGlobalRow(UiComposition builder, StackingGlobalRule row, float width)
    {
        var text = Window.Text;
        var fieldId = row.FieldId;
        bool IsCurrent() => Window.IsTopScreen(this) && ReferenceEquals(_editor.Config.FindGlobal(fieldId), row);
        RuleCardWidgets.BeginCard(builder, Gap, width);
        var fieldName = TooltipLiteralText.ForRichText(FieldName(fieldId));
        var fieldLabel = builder.AddLabel(fieldName);
        RuleCardWidgets.FixWidth(fieldLabel.Root, width - 2 * RuleCardWidgets.CardPadding - ToggleWidth - ModeWidth -
            RuleCardWidgets.ControlHeight - 3 * Gap);
        RuleCardWidgets.Ellipsis(fieldLabel);
        var description = ShowsIdentifier(fieldId) && StackingFieldCatalog.Find(fieldId) is { } attribute
            ? StackingPageText.Description(text, attribute) : string.Empty;
        var overrides = row.Enabled ? _editor.Config.CountOverrides(fieldId) : 0;
        var overridden = overrides > 0 ? text.Get("stacking_global_overridden_by", overrides) : string.Empty;
        TerminalTooltipPresenter.SetText(fieldLabel, string.Join("\n",
            new[] { fieldName, TooltipLiteralText.ForRichText(description), overridden }.Where(line => line.Length > 0)));
        var switchButton = builder.AddPointerButton(text.Get(row.Enabled ? "stacking_item_on" : "stacking_item_off"),
            () => Edit(() => IsCurrent() && _editor.SetGlobalEnabled(fieldId, !row.Enabled)));
        RuleCardWidgets.SetSize(switchButton, ToggleWidth, RuleCardWidgets.ControlHeight);
        TerminalTooltipPresenter.SetButtonText(switchButton, text.Get("stacking_global_switch_tip"));
        var modeLabels = Modes.Select(mode => new DropdownOption(text.Get(StackingPageText.ModeKey(mode)))).ToList();
        var current = Array.IndexOf(Modes, row.Mode);
        UiButton? mode = null;
        mode = PopupDropdown.AddField(builder, modeLabels[current].Label, ModeWidth, () =>
        {
            if (_dropdown == null || !IsCurrent() || !((ITerminalViewHost)Window).IsCurrentSession()) return;
            if (_dropdown.IsOpenFor(mode!)) _dropdown.Close();
            else _dropdown.Open(mode!, modeLabels, current, choice => Edit(() => IsCurrent() && _editor.SetGlobalMode(fieldId, Modes[choice])));
        });
        var delete = UiIconButton.AddIcon(builder, Window.ButtonIcons, "button_delete", false,
            () => Edit(() => IsCurrent() && _editor.RemoveGlobal(fieldId)), RuleCardWidgets.ControlHeight);
        TerminalTooltipPresenter.SetButtonText(delete, text.Get("stacking_global_delete_tip"));
        builder.End();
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
        _dropdown.Open(anchor, labels, -1, choice => Edit(() =>
            {
                var added = _editor.AddGlobal(options[choice].Field.Id);
                if (added) _pendingGlobalQuery = null;
                return added;
            }, revealGlobal: true),
            settings: new PopupDropdownSettings(searchPlaceholder: text.Get("stacking_search"),
                searchHintKey: "stacking_rule_search_tip"), hover: new PopupOptionTooltip(details));
    }

    private void AddBulk(UiComposition builder, string labelKey, bool enabled, Func<bool> edit)
    {
        var button = builder.AddPointerButton(Window.Text.Get(labelKey), () => Edit(edit));
        if (button.Button != null) button.Button.interactable = enabled;
    }

    private bool ShowsIdentifier(string fieldId) => _visibleFieldIds == null ||
        !fieldId.StartsWith(StackingFieldCatalog.FeaturePrefix, StringComparison.Ordinal) || _visibleFieldIds.Contains(fieldId);

    private string FieldName(string fieldId) => ShowsIdentifier(fieldId)
        ? StackingPageText.FieldName(Window.Text, fieldId)
        : Window.Text.Get("stacking_field_hidden");

    /// <summary>Opens the panel of one rule list; the caller closes it.</summary>
    private void BeginSection(UiComposition builder, string titleKey, int count)
    {
        var text = Window.Text;
        // The bulk actions apply to every saved rule, so the count stays the total while searching.
        MachinerySection.BeginPanel(builder, text.Get(titleKey), BodyWidth, text.Get("stacking_item_rule_count", count));
    }

    private bool RebuildRows(string query, bool opening = false)
    {
        if (_rowHost == null || _names is not { } names) return false;
        var previous = _rowList;
        var offset = Offset(_rowScroll);
        ScrollRect? scroll = null;
        return UiStaging.TryReplace(_rowHost, previous, "stacking_item_rows", candidate =>
        {
            var items = StackingRulesEditor.FindItems(_editor.Config, query, names.Of, _storage.Search.MatchesText);
            var builder = new UiComposition(Window.CustomWindow, candidate);
            var rowWidth = BeginList(builder, items.Count, out scroll);
            foreach (var item in items) BuildRow(builder, item, rowWidth, names);
            if (items.Count == 0)
            {
                var search = builder.AddLabel(Window.Text.Get(query.Trim().Length != 0 ? "stacking_item_search_empty" : "stacking_items_empty"));
                RuleCardWidgets.FixWidth(search.Root, rowWidth);
                StackingPageText.Muted(search);
            }
            builder.End();
            builder.End();
        }, () =>
        {
            if (!opening) Window.FitSubScreenContent(this);
            RestoreScroll(scroll, offset);
        }, candidate => (_rowList, _rowScroll, _query) = (candidate, scroll, query), Window.WriteWarning,
            opening ? null : Window.CaptureGeometry());
    }

    private void BuildRow(UiComposition builder, StackingItemRule item, float width, StackingItemNames names)
    {
        var text = Window.Text;
        var itemId = item.ItemId;
        RuleCardWidgets.BeginCard(builder, Gap, width);
        var iconsWidth = 2 * (RuleCardWidgets.ControlHeight + Gap);
        var nameLabel = builder.AddLabel(TooltipLiteralText.ForRichText(names.Of(itemId)));
        RuleCardWidgets.FixWidth(nameLabel.Root, width - 2 * RuleCardWidgets.CardPadding - ToggleWidth - iconsWidth - Gap);
        RuleCardWidgets.Ellipsis(nameLabel);
        var lore = TooltipLiteralText.ForRichText(itemId);
        if (!names.IsStored(itemId)) lore += "\n" + text.Get("stacking_item_absent");
        var overrides = item.Enabled ? item.Rules.Count(row => _editor.Config.OverriddenGlobal(row) != null) : 0;
        if (overrides > 0)
        {
            lore += "\n" + text.Get("stacking_item_overrides", overrides);
            if (nameLabel.Text != null) nameLabel.Text.color = StackingPageText.OverrideText;
        }

        TerminalTooltipPresenter.SetText(nameLabel, lore);
        var switchButton = builder.AddPointerButton(text.Get(item.Enabled ? "stacking_item_on" : "stacking_item_off"),
            () => Edit(() => _editor.SetItemEnabled(itemId, !item.Enabled)));
        RuleCardWidgets.SetSize(switchButton, ToggleWidth, RuleCardWidgets.ControlHeight);
        TerminalTooltipPresenter.SetButtonText(switchButton, text.Get("stacking_item_switch_tip"));
        var edit = UiIconButton.AddIcon(builder, Window.ButtonIcons, "button_edit", false,
            () => OpenEditor(itemId), RuleCardWidgets.ControlHeight);
        TerminalTooltipPresenter.SetButtonText(edit, text.Get("stacking_item_edit_tip"));
        var delete = UiIconButton.AddIcon(builder, Window.ButtonIcons, "button_delete", false,
            () => Edit(() => _editor.RemoveItem(itemId)), RuleCardWidgets.ControlHeight);
        TerminalTooltipPresenter.SetButtonText(delete, text.Get("stacking_item_delete_tip"));
        builder.End();
    }

    private void BuildButtons(UiComposition builder, StackingConfig config)
    {
        var text = Window.Text;
        var any = config.Items.Count > 0;
        builder.BeginRow(Gap, TextAnchor.MiddleLeft);
        RuleCardWidgets.FixWidth(builder.CurrentContainer.gameObject, BodyWidth);
        AddBulk(builder, "stacking_all_on", any, () => _editor.SetAllEnabled(true));
        AddBulk(builder, "stacking_all_off", any, () => _editor.SetAllEnabled(false));
        AddBulk(builder, "stacking_all_delete", any, () => _editor.RemoveAll());
        builder.AddFlexibleSpace();
        UiButton? add = null;
        add = UiIconButton.AddIcon(builder, Window.ButtonIcons, ButtonIcons.Add, false,
            () => OpenItemPicker(add!), RuleCardWidgets.ControlHeight);
        TerminalTooltipPresenter.SetButtonText(add, text.Get("stacking_item_add"));
        builder.End();
    }

    /// <summary>Lists the stored items by name; choosing one opens its rule, or a new empty draft.</summary>
    private void OpenItemPicker(UiButton anchor)
    {
        if (_dropdown == null || _names == null || !Window.IsTopScreen(this) || !((ITerminalViewHost)Window).IsCurrentSession()) return;
        if (_dropdown.IsOpenFor(anchor))
        {
            _dropdown.Close();
            return;
        }

        var names = _names;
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

    // A global row just added goes to the end of its list, so that list scrolls to the bottom to show it.
    private void Edit(Func<bool> edit, bool revealGlobal = false)
    {
        if (!Window.IsTopScreen(this)) return;
        _revealGlobal |= edit() && revealGlobal;
        RefreshContent();
    }

    private void Tick()
    {
        _dropdown?.CloseOnOutsidePress();
        if (!Window.IsTopScreen(this)) return;
        FitPrepared();
        _pendingScroll = null;
        if (_pendingQuery is { } item && _rowList != null && !Window.IsContentPress(_rowList))
        {
            _pendingQuery = null;
            if (!RebuildRows(item.Query)) item.Input.Input.SetTextWithoutNotify(_query);
        }
        if (_pendingGlobalQuery is { } global && _globalList is { } list && list != null &&
            !Window.IsContentPress(list) && _dropdown?.IsAnchoredIn(list) != true)
        {
            _pendingGlobalQuery = null;
            if (!_revealGlobal && !RebuildGlobals(global.Query)) global.Input.Input.SetTextWithoutNotify(_globalQuery);
        }
    }

    private static float Offset(ScrollRect? scroll) => scroll?.content?.anchoredPosition.y ?? 0f;

    private static void RestoreScroll(ScrollRect? scroll, float offset)
    {
        if (scroll == null || scroll.content == null || scroll.viewport == null) return;
        LayoutRebuilder.ForceRebuildLayoutImmediate((RectTransform)scroll.transform);
        scroll.StopMovement();
        var maxOffset = Mathf.Max(0f, scroll.content.rect.height - scroll.viewport.rect.height);
        scroll.verticalNormalizedPosition = maxOffset <= 0f ? 1f : 1f - Mathf.Clamp(offset, 0f, maxOffset) / maxOffset;
    }
}
