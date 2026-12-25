using System;
using System.Collections.Generic;
using System.Linq;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage.Partition;

namespace ProbablyStolen.DigitalStorage.Client.Workbench;

/// <summary>One editable condition row. Unlike a stored condition it may still lack values.</summary>
public sealed class ConditionRow
{
    private string? _targetInput;
    private string? _upperInput;

    internal ConditionRow(RowId id, PartitionField field, PartitionOperator op, PartitionValue? target, PartitionValue? upper)
    {
        Id = id;
        Field = field;
        Operator = op;
        Target = target;
        Upper = upper;
    }

    /// <summary>Gets the row's identifier, which a copy and a switch of field keep.</summary>
    public RowId Id { get; }

    /// <summary>Gets the field.</summary>
    public PartitionField Field { get; }

    /// <summary>Gets the operator.</summary>
    public PartitionOperator Operator { get; private set; }

    /// <summary>Gets the target or lower bound, or null when not entered yet.</summary>
    public PartitionValue? Target { get; private set; }

    /// <summary>Gets the upper bound of a range, or null when not entered yet.</summary>
    public PartitionValue? Upper { get; private set; }

    /// <summary>Gets the input, including unfinished edits that do not have a parsed value.</summary>
    public string InputText(bool upper = false) => upper
        ? _upperInput ?? Upper?.ToString() ?? string.Empty
        : _targetInput ?? Target?.ToString() ?? string.Empty;

    /// <summary>Gets the operators offered for the row's current input.</summary>
    public IReadOnlyList<PartitionOperator> OperatorChoices()
    {
        if (Field.Kind != PartitionFieldKind.Tag) return Field.Operators;
        var numbers = Target?.Kind == PartitionValueKind.Number ||
            (Target == null && Operator is PartitionOperator.Eq or PartitionOperator.Ne);
        return Field.Operators.Where(op => op == Operator || Field.ComparesNumbers(op) == numbers).ToArray();
    }

    /// <summary>Gets a localization key for an invalid numeric input, including a prospective typing edit.</summary>
    public string? NumericInputError(string text, string? upperText, bool upper = false)
    {
        var op = text == InputText() ? Operator : OperatorForInput(text);
        if (!Field.ComparesNumbers(op)) return null;
        var input = upper ? upperText : text;
        if (string.IsNullOrWhiteSpace(input)) return "partition_input_number_required";
        if (!PartitionValue.TryParseNumber(input, out _)) return "partition_input_number_invalid";
        if (op == PartitionOperator.Range && IsEditedRange(text, upperText) &&
            PartitionValue.TryParseNumber(text, out var lower) && PartitionValue.TryParseNumber(upperText, out var high) && lower > high)
            return "partition_input_range_reversed";
        return null;
    }

    /// <summary>Gets the stored condition this row stands for.</summary>
    public PartitionCondition ToCondition() => new(Field.Id, Operator, Target, Upper);

    /// <summary>Gets why the row cannot be saved, or null.</summary>
    public PartitionIssue? Validate()
    {
        if (Operator == PartitionOperator.Range && IsEditedRange(InputText(), InputText(upper: true)) && Target?.Number > Upper?.Number)
            return PartitionIssue.InvalidValue;
        return ToCondition().Validate();
    }

    internal ConditionRow Copy() => new(Id, Field, Operator, Target, Upper) { _targetInput = _targetInput, _upperInput = _upperInput };

    internal void SetOperator(PartitionOperator op)
    {
        if (!Field.Supports(op)) throw new ArgumentException($"{Field.Id} does not support {op}.", nameof(op));
        if (Field.Kind == PartitionFieldKind.Tag && Field.ComparesNumbers(op) != Field.ComparesNumbers(Operator))
        {
            Target = ParseInput(InputText(), op);
            if (!Field.ComparesNumbers(op)) _targetInput = null;
        }
        Operator = op;
        if (op == PartitionOperator.Range) return;
        _upperInput = null;
        Upper = null;
    }

    internal void SetValue(PartitionValue? value, bool upper)
    {
        if (upper)
        {
            if (Operator != PartitionOperator.Range) throw new InvalidOperationException("Only a range has an upper bound.");
            Upper = value;
            _upperInput = null;
        }
        else
        {
            Target = value;
            _targetInput = null;
        }
    }

    internal bool EditInput(string text, bool upper)
    {
        if (text == InputText(upper)) return false;
        if (upper)
        {
            if (Operator != PartitionOperator.Range) throw new InvalidOperationException("Only a range has an upper bound.");
            _upperInput = text;
            Upper = ParseInput(text, Operator);
        }
        else
        {
            Operator = OperatorForInput(text);
            _targetInput = Field.ComparesNumbers(Operator) ? text : null;
            Target = ParseInput(text, Operator);
        }
        return true;
    }

    private PartitionOperator OperatorForInput(string text)
    {
        if (Field.Kind != PartitionFieldKind.Tag || string.IsNullOrWhiteSpace(text)) return Operator;
        var number = PartitionValue.TryParseNumber(text, out _);
        return Operator switch
        {
            PartitionOperator.Is or PartitionOperator.Eq => number ? PartitionOperator.Eq : PartitionOperator.Is,
            PartitionOperator.IsNot or PartitionOperator.Ne => number ? PartitionOperator.Ne : PartitionOperator.IsNot,
            _ => Operator
        };
    }

    private PartitionValue? ParseInput(string text, PartitionOperator op)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        if (!Field.ComparesNumbers(op)) return PartitionValue.Of(text.Trim());
        return PartitionValue.TryParseNumber(text, out var number) ? PartitionValue.Of(number) : null;
    }

    // Existing reversed ranges remain readable and linted. New edits must repair their bounds before saving.
    private bool IsEditedRange(string text, string? upperText) =>
        _targetInput != null || _upperInput != null || text != InputText() || upperText != InputText(upper: true);
}
