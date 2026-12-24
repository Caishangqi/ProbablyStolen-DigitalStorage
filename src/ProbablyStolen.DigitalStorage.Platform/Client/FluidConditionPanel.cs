using System;
using System.Collections.Generic;
using System.Linq;
using ProbablyStolen.DigitalStorage.Api.Stacks;
using ProbablyStolen.DigitalStorage.Client.Workbench;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage.Fluids;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage.Partition;
using ProbablyStolen.DigitalStorage.Platform.Client.Rules;
using ProbablyStolen.DigitalStorage.Platform.Client.Terminal;
using ProbablyStolen.DigitalStorage.Platform.Client.Terminal.Widgets;
using ProbablyStolen.DigitalStorage.Platform.Localization;
using ProbablyStolen.DigitalStorage.Platform.Native;
using UnityEngine;
using UnityEngine.UI;

namespace ProbablyStolen.DigitalStorage.Platform.Client;

/// <summary>A page that edits a list of fluid conditions. Every edit is stored by the page, which then redraws.</summary>
internal interface IFluidConditionHost
{
    IReadOnlyList<FluidCondition> Conditions { get; }

    bool CanEdit { get; }

    FluidMixture? Sample { get; }

    void AddConditions(IReadOnlyList<FluidCondition> conditions);

    void ReplaceCondition(int index, FluidCondition condition);

    void RemoveCondition(int index);

    /// <summary>Reports text that gives no value; the condition keeps its own.</summary>
    void RefuseCondition(string messageKey);

    /// <summary>Redraws the page after the sample table was shown or hidden.</summary>
    void RefreshPage();
}

/// <summary>
/// The condition list shared by the fluid cell partition and the fluid rules of a bus, laid out like the item rule page:
/// one card per condition with its liquid, operator and shares, then the add, copy-shares and sample buttons, and a
/// warning when no batch can match. The page draws the panel and title around it.
/// </summary>
internal sealed class FluidConditionPanel
{
    private const float Gap = 4f;
    private const float RangeSeparatorWidth = 10f;
    private const int VisibleCards = 4;
    private static readonly Color WarningFill = new(1f, 0.78f, 0.1f, 0.28f);
    private readonly TerminalWindowHost _window;
    private readonly IFluidConditionHost _host;
    private PopupDropdown? _dropdown;
    private ScrollRect? _scroll;
    private bool _showSample;
    private float? _returnOffset;

    internal FluidConditionPanel(TerminalWindowHost window, IFluidConditionHost host)
    {
        _window = window ?? throw new ArgumentNullException(nameof(window));
        _host = host ?? throw new ArgumentNullException(nameof(host));
    }

    internal bool IsOpen => _dropdown?.IsOpen == true;

    /// <summary>Takes over what the player had scrolled to and opened on the page this one replaces.</summary>
    internal void Continue(FluidConditionPanel previous) =>
        (_returnOffset, _showSample) = (ListScroll.Offset(previous._scroll), previous._showSample);

    internal void Build(UiComposition builder, float width, string emptyNote, IReadOnlyList<FluidRuleIssue> issues)
    {
        var text = _window.Text;
        _dropdown ??= new PopupDropdown(_window.CustomWindow, text,
            (label, query) => label.IndexOf(query, StringComparison.CurrentCultureIgnoreCase) >= 0);
        var conditions = _host.Conditions;
        var cardHeight = RuleCardWidgets.ControlHeight + 2 * RuleCardWidgets.CardPadding;
        RuleCardWidgets.BeginListBox(builder, Gap, width);
        var view = builder.BeginScroll(VisibleCards * (cardHeight + Gap) - Gap);
        var cardWidth = RuleCardWidgets.ConfigureListScroll(view, width - 2 * RuleCardWidgets.ListPadding, Gap,
            conditions.Count > VisibleCards);
        _scroll = view.Scroll;
        if (conditions.Count == 0) Note(builder.AddLabel(emptyNote), cardWidth);
        for (var index = 0; index < conditions.Count; index++) BuildCondition(builder, text, conditions[index], index, cardWidth);
        builder.End();
        builder.End();

        var sample = _host.Sample;
        BuildButtons(builder, text, sample, width);
        if (issues.Count > 0) BuildWarning(builder, text, issues, width);
        if (_showSample && sample != null)
            RulePageParts.BuildSampleTable(builder, width, FluidConditionText.SampleShares(sample), string.Empty);

        // The shared dropdown closes on a press outside it only when its page asks every frame.
        var dropdown = _dropdown;
        builder.CurrentContainer.gameObject.AddComponent<TerminalInventoryRefreshHandler>()
            .Initialize(() => dropdown.CloseOnOutsidePress(), hidden: () => dropdown.Close());
    }

    private void BuildButtons(UiComposition builder, ModText text, FluidMixture? sample, float width)
    {
        builder.BeginRow(Gap, TextAnchor.MiddleLeft);
        RuleCardWidgets.FixWidth(builder.CurrentContainer.gameObject, width);
        UiButton? add = null;
        add = UiIconButton.AddIcon(builder, _window.ButtonIcons, ButtonIcons.Add, false, () => OpenLiquidPicker(add!),
            RuleCardWidgets.ControlHeight);
        TerminalTooltipPresenter.SetButtonText(add, text.Get("fluid_partition_add_condition"));
        if (sample != null)
        {
            UiButton? copy = null;
            copy = UiIconButton.AddIcon(builder, _window.ButtonIcons, "button_copy", false, () => OpenSharePicker(copy!, sample),
                RuleCardWidgets.ControlHeight);
            copy.SetInteractable(FluidSampleConditions.Shares(sample, _host.Conditions).Count > 0);
            TerminalTooltipPresenter.SetButtonText(copy, text.Get("fluid_partition_copy_shares_tip"));
            builder.AddFlexibleSpace();
            var table = UiIconButton.AddIcon(builder, _window.ButtonIcons, ButtonIcons.SampleAttributes, _showSample, () =>
            {
                if (!_host.CanEdit) return;
                _showSample = !_showSample;
                _host.RefreshPage();
            }, RuleCardWidgets.ControlHeight);
            TerminalTooltipPresenter.SetButtonText(table, text.Get("partition_sample_attributes"));
        }

        builder.End();
    }

    /// <summary>Puts the condition list back where it was before the redraw that follows each edit.</summary>
    internal void RestoreScroll()
    {
        if (_returnOffset is { } offset) ListScroll.Restore(_scroll, offset);
    }

    /// <summary>Closes an open list; false when none was open.</summary>
    internal bool Close()
    {
        if (_dropdown?.IsOpen != true) return false;
        _dropdown.Close();
        return true;
    }

    internal void Dispose()
    {
        _dropdown?.Close();
        _dropdown = null;
        _scroll = null;
    }

    internal static void Note(UiText label, float width)
    {
        label.Text.fontSize = 14f;
        TerminalControls.Wrap(label, width);
    }

    // Only a warning: the rule is saved as typed.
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

    private void BuildCondition(UiComposition builder, ModText text, FluidCondition condition, int index, float width)
    {
        RuleCardWidgets.BeginCard(builder, Gap, width);
        var count = condition.HasThreshold ? 3 : 2;
        var column = (width - 2 * RuleCardWidgets.CardPadding - RuleCardWidgets.ControlHeight - count * Gap) / count;
        var liquidName = NativeLiquid.DisplayName(condition.Key);
        UiButton? field = null;
        field = PopupDropdown.AddField(builder, liquidName, column, () => OpenLiquids(field!, condition, index));
        TerminalTooltipPresenter.SetButtonText(field, liquidName);
        UiButton? operatorField = null;
        operatorField = PopupDropdown.AddField(builder, FluidConditionText.Operator(text, condition.Operator), column,
            () => OpenOperators(operatorField!, text, condition, index));

        if (condition.Operator == PartitionOperator.Range)
        {
            var bound = (column - RangeSeparatorWidth - 2 * Gap) / 2f;
            AddThreshold(builder, condition.PartsPerMillion, bound,
                ppm => Replace(index, condition.Key, condition.Operator, ppm, condition.UpperPartsPerMillion));
            var separator = builder.AddLabel("~");
            RuleCardWidgets.SetSize(separator, RangeSeparatorWidth, RuleCardWidgets.ControlHeight);
            AddThreshold(builder, condition.UpperPartsPerMillion, bound,
                ppm => Replace(index, condition.Key, condition.Operator, condition.PartsPerMillion, ppm));
        }
        else if (condition.HasThreshold)
        {
            AddThreshold(builder, condition.PartsPerMillion, column, ppm => Replace(index, condition.Key, condition.Operator, ppm));
        }

        var remove = UiIconButton.AddIcon(builder, _window.ButtonIcons, "button_delete", false, () =>
        {
            if (_host.CanEdit) _host.RemoveCondition(index);
        }, RuleCardWidgets.ControlHeight);
        TerminalTooltipPresenter.SetButtonText(remove, text.Get("fluid_partition_remove_condition"));
        builder.End();
    }

    private void AddThreshold(UiComposition builder, int ppm, float width, Action<int> commit)
    {
        var input = builder.AddInput("%", FluidConditionText.Percent(ppm), onChanged: typed =>
        {
            if (FluidConditionText.TryPartsPerMillion(typed, out var value)) commit(value);
            else _host.RefuseCondition("fluid_partition_invalid");
        });
        RuleCardWidgets.SetSize(input, width, RuleCardWidgets.ControlHeight);
    }

    private void Replace(int index, FluidKey key, PartitionOperator op, int lower, int upper = 0)
    {
        if (!_host.CanEdit) return;
        FluidCondition condition;
        try
        {
            condition = new FluidCondition(key, op, lower, upper);
        }
        catch (ArgumentException)
        {
            _host.RefuseCondition("fluid_partition_invalid");
            return;
        }

        _host.ReplaceCondition(index, condition);
    }

    private void OpenLiquids(UiButton field, FluidCondition condition, int index)
    {
        if (_dropdown == null || !_host.CanEdit) return;
        if (_dropdown.IsOpenFor(field))
        {
            _dropdown.Close();
            return;
        }

        var liquids = Liquids();
        var options = liquids.Select(key => new DropdownOption(NativeLiquid.DisplayName(key))).ToArray();
        _dropdown.Open(field, options, liquids.ToList().IndexOf(condition.Key),
            chosen => Replace(index, liquids[chosen], condition.Operator, condition.PartsPerMillion, condition.UpperPartsPerMillion),
            new PopupDropdownSettings(searchPlaceholder: _window.Text.Get("fluid_partition_search")));
    }

    private void OpenOperators(UiButton field, ModText text, FluidCondition condition, int index)
    {
        if (_dropdown == null || !_host.CanEdit) return;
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
            Replace(index, condition.Key, operators[chosen], lower, upper);
        });
    }

    private void OpenLiquidPicker(UiButton anchor)
    {
        if (_dropdown == null || !_host.CanEdit) return;
        if (_dropdown.IsOpenFor(anchor))
        {
            _dropdown.Close();
            return;
        }

        var text = _window.Text;
        var liquids = Liquids();
        var options = liquids.Select(key =>
        {
            var name = NativeLiquid.DisplayName(key);
            return new DropdownOption(name, searchLabel: name + " " + key.LiquidId);
        }).ToList();
        _dropdown.OpenChecklist(anchor, options, liquids.Select(_ => false).ToList(),
            count => text.Get("fluid_partition_add_liquids_confirm", count), chosen =>
            {
                if (chosen.Count > 0 && _host.CanEdit)
                    _host.AddConditions(chosen.Select(index => new FluidCondition(liquids[index], PartitionOperator.Contains)).ToArray());
            }, new PopupDropdownSettings(searchPlaceholder: text.Get("fluid_partition_search")));
    }

    private void OpenSharePicker(UiButton anchor, FluidMixture sample)
    {
        if (_dropdown == null || !_host.CanEdit) return;
        if (_dropdown.IsOpenFor(anchor))
        {
            _dropdown.Close();
            return;
        }

        var text = _window.Text;
        var offered = FluidSampleConditions.Shares(sample, _host.Conditions);
        _dropdown.OpenChecklist(anchor, offered.Select(share => new DropdownOption(FluidConditionText.Describe(text, share))).ToList(),
            offered.Select(_ => true).ToList(), count => text.Get("partition_copy_details_confirm", count), chosen =>
            {
                if (chosen.Count > 0 && _host.CanEdit) _host.AddConditions(chosen.Select(index => offered[index]).ToArray());
            }, new PopupDropdownSettings(searchPlaceholder: text.Get("fluid_partition_search")));
    }

    // Includes liquids of saved conditions that the game no longer registers.
    private IReadOnlyList<FluidKey> Liquids() => NativeLiquid.Known()
        .Concat(_host.Conditions.Select(condition => condition.Key))
        .Distinct()
        .OrderBy(NativeLiquid.DisplayName, StringComparer.CurrentCultureIgnoreCase)
        .ToArray();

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
}
