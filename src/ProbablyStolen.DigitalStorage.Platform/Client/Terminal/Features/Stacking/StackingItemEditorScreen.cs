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

namespace ProbablyStolen.DigitalStorage.Platform.Client.Terminal.Features.Stacking;

/// <summary>Screen for a single item rule. Changes remain in the draft until Apply succeeds.</summary>
internal sealed class StackingItemEditorScreen : SubScreen
{
    private const float Gap = 4f;
    private const float FieldWidth = 224f;
    private const float ModeWidth = 96f;
    // The list keeps this many rows of height whatever it holds, so the page does not resize as rows come and go.
    private const int VisibleCards = 4;
    private static readonly Color LocatedCardFill = new(1f, 1f, 1f, 0.16f);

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
    private UiListView<string, StackingRule>? _rules;
    private UiText? _count;
    private UiButton? _clear;
    private HashSet<string>? _visibleFieldIds;
    private bool _rulesOutdated;
    private string? _revealedFieldId;
    private string _ruleQuery = string.Empty;
    private readonly float? _returnScroll;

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
        _ruleQuery = source._ruleQuery;
        _revealedFieldId = source._revealedFieldId;
        _returnScroll = source._rules?.ScrollOffset;
    }

    internal override bool HasTransientInteraction => _dropdown?.IsOpen == true;

    internal override SubScreen CreateLayoutPage() => new StackingItemEditorScreen(this);

    internal override void FitPrepared()
    {
        if (_returnScroll is { } offset) _rules?.ScrollBackTo(offset);
    }

    /// <inheritdoc />
    public override string ScreenId => StackingFeature.ItemEditorScreenId;


    internal override bool FitsContentHeight => true;

    // Stacking pages keep the original width; only the slot grids follow the slot size setting.
    private static float BodyWidth => TerminalWindowMetrics.GetGridWidth(ProbablyStolen.DigitalStorage.Api.Client.UiMetricsSnapshot.Default) + 36f;

    protected override bool BuildContent(UiComposition builder)
    {
        var text = Window.Text;
        _dropdown ??= new PopupDropdown(Window.CustomWindow, text, _storage.Search.MatchesText);
        builder.CurrentContainer.gameObject.AddComponent<TerminalInventoryRefreshHandler>().Initialize(Tick);

        MachinerySection.BeginPanel(builder, _itemName, BodyWidth);
        var itemId = builder.AddLabel(_draft.ItemId);
        RuleCardWidgets.FixWidth(itemId.Root, BodyWidth);
        StackingPageText.Muted(itemId);
        if (!_editor.IsEditable)
        {
            TerminalControls.Wrap(builder.AddWarning(text.Get("stacking_config_unreadable")), BodyWidth);
            builder.End();
            return true;
        }

        _count = PageTitle.Add(builder, text.Get("stacking_conditions"), BodyWidth, string.Empty);
        builder.BeginRow(Gap, TextAnchor.MiddleLeft);
        RuleCardWidgets.FixWidth(builder.CurrentContainer.gameObject, BodyWidth);
        var searchField = builder.AddInput(text.Get("stacking_rule_search"), _ruleQuery, onTyping: typed =>
        {
            // The list follows on a later frame, once it is not pressed; a search hides a row it was showing.
            if (Window.IsTopScreen(this)) (_ruleQuery, _revealedFieldId, _rulesOutdated) = (typed ?? string.Empty, null, true);
        });
        SearchInputs.Attach(searchField, text, "stacking_rule_search_tip", _storage.Search, syntax: false);
        RuleCardWidgets.SetSize(searchField, BodyWidth - Gap - RuleCardWidgets.ControlHeight, RuleCardWidgets.ControlHeight);
        UiButton? add = null;
        add = UiIconButton.AddIcon(builder, Window.ButtonIcons, ButtonIcons.Add, false,
            () => OpenFieldPicker(add!, null), RuleCardWidgets.ControlHeight);
        TerminalTooltipPresenter.SetButtonText(add, text.Get("stacking_add_rule"));
        builder.End();
        _rules = new UiListView<string, StackingRule>(builder, BodyWidth, Gap, VisibleCards, StackingPageText.EmptyNote,
            rule => rule.FieldId, parent => new RuleRow(this, parent));
        BuildButtons(builder);
        builder.End();
        _status = builder.AddLabel(text.Get(_editor.LastError ?? "stacking_draft_hint"));
        StackingPageText.Muted(_status);
        TerminalControls.Wrap(_status, BodyWidth);
        ShowRules();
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
        _networkSubscription?.Dispose();
        _networkSubscription = null;
        ReleaseInventory();
        base.Dispose();
    }

    private void ShowRules()
    {
        if (_rules == null) return;
        _rulesOutdated = false;
        ReadVisibility();
        var text = Window.Text;
        _visibleFieldIds = _editor.Config.Advanced ? null : new HashSet<string>(_draft.MenuOptions(_keys, includeHidden: false)
            .Select(option => option.Field.Id), StringComparer.Ordinal);
        _count?.SetText(text.Get("stacking_rule_count", _draft.Rules.Count));
        if (_clear != null) _clear.Button.interactable = _draft.Rules.Count > 0;
        _rules.EmptyNote!.SetText(text.Get(_ruleQuery.Trim().Length != 0 ? "stacking_rule_search_empty" : "stacking_rules_empty"));
        _rules.SetItems(StackingRulesEditor.FindRows(_draft.Rules, _ruleQuery, FieldName, _storage.Search.MatchesText,
            _revealedFieldId, ShowsIdentifier).Select(row => _draft.Rules[row]).ToArray());
    }

    /// <summary>Reads which attributes stored items have; outside the advanced option only those are named.</summary>
    private void ReadVisibility()
    {
        if (!_visibilityDirty || _editor.Config.Advanced) return;
        StorageService.SupplierStorage? inventory = null;
        try
        {
            inventory = _storage.ReadInventory();
            var keys = new HashSet<ItemKey>();
            if (inventory?.Snapshot is { } snapshot) keys.UnionWith(snapshot.Entries.Select(entry => entry.Key).OfType<ItemKey>());
            var retired = _inventory;
            (_inventory, _keys) = (inventory, keys);
            inventory = retired;
            _visibilityDirty = _inventory?.Snapshot == null;
        }
        catch (Exception error)
        {
            // The rows keep the names they have; the next edit or network change reads again.
            Window.WriteWarning($"stacking_page failed=read_inventory error={error.GetType().Name}");
        }
        finally { inventory?.Dispose(); }
    }

    private bool ShowsIdentifier(string fieldId) => _visibleFieldIds == null ||
        !fieldId.StartsWith(StackingFieldCatalog.FeaturePrefix, StringComparison.Ordinal) || _visibleFieldIds.Contains(fieldId);

    private string FieldName(string fieldId) => ShowsIdentifier(fieldId)
        ? StackingPageText.FieldName(Window.Text, fieldId)
        : Window.Text.Get("stacking_field_hidden");

    private void BuildButtons(UiComposition builder)
    {
        var text = Window.Text;
        builder.BeginRow(Gap, TextAnchor.MiddleLeft);
        RuleCardWidgets.FixWidth(builder.CurrentContainer.gameObject, BodyWidth);
        _clear = builder.AddPointerButton(text.Get("stacking_clear_rules"), () => Edit(() =>
        {
            _draft.Clear();
            return true;
        }));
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

    /// <summary>Opens the attribute menu for the row of a field, or for a new row.</summary>
    private void OpenFieldPicker(UiButton anchor, string? fieldId)
    {
        if (_dropdown == null || !Window.IsTopScreen(this) || !((ITerminalViewHost)Window).IsCurrentSession()) return;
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
        var current = options.ToList().FindIndex(option => option.Field.Id == fieldId);
        _dropdown.Open(anchor, labels, current, choice =>
        {
            var id = options[choice].Field.Id;
            Edit(() =>
            {
                if (fieldId != null && _draft.Find(fieldId) == null) return false;
                if (!(fieldId == null ? _draft.AddOrLocate(id) : _draft.ReplaceField(fieldId, id))) return false;
                _revealedFieldId = id;
                return true;
            }, reveal: true);
        }, settings: new PopupDropdownSettings(searchPlaceholder: text.Get("stacking_search"),
            searchHintKey: "stacking_rule_search_tip"), hover: new PopupOptionTooltip(details));
    }

    private void Edit(Func<bool> edit, bool reveal = false)
    {
        if (!Window.IsTopScreen(this)) return;
        var changed = edit();
        Update("stacking_rule_cards", ShowRules);
        _status?.SetText(Window.Text.Get(_editor.LastError ?? "stacking_draft_hint"));
        if (reveal && changed && _revealedFieldId is { } shown) _rules?.ScrollTo(shown);
    }

    private void Tick()
    {
        _dropdown?.CloseOnOutsidePress();
        if (_rules == null || !Window.IsTopScreen(this) || !((ITerminalViewHost)Window).IsCurrentSession()) return;
        if (!_editor.Config.Advanced) _rulesOutdated |= InventoryKeysChanged();
        if (_rulesOutdated && !Window.IsContentPress(_rules.Rect) && _dropdown?.IsAnchoredIn(_rules.Rect) != true)
            Update("stacking_rule_cards", ShowRules);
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

    /// <summary>The card of one condition: attribute, mode and delete button.</summary>
    private sealed class RuleRow : IUiListRow<StackingRule>
    {
        private readonly StackingItemEditorScreen _page;
        private readonly UiButton _field;
        private readonly UiButton _mode;
        private StackingRule? _rule;

        internal RuleRow(StackingItemEditorScreen page, RectTransform parent)
        {
            _page = page;
            var builder = new UiComposition(page.CustomWindow, parent);
            RuleCardWidgets.BeginCard(builder, Gap, 0f);
            Rect = builder.CurrentContainer;
            _field = PopupDropdown.AddField(builder, string.Empty, FieldWidth,
                () => { if (_rule is { } rule) page.OpenFieldPicker(_field!, rule.FieldId); });
            _mode = PopupDropdown.AddField(builder, string.Empty, ModeWidth, OpenModes);
            builder.AddFlexibleSpace();
            var delete = UiIconButton.AddIcon(builder, page.Window.ButtonIcons, "button_delete", false,
                () => Edit((draft, fieldId) => draft.Remove(fieldId)), RuleCardWidgets.ControlHeight);
            TerminalTooltipPresenter.SetButtonText(delete, page.Window.Text.Get("stacking_remove_rule_tip"));
            builder.End();
        }

        public RectTransform Rect { get; }

        public void SetWidth(float width) => RuleCardWidgets.FixWidth(Rect.gameObject, width);

        public void Bind(StackingRule rule)
        {
            _rule = rule;
            var text = _page.Window.Text;
            var config = _page._editor.Config;
            RuleCardWidgets.Fill(Rect.gameObject, rule.FieldId == _page._revealedFieldId ? LocatedCardFill
                : config.OverriddenGlobal(rule) != null ? StackingPageText.OverrideFill : RuleCardWidgets.CardFill);
            var name = TooltipLiteralText.ForRichText(_page.FieldName(rule.FieldId));
            var description = _page.ShowsIdentifier(rule.FieldId) && StackingFieldCatalog.Find(rule.FieldId) is { } attribute
                ? StackingPageText.Description(text, attribute) : string.Empty;
            var rules = _page._draft.Rules;
            var lore = new[] { name, TooltipLiteralText.ForRichText(description), StackingPageText.GlobalRelation(text, config, rule) ?? string.Empty }
                .Concat(StackingRuleSummary.RowNotes(rules, rules.ToList().IndexOf(rule)).Select(note => text.Get(note)))
                .Where(line => !string.IsNullOrEmpty(line));
            _field.Text!.text = name;
            TerminalTooltipPresenter.SetButtonText(_field, string.Join("\n", lore));
            _mode.Text!.text = text.Get(StackingPageText.ModeKey(rule.Mode));
        }

        public void Unbind() => _rule = null;

        private void OpenModes()
        {
            if (_rule is not { } rule || _page._dropdown is not { } dropdown || !_page.Window.IsTopScreen(_page) ||
                !((ITerminalViewHost)_page.Window).IsCurrentSession()) return;
            if (dropdown.IsOpenFor(_mode)) dropdown.Close();
            else StackingPageText.OpenModes(dropdown, _mode, _page.Window.Text, rule.Mode,
                mode => Edit((draft, fieldId) => draft.SetMode(fieldId, mode)));
        }

        private void Edit(Action<StackingItemDraft, string> edit)
        {
            if (_rule is not { } rule) return;
            _page.Edit(() =>
            {
                edit(_page._draft, rule.FieldId);
                return true;
            });
        }
    }
}
