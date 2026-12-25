using System;
using System.Collections.Generic;
using System.Linq;
using ProbablyStolen.DigitalStorage.Client.Tooltips;
using ProbablyStolen.DigitalStorage.Client.Workbench;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage.Partition;
using ProbablyStolen.DigitalStorage.Platform.Client.Terminal.Widgets;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using static ProbablyStolen.DigitalStorage.Platform.Client.Terminal.Widgets.RuleCardWidgets;

namespace ProbablyStolen.DigitalStorage.Platform.Client.Rules;

/// <summary>What the condition rows of a rule page share.</summary>
internal interface IConditionRowHost
{
    RuleText Text { get; }

    ButtonIcons Icons { get; }

    RuleDetailPresenter Presenter { get; }

    /// <summary>Gets the sample's attributes, or null.</summary>
    ItemAttributeSet? Sample { get; }

    /// <summary>Opens a list on a field, or closes it when it is open there.</summary>
    void OpenList(UiButton field, Action<PopupDropdown> open);

    /// <summary>Opens the field list for a condition.</summary>
    void OpenFields(UiButton field, RowId id);
}

/// <summary>
/// The card of one item condition: field, operator, value and delete button. The card stays while its condition does;
/// only the controls for the value depend on the field, and each kind is created when it is first needed.
/// </summary>
internal sealed class ConditionRowView : IUiListRow<ConditionRow>
{
    private const float RangeSeparatorWidth = 10f;
    private const float UnitWidth = 32f;
    private readonly IConditionRowHost _host;
    private readonly CustomUIWindow? _window;
    private readonly float _gap;
    private readonly UiButton _field;
    private readonly UiButton _operator;
    private readonly RectTransform _value;
    private ValueInput? _lower;
    private ValueInput? _upper;
    private UiText? _separator;
    private UiText? _unit;
    private UiButton? _choice;
    private RowId? _id;
    private float _width;

    internal ConditionRowView(IConditionRowHost host, CustomUIWindow? window, RectTransform parent, float gap)
    {
        _host = host;
        _window = window;
        _gap = gap;
        var builder = new UiComposition(window, parent);
        BeginCard(builder, gap, 0f);
        Rect = builder.CurrentContainer;
        _field = PopupDropdown.AddField(builder, string.Empty, 0f, () => { if (Row() is { } row) _host.OpenFields(_field!, row.Id); });
        _operator = PopupDropdown.AddField(builder, string.Empty, 0f, OpenOperators);
        _value = builder.BeginRow(gap, TextAnchor.MiddleLeft);
        builder.End();
        var delete = UiIconButton.AddIcon(builder, host.Icons, "button_delete", false,
            () => { if (_id is { } id) _host.Presenter.Remove(id); }, ControlHeight);
        TerminalTooltipPresenter.SetButtonText(delete, host.Text.Get("partition_remove_condition_tip"));
        builder.End();
    }

    public RectTransform Rect { get; }

    public void SetWidth(float width)
    {
        _width = width;
        if (Row(evenHidden: true) is { } row) Arrange(row);
    }

    public void Bind(ConditionRow row)
    {
        _id = row.Id;
        SetLabel(_field, TooltipLiteralText.ForRichText(_host.Text.FieldName(row.Field)));
        SetLabel(_operator, OperatorLabel(row, row.Operator));
        _value.gameObject.SetActive(row.Field.HasTarget);
        var typed = row.Field.Kind is PartitionFieldKind.Number or PartitionFieldKind.Tag or PartitionFieldKind.ItemId;
        var listed = row.Field.Kind is PartitionFieldKind.Enum or PartitionFieldKind.TypeSet;
        if (typed) BindInputs(row);
        if (listed) BindChoice(row);
        _lower?.SetVisible(typed);
        _separator?.SetVisible(typed && row.Operator == PartitionOperator.Range);
        _upper?.SetVisible(typed && row.Operator == PartitionOperator.Range);
        _unit?.SetVisible(typed && row.Field.UnitKey != null);
        _choice?.SetVisible(listed);
        Arrange(row);
    }

    public void Unbind() => _id = null;

    private ConditionRow? Row(bool evenHidden = false) =>
        _id is not { } id ? null : evenHidden ? _host.Presenter.Rule.Find(id) : _host.Presenter.Find(id);

    private void Arrange(ConditionRow row)
    {
        FixWidth(Rect.gameObject, _width);
        var count = row.Field.HasTarget ? 3 : 2;
        var column = Mathf.Max(0f, (_width - 2 * CardPadding - ControlHeight - count * _gap) / count);
        SetSize(_field, column, ControlHeight);
        SetSize(_operator, column, ControlHeight);
        FixWidth(_value.gameObject, column);
        if (_choice != null) SetSize(_choice, column, ControlHeight);
        var input = column - (row.Field.UnitKey == null ? 0f : UnitWidth + _gap);
        if (row.Operator == PartitionOperator.Range) input = (input - RangeSeparatorWidth - 2 * _gap) / 2f;
        _lower?.SetWidth(Mathf.Max(0f, input));
        _upper?.SetWidth(Mathf.Max(0f, input));
    }

    private void OpenOperators()
    {
        if (Row() is not { } row) return;
        var operators = row.OperatorChoices();
        var options = operators.Select(choice => new DropdownOption(OperatorLabel(row, choice))).ToList();
        _host.OpenList(_operator, dropdown => dropdown.Open(_operator, options, IndexOf(operators, row.Operator), choice =>
        {
            if (Row() is { } current && current.Operator != operators[choice])
                _host.Presenter.SetOperator(current.Id, operators[choice]);
        }));
    }

    private string OperatorLabel(ConditionRow row, PartitionOperator op) => _host.Text.Get(row.Field.Kind == PartitionFieldKind.Bool
        ? (op == PartitionOperator.Is ? "partition_op_yes" : "partition_op_no")
        : "partition_op_" + op.ToString().ToLowerInvariant());

    private void BindInputs(ConditionRow row)
    {
        var builder = new UiComposition(_window, _value);
        _lower ??= AddInput(builder, "partition_value_placeholder", upper: false);
        if (row.Operator == PartitionOperator.Range && _upper == null)
        {
            _separator = builder.AddLabel("–");
            SetSize(_separator, RangeSeparatorWidth, ControlHeight);
            _separator.Text.alignment = TextAlignmentOptions.Center;
            _upper = AddInput(builder, "partition_upper_placeholder", upper: true);
            _unit?.Rect.SetAsLastSibling();
        }

        if (row.Field.UnitKey is { } unitKey)
        {
            if (_unit == null)
            {
                _unit = builder.AddLabel(string.Empty);
                SetSize(_unit, UnitWidth, ControlHeight);
                Ellipsis(_unit);
            }

            var unit = _host.Text.Get(unitKey);
            _unit.SetText(unit);
            EllipsisHint.Attach(_unit, unit);
        }

        _lower.Sync(row.InputText());
        _upper?.Sync(row.InputText(upper: true));
        ShowErrors(row, _lower.TextFor(row.InputText()), _upper?.TextFor(row.InputText(upper: true)));
    }

    private ValueInput AddInput(UiComposition builder, string placeholder, bool upper)
    {
        ValueInput? input = null;
        var control = builder.AddInput(_host.Text.Get(placeholder), string.Empty, value =>
        {
            // TMP can strip characters (e.g. NUL) on assignment, so a value is compared with what the control showed.
            if (Row() is { } row && input != null && value != input.CommittedText) _host.Presenter.EditInput(row.Id, value, upper);
        }, _ =>
        {
            if (Row() is { } row) ShowErrors(row, _lower?.Text ?? string.Empty, _upper?.Text);
        });
        InputEllipsis.Attach(control);
        return input = new ValueInput(control, _host.Text);
    }

    private void ShowErrors(ConditionRow row, string lower, string? upper)
    {
        var second = row.Operator == PartitionOperator.Range ? upper : null;
        _lower?.Show(row.NumericInputError(lower, second));
        if (row.Operator == PartitionOperator.Range) _upper?.Show(row.NumericInputError(lower, second, upper: true));
    }

    private void BindChoice(ConditionRow row)
    {
        _choice ??= PopupDropdown.AddField(new UiComposition(_window, _value), string.Empty, 0f, OpenChoices);
        SetLabel(_choice, TooltipLiteralText.ForRichText(
            row.Target is not { } target ? _host.Text.Get("partition_choose")
            : row.Field.Kind == PartitionFieldKind.TypeSet ? _host.Text.TypeNames(target)
            : row.Field.EnumValues!.Contains(target.Text) ? _host.Text.EnumText(row.Field, target.Text!)
            : _host.Text.Get("partition_choose")));
    }

    private void OpenChoices()
    {
        if (Row() is not { } row) return;
        if (row.Field.Kind == PartitionFieldKind.TypeSet) OpenTypes(row);
        else OpenValues(row);
    }

    /// <summary>A value chosen from a list; the first entry asks the player to choose and clears the value.</summary>
    private void OpenValues(ConditionRow row)
    {
        var values = row.Field.EnumValues!;
        var options = new List<DropdownOption> { new(_host.Text.Get("partition_choose")) };
        options.AddRange(values.Select(value =>
        {
            var label = _host.Text.EnumText(row.Field, value);
            return new DropdownOption(TooltipLiteralText.ForRichText(label), searchLabel: label + " " + value);
        }));
        var selected = row.Target?.Text is { } text ? IndexOf(values, text) + 1 : 0;
        _host.OpenList(_choice!, dropdown => dropdown.Open(_choice!, options, selected, choice =>
        {
            if (Row() is { } current && ReferenceEquals(current.Field, row.Field))
                _host.Presenter.SetTarget(current.Id, choice == 0 ? null : PartitionValue.Of(values[choice - 1]));
        }));
    }

    /// <summary>
    /// The types of a type condition, ticked in a list: the condition holds for an item of any ticked type. Confirming
    /// with nothing ticked clears the value.
    /// </summary>
    private void OpenTypes(ConditionRow row)
    {
        var chosen = row.Target?.Texts ?? Array.Empty<string>();
        var types = RuleText.TypeChoices(chosen, _host.Sample);
        var options = types.Select(type =>
        {
            var name = RuleText.TypeName(type);
            return new DropdownOption(TooltipLiteralText.ForRichText(name), searchLabel: name + " " + type);
        }).ToList();
        _host.OpenList(_choice!, dropdown => dropdown.OpenChecklist(_choice!, options, types.Select(chosen.Contains).ToList(),
            count => _host.Text.Get("partition_type_confirm", count), ticked =>
            {
                if (Row() is { } current && current.Field.Kind == PartitionFieldKind.TypeSet)
                    _host.Presenter.SetTarget(current.Id,
                        ticked.Count == 0 ? null : PartitionValue.OfAny(ticked.Select(choice => types[choice])));
            }, settings: new PopupDropdownSettings(searchPlaceholder: _host.Text.Get("partition_search_value"))));
    }

    private static void SetLabel(UiButton button, string label)
    {
        if (button.Text != null) button.Text.text = label;
        TerminalTooltipPresenter.SetButtonText(button, label);
    }

    private static int IndexOf<T>(IReadOnlyList<T> list, T value)
    {
        for (var index = 0; index < list.Count; index++)
            if (EqualityComparer<T>.Default.Equals(list[index], value)) return index;
        return -1;
    }

    /// <summary>A typed value; a number that cannot be used colors the input and explains why in its hint.</summary>
    private sealed class ValueInput
    {
        private readonly UiInput _input;
        private readonly RuleText _text;
        private readonly Graphic? _background;
        private readonly Color _normal;
        private readonly Action<string> _setHint;
        private string? _error;

        internal ValueInput(UiInput input, RuleText text)
        {
            _input = input;
            _text = text;
            _setHint = TerminalTooltipPresenter.BindInputHint(input);
            _background = input.Input.targetGraphic ?? input.Root.GetComponentInChildren<Image>(true);
            _normal = _background != null ? _background.color : Color.white;
            CommittedText = Text;
        }

        internal string Text => _input.Input.text;

        internal string CommittedText { get; private set; }

        internal string TextFor(string value) => _input.Input.isFocused ? Text : value;

        internal void SetVisible(bool visible) => _input.SetVisible(visible);

        internal void SetWidth(float width) => SetSize(_input, width, ControlHeight);

        /// <summary>Shows a stored value unless the player is typing here.</summary>
        internal void Sync(string value)
        {
            if (_input.Input.isFocused) return;
            _input.Input.SetTextWithoutNotify(value);
            CommittedText = Text;
        }

        internal void Show(string? error)
        {
            if (_error == error) return;
            _error = error;
            if (_background != null) _background.color = error == null ? _normal : MachineryStyle.PROGRESS_FILL_DANGER;
            _setHint(error == null ? string.Empty : _text.Get(error));
        }
    }
}
