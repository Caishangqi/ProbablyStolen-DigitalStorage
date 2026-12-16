using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using ProbablyStolen.DigitalStorage.Api.Stacks;
using ProbablyStolen.DigitalStorage.Client.Terminal.Features.Partition;
using ProbablyStolen.DigitalStorage.Client.Terminal.Presentation;
using ProbablyStolen.DigitalStorage.Client.Workbench;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage.Fluids;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage.Partition;
using ProbablyStolen.DigitalStorage.Common.Domain.Terminal.Stacking;
using ProbablyStolen.DigitalStorage.Platform.Client.Rules;
using ProbablyStolen.DigitalStorage.Platform.Client.Terminal;
using ProbablyStolen.DigitalStorage.Platform.Client.Terminal.Features.Fluids;
using ProbablyStolen.DigitalStorage.Platform.Client.Terminal.Widgets;
using ProbablyStolen.DigitalStorage.Platform.Localization;
using ProbablyStolen.DigitalStorage.Platform.Native;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace ProbablyStolen.DigitalStorage.Platform.Client;

/// <summary>
/// One rule slot of the fluid rule editor: its conditions, names, color and removal. Conditions no batch can meet are
/// kept and flagged. While the slot's bucket holds liquid it cannot be removed, and a line says why.
/// </summary>
internal sealed class FluidSlotScreen : SubScreen
{
    private const float Gap = 4f;
    private const float LiquidWidth = 156f;
    private const float OperatorWidth = 84f;
    private const float FieldWidth = 72f;
    private const float RangeFieldWidth = 52f;
    private const float RangeSeparatorWidth = 12f;
    private const float SwatchSize = 28f;
    private const int VisibleCards = 4;
    private static readonly Color WarningFill = new(1f, 0.78f, 0.1f, 0.28f);
    private readonly FluidPartitionBoard _owner;
    private PopupDropdown? _dropdown;
    private ScrollRect? _scroll;
    private float? _restoreScroll;
    private FluidPartitionConfig? _displayedConfig;

    internal FluidSlotScreen(FluidPartitionBoard owner) : base(owner.Window) => _owner = owner;

    /// <inheritdoc />
    public override string ScreenId => FluidPartitionTerminalFeature.SlotScreenId;

    internal override bool FitsContentHeight => true;

    internal override bool HasTransientInteraction => _dropdown?.IsOpen == true;

    internal override SubScreen CreateLayoutPage() => new FluidSlotScreen(_owner)
    {
        _restoreScroll = ScrollOffset
    };

    // Keeps the condition list where it was across the redraw that follows each edit.
    internal override void FitPrepared()
    {
        if (_restoreScroll is not { } offset || _scroll == null || _scroll.content == null || _scroll.viewport == null) return;
        LayoutRebuilder.ForceRebuildLayoutImmediate((RectTransform)_scroll.transform);
        _scroll.StopMovement();
        var content = _scroll.content.rect.height;
        var viewport = _scroll.viewport.rect.height;
        var maxOffset = Mathf.Max(0f, content - viewport);
        var clamped = PartitionViewRefreshCoordinator.ClampScrollOffset(offset, content, viewport);
        _scroll.verticalNormalizedPosition = maxOffset <= 0f ? 1f : 1f - clamped / maxOffset;
    }

    private float ScrollOffset => _scroll != null && _scroll.content != null && _scroll.viewport != null
        ? Mathf.Max(0f, _scroll.content.rect.height - _scroll.viewport.rect.height) * (1f - _scroll.verticalNormalizedPosition)
        : 0f;

    protected override bool BuildContent(UiComposition builder)
    {
        var text = Window.Text;
        var width = RuleDetailPanel.WidthFor(384f);
        _dropdown ??= new PopupDropdown(Window.CustomWindow, text,
            (label, query) => label.IndexOf(query, StringComparison.CurrentCultureIgnoreCase) >= 0);
        if (_owner.Editor is not { Selected: { } slot } editor)
        {
            builder.AddWarning(text.Get("fluid_partition_no_slot"));
            return true;
        }

        _displayedConfig = editor.Config;
        var holdsLiquid = editor.HoldsLiquid(slot.SlotId);
        BuildNames(builder, text, slot, width);
        BuildColor(builder, text, slot, width);
        BuildConditions(builder, text, editor, slot, width);
        var remove = builder.AddPointerButton(text.Get("fluid_partition_remove"), Remove);
        TerminalControls.FitWidth(remove, RuleCardWidgets.ControlHeight, width);
        remove.SetInteractable(!holdsLiquid);
        if (holdsLiquid) Note(builder.AddLabel(text.Get("fluid_partition_locked")), width);
        if (_owner.MessageKey is { } message) Note(builder.AddLabel(text.Get(message)), width);
        // The shared dropdown closes on a press outside it only when its page asks every frame.
        var dropdown = _dropdown;
        builder.CurrentContainer.gameObject.AddComponent<TerminalInventoryRefreshHandler>()
            .Initialize(() => dropdown.CloseOnOutsidePress(), hidden: () => dropdown.Close());
        return true;
    }

    public override bool HandleBack()
    {
        if (_dropdown?.IsOpen != true) return false;
        _dropdown.Close();
        return true;
    }

    internal override void OnCovered() => _dropdown?.Close();

    internal override void Publish() => _owner.PublishSlotScreen(this);

    internal override void Dispose()
    {
        if (!Window.IsHostClosing) _owner.ReturnFromSlotScreen();
        DiscardCandidate();
    }

    internal override void DiscardCandidate()
    {
        _dropdown?.Close();
        _dropdown = null;
        _scroll = null;
        base.Dispose();
    }

    private void BuildConditions(UiComposition builder, ModText text, FluidPartitionEditor editor, FluidRuleSlot slot,
        float width)
    {
        MachinerySection.BeginPanel(builder, text.Get("fluid_partition_conditions"), width);
        var cardHeight = RuleCardWidgets.ControlHeight + 2 * RuleCardWidgets.CardPadding;
        RuleCardWidgets.BeginListBox(builder, Gap, width);
        var view = builder.BeginScroll(VisibleCards * (cardHeight + Gap) - Gap);
        var cardWidth = RuleCardWidgets.ConfigureListScroll(view, width - 2 * RuleCardWidgets.ListPadding, Gap,
            slot.Conditions.Count > VisibleCards);
        _scroll = view.Scroll;
        if (slot.Conditions.Count == 0) Note(builder.AddLabel(text.Get("fluid_partition_any")), cardWidth);
        for (var index = 0; index < slot.Conditions.Count; index++) BuildCondition(builder, text, slot, index, cardWidth);
        builder.End();
        builder.End();

        UiButton? add = null;
        add = UiIconButton.AddIcon(builder, Window.ButtonIcons, ButtonIcons.Add, false, () => OpenLiquidPicker(add!),
            RuleCardWidgets.ControlHeight);
        TerminalTooltipPresenter.SetButtonText(add, text.Get("fluid_partition_add_condition"));

        if (editor.Issues() is { Count: > 0 } issues) BuildWarning(builder, text, issues, width);
        if (editor.SampleOf(slot.SlotId) is { } sample) Note(builder.AddLabel(FluidConditionText.Sample(text, sample)), width);
        Note(builder.AddLabel(text.Get("fluid_partition_stored", FluidDropHint.Format(editor.Stored().Total))), width);
        builder.End();
    }

    // A yellow strip, not a refusal: the rule is saved as typed, and hovering it lists why nothing can enter.
    private static void BuildWarning(UiComposition builder, ModText text, IReadOnlyList<FluidRuleIssue> issues, float width)
    {
        builder.BeginRow(Gap, TextAnchor.MiddleLeft);
        var strip = builder.CurrentContainer.gameObject;
        RuleCardWidgets.Fill(strip, WarningFill);
        if (strip.GetComponent<HorizontalLayoutGroup>() is { } row)
            row.padding = new RectOffset((int)RuleCardWidgets.CardPadding, (int)RuleCardWidgets.CardPadding,
                (int)RuleCardWidgets.CardPadding, (int)RuleCardWidgets.CardPadding);
        RuleCardWidgets.FixWidth(strip, width);
        var label = builder.AddLabel(text.Get("fluid_partition_infeasible"));
        Note(label, width - 2 * RuleCardWidgets.CardPadding);
        TerminalTooltipPresenter.SetText(label, string.Join("\n", FluidConditionText.Issues(text, issues)));
        builder.End();
    }

    private void BuildCondition(UiComposition builder, ModText text, FluidRuleSlot slot, int index, float width)
    {
        var condition = slot.Conditions[index];
        var range = condition.Operator == PartitionOperator.Range;
        var valueWidth = !condition.HasThreshold ? 0f : range ? 2 * RangeFieldWidth + RangeSeparatorWidth + 2 * Gap : FieldWidth;
        RuleCardWidgets.BeginCard(builder, Gap, width);
        var available = width - 2 * RuleCardWidgets.CardPadding - OperatorWidth - valueWidth - RuleCardWidgets.ControlHeight -
                        (condition.HasThreshold ? 3 : 2) * Gap;
        var liquidName = NativeLiquid.DisplayName(condition.Key);
        UiButton? field = null;
        field = PopupDropdown.AddField(builder, liquidName, Mathf.Min(LiquidWidth, available), () => OpenLiquids(field!, slot, index));
        TerminalTooltipPresenter.SetButtonText(field, liquidName);
        UiButton? operatorField = null;
        operatorField = PopupDropdown.AddField(builder, FluidConditionText.Operator(text, condition.Operator), OperatorWidth,
            () => OpenOperators(operatorField!, text, condition, index));

        if (range)
        {
            AddThreshold(builder, condition.PartsPerMillion, RangeFieldWidth,
                ppm => Edit(current => current.ReplaceCondition(index, condition.Key, condition.Operator, ppm, condition.UpperPartsPerMillion)));
            var separator = builder.AddLabel("~");
            RuleCardWidgets.SetSize(separator, RangeSeparatorWidth, RuleCardWidgets.ControlHeight);
            AddThreshold(builder, condition.UpperPartsPerMillion, RangeFieldWidth,
                ppm => Edit(current => current.ReplaceCondition(index, condition.Key, condition.Operator, condition.PartsPerMillion, ppm)));
        }
        else if (condition.HasThreshold)
        {
            AddThreshold(builder, condition.PartsPerMillion, FieldWidth,
                ppm => Edit(current => current.ReplaceCondition(index, condition.Key, condition.Operator, ppm)));
        }

        var remove = UiIconButton.AddIcon(builder, Window.ButtonIcons, "button_delete", false,
            () => Edit(current => current.RemoveCondition(index)), RuleCardWidgets.ControlHeight);
        TerminalTooltipPresenter.SetButtonText(remove, text.Get("fluid_partition_remove_condition"));
        builder.End();
    }

    private void AddThreshold(UiComposition builder, int ppm, float width, Action<int> commit)
    {
        var input = builder.AddInput("%", FluidConditionText.Percent(ppm), onChanged: typed =>
        {
            if (FluidConditionText.TryPartsPerMillion(typed, out var value)) commit(value);
            else
            {
                _owner.Refuse("fluid_partition_invalid");
                RefreshContent();
            }
        });
        RuleCardWidgets.SetSize(input, width, RuleCardWidgets.ControlHeight);
    }

    private void BuildNames(UiComposition builder, ModText text, FluidRuleSlot slot, float width)
    {
        MachinerySection.BeginPanel(builder, text.Get("fluid_partition_names"), width);
        var partition = builder.AddInput(text.Get("fluid_partition_name"), slot.PartitionName,
            onChanged: typed => Edit(current => current.SetNames(typed ?? string.Empty, slot.TerminalName)));
        RuleCardWidgets.SetSize(partition, width, RuleCardWidgets.ControlHeight);
        var terminal = builder.AddInput(text.Get("fluid_partition_terminal_name"), slot.TerminalName ?? string.Empty,
            onChanged: typed => Edit(current =>
                current.SetNames(slot.PartitionName, string.IsNullOrWhiteSpace(typed) ? null : typed)));
        RuleCardWidgets.SetSize(terminal, width, RuleCardWidgets.ControlHeight);
        builder.AddToggle(text.Get("fluid_partition_auto_name"), slot.AutoNameEnabled,
            on => Edit(current => current.SetAutoName(on, slot.AutoNameMax)));
        builder.BeginRow(Gap, TextAnchor.MiddleLeft);
        var label = builder.AddLabel(text.Get("fluid_partition_auto_name_max"));
        RuleCardWidgets.Ellipsis(label);
        var max = builder.AddInput("3", slot.AutoNameMax.ToString(CultureInfo.InvariantCulture), onChanged: typed =>
        {
            if (int.TryParse(typed, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value))
                Edit(current => current.SetAutoName(slot.AutoNameEnabled, value));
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
            () => Edit(current => current.SetColor(FluidColorMode.Auto, slot.CustomRgb)));
        RuleCardWidgets.SetSize(auto, (width - Gap) / 2f, RuleCardWidgets.ControlHeight);
        TabChoice.Style(auto, slot.ColorMode == FluidColorMode.Auto);
        var custom = builder.AddPointerButton(text.Get("fluid_partition_color_custom"),
            () => Edit(current => current.SetColor(FluidColorMode.Custom, slot.CustomRgb ?? StackingMarker.Presets[0].Rgb)));
        RuleCardWidgets.SetSize(custom, (width - Gap) / 2f, RuleCardWidgets.ControlHeight);
        TabChoice.Style(custom, slot.ColorMode == FluidColorMode.Custom);
        builder.End();
        if (slot.ColorMode == FluidColorMode.Custom && slot.CustomRgb is { } rgb)
        {
            builder.BeginRow(Gap, TextAnchor.MiddleLeft);
            ColorSwatches.AddPreview(builder, ColorOf(rgb), SwatchSize);
            ColorSwatches.AddPresets(builder, rgb, SwatchSize, marker => ColorOf(marker.Rgb),
                marker => Edit(current => current.SetColor(FluidColorMode.Custom, marker.Rgb)));
            builder.End();
            var hex = builder.AddInput("#RRGGBB", "#" + rgb.ToString("X6", CultureInfo.InvariantCulture), onChanged: typed =>
            {
                if (StackingMarker.TryParse(typed, out var marker))
                    Edit(current => current.SetColor(FluidColorMode.Custom, marker.Rgb));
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

    private void OpenLiquids(UiButton field, FluidRuleSlot slot, int index)
    {
        if (_dropdown == null || !Window.IsTopScreen(this)) return;
        if (_dropdown.IsOpenFor(field))
        {
            _dropdown.Close();
            return;
        }

        var condition = slot.Conditions[index];
        var liquids = Liquids(slot);
        var options = liquids.Select(key => new DropdownOption(NativeLiquid.DisplayName(key))).ToArray();
        var selected = liquids.ToList().IndexOf(condition.Key);
        _dropdown.Open(field, options, selected, chosen =>
                Edit(current => current.ReplaceCondition(index, liquids[chosen], condition.Operator, condition.PartsPerMillion,
                    condition.UpperPartsPerMillion)),
            new PopupDropdownSettings(searchPlaceholder: Window.Text.Get("fluid_partition_search")));
    }

    private void OpenOperators(UiButton field, ModText text, FluidCondition condition, int index)
    {
        if (_dropdown == null || !Window.IsTopScreen(this)) return;
        if (_dropdown.IsOpenFor(field))
        {
            _dropdown.Close();
            return;
        }

        var operators = FluidCondition.Operators;
        var options = operators.Select(op => new DropdownOption(FluidConditionText.Operator(text, op))).ToArray();
        _dropdown.Open(field, options, operators.ToList().IndexOf(condition.Operator), chosen =>
        {
            var (lower, upper) = DefaultBounds(operators[chosen], condition);
            Edit(current => current.ReplaceCondition(index, condition.Key, operators[chosen], lower, upper));
        });
    }

    // Every liquid the game registers can be picked; each picked one adds a presence condition.
    private void OpenLiquidPicker(UiButton anchor)
    {
        if (_dropdown == null || !Window.IsTopScreen(this) || _owner.Editor?.Selected is not { } slot) return;
        if (_dropdown.IsOpenFor(anchor))
        {
            _dropdown.Close();
            return;
        }

        var text = Window.Text;
        var liquids = Liquids(slot);
        var options = liquids.Select(key =>
        {
            var name = NativeLiquid.DisplayName(key);
            return new DropdownOption(name, searchLabel: name + " " + key.LiquidId);
        }).ToList();
        _dropdown.OpenChecklist(anchor, options, liquids.Select(_ => false).ToList(),
            count => text.Get("fluid_partition_add_liquids_confirm", count), chosen =>
            {
                if (chosen.Count > 0) Edit(current => current.AddLiquids(chosen.Select(index => liquids[index])));
            }, new PopupDropdownSettings(searchPlaceholder: text.Get("fluid_partition_search")));
    }

    // The game's liquids by name, and any condition's liquid this game does not know, so the condition can still show it.
    private static IReadOnlyList<FluidKey> Liquids(FluidRuleSlot slot) => NativeLiquid.Known()
        .Concat(slot.Conditions.Select(condition => condition.Key))
        .Distinct()
        .OrderBy(NativeLiquid.DisplayName, StringComparer.CurrentCultureIgnoreCase)
        .ToArray();

    private void Edit(Func<FluidPartitionEditor, FluidEditorOutcome> edit)
    {
        if (!CanApply()) return;
        _owner.Apply(edit);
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

    // A new operator keeps the bound the player already typed where it still means something.
    private static (int Lower, int Upper) DefaultBounds(PartitionOperator next, FluidCondition current)
    {
        var lower = current.Operator is PartitionOperator.Gt or PartitionOperator.Ge or PartitionOperator.Range ? current.PartsPerMillion : 0;
        var upper = current.Operator switch
        {
            PartitionOperator.Range => current.UpperPartsPerMillion,
            PartitionOperator.Lt or PartitionOperator.Le => current.PartsPerMillion,
            _ => FluidCondition.Million,
        };
        return next switch
        {
            PartitionOperator.Gt or PartitionOperator.Ge => (lower, 0),
            PartitionOperator.Lt or PartitionOperator.Le => (upper, 0),
            PartitionOperator.Range => (Math.Min(lower, upper), upper),
            _ => (0, 0),
        };
    }

    private static Color ColorOf(int rgb) => new Color32((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb, 255);

    private static void Note(UiText label, float width)
    {
        if (label.Text != null)
        {
            label.Text.fontSize = 14f;
            label.Text.enableWordWrapping = true;
            label.Text.overflowMode = TextOverflowModes.Overflow;
        }

        TerminalControls.SetSize(label, width, -1f);
    }
}
