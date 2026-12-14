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
    private bool _rendering;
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
        _panel = new RuleDetailPanel(owner.RuleText, owner.ButtonIcons, owner.Pictures, this);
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

    internal override float MinimumContentWidth => 468f;
    internal override bool FitsContentHeight => true;

    /// <summary>Gets the identifier of the item rule being edited, or null for a global rule.</summary>
    internal string? ItemRuleId => _global ? null : Stored.RuleId;

    private ItemAttributeSet? Sample { get; }

    private PartitionRule Stored { get; set; }

    protected override bool BuildContent(UiComposition builder)
    {
        if (_rule == null || _owner.Draft.Editing == null) return false;
        _rendering = true;
        try
        {
            _dropdown = new PopupDropdown(Window.CustomWindow, Window.Text,
                (text, query) => text.IndexOf(query, StringComparison.CurrentCultureIgnoreCase) >= 0);
            var width = RuleDetailPanel.WidthFor(384f);
            MachinerySection.BeginPanel(builder, Window.Text.Get("partition_rule_title"), width);
            _panel.Build(builder, _rule, Sample, Stored.DisplayKey, _owner.RulePicture(Stored), width);
            builder.End();
        }
        finally { _rendering = false; }
        return true;
    }

    RuleDraft? IRuleDetailHost.Detail => _rule;

    bool IRuleDetailHost.IsActive => !_owner.Draft.IsReadOnly && _owner.Draft.Editing != null;

    bool IRuleDetailHost.IsRendering => _rendering || !Window.IsTopScreen(this);

    CustomUIWindow? IRuleDetailHost.Window => Window.CustomWindow;

    PopupDropdown? IRuleDetailHost.Dropdown => _dropdown;

    void IRuleDetailHost.Save()
    {
        if (_rule == null || _owner.Draft.IsReadOnly || _rule.Validate() != null) return;
        var edited = _rule.Complete();
        var positionAdjusted = edited.With(slot: Stored.Slot);
        if (PartitionRuleCodec.EncodeBus(new[] { positionAdjusted }) == PartitionRuleCodec.EncodeBus(new[] { Stored })) return;
        var draft = _owner.Draft;
        bool saved;
        if (!_global) saved = Replace(edited);
        else if (_new) saved = draft.AddGlobal(edited);
        else saved = draft.ReplaceGlobal(edited);
        if (!saved) return;
        _new = false;
        Stored = (_global ? draft.Editing?.GlobalRules.FirstOrDefault(rule => rule.RuleId == edited.RuleId) : draft.List?.Rules.FirstOrDefault(rule => rule.RuleId == edited.RuleId)) ?? edited;
    }

    private bool Replace(PartitionRule edited)
    {
        var list = _owner.Draft.List;
        if (list == null || list.Rules.All(rule => rule.RuleId != edited.RuleId)) return false;
        list.Replace(edited);
        return true;
    }

    void IRuleDetailHost.Refresh() => RefreshContent();

    void IRuleDetailHost.Rerender() => RefreshContent();

    Action IRuleDetailHost.CaptureGeometry() => Window.CaptureGeometry();

    void IRuleDetailHost.WarnRedraw(string warning) => Window.WriteWarning(warning);

    void IRuleDetailHost.FitContent() => Window.FitSubScreenContent(this);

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
