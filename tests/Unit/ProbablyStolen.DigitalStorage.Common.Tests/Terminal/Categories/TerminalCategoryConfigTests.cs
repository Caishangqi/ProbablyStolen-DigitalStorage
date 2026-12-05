using System;
using System.Linq;
using NUnit.Framework;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage.Partition;
using ProbablyStolen.DigitalStorage.Common.Domain.Terminal.Categories;

namespace ProbablyStolen.DigitalStorage.Common.Tests.Terminal.Categories;

[TestFixture]
public sealed class TerminalCategoryConfigTests
{
    [Test]
    public void Add_AppendsWithTheNextIdAndNoRules()
    {
        var config = TerminalCategoryConfig.Empty.Add("Food", 0x4CD964, out var first).Add("Tools", 0x4CD964, out var second);

        Assert.That(first.Id, Is.EqualTo("c1"));
        Assert.That(second.Id, Is.EqualTo("c2"));
        Assert.That(config.Categories.Select(category => category.Name), Is.EqualTo(new[] { "Food", "Tools" }));
        Assert.That(second.Rules, Is.Empty);
    }

    [Test]
    public void NextId_NeverReusesTheHighestNumber()
    {
        var config = TerminalCategoryConfig.Empty.Add("A", 0x4CD964, out _).Add("B", 0x4CD964, out _).Add("C", 0x4CD964, out _).Remove("c2");

        Assert.That(config.NextId(), Is.EqualTo("c4"));
        Assert.That(config.Remove("c3").NextId(), Is.EqualTo("c2"));
    }

    [Test]
    public void NextDefaultNumber_IsTheSmallestFreeNumber()
    {
        Func<int, string> format = number => "Category " + number;

        Assert.That(TerminalCategoryConfig.NextDefaultNumber(Array.Empty<string>(), format), Is.EqualTo(1));
        Assert.That(TerminalCategoryConfig.NextDefaultNumber(new[] { "Category 1", "Category 3", null }, format), Is.EqualTo(2));
    }

    [Test]
    public void RenameRecolorAndWithRules_ReplaceOnlyTheirCategoryAndKeepTheRest()
    {
        var config = TerminalCategoryConfig.Empty.Add("A", 0x4CD964, out _).Add("B", 0x4DA3FF, out _);

        config = config.Rename("c1", "Food").WithRules("c2", new[] { Rule("r1") }).Recolor("c2", 0xFF5C5C);

        Assert.That(config.Find("c1")!.Name, Is.EqualTo("Food"));
        Assert.That(config.Find("c1")!.Color, Is.EqualTo(0x4CD964));
        Assert.That(config.Find("c1")!.Rules, Is.Empty);
        Assert.That(config.Find("c2")!.Name, Is.EqualTo("B"));
        Assert.That(config.Find("c2")!.Color, Is.EqualTo(0xFF5C5C));
        Assert.That(config.Find("c2")!.Rules.Single().RuleId, Is.EqualTo("r1"));
    }

    [TestCase(-1)]
    [TestCase(0x1000000)]
    public void Colors_OutsideRgbAreRefused(int color) =>
        Assert.Throws<ArgumentOutOfRangeException>(new Action(() => TerminalCategoryConfig.Empty.Add("A", color, out _)));

    [TestCase("")]
    [TestCase("   ")]
    [TestCase("a\nb")]
    [TestCase("123456789012345678901234567890123")]
    public void InvalidNames_AreRefused(string name)
    {
        Assert.That(TerminalCategoryConfig.IsValidName(name), Is.False);
        Assert.Throws<ArgumentException>(new Action(() => TerminalCategoryConfig.Empty.Add(name, 0x4CD964, out _)));
    }

    [Test]
    public void Limits_HoldForCategoriesAndRules()
    {
        var config = TerminalCategoryConfig.Empty;
        for (var index = 0; index < TerminalCategoryConfig.MaxCategories; index++) config = config.Add("N" + index, 0x4CD964, out _);

        Assert.That(config.CanAdd, Is.False);
        Assert.Throws<InvalidOperationException>(new Action(() => config.Add("more", 0x4CD964, out _)));
        var tooMany = Enumerable.Range(0, TerminalCategoryConfig.MaxRulesPerCategory + 1).Select(i => Rule("r" + i, i)).ToArray();
        Assert.Throws<ArgumentException>(new Action(() => config.WithRules("c1", tooMany)));
        Assert.Throws<ArgumentException>(new Action(() =>
            config.WithRules("c1", new[] { new PartitionRule("bad", 0, null, null, Array.Empty<PartitionCondition>()) })));
    }

    [Test]
    public void UnreadableRow_IsNeverSaved()
    {
        Assert.Throws<ArgumentException>(new Action(() => new TerminalCategoryConfig(new[]
        {
            TerminalCategory.Unreadable("c1", "Future", 0x4CD964)
        })));
    }

    internal static PartitionRule Rule(string id, int slot = 0, string type = "FOOD") => new(id, slot, null, null, new[]
    {
        new PartitionCondition(PartitionFieldRegistry.Type, PartitionOperator.Contains, PartitionValue.Of(type))
    });
}
