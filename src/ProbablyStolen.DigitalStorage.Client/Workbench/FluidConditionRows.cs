using System;
using System.Collections.Generic;
using System.Linq;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage.Fluids;

namespace ProbablyStolen.DigitalStorage.Client.Workbench;

/// <summary>One fluid condition with its identity in the open editor; two rows may hold equal conditions.</summary>
public sealed class FluidConditionRow
{
    internal FluidConditionRow(RowId id, FluidCondition condition) => (Id, Condition) = (id, condition);

    /// <summary>Gets the row's identifier.</summary>
    public RowId Id { get; }

    /// <summary>Gets the condition as stored.</summary>
    public FluidCondition Condition { get; }
}

/// <summary>
/// Gives stored fluid conditions identifiers. Edits go through <see cref="Adding"/>, <see cref="Replacing"/> and
/// <see cref="Removing"/> and are accepted once stored; conditions changed elsewhere get new identifiers.
/// </summary>
internal sealed class FluidConditionRows
{
    private int _nextId;

    internal IReadOnlyList<FluidConditionRow> Current { get; private set; } = Array.Empty<FluidConditionRow>();

    internal IReadOnlyList<FluidConditionRow> Read(IReadOnlyList<FluidCondition> stored)
    {
        if (!stored.SequenceEqual(Current.Select(row => row.Condition))) Current = stored.Select(Create).ToArray();
        return Current;
    }

    internal IReadOnlyList<FluidConditionRow> Adding(IEnumerable<FluidCondition> conditions) =>
        Current.Concat(conditions.Select(Create)).ToArray();

    /// <summary>Gets the rows with one condition replaced, or null when the row is gone.</summary>
    internal IReadOnlyList<FluidConditionRow>? Replacing(RowId id, FluidCondition condition) => Current.Any(row => row.Id == id)
        ? Current.Select(row => row.Id == id ? new FluidConditionRow(id, condition) : row).ToArray()
        : null;

    /// <summary>Gets the rows without one, or null when the row is gone.</summary>
    internal IReadOnlyList<FluidConditionRow>? Removing(RowId id) => Current.Any(row => row.Id == id)
        ? Current.Where(row => row.Id != id).ToArray()
        : null;

    /// <summary>Takes rows whose conditions were stored, or puts earlier ones back after an undone edit.</summary>
    internal void Accept(IReadOnlyList<FluidConditionRow> rows) => Current = rows;

    private FluidConditionRow Create(FluidCondition condition) => new(new RowId(_nextId++), condition);
}
