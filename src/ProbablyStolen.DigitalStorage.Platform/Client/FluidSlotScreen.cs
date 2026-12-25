using System;
using System.Collections.Generic;
using System.Globalization;
using ProbablyStolen.DigitalStorage.Client.Terminal.Features.Partition;
using ProbablyStolen.DigitalStorage.Client.Terminal.Presentation;
using ProbablyStolen.DigitalStorage.Client.Workbench;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage.Fluids;
using ProbablyStolen.DigitalStorage.Common.Domain.Terminal.Stacking;
using ProbablyStolen.DigitalStorage.Platform.Client.Rules;
using ProbablyStolen.DigitalStorage.Platform.Client.Terminal;
using ProbablyStolen.DigitalStorage.Platform.Client.Terminal.Features.Fluids;
using ProbablyStolen.DigitalStorage.Platform.Client.Terminal.Widgets;
using ProbablyStolen.DigitalStorage.Platform.Localization;
using ProbablyStolen.DigitalStorage.Platform.Native;
using UnityEngine;
using UnityEngine.UI;

namespace ProbablyStolen.DigitalStorage.Platform.Client;

/// <summary>
/// One rule slot of the fluid rule editor: its conditions, names, color and removal. Conditions no batch can meet are
/// kept and flagged. While the slot's bucket holds liquid it cannot be removed, and a line says why.
/// </summary>
internal sealed class FluidSlotScreen : SubScreen, IFluidConditionHost
{
    private const float Gap = 4f;
    private const float FieldWidth = 72f;
    private const float SwatchSize = 28f;
    private readonly FluidPartitionBoard _owner;
    private readonly FluidConditionPanel _panel;
    private FluidPartitionConfig? _displayedConfig;
    private UiText? _count;
    private UiRegion? _message;

    internal FluidSlotScreen(FluidPartitionBoard owner) : base(owner.Window)
    {
        _owner = owner;
        _panel = new FluidConditionPanel(owner.Window, this, this);
    }

    /// <inheritdoc />
    public override string ScreenId => FluidPartitionTerminalFeature.SlotScreenId;

    internal override bool FitsContentHeight => true;

    internal override bool HasTransientInteraction => _panel.IsOpen;

    internal override SubScreen CreateLayoutPage()
    {
        var page = new FluidSlotScreen(_owner);
        page._panel.Continue(_panel);
        return page;
    }

    internal override void FitPrepared() => _panel.RestoreScroll();

    protected override bool BuildContent(UiComposition builder)
    {
        var text = Window.Text;
        var width = RuleDetailPanel.WidthFor(384f);
        if (_owner.Editor is not { Selected: { } slot } editor)
        {
            TerminalControls.Wrap(builder.AddWarning(text.Get("fluid_partition_no_slot")), width);
            return true;
        }

        _displayedConfig = editor.Config;
        var holdsLiquid = editor.HoldsLiquid(slot.SlotId);
        BuildNames(builder, text, slot, width);
        BuildColor(builder, text, slot, width);
        if (slot.IsDamaged) BuildDamaged(builder, text, width);
        MachinerySection.BeginPanel(builder, text.Get("partition_all_conditions"), width,
            CountText(slot.Conditions.Count), out _count);
        _panel.Build(builder, width, text.Get(slot.IsDamaged ? "fluid_partition_damaged" : "fluid_partition_any"));
        FluidConditionPanel.Note(builder.AddLabel(text.Get("fluid_partition_stored", FluidDropHint.Format(editor.Stored().Total))), width);
        builder.End();
        var remove = builder.AddPointerButton(text.Get("fluid_partition_remove"), Remove);
        TerminalControls.FitWidth(remove, RuleCardWidgets.ControlHeight, width);
        remove.SetInteractable(!holdsLiquid);
        if (holdsLiquid) FluidConditionPanel.Note(builder.AddLabel(text.Get("fluid_partition_locked")), width);
        _message = UiRegion.Add(builder, this, "fluid_slot_message", region =>
        {
            if (_owner.MessageKey is { } message) FluidConditionPanel.Note(region.AddLabel(Window.Text.Get(message)), width);
        });
        return true;
    }

    public override bool HandleBack() => _panel.Close();

    internal override void OnCovered() => _panel.Close();

    internal override void Publish() => _owner.PublishSlotScreen(this);

    internal override void Dispose()
    {
        if (!Window.IsHostClosing) _owner.ReturnFromSlotScreen();
        DiscardCandidate();
    }

    internal override void DiscardCandidate()
    {
        _panel.Dispose();
        base.Dispose();
    }

    IReadOnlyList<FluidConditionRow> IFluidConditionModel.Rows => _owner.Editor?.Rows ?? Array.Empty<FluidConditionRow>();

    FluidMixture? IFluidConditionModel.Sample =>
        _owner.Editor is { Selected: { } slot } editor ? editor.SampleOf(slot.SlotId) : null;

    IReadOnlyList<FluidRuleIssue> IFluidConditionModel.Issues => _owner.Editor?.Issues() ?? Array.Empty<FluidRuleIssue>();

    bool IFluidConditionModel.CanEdit => CanApply();

    bool IFluidConditionModel.Add(IReadOnlyList<FluidCondition> conditions) => EditConditions(current => current.AddConditions(conditions));

    bool IFluidConditionModel.Replace(RowId id, FluidCondition condition) =>
        EditConditions(current => current.ReplaceCondition(id, condition));

    bool IFluidConditionModel.Remove(RowId id) => EditConditions(current => current.RemoveCondition(id));

    void IFluidConditionModel.Refuse(string messageKey) => _owner.Refuse(messageKey);

    void IFluidConditionHost.ShowAround(FluidConditionState state)
    {
        _count?.SetText(CountText(state.Rows.Count));
        _message?.Request();
    }

    private string CountText(int count) => Window.Text.Get("partition_condition_count", count);

    private bool EditConditions(Func<FluidPartitionEditor, FluidEditorOutcome> edit)
    {
        if (!CanApply()) return false;
        var wasDamaged = _owner.Editor?.Selected?.IsDamaged == true;
        var saved = Apply(edit);
        // New conditions replace a damaged rule, whose notice and reset button go with it.
        if (saved && wasDamaged) RefreshContent();
        return saved;
    }

    // The page shows its own edits, so only a change from elsewhere makes it outdated.
    private bool Apply(Func<FluidPartitionEditor, FluidEditorOutcome> edit)
    {
        var saved = _owner.Apply(edit);
        _displayedConfig = _owner.Editor?.Config;
        return saved;
    }

    // The bucket stays readable and its liquid can be taken out; only the rule that decided what enters is gone.
    private void BuildDamaged(UiComposition builder, ModText text, float width)
    {
        TerminalControls.Wrap(builder.AddWarning(text.Get("fluid_partition_damaged")), width);
        var reset = builder.AddPointerButton(text.Get("fluid_partition_reset"), () => Edit((current, _) => current.ResetDamaged()));
        TerminalControls.FitWidth(reset, RuleCardWidgets.ControlHeight, width);
        TerminalTooltipPresenter.SetButtonText(reset, text.Get("fluid_partition_reset_tip"));
    }

    private void BuildNames(UiComposition builder, ModText text, FluidRuleSlot slot, float width)
    {
        MachinerySection.BeginPanel(builder, text.Get("fluid_partition_names"), width);
        var partition = builder.AddInput(text.Get("fluid_partition_name"), slot.PartitionName,
            onChanged: typed => Edit((current, now) => current.SetNames(typed ?? string.Empty, now.TerminalName)));
        RuleCardWidgets.SetSize(partition, width, RuleCardWidgets.ControlHeight);
        var terminal = builder.AddInput(text.Get("fluid_partition_terminal_name"), slot.TerminalName ?? string.Empty,
            onChanged: typed => Edit((current, now) =>
                current.SetNames(now.PartitionName, string.IsNullOrWhiteSpace(typed) ? null : typed)));
        RuleCardWidgets.SetSize(terminal, width, RuleCardWidgets.ControlHeight);
        builder.AddToggle(text.Get("fluid_partition_auto_name"), slot.AutoNameEnabled,
            on => Edit((current, now) => current.SetAutoName(on, now.AutoNameMax)));
        builder.BeginRow(Gap, TextAnchor.MiddleLeft);
        var label = builder.AddLabel(text.Get("fluid_partition_auto_name_max"));
        RuleCardWidgets.Ellipsis(label);
        var max = builder.AddInput("3", slot.AutoNameMax.ToString(CultureInfo.InvariantCulture), onChanged: typed =>
        {
            if (int.TryParse(typed, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value))
                Edit((current, now) => current.SetAutoName(now.AutoNameEnabled, value));
            else
            {
                _owner.Refuse("fluid_partition_invalid");
                RefreshContent();
            }
        });
        RuleCardWidgets.SetSize(max, FieldWidth, RuleCardWidgets.ControlHeight);
        builder.End();
        builder.End();
    }

    private void BuildColor(UiComposition builder, ModText text, FluidRuleSlot slot, float width)
    {
        MachinerySection.BeginPanel(builder, text.Get("fluid_partition_color"), width);
        builder.BeginRow(Gap, TextAnchor.MiddleLeft);
        var auto = builder.AddPointerButton(text.Get("fluid_partition_color_auto"),
            () => Edit((current, now) => current.SetColor(FluidColorMode.Auto, now.CustomRgb)));
        RuleCardWidgets.SetSize(auto, (width - Gap) / 2f, RuleCardWidgets.ControlHeight);
        TabChoice.Style(auto, slot.ColorMode == FluidColorMode.Auto);
        var custom = builder.AddPointerButton(text.Get("fluid_partition_color_custom"),
            () => Edit((current, now) => current.SetColor(FluidColorMode.Custom, now.CustomRgb ?? StackingMarker.Presets[0].Rgb)));
        RuleCardWidgets.SetSize(custom, (width - Gap) / 2f, RuleCardWidgets.ControlHeight);
        TabChoice.Style(custom, slot.ColorMode == FluidColorMode.Custom);
        builder.End();
        if (slot.ColorMode == FluidColorMode.Custom && slot.CustomRgb is { } rgb)
        {
            builder.BeginRow(Gap, TextAnchor.MiddleLeft);
            ColorSwatches.AddPreview(builder, ColorOf(rgb), SwatchSize);
            ColorSwatches.AddPresets(builder, rgb, SwatchSize, marker => ColorOf(marker.Rgb),
                marker => Edit((current, _) => current.SetColor(FluidColorMode.Custom, marker.Rgb)));
            builder.End();
            var hex = builder.AddInput("#RRGGBB", "#" + rgb.ToString("X6", CultureInfo.InvariantCulture), onChanged: typed =>
            {
                if (StackingMarker.TryParse(typed, out var marker))
                    Edit((current, _) => current.SetColor(FluidColorMode.Custom, marker.Rgb));
                else
                {
                    _owner.Refuse("fluid_partition_invalid");
                    RefreshContent();
                }
            });
            RuleCardWidgets.SetSize(hex, FieldWidth * 1.5f, RuleCardWidgets.ControlHeight);
        }

        builder.End();
    }

    // Reads the slot as it is now: another field may have been saved since the page was built.
    private void Edit(Func<FluidPartitionEditor, FluidRuleSlot, FluidEditorOutcome> edit)
    {
        if (!CanApply() || _owner.Editor?.Selected is not { } now) return;
        Apply(current => edit(current, now));
        RefreshContent();
    }

    private void Remove()
    {
        if (!CanApply()) return;
        if (_owner.Apply(current => current.RemoveSelected())) Window.PopScreen();
        else RefreshContent();
    }

    private bool CanApply() => Window.IsTopScreen(this) && _displayedConfig != null &&
        ReferenceEquals(_displayedConfig, _owner.Editor?.Config);

    private static Color ColorOf(int rgb) => new Color32((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb, 255);
}
