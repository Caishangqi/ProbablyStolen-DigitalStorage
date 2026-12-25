using System.Collections.Generic;
using ProbablyStolen.DigitalStorage.Client.Machines.Bus;
using ProbablyStolen.DigitalStorage.Client.Terminal.Features.IOBus;
using ProbablyStolen.DigitalStorage.Client.Terminal.Presentation;
using ProbablyStolen.DigitalStorage.Client.Workbench;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage.Fluids;
using ProbablyStolen.DigitalStorage.Platform.Client.Rules;
using ProbablyStolen.DigitalStorage.Platform.Client.Terminal;
using ProbablyStolen.DigitalStorage.Platform.Client.Terminal.Widgets;

namespace ProbablyStolen.DigitalStorage.Platform.Client.Bus;

/// <summary>
/// Edits one fluid rule of a slot. A new rule is stored with its first condition, and every later change at once.
/// </summary>
internal sealed class IOBusFluidRuleScreen : SubScreen, IFluidConditionHost
{
    private readonly IOBusWindow _owner;
    private readonly BusFluidRuleEditor _editor;
    private readonly FluidConditionPanel _panel;
    private string? _message;
    private RuleHeader? _header;
    private UiText? _count;
    private UiRegion? _messageRegion;

    internal IOBusFluidRuleScreen(IOBusWindow owner, string ruleId, int origin = 0)
        : this(owner, new BusFluidRuleEditor(owner.Draft, ruleId, origin), null)
    {
    }

    private IOBusFluidRuleScreen(IOBusWindow owner, BusFluidRuleEditor editor, string? message) : base(owner)
    {
        _owner = owner;
        _editor = editor;
        _message = message;
        _panel = new FluidConditionPanel(owner, this, this);
    }

    public override string ScreenId => IOBusTerminalFeature.FluidRuleScreenId;

    internal override bool FitsContentHeight => true;

    internal override bool HasTransientInteraction => _panel.IsOpen;

    /// <summary>Gets the stored rule's identifier, or null while a new rule has no condition.</summary>
    internal string? StoredRuleId => _editor.Rule?.RuleId;

    internal override SubScreen CreateLayoutPage()
    {
        var page = new IOBusFluidRuleScreen(_owner, _editor, _message);
        page._panel.Continue(_panel);
        return page;
    }

    internal override void FitPrepared() => _panel.RestoreScroll();

    protected override bool BuildContent(UiComposition builder)
    {
        if (!_owner.Draft.EditsFluids) return false;
        var text = Window.Text;
        var width = RuleDetailPanel.WidthFor(384f);
        MachinerySection.BeginPanel(builder, text.Get("bus_fluid_rule_title"), width);
        BusSlotOffNote.Add(builder, _owner, width);
        _header = RulePageParts.BuildHeader(builder, _owner.Pictures, Picture(), text.Get("partition_rule_name"), _editor.Name, width,
            value =>
            {
                if (!Window.IsTopScreen(this) || _owner.Draft.IsReadOnly) return;
                if (_editor.SetName(value))
                {
                    Show(null);
                    return;
                }

                _header?.ShowName(_editor.Name);
                Show((value?.Trim().Length ?? 0) > FluidRuleSlot.MaxNameLength ? "fluid_partition_invalid" : "bus_save_failed");
            });
        _count = PageTitle.Add(builder, text.Get("partition_all_conditions"), width, CountText(_editor.Conditions.Count));
        _panel.Build(builder, width, text.Get("bus_fluid_rule_empty"));
        _messageRegion = UiRegion.Add(builder, this, "bus_fluid_rule_message", region =>
        {
            if (_message != null) FluidConditionPanel.Note(region.AddLabel(Window.Text.Get(_message)), width);
        });
        builder.End();
        return true;
    }

    IReadOnlyList<FluidConditionRow> IFluidConditionModel.Rows => _editor.Rows;

    FluidMixture? IFluidConditionModel.Sample => _editor.Rule?.Sample;

    IReadOnlyList<FluidRuleIssue> IFluidConditionModel.Issues => _editor.Issues;

    bool IFluidConditionModel.CanEdit => Window.IsTopScreen(this) && !_owner.Draft.IsReadOnly && _owner.Draft.EditsFluids;

    bool IFluidConditionModel.Add(IReadOnlyList<FluidCondition> conditions) => Stored(_editor.AddConditions(conditions));

    bool IFluidConditionModel.Replace(RowId id, FluidCondition condition) => Stored(_editor.Replace(id, condition));

    bool IFluidConditionModel.Remove(RowId id) => Stored(_editor.Remove(id));

    void IFluidConditionModel.Refuse(string messageKey) => Show(messageKey);

    void IFluidConditionHost.ShowAround(FluidConditionState state)
    {
        _count?.SetText(CountText(state.Rows.Count));
        _header?.ShowPicture(Picture());
    }

    private string CountText(int count) => Window.Text.Get("partition_condition_count", count);

    private ItemPicture? Picture() => _editor.Rule is { } rule ? _owner.FluidPicture(rule) : null;

    private bool Stored(string? refusal)
    {
        Show(refusal);
        return refusal == null;
    }

    private void Show(string? message)
    {
        if (_message == message) return;
        _message = message;
        _messageRegion?.Request();
    }

    public override bool HandleBack() => _panel.Close();

    internal override void OnCovered() => _panel.Close();

    internal override void Dispose()
    {
        _panel.Dispose();
        base.Dispose();
    }
}
