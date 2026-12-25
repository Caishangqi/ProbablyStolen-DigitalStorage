using System;
using System.Collections.Generic;
using System.Linq;
using ProbablyStolen.DigitalStorage.Api.Stacks;
using ProbablyStolen.DigitalStorage.Client.Workbench;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage.Fluids;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage.Partition;
using ProbablyStolen.DigitalStorage.Platform.Client.Terminal;
using ProbablyStolen.DigitalStorage.Platform.Client.Terminal.Widgets;
using ProbablyStolen.DigitalStorage.Platform.Native;
using UnityEngine;

namespace ProbablyStolen.DigitalStorage.Platform.Client;

/// <summary>
/// The card of one fluid condition: liquid, operator, shares and delete button. All controls stay while the condition
/// does; the operator decides which shares are shown.
/// </summary>
internal sealed class FluidConditionRowView : IUiListRow<FluidConditionRow>
{
    private const float RangeSeparatorWidth = 10f;
    private readonly TerminalWindowHost _window;
    private readonly FluidConditionPresenter _presenter;
    private readonly Action<UiButton, Action<PopupDropdown>> _openList;
    private readonly Func<IReadOnlyList<FluidKey>> _liquids;
    private readonly float _gap;
    private readonly UiButton _liquid;
    private readonly UiButton _operator;
    private readonly UiInput _lower;
    private readonly UiText _separator;
    private readonly UiInput _upper;
    private RowId? _id;
    private float _width;

    /// <param name="window">The window the row is shown in.</param>
    /// <param name="presenter">Applies the row's edits.</param>
    /// <param name="openList">Opens a list on a field, or closes it when it is open there.</param>
    /// <param name="liquids">Reads the liquids a condition can test.</param>
    /// <param name="parent">The content of the list.</param>
    /// <param name="gap">The gap between the row's controls.</param>
    internal FluidConditionRowView(TerminalWindowHost window, FluidConditionPresenter presenter,
        Action<UiButton, Action<PopupDropdown>> openList, Func<IReadOnlyList<FluidKey>> liquids, RectTransform parent, float gap)
    {
        _window = window;
        _presenter = presenter;
        _openList = openList;
        _liquids = liquids;
        _gap = gap;
        var builder = new UiComposition(window.CustomWindow, parent);
        RuleCardWidgets.BeginCard(builder, gap, 0f);
        Rect = builder.CurrentContainer;
        _liquid = PopupDropdown.AddField(builder, string.Empty, 0f, OpenLiquids);
        _operator = PopupDropdown.AddField(builder, string.Empty, 0f, OpenOperators);
        _lower = builder.AddInput("%", string.Empty, typed => Commit(typed, upper: false));
        _separator = builder.AddLabel("~");
        RuleCardWidgets.SetSize(_separator, RangeSeparatorWidth, RuleCardWidgets.ControlHeight);
        _upper = builder.AddInput("%", string.Empty, typed => Commit(typed, upper: true));
        var remove = UiIconButton.AddIcon(builder, window.ButtonIcons, "button_delete", false,
            () => { if (_id is { } id) _presenter.Remove(id); }, RuleCardWidgets.ControlHeight);
        TerminalTooltipPresenter.SetButtonText(remove, window.Text.Get("fluid_partition_remove_condition"));
        builder.End();
    }

    public RectTransform Rect { get; }

    private FluidCondition? Condition => _id is { } id ? _presenter.Find(id) : null;

    public void SetWidth(float width)
    {
        _width = width;
        if (Condition is { } condition) Arrange(condition);
    }

    public void Bind(FluidConditionRow row)
    {
        _id = row.Id;
        var condition = row.Condition;
        var liquid = NativeLiquid.DisplayName(condition.Key);
        if (_liquid.Text != null) _liquid.Text.text = liquid;
        TerminalTooltipPresenter.SetButtonText(_liquid, liquid);
        if (_operator.Text != null) _operator.Text.text = FluidConditionText.Operator(_window.Text, condition.Operator);
        var range = condition.Operator == PartitionOperator.Range;
        _lower.SetVisible(condition.HasThreshold);
        _separator.SetVisible(range);
        _upper.SetVisible(range);
        Sync(_lower, condition.PartsPerMillion);
        Sync(_upper, condition.UpperPartsPerMillion);
        Arrange(condition);
    }

    public void Unbind() => _id = null;

    private void Arrange(FluidCondition condition)
    {
        const float height = RuleCardWidgets.ControlHeight;
        RuleCardWidgets.FixWidth(Rect.gameObject, _width);
        var count = condition.HasThreshold ? 3 : 2;
        var column = Mathf.Max(0f, (_width - 2 * RuleCardWidgets.CardPadding - height - count * _gap) / count);
        RuleCardWidgets.SetSize(_liquid, column, height);
        RuleCardWidgets.SetSize(_operator, column, height);
        var bound = condition.Operator == PartitionOperator.Range
            ? Mathf.Max(0f, (column - RangeSeparatorWidth - 2 * _gap) / 2f)
            : column;
        RuleCardWidgets.SetSize(_lower, bound, height);
        RuleCardWidgets.SetSize(_upper, bound, height);
    }

    // Keeps what the player is typing.
    private static void Sync(UiInput input, int ppm)
    {
        if (!input.Input.isFocused) input.Input.SetTextWithoutNotify(FluidConditionText.Percent(ppm));
    }

    private void Commit(string typed, bool upper)
    {
        if (_id is not { } id || Condition is not { } condition) return;
        if (typed == FluidConditionText.Percent(upper ? condition.UpperPartsPerMillion : condition.PartsPerMillion)) return;
        _presenter.SetBound(id, FluidConditionText.TryPartsPerMillion(typed, out var ppm) ? ppm : null, upper);
    }

    private void OpenLiquids()
    {
        if (_id is not { } id || Condition is not { } condition || !_presenter.CanEdit) return;
        var liquids = _liquids();
        var options = liquids.Select(key => new DropdownOption(NativeLiquid.DisplayName(key))).ToArray();
        _openList(_liquid, dropdown => dropdown.Open(_liquid, options, liquids.ToList().IndexOf(condition.Key),
            chosen => _presenter.SetLiquid(id, liquids[chosen]),
            new PopupDropdownSettings(searchPlaceholder: _window.Text.Get("fluid_partition_search"))));
    }

    private void OpenOperators()
    {
        if (_id is not { } id || Condition is not { } condition || !_presenter.CanEdit) return;
        var operators = FluidCondition.Operators;
        var options = operators.Select(op => new DropdownOption(FluidConditionText.Operator(_window.Text, op))).ToArray();
        _openList(_operator, dropdown => dropdown.Open(_operator, options, operators.ToList().IndexOf(condition.Operator),
            chosen => _presenter.SetOperator(id, operators[chosen])));
    }
}
