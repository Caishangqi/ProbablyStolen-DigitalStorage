using System;
using System.Collections.Generic;
using System.Linq;
using ProbablyStolen.DigitalStorage.Client.Machines.Bus;
using ProbablyStolen.DigitalStorage.Client.Terminal.Features.AdvancedLogistics;
using ProbablyStolen.DigitalStorage.Client.Terminal.Presentation;
using ProbablyStolen.DigitalStorage.Common.Domain.Machines.Bus.Quantity;
using ProbablyStolen.DigitalStorage.Platform.Client.Bus;
using ProbablyStolen.DigitalStorage.Platform.Client.Rules;
using ProbablyStolen.DigitalStorage.Platform.Client.Terminal;
using ProbablyStolen.DigitalStorage.Platform.Client.Terminal.Widgets;
using ProbablyStolen.DigitalStorage.Platform.Logistics;
using UnityEngine;

namespace ProbablyStolen.DigitalStorage.Platform.Client.Terminal.Features.AdvancedLogistics;

/// <summary>
/// The quantity limits of one item or fluid rule. Every valid change is stored at once; a field still focused is
/// submitted when the page is left, covered or hidden. Limits that conflict are stored, and the rule moves nothing until
/// they are fixed. Limits that cannot be read stay stored until the player resets them.
/// </summary>
internal sealed class QuantityRulesScreen : SubScreen
{
    private const float Gap = 3f;
    private const float FieldWidth = 64f;
    private const float VolumeFieldWidth = 100f;
    private const float UnitWidth = 64f;
    // The same height as the condition list of the rule page, so the two pages line up.
    private const int VisibleCards = 4;
    private const float CardHeight = RuleCardWidgets.ControlHeight + 2 * RuleCardWidgets.CardPadding;
    private static readonly Color MarkedFill = WithAlpha(MachineryStyle.PROGRESS_FILL_DANGER, 0.35f);

    private readonly IOBusWindow _owner;
    private readonly AdvancedLogisticsConfigStore _store;
    private readonly string _ruleId;
    private readonly bool _fluid;
    private readonly Session _session;
    private readonly Dictionary<QuantityKind, UiInput> _fields = new();
    private PopupDropdown? _dropdown;

    internal QuantityRulesScreen(IOBusWindow owner, AdvancedLogisticsConfigStore store, string ruleId, bool fluid) : base(owner)
    {
        _owner = owner;
        _store = store;
        _ruleId = ruleId ?? throw new ArgumentNullException(nameof(ruleId));
        _fluid = fluid;
        _session = new Session();
    }

    private QuantityRulesScreen(QuantityRulesScreen source) : base(source._owner)
    {
        _owner = source._owner;
        _store = source._store;
        _ruleId = source._ruleId;
        _fluid = source._fluid;
        _session = source._session;
    }

    public override string ScreenId => AdvancedLogisticsFeature.ScreenId;

    internal override bool FitsContentHeight => true;

    internal override bool HasTransientInteraction => _dropdown?.IsOpen == true;

    internal override SubScreen CreateLayoutPage() => new QuantityRulesScreen(this);

    private bool Editable => !_owner.Draft.IsReadOnly;

    protected override bool BuildContent(UiComposition builder)
    {
        var text = Window.Text;
        _fields.Clear();
        _dropdown ??= new PopupDropdown(Window.CustomWindow, text,
            (label, query) => label.IndexOf(query, StringComparison.CurrentCultureIgnoreCase) >= 0);
        builder.CurrentContainer.gameObject.AddComponent<TerminalInventoryRefreshHandler>()
            .Initialize(() => _dropdown?.CloseOnOutsidePress(), hidden: Leave);

        var read = _store.Read(_owner.Bus);
        if (read.IsUnread(_ruleId)) _session.Editor = null;
        else _session.Editor ??= new QuantityRuleEditor(NodeIn(read));

        var width = RuleDetailPanel.WidthFor(384f);
        MachinerySection.BeginPanel(builder, text.Get("bus_quantity_rules_title"), width);
        BusSlotOffNote.Add(builder, _owner, width);
        if (_session.Editor is not { } editor)
        {
            TerminalControls.Wrap(builder.AddWarning(text.Get("bus_quantity_unreadable")), width);
            if (Editable)
            {
                var reset = builder.AddPointerButton(text.Get("bus_quantity_reset"), ResetUnread);
                TerminalControls.FitWidth(reset, RuleCardWidgets.ControlHeight, width);
                TerminalTooltipPresenter.SetButtonText(reset, text.Get("bus_quantity_reset_tip"));
            }

            if (_session.Message is { } failure) Muted(builder.AddLabel(text.Get(failure)), width);
            builder.End();
            return true;
        }

        var issue = editor.Issue;
        var issueText = QuantityRuleEditor.IssueKey(issue) is { } issueKey ? text.Get(issueKey) : null;
        var rows = editor.Rows;
        RuleCardWidgets.BeginListBox(builder, Gap, width);
        var view = builder.BeginScroll(VisibleCards * (CardHeight + Gap) - Gap);
        var cardWidth = RuleCardWidgets.ConfigureListScroll(view, width - 2 * RuleCardWidgets.ListPadding, Gap,
            rows.Count > VisibleCards);
        foreach (var kind in rows) BuildRow(builder, editor, kind, cardWidth, issueText);
        if (rows.Count == 0) Muted(builder.AddLabel(text.Get("bus_quantity_rules_empty")), cardWidth);
        builder.End();
        builder.End();

        if (Editable)
        {
            builder.BeginRow(Gap, TextAnchor.MiddleLeft);
            RuleCardWidgets.FixWidth(builder.CurrentContainer.gameObject, width);
            UiButton? add = null;
            add = UiIconButton.AddIcon(builder, Window.ButtonIcons, ButtonIcons.Add, false, () => OpenAddMenu(add!),
                RuleCardWidgets.ControlHeight);
            TerminalTooltipPresenter.SetButtonText(add, text.Get("bus_quantity_add"));
            if (add.Button != null) add.Button.interactable = editor.Addable.Count > 0;
            builder.End();
        }

        if (issueText != null) Colored(builder.AddLabel(issueText), width, MachineryStyle.PROGRESS_FILL_DANGER);
        if (_session.Message is { } message) Muted(builder.AddLabel(text.Get(message)), width);
        builder.End();
        return true;
    }

    public override bool HandleBack()
    {
        if (_dropdown?.IsOpen == true)
        {
            _dropdown.Close();
            return true;
        }

        SubmitFocused();
        return false;
    }

    internal override void OnCovered() => Leave();

    internal override void Dispose()
    {
        Leave();
        _dropdown = null;
        _fields.Clear();
        base.Dispose();
    }

    private void BuildRow(UiComposition builder, QuantityRuleEditor editor, QuantityKind kind, float width, string? issueText)
    {
        var text = Window.Text;
        var marked = editor.IsMarked(kind);
        RuleCardWidgets.BeginCard(builder, Gap, width);
        if (marked) RuleCardWidgets.Fill(builder.CurrentContainer.gameObject, MarkedFill);
        var description = text.Get(QuantityRuleEditor.DescriptionKey(kind, _owner.Kind, _fluid));
        var tooltip = marked && issueText != null ? description + "\n" + issueText : description;

        var name = builder.AddLabel(text.Get(QuantityRuleEditor.NameKey(kind)));
        RuleCardWidgets.Ellipsis(name);
        TerminalTooltipPresenter.SetText(name, tooltip);
        builder.AddFlexibleSpace();

        var unit = editor.Node.UnitOf(kind);
        var field = builder.AddInput(unit is { } shown ? FluidVolumeText.Symbol(shown) : text.Get("bus_quantity_placeholder"),
            editor.TextOf(kind),
            onChanged: typed => Submit(kind, typed));
        RuleCardWidgets.SetSize(field, _fluid ? VolumeFieldWidth : FieldWidth, RuleCardWidgets.ControlHeight);
        field.Input.interactable = Editable;
        TerminalTooltipPresenter.SetText(field, tooltip);
        _fields[kind] = field;
        if (unit is { } chosen)
        {
            UiButton? units = null;
            units = PopupDropdown.AddField(builder, FluidVolumeText.Symbol(chosen), UnitWidth, () => OpenUnits(units!, kind, chosen));
            units.SetInteractable(Editable);
            TerminalTooltipPresenter.SetButtonText(units, text.Get("bus_quantity_unit_tip"));
        }

        if (Editable)
        {
            var remove = UiIconButton.AddIcon(builder, Window.ButtonIcons, "button_delete", false,
                () => Edit(current => current.Remove(kind)), RuleCardWidgets.ControlHeight);
            TerminalTooltipPresenter.SetButtonText(remove, text.Get("bus_quantity_remove_tip"));
        }

        builder.End();
    }

    private void OpenAddMenu(UiButton anchor)
    {
        if (_dropdown == null || _session.Editor is not { } editor || !Window.IsTopScreen(this)) return;
        if (_dropdown.IsOpenFor(anchor))
        {
            _dropdown.Close();
            return;
        }

        var text = Window.Text;
        var kinds = editor.Addable;
        if (kinds.Count == 0) return;
        var names = kinds.Select(kind => text.Get(QuantityRuleEditor.NameKey(kind))).ToArray();
        var details = kinds.Select((kind, index) =>
            (names[index], text.Get(QuantityRuleEditor.DescriptionKey(kind, _owner.Kind, _fluid)), (string?)null)).ToArray();
        _dropdown.Open(anchor, names.Select(name => new DropdownOption(name)).ToArray(), -1,
            choice => Edit(current => current.Add(kinds[choice])), hover: new PopupOptionTooltip(details));
    }

    private void OpenUnits(UiButton anchor, QuantityKind kind, FluidVolumeUnit current)
    {
        if (_dropdown == null || !Editable || !Window.IsTopScreen(this)) return;
        if (_dropdown.IsOpenFor(anchor))
        {
            _dropdown.Close();
            return;
        }

        var units = FluidVolumeText.Units;
        _dropdown.Open(anchor, units.Select(unit => new DropdownOption(FluidVolumeText.Symbol(unit))).ToArray(), units.ToList().IndexOf(current),
            choice => Edit(editor => ChangeUnit(editor, kind, units[choice])));
    }

    private bool ChangeUnit(QuantityRuleEditor editor, QuantityKind kind, FluidVolumeUnit unit)
    {
        var result = editor.SetUnit(kind, unit);
        if (result == QuantitySubmit.Rejected) _session.Message = "bus_quantity_unit_refused";
        return result == QuantitySubmit.Changed;
    }

    private void Submit(QuantityKind kind, string? typed)
    {
        if (_session.Storing || _session.Editor is not { } editor || !Editable) return;
        switch (editor.Submit(kind, typed))
        {
            case QuantitySubmit.Changed:
                Store(editor);
                break;
            case QuantitySubmit.Rejected:
                _session.Message = editor.InvalidKey;
                if (_fields.TryGetValue(kind, out var field))
                    field.Input.SetTextWithoutNotify(editor.TextOf(kind));
                break;
            default:
                return;
        }

        RefreshContent();
    }

    private void Edit(Func<QuantityRuleEditor, bool> change)
    {
        if (_session.Storing || _session.Editor is not { } editor || !Editable || !Window.IsTopScreen(this)) return;
        // A field still focused holds a number the player has not submitted; it goes in before the list changes.
        SubmitFocused();
        if (change(editor)) Store(editor);
        RefreshContent();
    }

    private void Store(QuantityRuleEditor editor)
    {
        _session.Storing = true;
        try
        {
            var bus = _owner.Bus;
            if (_store.TryCommit(bus, _store.Read(bus).With(editor.Node)))
            {
                _session.Message = null;
                return;
            }

            SaveFailed();
            var reread = _store.Read(bus);
            if (reread.IsUnread(_ruleId)) _session.Editor = null;
            else editor.Reset(NodeIn(reread));
        }
        finally { _session.Storing = false; }
    }

    private void ResetUnread()
    {
        if (!Editable || !Window.IsTopScreen(this)) return;
        var bus = _owner.Bus;
        _session.Message = null;
        if (!_store.TryCommit(bus, _store.Read(bus).Reset(_ruleId, _owner.Draft.Config.LimitedRuleIds))) SaveFailed();
        RefreshContent();
    }

    private void SaveFailed()
    {
        _owner.Log.Warning("bus_quantity_save_failed", "Quantity limits were not saved.");
        _session.Message = "bus_quantity_save_failed";
    }

    private AdvancedLogisticsNode NodeIn(AdvancedLogisticsConfig config) =>
        config.TryGet(_ruleId, out var node) ? node
            : _fluid ? AdvancedLogisticsNode.ForFluid(_ruleId) : new AdvancedLogisticsNode(_ruleId);

    private void Leave()
    {
        _dropdown?.Close();
        SubmitFocused();
    }

    private void SubmitFocused()
    {
        foreach (var entry in _fields.ToArray())
            if (entry.Value.Input != null && entry.Value.Input.isFocused) Submit(entry.Key, entry.Value.Input.text);
    }

    private static void Muted(UiText label, float width) => Colored(label, width, null);

    private static void Colored(UiText label, float width, Color? color)
    {
        RuleCardWidgets.FixWidth(label.Root, width);
        if (label.Text == null) return;
        label.Text.enableWordWrapping = true;
        if (color is { } tint) label.Text.color = tint;
        else label.Text.alpha = 0.7f;
    }

    private static Color WithAlpha(Color color, float alpha) => new(color.r, color.g, color.b, alpha);

    /// <summary>The editing state a page keeps when it is rebuilt.</summary>
    private sealed class Session
    {
        internal QuantityRuleEditor? Editor { get; set; }
        internal string? Message { get; set; }
        internal bool Storing { get; set; }
    }
}
