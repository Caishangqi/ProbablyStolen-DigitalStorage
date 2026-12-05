using System;
using System.Collections.Generic;
using NUnit.Framework;
using ProbablyStolen.DigitalStorage.Api.Stacks;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage.Partition;
using ProbablyStolen.DigitalStorage.Common.Domain.Terminal.Categories;

namespace ProbablyStolen.DigitalStorage.Common.Tests.Terminal.Categories;

[TestFixture]
public sealed class CategoryPartitionListTests
{
    private static readonly ItemKey Bread = Canonical("bread", "FOOD");
    private static readonly ItemKey Knife = Canonical("knife", "WEAPON", "TOOL");
    private static readonly ItemKey Pill = Canonical("pill", "DRUG");
    private static readonly ItemKey Legacy = new("legacy");

    [Test]
    public void Selection_IsTheUnionOfItsCategories()
    {
        var list = new CategoryPartitionList(new[] { TerminalCategory.BuiltIn("FOOD"), TerminalCategory.BuiltIn("TOOL") });

        Assert.That(list.IsEmpty(), Is.False);
        Assert.That(list.IsListed(Bread), Is.True);
        Assert.That(list.IsListed(Knife), Is.True);
        Assert.That(list.IsListed(Pill), Is.False);
    }

    [Test]
    public void CustomCategory_MatchesThroughItsRules()
    {
        var drugs = TerminalCategory.Custom("c1", "Drugs", 0x4CD964, new[] { Rule("r1", "DRUG") });
        var list = new CategoryPartitionList(new[] { drugs });

        Assert.That(list.IsListed(Pill), Is.True);
        Assert.That(list.IsListed(Bread), Is.False);
    }

    [Test]
    public void UnreadableAttributes_BelongToNoCategory()
    {
        var list = new CategoryPartitionList(new[] { TerminalCategory.BuiltIn("FOOD") });

        Assert.That(list.Evaluate(Legacy), Is.EqualTo(PartitionMatch.Unknown));
        Assert.That(list.IsListed(Legacy), Is.False);
    }

    [Test]
    public void UnavailableCategories_AreSkippedAndAloneLeaveTheListEmpty()
    {
        var broken = TerminalCategory.Unreadable("c1", "Broken", 0x4CD964);

        Assert.That(new CategoryPartitionList(new[] { broken }).IsEmpty(), Is.True);
        var mixed = new CategoryPartitionList(new[] { broken, TerminalCategory.BuiltIn("FOOD") });
        Assert.That(mixed.IsListed(Bread), Is.True);
        Assert.That(mixed.IsListed(Pill), Is.False);
    }

    [Test]
    public void SelectedCategoryWithoutRules_ListsNothing()
    {
        var list = new CategoryPartitionList(new[] { TerminalCategory.Custom("c1", "New", 0x4CD964, Array.Empty<PartitionRule>()) });

        Assert.That(list.IsEmpty(), Is.False);
        Assert.That(list.IsListed(Bread), Is.False);
    }

    [Test]
    public void Results_AreCachedPerIdentity()
    {
        var source = new CountingSource();
        var list = new CategoryPartitionList(new[] { TerminalCategory.BuiltIn("FOOD") }, source);

        list.IsListed(Bread);
        list.IsListed(Bread);
        list.IsListed(Pill);

        Assert.That(source.Reads, Is.EqualTo(2));
    }

    private static PartitionRule Rule(string id, string type) => new(id, 0, null, null, new[]
    {
        new PartitionCondition(PartitionFieldRegistry.Type, PartitionOperator.Contains, PartitionValue.Of(type))
    });

    private static ItemKey Canonical(string identifier, params string[] types) =>
        CanonicalIdentityEncoder.Encode(new CanonicalIdentityInput(identifier, types,
            Array.Empty<CanonicalIdentityTag>(), Array.Empty<CanonicalIdentityFeature>()));

    private sealed class CountingSource : IItemAttributeSource
    {
        public int Reads { get; private set; }

        public ItemAttributeSet Read(ItemKey key)
        {
            Reads++;
            return CanonicalAttributeSource.Instance.Read(key);
        }
    }
}
