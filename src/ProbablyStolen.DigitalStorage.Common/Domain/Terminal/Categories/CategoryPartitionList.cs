using System;
using System.Collections.Generic;
using System.Linq;
using ProbablyStolen.DigitalStorage.Api.Stacks;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage.Partition;

namespace ProbablyStolen.DigitalStorage.Common.Domain.Terminal.Categories;

/// <summary>
/// Lists the items of any selected category. A union of categories is the OR of all their rules, so one rule list
/// evaluates it and caches each identity's result for the lifetime of this selection. Not thread-safe.
/// </summary>
public sealed class CategoryPartitionList : IPartitionList
{
    private readonly RulePartitionList _rules;
    private readonly bool _empty;

    /// <summary>Creates the union of the selected categories; the unreadable row is skipped.</summary>
    public CategoryPartitionList(IEnumerable<TerminalCategory> selected, IItemAttributeSource? attributes = null)
    {
        var available = (selected ?? throw new ArgumentNullException(nameof(selected)))
            .Where(category => category != null && category.IsAvailable).ToArray();
        // A selected category without rules still narrows the view: it lists nothing rather than everything.
        _empty = available.Length == 0;
        _rules = new RulePartitionList(available.SelectMany(category => category.Rules),
            attributes ?? CanonicalAttributeSource.Instance);
    }

    /// <inheritdoc />
    public bool IsListed(ItemKey key) => key != null && Evaluate(key) == PartitionMatch.Match;

    /// <inheritdoc />
    public bool IsEmpty() => _empty;

    /// <inheritdoc />
    public PartitionMatch Evaluate(ItemKey key) => _rules.Evaluate(key);
}
