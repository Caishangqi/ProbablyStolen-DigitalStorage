using System;
using System.Collections.Generic;
using System.Linq;
using ProbablyStolen.DigitalStorage.Api.Stacks;
using ProbablyStolen.DigitalStorage.Client.Terminal.Features.Stacking;
using ProbablyStolen.DigitalStorage.Client.Terminal.Presentation;
using ProbablyStolen.DigitalStorage.Client.Tooltips;
using ProbablyStolen.DigitalStorage.Common.Application.Events;
using ProbablyStolen.DigitalStorage.Common.Domain.Terminal.Stacking;
using ProbablyStolen.DigitalStorage.Platform.Client.Terminal.Features.StorageTerminal;
using ProbablyStolen.DigitalStorage.Platform.Client.Terminal.Widgets;
using ProbablyStolen.DigitalStorage.Platform.Storage;
using UnityEngine;
using UnityEngine.UI;

namespace ProbablyStolen.DigitalStorage.Platform.Client.Terminal.Features.Stacking;

/// <summary>Screen for a single item rule. Changes remain in the draft until Apply succeeds.</summary>
internal sealed class StackingItemEditorScreen : SubScreen
{
    private const float Gap = 4f;
    private const float FieldWidth = 224f;
    private const float ModeWidth = 96f;
    // The list keeps this many rows of height whatever it holds, so the page does not resize as rows come and go.
    private const int VisibleCards = 4;
    private const float CardHeight = RuleCardWidgets.ControlHeight + 2 * RuleCardWidgets.CardPadding;
    private static readonly Color LocatedCardFill = new(1f, 1f, 1f, 0.16f);
    private static readonly StackingMode[] Modes = { StackingMode.Match, StackingMode.Ignore };

    private readonly StackingRulesEditor _editor;
    private readonly StorageTerminalServices _storage;
    private readonly StackingItemDraft _draft;
    private readonly string _itemName;
    private PopupDropdown? _dropdown;
    private UiText? _status;
    private IDisposable? _networkSubscription;
    private StorageService.SupplierStorage? _inventory;
    private HashSet<ItemKey> _keys = new();
    private bool _checkNetwork;
    private bool _visibilityDirty = true;
    private RectTransform? _cardHost;
    private RectTransform? _cardList;
    private bool _redrawCards;
    private float _retryCardsAt;
    private (UiInput Input, string Query)? _pendingQuery;
    private ScrollRect? _ruleScroll;
    private int? _revealedPosition;
    private string? _revealedFieldId;
    private string _ruleQuery = string.Empty;
    private float? _pendingScroll;
    private bool _revealAfterEdit;

    internal StackingItemEditorScreen(TerminalWindowHost window, StorageTerminalServices storage, string itemId) : base(window)
    {
        _storage = storage ?? throw new ArgumentNullException(nameof(storage));
        var data = window.CurrentContext?.FeatureData ?? throw new InvalidOperationException("The window is not open.");
        _editor = new StackingRulesEditor(StackingProjector.StoreOf(data), () => window.StoragePipeline.Invalidate());
        _draft = new StackingItemDraft(_editor.Config, itemId);
        _itemName = new StackingItemNames(window, storage).Of(itemId);
    }

    private StackingItemEditorScreen(StackingItemEditorScreen source) : base(source.Window)
    {
        _storage = source._storage;
        _editor = source._editor;
        _draft = source._draft;
        _itemName = source._itemName;
        _ruleQuery = source._pendingQuery?.Query ?? source._ruleQuery;
        _revealedFieldId = source._pendingQuery == null || source._revealAfterEdit ? source._revealedFieldId : null;
        _pendingScroll = source._ruleScroll?.content?.anchoredPosition.y ?? source._pendingScroll;
        _revealAfterEdit = source._revealAfterEdit;
    }

    internal override bool HasTransientInteraction => _dropdown?.IsOpen == true;

    internal override SubScreen CreateLayoutPage() => new StackingItemEditorScreen(this);

    internal override void FitPrepared()
    {
        if (_pendingScroll is not { } offset) return;
        _pendingScroll = null;
        RestoreRuleScroll(_ruleScroll, offset, _revealAfterEdit ? _revealedPosition : null);
        _revealAfterEdit = false;
    }

    /// <inheritdoc />
    public override string ScreenId => StackingFeature.ItemEditorScreenId;


    internal override float MinimumContentWidth => 468f;
    internal override bool FitsContentHeight => true;

    // Stacking pages keep the original width; only the slot grids follow the slot size setting.
    private static float BodyWidth => TerminalWindowMetrics.GetGridWidth(ProbablyStolen.DigitalStorage.Api.Client.UiMetricsSnapshot.Default) + 36f;

    protected override bool BuildContent(UiComposition builder)
    {
        var text = Window.Text;
        _dropdown ??= new PopupDropdown(Window.CustomWindow, text, _storage.Search.MatchesText);
        builder.CurrentContainer.gameObject.AddComponent<TerminalInventoryRefreshHandler>().Initialize(Tick);

        _cardHost = null;
        _ruleScroll = null;
        _status = null;
        MachinerySection.BeginPanel(builder, _itemName, BodyWidth);
        var itemId = builder.AddLabel(_draft.ItemId);
        RuleCardWidgets.FixWidth(itemId.Root, BodyWidth);
        StackingPageText.Muted(itemId);
        if (!_editor.IsEditable)
        {
            builder.AddWarning(text.Get("stacking_config_unreadable"));
            builder.End();
            return true;
        }

        BuildListHeader(builder);
        builder.BeginRow(Gap, TextAnchor.MiddleLeft);
        RuleCardWidgets.FixWidth(builder.CurrentContainer.gameObject, BodyWidth);
        UiInput? searchField = null;
        searchField = builder.AddInput(text.Get("stacking_rule_search"), _ruleQuery, onTyping: typed =>
        {
            if (Window.IsTopScreen(this)) _pendingQuery = (searchField!, typed ?? string.Empty);
        });
        SearchInputs.Attach(searchField, text, "stacking_rule_search_tip", _storage.Search, syntax: false);
        RuleCardWidgets.SetSize(searchField, BodyWidth - Gap - RuleCardWidgets.ControlHeight, RuleCardWidgets.ControlHeight);
        UiButton? add = null;
        add = UiIconButton.AddIcon(builder, Window.ButtonIcons, ButtonIcons.Add, false,
            () => OpenFieldPicker(add!, -1), RuleCardWidgets.ControlHeight);
        TerminalTooltipPresenter.SetButtonText(add, text.Get("stacking_add_rule"));
        builder.End();
        builder.BeginColumn(Gap);
        _cardHost = builder.CurrentContainer;
        if (!RebuildCards(_ruleQuery, _revealedFieldId, opening: true)) return false;
        builder.End();
        BuildButtons(builder);
        builder.End();
        _status = builder.AddLabel(text.Get(_editor.LastError ?? "stacking_draft_hint"));
        StackingPageText.Muted(_status);
        return true;
    }

    public override bool HandleBack()
    {
        if (_dropdown?.IsOpen != true) return false;
        _dropdown.Close();
        return true;
    }

    internal override void OnCovered()
    {
        _dropdown?.Close();
        ReleaseInventory();
    }

    private void ReleaseInventory()
    {
        _inventory?.Dispose();
        _inventory = null;
        _keys.Clear();
        _visibilityDirty = true;
    }

    internal override void Publish()
    {
        _networkSubscription ??= _storage.SubscribeNetwork(change =>
        {
            if (change.Reason is NetworkChangeReason.ConfigChanged or NetworkChangeReason.ItemMetadataChanged)
                _visibilityDirty = true;
            _checkNetwork = true;
        });
    }

    internal override void Dispose()
    {
        _dropdown?.Close();
        _dropdown = null;
        _status = null;
        _cardHost = null;
        _ruleScroll = null;
        _networkSubscription?.Dispose();
        _networkSubscription = null;
        ReleaseInventory();
        base.Dispose();
    }

    private void BuildListHeader(UiComposition builder)
    {
        var text = Window.Text;
        PageTitle.Add(builder, text.Get("stacking_conditions"), BodyWidth, text.Get("stacking_rule_count", _draft.Rules.Count));
    }

    private bool RebuildCards(string query, string? revealedField, bool opening = false)
    {
        if (_cardHost == null) return false;
        var previous = _cardList;
        var offset = _ruleScroll?.content?.anchoredPosition.y ?? 0f;
        var advanced = _editor.Config.Advanced;
        var readInventory = _visibilityDirty && !advanced;
        StorageService.SupplierStorage? inventory = null;
        ScrollRect? scroll = null;
        HashSet<ItemKey>? keys = null;
        int? revealedPosition = null;
        try
        {
            return UiStaging.TryReplace(_cardHost, previous, "stacking_rule_cards", candidate =>
            {
                if (readInventory)
                {
                    inventory = _storage.ReadInventory();
                    keys = inventory?.Snapshot is { } snapshot
                        ? new HashSet<ItemKey>(snapshot.Entries.Select(entry => entry.Key).OfType<ItemKey>()) : new HashSet<ItemKey>();
                }

                var visible = advanced ? null : new HashSet<string>(_draft.MenuOptions(keys ?? _keys, includeHidden: false)
                    .Select(option => option.Field.Id), StringComparer.Ordinal);
                bool ShowsIdentifier(string id) => visible == null ||
                    !id.StartsWith(StackingFieldCatalog.FeaturePrefix, StringComparison.Ordinal) || visible.Contains(id);
                string FieldName(string id) => ShowsIdentifier(id)
                    ? StackingPageText.FieldName(Window.Text, id) : Window.Text.Get("stacking_field_hidden");
                var rows = StackingRulesEditor.FindRows(_draft.Rules, query, FieldName, _storage.Search.MatchesText,
                    revealedField, ShowsIdentifier);
                var builder = new UiComposition(Window.CustomWindow, candidate);
                RuleCardWidgets.BeginListBox(builder, Gap, BodyWidth);
                var inner = BodyWidth - 2 * RuleCardWidgets.ListPadding;
                var view = builder.BeginScroll(VisibleCards * (CardHeight + Gap) - Gap);
                var cardWidth = RuleCardWidgets.ConfigureListScroll(view, inner, Gap, rows.Count > VisibleCards);
                scroll = view.Scroll;
                for (var position = 0; position < rows.Count; position++)
                {
                    var row = rows[position];
                    var rule = _draft.Rules[row];
                    var located = rule.FieldId == revealedField;
                    if (located) revealedPosition = position;
                    BuildCard(builder, row, cardWidth, located, FieldName(rule.FieldId), ShowsIdentifier(rule.FieldId));
                }
                if (rows.Count == 0)
                {
                    var label = builder.AddLabel(Window.Text.Get(query.Trim().Length != 0 ? "stacking_rule_search_empty" : "stacking_rules_empty"));
                    RuleCardWidgets.FixWidth(label.Root, cardWidth);
                    StackingPageText.Muted(label);
                }
                builder.End();
                builder.End();
            }, () =>
            {
                if (!opening) Window.FitSubScreenContent(this);
                RestoreRuleScroll(scroll, offset, null);
            }, candidate =>
            {
                if (readInventory)
                {
                    var retired = _inventory;
                    (_inventory, _keys) = (inventory, keys!);
                    inventory = retired;
                    _visibilityDirty = _inventory?.Snapshot == null;
                }
                (_cardList, _ruleScroll, _ruleQuery, _revealedFieldId, _revealedPosition) =
                    (candidate, scroll, query, revealedField, revealedPosition);
            }, Window.WriteWarning, opening ? null : Window.CaptureGeometry());
        }
        finally { inventory?.Dispose(); }
    }

    private void BuildCard(UiComposition builder, int row, float width, bool located, string name, bool showsIdentifier)
    {
        var text = Window.Text;
        var rule = _draft.Rules[row];
        bool IsCurrent() => Window.IsTopScreen(this) && row < _draft.Rules.Count && ReferenceEquals(_draft.Rules[row], rule);
        RuleCardWidgets.BeginCard(builder, Gap, width);
        var relation = StackingPageText.GlobalRelation(text, _editor.Config, rule);
        if (located) RuleCardWidgets.Fill(builder.CurrentContainer.gameObject, LocatedCardFill);
        else if (_editor.Config.OverriddenGlobal(rule) != null)
            RuleCardWidgets.Fill(builder.CurrentContainer.gameObject, StackingPageText.OverrideFill);
        var fieldName = TooltipLiteralText.ForRichText(name);
        UiButton? field = null;
        field = PopupDropdown.AddField(builder, fieldName, FieldWidth, () => { if (IsCurrent()) OpenFieldPicker(field!, row); });
        var description = showsIdentifier && StackingFieldCatalog.Find(rule.FieldId) is { } attribute
            ? StackingPageText.Description(text, attribute) : string.Empty;
        var lore = new[] { fieldName, TooltipLiteralText.ForRichText(description), relation ?? string.Empty }
            .Concat(StackingRuleSummary.RowNotes(_draft.Rules, row).Select(note => text.Get(note)))
            .Where(line => !string.IsNullOrEmpty(line));
        TerminalTooltipPresenter.SetButtonText(field, string.Join("\n", lore));
        var modeLabels = Modes.Select(mode => new DropdownOption(text.Get(StackingPageText.ModeKey(mode)))).ToList();
        var current = Array.IndexOf(Modes, rule.Mode);
        UiButton? mode = null;
        mode = PopupDropdown.AddField(builder, modeLabels[current].Label, ModeWidth, () =>
            Toggle(mode!, modeLabels, current, choice => Edit(() =>
            {
                if (!IsCurrent()) return false;
                _draft.SetMode(row, Modes[choice]);
                return true;
            })));
        builder.AddFlexibleSpace();
        var delete = UiIconButton.AddIcon(builder, Window.ButtonIcons, "button_delete", false,
            () => Edit(() =>
            {
                if (!IsCurrent()) return false;
                _draft.Remove(row);
                return true;
            }), RuleCardWidgets.ControlHeight);
        TerminalTooltipPresenter.SetButtonText(delete, text.Get("stacking_remove_rule_tip"));
        builder.End();
    }

    private void BuildButtons(UiComposition builder)
    {
        var text = Window.Text;
        builder.BeginRow(Gap, TextAnchor.MiddleLeft);
        RuleCardWidgets.FixWidth(builder.CurrentContainer.gameObject, BodyWidth);
        var clear = builder.AddPointerButton(text.Get("stacking_clear_rules"), () => Edit(() =>
        {
            _draft.Clear();
            return true;
        }));
        if (clear.Button != null) clear.Button.interactable = _draft.Rules.Count > 0;
        builder.AddFlexibleSpace();
        builder.AddPointerButton(text.Get("stacking_apply"), Apply);
        builder.End();
    }

    /// <summary>Saves the draft and returns to the page below; a refused save keeps the page and the draft.</summary>
    private void Apply()
    {
        _dropdown?.Close();
        if (_editor.Apply(_draft.ToRule()))
        {
            Window.PopScreen();
            return;
        }

        _status?.SetText(Window.Text.Get(_editor.LastError ?? "stacking_draft_hint"));
    }

    /// <summary>Opens the attribute menu for a row, or for a new row when <paramref name="row"/> is -1.</summary>
    private void OpenFieldPicker(UiButton anchor, int row)
    {
        if (_dropdown == null || !Window.IsTopScreen(this) || !((ITerminalViewHost)Window).IsCurrentSession()) return;
        var currentRule = row >= 0 && row < _draft.Rules.Count ? _draft.Rules[row] : null;
        if (row >= 0 && currentRule == null) return;
        if (_dropdown.IsOpenFor(anchor))
        {
            _dropdown.Close();
            return;
        }

        var text = Window.Text;
        using var inventory = _storage.ReadInventory();
        if (inventory?.Snapshot is not { Online: true, StorageUnavailable: false } snapshot)
        {
            _dropdown.Close();
            _status?.SetText(text.Get("stacking_fields_unverified"));
            return;
        }
        _status?.SetText(text.Get(_editor.LastError ?? "stacking_draft_hint"));
        var options = _draft.MenuOptions(snapshot.Entries.Select(entry => entry.Key).OfType<ItemKey>(), _editor.Config.Advanced);
        var absence = text.Get("stacking_field_absent");
        var hidden = text.Get("stacking_field_hidden");
        var names = options.Select(option => StackingPageText.FieldName(text, option.Field.Id)).ToArray();
        var details = options.Select((option, index) => (Title: TooltipLiteralText.ForRichText(names[index]),
            Description: TooltipLiteralText.ForRichText(StackingPageText.Description(text, option.Field)),
            Absence: option.AbsentFromInventory ? absence : option.Hidden ? hidden : null)).ToArray();
        var labels = details.Select((detail, index) =>
            new DropdownOption(detail.Title, detail.Absence ?? detail.Description, names[index])).ToArray();
        var current = row < 0 ? -1 : options.ToList().FindIndex(option => option.Field.Id == _draft.Rules[row].FieldId);
        _dropdown.Open(anchor, labels, current, choice =>
        {
            var id = options[choice].Field.Id;
            Edit(() =>
            {
                if (row >= 0 && (row >= _draft.Rules.Count || !ReferenceEquals(_draft.Rules[row], currentRule))) return false;
                var selected = row < 0 ? _draft.AddOrLocate(id) : _draft.ReplaceField(row, id);
                if (selected < 0) return false;
                _revealedFieldId = _draft.Rules[selected].FieldId;
                return true;
            }, reveal: true);
        }, settings: new PopupDropdownSettings(searchPlaceholder: text.Get("stacking_search"),
            searchHintKey: "stacking_rule_search_tip"), hover: new PopupOptionTooltip(details));
    }

    private void Toggle(UiButton field, IReadOnlyList<DropdownOption> options, int selected, Action<int> choose)
    {
        if (_dropdown == null || !Window.IsTopScreen(this) || !((ITerminalViewHost)Window).IsCurrentSession()) return;
        if (_dropdown.IsOpenFor(field)) _dropdown.Close();
        else _dropdown.Open(field, options, selected, choose);
    }

    private void Edit(Func<bool> edit, bool reveal = false)
    {
        if (!Window.IsTopScreen(this)) return;
        var changed = edit();
        _revealAfterEdit |= reveal && changed;
        RefreshContent();
    }

    private void Tick()
    {
        _dropdown?.CloseOnOutsidePress();
        if (_cardList == null || !Window.IsTopScreen(this) || !((ITerminalViewHost)Window).IsCurrentSession()) return;
        if (!_editor.Config.Advanced) _redrawCards |= InventoryKeysChanged();
        if (Window.IsContentPress(_cardList) || _dropdown?.IsAnchoredIn(_cardList) == true) return;
        var search = _pendingQuery;
        if (search == null && (!_redrawCards || Time.unscaledTime < _retryCardsAt)) return;
        _pendingQuery = null;
        if (RebuildCards(search?.Query ?? _ruleQuery, search == null || _revealAfterEdit ? _revealedFieldId : null)) _redrawCards = false;
        else
        {
            if (search is { } typed) typed.Input.Input.SetTextWithoutNotify(_ruleQuery);
            _retryCardsAt = Time.unscaledTime + 0.25f;
        }
    }

    private bool InventoryKeysChanged()
    {
        var checkNetwork = _checkNetwork;
        _checkNetwork = false;
        if (_visibilityDirty) return checkNetwork;
        if (_inventory == null) return false;
        try
        {
            if ((!checkNetwork || !_inventory.HasNetworkChanged()) && _inventory.TryDrain(out var changes))
            {
                var changed = false;
                foreach (var change in changes)
                {
                    if (change.Entry.Key is not ItemKey key) continue;
                    changed |= change.Entry.Amount > 0 ? _keys.Add(key) : _keys.Remove(key);
                }
                return changed;
            }
        }
        catch (Exception error)
        {
            Window.WriteWarning($"stacking_page failed=inventory_update error={error.GetType().Name}");
        }
        ReleaseInventory();
        return true;
    }

    private static void RestoreRuleScroll(ScrollRect? scroll, float offset, int? reveal)
    {
        if (scroll == null || scroll.content == null || scroll.viewport == null) return;
        LayoutRebuilder.ForceRebuildLayoutImmediate((RectTransform)scroll.transform);
        scroll.StopMovement();
        var viewportHeight = scroll.viewport.rect.height;
        var maxOffset = Mathf.Max(0f, scroll.content.rect.height - viewportHeight);
        if (reveal is { } position)
        {
            var rowTop = position * (CardHeight + Gap);
            var rowBottom = rowTop + CardHeight;
            if (offset > rowTop) offset = rowTop;
            else if (offset + viewportHeight < rowBottom) offset = rowBottom - viewportHeight;
        }

        scroll.verticalNormalizedPosition = maxOffset <= 0f ? 1f : 1f - Mathf.Clamp(offset, 0f, maxOffset) / maxOffset;
    }
}
