using System;
using System.Collections.Generic;
using System.Linq;
using ProbablyStolen.DigitalStorage.Client.Machines.Bus;
using ProbablyStolen.DigitalStorage.Client.Terminal.Features.IOBus;
using ProbablyStolen.DigitalStorage.Client.Terminal.Presentation;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage.Fluids;
using ProbablyStolen.DigitalStorage.Platform.Client.Rules;
using ProbablyStolen.DigitalStorage.Platform.Client.Terminal;
using ProbablyStolen.DigitalStorage.Platform.Client.Terminal.Widgets;
using UnityEngine.UI;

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
    private IReadOnlyList<FluidCondition> _displayed = Array.Empty<FluidCondition>();

    internal IOBusFluidRuleScreen(IOBusWindow owner, string ruleId, int origin = 0)
        : this(owner, new BusFluidRuleEditor(owner.Draft, ruleId, origin), null)
    {
    }

    private IOBusFluidRuleScreen(IOBusWindow owner, BusFluidRuleEditor editor, string? message) : base(owner)
    {
        _owner = owner;
        _editor = editor;
        _message = message;
        _panel = new FluidConditionPanel(owner, this);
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
        _displayed = _editor.Conditions;
        MachinerySection.BeginPanel(builder, text.Get("bus_fluid_rule_title"), width);
        RulePageParts.BuildHeader(builder, _owner.Pictures, new List<Image>(), _editor.Rule is { } rule ? _owner.FluidPicture(rule) : null,
            text.Get("partition_rule_name"), _editor.Name, width, value =>
            {
                if (!Window.IsTopScreen(this) || _owner.Draft.IsReadOnly) return;
                if (!_editor.SetName(value) && (value?.Trim().Length ?? 0) > FluidRuleSlot.MaxNameLength) Show("fluid_partition_invalid");
            });
        PageTitle.Add(builder, text.Get("partition_all_conditions"), width, text.Get("partition_condition_count", _displayed.Count));
        _panel.Build(builder, width, text.Get("bus_fluid_rule_empty"), _editor.Issues);
        if (_message != null) FluidConditionPanel.Note(builder.AddLabel(text.Get(_message)), width);
        builder.End();
        return true;
    }

    IReadOnlyList<FluidCondition> IFluidConditionHost.Conditions => _editor.Conditions;

    bool IFluidConditionHost.CanEdit => Window.IsTopScreen(this) && !_owner.Draft.IsReadOnly && _owner.Draft.EditsFluids &&
        _displayed.SequenceEqual(_editor.Conditions);

    FluidMixture? IFluidConditionHost.Sample => _editor.Rule?.Sample;

    void IFluidConditionHost.AddConditions(IReadOnlyList<FluidCondition> conditions) => Show(_editor.AddConditions(conditions));

    void IFluidConditionHost.ReplaceCondition(int index, FluidCondition condition) => Show(_editor.Replace(index, condition));

    void IFluidConditionHost.RemoveCondition(int index) => Show(_editor.Remove(index));

    void IFluidConditionHost.RefuseCondition(string messageKey) => Show(messageKey);

    void IFluidConditionHost.RefreshPage() => RefreshContent();

    private void Show(string? message)
    {
        _message = message;
        RefreshContent();
    }

    public override bool HandleBack() => _panel.Close();

    internal override void OnCovered() => _panel.Close();

    internal override void Dispose()
    {
        _panel.Dispose();
        base.Dispose();
    }
}
