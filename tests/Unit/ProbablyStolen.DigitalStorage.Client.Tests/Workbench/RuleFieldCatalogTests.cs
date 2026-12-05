using System;
using System.Linq;
using NUnit.Framework;
using ProbablyStolen.DigitalStorage.Api.Stacks;
using ProbablyStolen.DigitalStorage.Client.Workbench;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage.Partition;

namespace ProbablyStolen.DigitalStorage.Client.Tests.Workbench;

[TestFixture]
public sealed class RuleFieldCatalogTests
{
    [Test]
    public void Fields_ListTheFixedFieldsThenFeaturesInFirstSeenOrderThenSortedTags()
    {
        var lamp = Item("lamp", new[] { Tag("zeta"), Tag("alpha") }, Feature("glow", exposed: true), Feature("hidden", exposed: false));
        var torch = Item("torch", new[] { Tag("alpha"), Tag("beta") }, Feature("heat", exposed: true), Feature("glow", exposed: true));

        var fields = RuleFieldCatalog.Fields(new ItemKey?[] { null, lamp, torch, new ItemKey("plain") });

        var fixedCount = PartitionFieldRegistry.All.Count;
        Assert.That(fields.Take(fixedCount), Is.EqualTo(PartitionFieldRegistry.All));
        Assert.That(fields.Skip(fixedCount).Select(field => field.Id), Is.EqualTo(new[]
        {
            PartitionFieldRegistry.FeatureField("glow"), PartitionFieldRegistry.FeatureField("heat"),
            PartitionFieldRegistry.TagField("alpha"), PartitionFieldRegistry.TagField("beta"), PartitionFieldRegistry.TagField("zeta")
        }));
    }

    [Test]
    public void Fields_WithoutItems_AreTheFixedFields() =>
        Assert.That(RuleFieldCatalog.Fields(Array.Empty<ItemKey?>()), Is.EqualTo(PartitionFieldRegistry.All));

    private static ItemKey Item(string identifier, CanonicalIdentityTag[] tags, params CanonicalIdentityFeature[] features) =>
        CanonicalIdentityEncoder.Encode(new CanonicalIdentityInput(identifier, Array.Empty<string>(), tags, features));

    private static CanonicalIdentityTag Tag(string key) => new(key, enabled: true);

    private static CanonicalIdentityFeature Feature(string identifier, bool exposed) =>
        new(identifier, "", publicDisplay: identifier, isFeatureExposed: exposed, isFeatureDiscovered: exposed);
}
