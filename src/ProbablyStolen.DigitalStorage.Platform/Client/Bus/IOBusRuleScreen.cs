using System;
using System.Linq;
using ProbablyStolen.DigitalStorage.Client.Terminal.Features.IOBus;
using ProbablyStolen.DigitalStorage.Client.Terminal.Presentation;
using ProbablyStolen.DigitalStorage.Client.Workbench;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage.Partition;
using ProbablyStolen.DigitalStorage.Platform.Client.Rules;
using ProbablyStolen.DigitalStorage.Platform.Client.Terminal;
using ProbablyStolen.DigitalStorage.Platform.Client.Terminal.Widgets;

namespace ProbablyStolen.DigitalStorage.Platform.Client.Bus;

/// <summary>
/// Edits one rule of a slot with the shared rule detail panel: an item rule of the 9 × 2 list or a global rule. A rule
/// is stored only while it is valid; a new global rule joins the slot the first time it becomes valid.
/// </summary>
internal sealed class IOBusRuleScreen : SubScreen, IRuleDetailHost
{
    private readonly IOBusWindow _owner;
    private readonly bool _global;
    private readonly RuleDetailPanel _panel;
    private RuleDraft? _rule;
    private PopupDropdown? _dropdown;
    private bool _new;
    private readonly float? _scroll;

    internal IOBusRuleScreen(IOBusWindow owner, PartitionRule rule, bool isGlobal, bool isNew) : base(owner)
    {
        _owner = owner;
        _global = isGlobal;
        _new = isNew;
        var sample = rule.DisplayKey == null ? null : CanonicalAttributeSource.Instance.Read(rule.DisplayKey);
        _rule = new RuleDraft(rule, sample);
        Sample = sample;
        Stored = rule;
        _panel = new RuleDetailPanel(this, owner.RuleText, owner.ButtonIcons, owner.Pictures, this);
    }

    private IOBusRuleScreen(IOBusRuleScreen source) : this(source._owner, source.Stored, source._global, source._new)
    {
        _rule = source._rule?.Copy();
        _panel.ShowSample = source._panel.ShowSample;
        _scroll = source._panel.ScrollOffset;
    }

    internal override bool HasTransientInteraction => _dropdown?.IsOpen == true;

    internal override SubScreen CreateLayoutPage() => new IOBusRuleScreen(this);

    internal override void FitPrepared()
    {
        if (_scroll is { } offset) _panel.RestoreScroll(offset);
    }

    public override string ScreenId => IOBusTerminalFeature.RuleScreenId;

    internal override bool FitsContentHeight => true;

    /// <summary>Gets the identifier of the item rule being edited, or null for a global rule.</summary>
    internal string? ItemRuleId => _global ? null : Stored.RuleId;

    private ItemAttributeSet? Sample { get; }

    private PartitionRule Stored { get; set; }

    protected override bool BuildContent(UiComposition builder)
    {
        if (_rule == null || _owner.Draft.Editing == null) return false;
        _dropdown = new PopupDropdown(Window.CustomWindow, Window.Text,
            (text, query) => text.IndexOf(query, StringComparison.CurrentCultureIgnoreCase) >= 0);
        var width = RuleDetailPanel.WidthFor(384f);
        MachinerySection.BeginPanel(builder, Window.Text.Get("partition_rule_title"), width);
        BusSlotOffNote.Add(builder, _owner, width);
        _panel.Build(builder, _rule, Sample, Stored.DisplayKey, _owner.RulePicture(Stored), width);
        builder.End();
        return true;
    }

    RuleDraft? IRuleDetailModel.Detail => _rule;

    bool IRuleDetailModel.CanEdit => Window.IsTopScreen(this) && !_owner.Draft.IsReadOnly && _owner.Draft.Editing != null;

    PopupDropdown? IRuleDetailHost.Dropdown => _dropdown;

    RuleSaveResult IRuleDetailModel.Save()
    {
        if (_rule == null) return RuleSaveResult.Unchanged;
        if (_rule.Validate() != null) return RuleSaveResult.Incomplete;
        var edited = _rule.Complete();
        if (Same(edited.With(slot: Stored.Slot), Stored)) return RuleSaveResult.Unchanged;
        var draft = _owner.Draft;
        var before = StoredRule();
        if (!_global) draft.List?.Replace(edited);
        else if (_new) draft.AddGlobal(edited);
        else draft.ReplaceGlobal(edited);
        // A refused save puts the slot back as it was.
        if (StoredRule() is not { } stored || (before != null && Same(stored, before))) return RuleSaveResult.Failed("bus_save_failed");
        _new = false;
        Stored = stored;
        return RuleSaveResult.Saved;
    }

    void IRuleDetailHost.RebuildPage() => RefreshContent();

    private PartitionRule? StoredRule()
    {
        var draft = _owner.Draft;
        return (_global ? draft.Editing?.GlobalRules : draft.List?.Rules)?.FirstOrDefault(rule => rule.RuleId == Stored.RuleId);
    }

    private static bool Same(PartitionRule left, PartitionRule right) =>
        PartitionRuleCodec.EncodeBus(new[] { left }) == PartitionRuleCodec.EncodeBus(new[] { right });

    public override bool HandleBack()
    {
        if (_dropdown?.IsOpen == true)
        {
            _dropdown.Close();
            return true;
        }

        return false;
    }

    internal override void OnCovered() => _dropdown?.Close();

    internal override void Dispose()
    {
        _dropdown?.Close();
        _dropdown = null;
        _rule = null;
        base.Dispose();
    }
}
