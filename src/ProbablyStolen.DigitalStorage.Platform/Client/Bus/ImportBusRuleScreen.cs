using System.Linq;
using ProbablyStolen.DigitalStorage.Client.Terminal.Features.ImportBus;
using ProbablyStolen.DigitalStorage.Client.Terminal.Presentation;
using ProbablyStolen.DigitalStorage.Client.Workbench;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage.Partition;
using ProbablyStolen.DigitalStorage.Platform.Client.Rules;
using ProbablyStolen.DigitalStorage.Platform.Client.Terminal;

namespace ProbablyStolen.DigitalStorage.Platform.Client.Bus;

/// <summary>
/// Edits one rule of a slot with the shared rule detail panel: an item rule of the 9 × 2 list or a global rule. A rule
/// is stored only while it is valid; a new global rule joins the slot the first time it becomes valid.
/// </summary>
internal sealed class ImportBusRuleScreen : SubScreen, IRuleDetailHost
{
    private readonly ImportBusWindow _owner;
    private readonly bool _global;
    private readonly RuleDetailPanel _panel;
    private RuleDraft? _rule;
    private PopupDropdown? _dropdown;
    private bool _new;
    private bool _rendering;

    internal ImportBusRuleScreen(ImportBusWindow owner, PartitionRule rule, bool isGlobal, bool isNew) : base(owner)
    {
        _owner = owner;
        _global = isGlobal;
        _new = isNew;
        var sample = rule.DisplayKey == null ? null : CanonicalAttributeSource.Instance.Read(rule.DisplayKey);
        _rule = new RuleDraft(rule, sample);
        Sample = sample;
        Stored = rule;
        // The bus window's left dock holds the back button of this page.
        _panel = new RuleDetailPanel(owner.RuleText, owner.ButtonIcons, owner.Pictures, this, drawsBack: false);
    }

    public override string ScreenId => ImportBusTerminalFeature.RuleScreenId;

    internal override bool FitsContent => true;

    private ItemAttributeSet? Sample { get; }

    private PartitionRule Stored { get; set; }

    protected override bool BuildContent(CustomUIBuilder builder)
    {
        if (_rule == null || _owner.Draft.Editing == null) return false;
        _rendering = true;
        try
        {
            _dropdown?.Close();
            _dropdown = new PopupDropdown(Window.CustomWindow,
                (text, query) => text.IndexOf(query, System.StringComparison.CurrentCultureIgnoreCase) >= 0);
            _panel.Build(builder, _rule, Sample, Stored.DisplayKey, _owner.Picture(Stored.DisplayKey),
                TerminalWindowMetrics.GetGridWidth(_owner.SlotMetrics));
        }
        finally { _rendering = false; }
        return true;
    }

    RuleDraft? IRuleDetailHost.Detail => _rule;

    bool IRuleDetailHost.IsActive => !_owner.Draft.IsReadOnly && _owner.Draft.Editing != null;

    bool IRuleDetailHost.IsRendering => _rendering;

    CustomUIWindow? IRuleDetailHost.Window => Window.CustomWindow;

    PopupDropdown? IRuleDetailHost.Dropdown => _dropdown;

    void IRuleDetailHost.Back() => Window.PopScreen();

    void IRuleDetailHost.Save()
    {
        if (_rule == null || _owner.Draft.IsReadOnly || _rule.Validate() != null) return;
        var edited = _rule.Complete();
        if (PartitionRuleCodec.Encode(new[] { edited.With(slot: Stored.Slot) }) == PartitionRuleCodec.Encode(new[] { Stored })) return;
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

    void IRuleDetailHost.Refresh()
    {
        if (!RefreshScreen()) Window.PopScreen();
    }

    void IRuleDetailHost.Rerender()
    {
        if (!RefreshScreen()) Window.PopScreen();
    }

    void IRuleDetailHost.FitHeight() => Window.FitSubScreenContent(this);

    private bool RefreshScreen()
    {
        var offset = _panel.ScrollOffset;
        RefreshContent();
        _panel.RestoreScroll(offset);
        return _rule != null;
    }

    public override bool HandleBack()
    {
        if (_dropdown?.IsOpen == true)
        {
            _dropdown.Close();
            return true;
        }

        return false;
    }

    internal override void Dispose()
    {
        _dropdown?.Close();
        _dropdown = null;
        _rule = null;
        base.Dispose();
    }
}
