using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using ProbablyStolen.DigitalStorage.Api.Stacks;
using ProbablyStolen.DigitalStorage.Client.Terminal.Search;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage.Fluids;

namespace ProbablyStolen.DigitalStorage.Client.Terminal.Features.Fluids;

/// <summary>
/// The searchable text of a bucket card, filed under the same prefixes as item cards: plain words and <c>$</c> match
/// the card name and each liquid with its share, <c>#</c> the rule's names, <c>@</c> the fluid type and
/// <c>&amp;</c> the liquid ids.
/// </summary>
public static class FluidSearchDocument
{
    /// <summary>The type keys every bucket card carries, so <c>@fluid</c> and <c>@liquid</c> list only liquids.</summary>
    public static IReadOnlyList<string> TypeIds { get; } = new[] { "fluid", "liquid" };

    /// <summary>Builds the document of a bucket card.</summary>
    /// <param name="name">The card name.</param>
    /// <param name="rule">The bucket's rule slot.</param>
    /// <param name="contents">What the bucket holds.</param>
    /// <param name="displayName">Names a liquid in the player's language.</param>
    /// <param name="typeLabels">The names of the fluid type in the player's language.</param>
    public static SearchDocument Of(string name, FluidRuleSlot rule, FluidMixture contents, Func<FluidKey, string> displayName,
        IEnumerable<string> typeLabels)
    {
        if (rule == null) throw new ArgumentNullException(nameof(rule));
        if (contents == null) throw new ArgumentNullException(nameof(contents));
        if (displayName == null) throw new ArgumentNullException(nameof(displayName));
        if (typeLabels == null) throw new ArgumentNullException(nameof(typeLabels));
        var parts = contents.IsEmpty
            ? Array.Empty<string>()
            : contents.Keys.OrderByDescending(contents.Get).ThenBy(key => key).Select(key => displayName(key) + " " +
                (FluidCondition.PartsPerMillionOf(contents.Get(key), contents.Total) / 10_000m)
                .ToString("0.##", CultureInfo.InvariantCulture) + "%").ToArray();
        var names = new[] { rule.PartitionName, rule.TerminalName ?? string.Empty }
            .Where(text => !string.IsNullOrWhiteSpace(text));
        return new SearchDocument(name, string.Join(" ", contents.Keys.Select(key => key.LiquidId)), names,
            TypeIds.Concat(typeLabels.Where(label => !string.IsNullOrWhiteSpace(label))), parts);
    }
}
