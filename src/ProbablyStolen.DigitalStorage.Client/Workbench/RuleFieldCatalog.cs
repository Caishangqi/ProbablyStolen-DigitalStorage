using System;
using System.Collections.Generic;
using System.Linq;
using ProbablyStolen.DigitalStorage.Api.Stacks;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage.Partition;

namespace ProbablyStolen.DigitalStorage.Client.Workbench;

/// <summary>The condition fields a rule page offers: the fixed fields, then the features and tags of known items.</summary>
public static class RuleFieldCatalog
{
    /// <summary>
    /// Lists every fixed field, then each exposed, enabled feature of <paramref name="items"/> in the order first seen,
    /// then their tags in ordinal order. Each field appears once; items whose identity cannot be read add nothing.
    /// </summary>
    public static IReadOnlyList<PartitionField> Fields(IEnumerable<ItemKey?> items)
    {
        if (items == null) throw new ArgumentNullException(nameof(items));
        var features = new List<string>();
        var seenFeatures = new HashSet<string>(StringComparer.Ordinal);
        var tags = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var item in items)
        {
            if (item?.ReadSummary() is not { } summary) continue;
            foreach (var feature in summary.Features)
            {
                if (feature.Exposed && !feature.Disabled && seenFeatures.Add(feature.Identifier))
                    features.Add(feature.Identifier);
            }

            foreach (var key in summary.Tags.Keys)
            {
                if (!string.IsNullOrEmpty(key)) tags.Add(key);
            }
        }

        return PartitionFieldRegistry.All
            .Concat(features.Select(id => PartitionFieldRegistry.Find(PartitionFieldRegistry.FeatureField(id))!))
            .Concat(tags.Select(key => PartitionFieldRegistry.Find(PartitionFieldRegistry.TagField(key))!))
            .ToArray();
    }
}
