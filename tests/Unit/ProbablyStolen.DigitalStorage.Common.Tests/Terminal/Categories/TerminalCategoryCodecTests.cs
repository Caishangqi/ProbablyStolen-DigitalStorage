using System;
using System.Linq;
using System.Text;
using NUnit.Framework;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage.Partition;
using ProbablyStolen.DigitalStorage.Common.Domain.Terminal.Categories;
using static ProbablyStolen.DigitalStorage.Common.Tests.Terminal.Categories.TerminalCategoryConfigTests;

namespace ProbablyStolen.DigitalStorage.Common.Tests.Terminal.Categories;

[TestFixture]
public sealed class TerminalCategoryCodecTests
{
    [Test]
    public void Config_RoundTrips()
    {
        var config = TerminalCategoryConfig.Empty.Add("食物 | and, more", 0xFF5C5C, out _).Add("Tools", 0x4CD964, out _)
            .WithRules("c2", new[] { Rule("r1", 0, "TOOL"), Rule("r2", 1, "WEAPON") });

        Assert.That(TerminalCategoryCodec.TryEncode(config, out var text), Is.True);
        Assert.That(text.Split('\n')[0], Is.EqualTo("categories\t1"));
        var read = TerminalCategoryCodec.Decode(text);

        Assert.That(read.Status, Is.EqualTo(TerminalCategoryReadStatus.Ok));
        Assert.That(read.Reason, Is.Null);
        Assert.That(read.Config!.Categories.Select(category => (category.Id, category.Name, category.Color)),
            Is.EqualTo(new[] { ("c1", "食物 | and, more", (int?)0xFF5C5C), ("c2", "Tools", 0x4CD964) }));
        Assert.That(read.Config.Find("c2")!.Rules.Select(rule => rule.Conditions.Single().Target!.Text),
            Is.EqualTo(new[] { "TOOL", "WEAPON" }));
        Assert.That(TerminalCategoryCodec.TryEncode(read.Config, out var again) && again == text, Is.True);
    }

    [TestCase(null)]
    [TestCase("")]
    public void MissingTag_IsAnEmptyConfiguration(string? text)
    {
        var read = TerminalCategoryCodec.Decode(text);

        Assert.That(read.Status, Is.EqualTo(TerminalCategoryReadStatus.Missing));
        Assert.That(read.Config!.Categories, Is.Empty);
    }

    [TestCase("categories\t2", "unknown_version")]
    [TestCase("something", "bad_header")]
    [TestCase("categories\t1\ncategory\tc1\tQQ==\tdjE=", "bad_line")]
    [TestCase("categories\t1\nother\tc1\tQQ==\t4CD964\tdjE=", "bad_line")]
    [TestCase("categories\t1\ncategory\tx1\tQQ==\t4CD964\tdjE=", "bad_id")]
    [TestCase("categories\t1\ncategory\tc01\tQQ==\t4CD964\tdjE=", "bad_id")]
    [TestCase("categories\t1\ncategory\tc1\tQQ==\t4CD964\tdjE=\ncategory\tc1\tQg==\t4CD964\tdjE=", "duplicate_id")]
    [TestCase("categories\t1\ncategory\tc1\t\t4CD964\tdjE=", "bad_name")]
    [TestCase("categories\t1\ncategory\tc1\t!!\t4CD964\tdjE=", "bad_name")]
    [TestCase("categories\t1\ncategory\tc1\tQQ==\t4cd964\tdjE=", "bad_color")]
    [TestCase("categories\t1\ncategory\tc1\tQQ==\t4CD96\tdjE=", "bad_color")]
    [TestCase("categories\t1\ncategory\tc1\tQQ==\t#4CD96\tdjE=", "bad_color")]
    [TestCase("categories\t1\ncategory\tc1\tQQ==\t4CD964\t!!", "bad_rules")]
    public void DamagedText_IsUnreadableAndKept(string text, string reason)
    {
        var read = TerminalCategoryCodec.Decode(text);

        Assert.That(read.Status, Is.EqualTo(TerminalCategoryReadStatus.Unreadable));
        Assert.That(read.Reason, Is.EqualTo(reason));
        Assert.That(read.Raw, Is.EqualTo(text));
        Assert.That(read.Config, Is.Null);
    }

    [Test]
    public void TooManyCategoriesOrTooLong_IsUnreadable()
    {
        var lines = Enumerable.Range(1, TerminalCategoryConfig.MaxCategories + 1).Select(i => $"category\tc{i}\tQQ==\t4CD964\tdjE=");
        Assert.That(TerminalCategoryCodec.Decode("categories\t1\n" + string.Join("\n", lines)).Reason, Is.EqualTo("too_many"));
        Assert.That(TerminalCategoryCodec.Decode("categories\t1" + new string(' ', TerminalCategoryCodec.MaxLength)).Reason,
            Is.EqualTo("too_long"));
    }

    [Test]
    public void UnknownRuleField_DropsOnlyThatCard()
    {
        var future = PartitionRuleCodec.Encode(new[]
        {
            new PartitionRule("r1", 0, null, null, new[] { new PartitionCondition("future_field", PartitionOperator.Is) }),
            Rule("r2", 1)
        });
        var good = PartitionRuleCodec.Encode(new[] { Rule("r1") });
        var text = "categories\t1\ncategory\tc1\t" + B64("Food") + "\t4CD964\t" + B64(good) + "\ncategory\tc2\t" +
                   B64("Future") + "\tFF5C5C\t" + B64(future);

        var read = TerminalCategoryCodec.Decode(text);

        Assert.That(read.Status, Is.EqualTo(TerminalCategoryReadStatus.Ok));
        Assert.That(read.Reason, Is.Null);
        Assert.That(read.DroppedRules, Is.EqualTo(1));
        Assert.That(read.Config!.Find("c1")!.Rules.Select(rule => rule.RuleId), Is.EqualTo(new[] { "r1" }));
        var future2 = read.Config.Find("c2")!;
        Assert.That((future2.Name, future2.Color, future2.IsAvailable), Is.EqualTo(("Future", (int?)0xFF5C5C, true)));
        Assert.That(future2.Rules.Select(rule => rule.RuleId), Is.EqualTo(new[] { "r2" }));
        Assert.That(TerminalCategoryCodec.TryEncode(read.Config, out var again), Is.True);
        Assert.That(TerminalCategoryCodec.Decode(again).DroppedRules, Is.Zero, "Saving stores the categories without the dropped card.");
    }

    [Test]
    public void Encode_RefusesTextOverTheLimit()
    {
        var config = TerminalCategoryConfig.Empty;
        for (var index = 0; index < TerminalCategoryConfig.MaxCategories; index++)
        {
            config = config.Add(new string('x', TerminalCategoryConfig.MaxNameLength - 2) + index.ToString("00"), 0x4CD964, out var created);
            config = config.WithRules(created.Id,
                Enumerable.Range(0, 4).Select(slot => Rule("rule-" + slot, slot, "TYPE_" + slot)).ToArray());
        }

        Assert.That(TerminalCategoryCodec.TryEncode(config, out var text), Is.False);
        Assert.That(text.Length, Is.GreaterThan(TerminalCategoryCodec.MaxLength));
    }

    private static string B64(string value) => Convert.ToBase64String(Encoding.UTF8.GetBytes(value));
}
