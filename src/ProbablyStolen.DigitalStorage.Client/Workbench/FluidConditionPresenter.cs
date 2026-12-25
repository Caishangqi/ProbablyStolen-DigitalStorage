using System;
using System.Collections.Generic;
using System.Linq;
using ProbablyStolen.DigitalStorage.Api.Stacks;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage.Fluids;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage.Partition;

namespace ProbablyStolen.DigitalStorage.Client.Workbench;

/// <summary>The fluid conditions a page edits. Every change is stored at once, or refused and left as it was.</summary>
public interface IFluidConditionModel
{
    /// <summary>Gets the stored conditions.</summary>
    IReadOnlyList<FluidConditionRow> Rows { get; }

    /// <summary>Gets the liquids the rule was made from, or null.</summary>
    FluidMixture? Sample { get; }

    /// <summary>Gets why no batch can meet the conditions; empty when one can.</summary>
    IReadOnlyList<FluidRuleIssue> Issues { get; }

    /// <summary>Gets whether the page is shown and may change its rule.</summary>
    bool CanEdit { get; }

    /// <summary>Adds conditions after the present ones; false when nothing was stored.</summary>
    bool Add(IReadOnlyList<FluidCondition> conditions);

    /// <summary>Replaces one condition; false when nothing was stored.</summary>
    bool Replace(RowId id, FluidCondition condition);

    /// <summary>Removes one condition; false when nothing was stored.</summary>
    bool Remove(RowId id);

    /// <summary>Notes input that gives no condition; the row keeps its own.</summary>
    void Refuse(string messageKey);
}

/// <summary>The controls of a fluid condition list.</summary>
public interface IFluidConditionView
{
    /// <summary>Shows the conditions, keeping the controls of rows that stay.</summary>
    void Render(FluidConditionState state);

    /// <summary>Scrolls just far enough to show a row.</summary>
    void ScrollTo(RowId id);

    /// <summary>Rebuilds the whole page, as after the rule changed elsewhere.</summary>
    void RebuildPage();
}

/// <summary>What a fluid condition list shows.</summary>
public sealed class FluidConditionState
{
    internal FluidConditionState(IFluidConditionModel model)
    {
        Rows = model.Rows;
        Sample = model.Sample;
        Issues = model.Issues;
        OfferedShares = Sample == null
            ? Array.Empty<FluidCondition>()
            : FluidSampleConditions.Shares(Sample, Rows.Select(row => row.Condition).ToArray());
    }

    /// <summary>Gets the conditions in order.</summary>
    public IReadOnlyList<FluidConditionRow> Rows { get; }

    /// <summary>Gets the liquids the rule was made from, or null.</summary>
    public FluidMixture? Sample { get; }

    /// <summary>Gets the sample's shares the rule has no condition for yet.</summary>
    public IReadOnlyList<FluidCondition> OfferedShares { get; }

    /// <summary>Gets why no batch can meet the conditions; empty when one can.</summary>
    public IReadOnlyList<FluidRuleIssue> Issues { get; }
}

/// <summary>Applies the edits of a fluid condition list and shows what was stored.</summary>
public sealed class FluidConditionPresenter
{
    /// <summary>The message for a bound that does not fit its operator.</summary>
    public const string InvalidKey = "fluid_partition_invalid";

    private readonly IFluidConditionModel _model;
    private readonly IFluidConditionView _view;

    /// <summary>Connects a page's conditions with their controls.</summary>
    public FluidConditionPresenter(IFluidConditionModel model, IFluidConditionView view)
    {
        _model = model ?? throw new ArgumentNullException(nameof(model));
        _view = view ?? throw new ArgumentNullException(nameof(view));
        State = new FluidConditionState(model);
    }

    /// <summary>Gets what the view shows.</summary>
    public FluidConditionState State { get; private set; }

    /// <summary>Gets whether edits are taken now.</summary>
    public bool CanEdit => _model.CanEdit;

    /// <summary>Reads the conditions again for controls about to be built.</summary>
    public FluidConditionState Read() => State = new FluidConditionState(_model);

    /// <summary>Gets a shown condition, or null when its row is gone.</summary>
    public FluidCondition? Find(RowId id) => State.Rows.FirstOrDefault(row => row.Id == id)?.Condition;

    /// <summary>Adds conditions after the present ones and shows the last of them.</summary>
    public void Add(IReadOnlyList<FluidCondition> conditions)
    {
        if (conditions == null) throw new ArgumentNullException(nameof(conditions));
        if (conditions.Count == 0 || !Ready()) return;
        var added = _model.Add(conditions);
        if (Render() && added && State.Rows.Count > 0) _view.ScrollTo(State.Rows[State.Rows.Count - 1].Id);
    }

    /// <summary>Removes a condition.</summary>
    public void Remove(RowId id)
    {
        if (!Ready() || Find(id) == null) return;
        _model.Remove(id);
        Render();
    }

    /// <summary>Tests another liquid, keeping the operator and bounds.</summary>
    public void SetLiquid(RowId id, FluidKey liquid) => Replace(id, current =>
        new FluidCondition(liquid, current.Operator, current.PartsPerMillion, current.UpperPartsPerMillion));

    /// <summary>Compares another way, keeping the bounds that still mean something.</summary>
    public void SetOperator(RowId id, PartitionOperator op) => Replace(id, current =>
    {
        var (lower, upper) = Bounds(op, current);
        return new FluidCondition(current.Key, op, lower, upper);
    });

    /// <summary>Sets the threshold, or one bound of a range; null refuses input that is no share.</summary>
    public void SetBound(RowId id, int? partsPerMillion, bool upper)
    {
        if (partsPerMillion is { } share)
        {
            Replace(id, current => upper
                ? new FluidCondition(current.Key, current.Operator, current.PartsPerMillion, share)
                : new FluidCondition(current.Key, current.Operator, share, current.UpperPartsPerMillion));
            return;
        }

        if (Ready() && Find(id) != null) Refuse();
    }

    private void Replace(RowId id, Func<FluidCondition, FluidCondition> edit)
    {
        if (!Ready() || Find(id) is not { } current) return;
        FluidCondition edited;
        try
        {
            edited = edit(current);
        }
        catch (ArgumentException)
        {
            Refuse();
            return;
        }

        _model.Replace(id, edited);
        Render();
    }

    private void Refuse()
    {
        _model.Refuse(InvalidKey);
        Render();
    }

    // Conditions that no longer match the shown ones were changed elsewhere; an edit meant for the old ones is dropped.
    private bool Ready()
    {
        if (!_model.CanEdit) return false;
        if (_model.Rows.SequenceEqual(State.Rows)) return true;
        _view.RebuildPage();
        return false;
    }

    // A save can close the page, whose controls are gone then.
    private bool Render()
    {
        if (!_model.CanEdit) return false;
        _view.Render(Read());
        return true;
    }

    private static (int Lower, int Upper) Bounds(PartitionOperator next, FluidCondition current)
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
