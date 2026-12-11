using NUnit.Framework;
using ProbablyStolen.DigitalStorage.Client.Machines.Bus;
using ProbablyStolen.DigitalStorage.Common.Domain.Machines.Bus;
using ProbablyStolen.DigitalStorage.Common.Domain.Machines.Bus.Quantity;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage.Partition;

namespace ProbablyStolen.DigitalStorage.Client.Tests.Bus;

[TestFixture]
public sealed class QuantityRuleEditorTests
{
    private static QuantityRuleEditor Editor(AdvancedLogisticsNode? node = null) => new(node ?? new AdvancedLogisticsNode("r"));

    [Test]
    public void Limits_ApplyOnlyToWhitelistSlots()
    {
        var whitelist = BusSlotConfig.New(0);

        Assert.That(QuantityRuleEditor.AppliesTo(whitelist), Is.True);
        Assert.That(QuantityRuleEditor.AppliesTo(whitelist.With(mode: PartitionMode.Blacklist)), Is.False);
    }

    [Test]
    public void AddedLimit_IsListedWithoutANumberAndLeavesTheAddMenu()
    {
        var editor = Editor();

        Assert.That(editor.Add(QuantityKind.TargetCeiling), Is.True);
        Assert.That(editor.Add(QuantityKind.TargetCeiling), Is.False);

        Assert.That(editor.Rows, Is.EqualTo(new[] { QuantityKind.TargetCeiling }));
        Assert.That(editor.Addable, Is.EqualTo(new[] { QuantityKind.SourceFloor, QuantityKind.RestockThreshold, QuantityKind.TransferChunk }));
        Assert.That(editor.Node.Get(QuantityKind.TargetCeiling).IsPending, Is.True);
        Assert.That(editor.Issue, Is.EqualTo(QuantityIssue.Pending));
        Assert.That(editor.IsMarked(QuantityKind.TargetCeiling), Is.True);
        Assert.That(QuantityRuleEditor.TextOf(editor.Node.Get(QuantityKind.TargetCeiling)), Is.Empty);
    }

    [Test]
    public void Rows_FollowTheDisplayOrderWhateverTheAddOrder()
    {
        var editor = Editor();
        editor.Add(QuantityKind.TransferChunk);
        editor.Add(QuantityKind.SourceFloor);

        Assert.That(editor.Rows, Is.EqualTo(new[] { QuantityKind.SourceFloor, QuantityKind.TransferChunk }));
    }

    [TestCase("0", 0)]
    [TestCase(" 42 ", 42)]
    [TestCase("999", 999)]
    public void ValidNumber_ReplacesTheLimit(string typed, int expected)
    {
        var editor = Editor();
        editor.Add(QuantityKind.SourceFloor);

        Assert.That(editor.Submit(QuantityKind.SourceFloor, typed), Is.EqualTo(QuantitySubmit.Changed));
        Assert.That(editor.Node.Get(QuantityKind.SourceFloor).Value, Is.EqualTo(expected));
        Assert.That(editor.Submit(QuantityKind.SourceFloor, typed), Is.EqualTo(QuantitySubmit.Unchanged));
        Assert.That(editor.Issue, Is.EqualTo(QuantityIssue.None));
    }

    [TestCase("1000")]
    [TestCase("-1")]
    [TestCase("1.5")]
    [TestCase("abc")]
    public void InvalidText_KeepsTheLastValidValue(string typed)
    {
        var editor = Editor(new AdvancedLogisticsNode("r", transferChunk: QuantityLimit.Of(8)));

        Assert.That(editor.Submit(QuantityKind.TransferChunk, typed), Is.EqualTo(QuantitySubmit.Rejected));
        Assert.That(editor.Node.Get(QuantityKind.TransferChunk), Is.EqualTo(QuantityLimit.Of(8)));
    }

    [TestCase("")]
    [TestCase("   ")]
    [TestCase(null)]
    public void BlankText_ReturnsTheLimitToWaitingForANumber(string? typed)
    {
        var editor = Editor(new AdvancedLogisticsNode("r", transferChunk: QuantityLimit.Of(8)));

        Assert.That(editor.Submit(QuantityKind.TransferChunk, typed), Is.EqualTo(QuantitySubmit.Changed));
        Assert.That(editor.Node.Get(QuantityKind.TransferChunk).IsPending, Is.True);
    }

    [Test]
    public void SubmittingAnUnlistedLimit_IsRejected()
    {
        var editor = Editor();

        Assert.That(editor.Submit(QuantityKind.SourceFloor, "5"), Is.EqualTo(QuantitySubmit.Rejected));
        Assert.That(editor.Node.IsEmpty, Is.True);
    }

    [Test]
    public void Remove_UnlistsTheLimit()
    {
        var editor = Editor(new AdvancedLogisticsNode("r", sourceFloor: QuantityLimit.Of(3)));

        Assert.That(editor.Remove(QuantityKind.SourceFloor), Is.True);
        Assert.That(editor.Remove(QuantityKind.SourceFloor), Is.False);
        Assert.That(editor.Node.IsEmpty, Is.True);
    }

    [Test]
    public void RestockAboveCeiling_MarksBothRowsOnly()
    {
        var editor = Editor(new AdvancedLogisticsNode("r", sourceFloor: QuantityLimit.Of(1), targetCeiling: QuantityLimit.Of(10),
            restockThreshold: QuantityLimit.Of(20)));

        Assert.That(editor.Issue, Is.EqualTo(QuantityIssue.RestockAboveCeiling));
        Assert.That(editor.IsMarked(QuantityKind.TargetCeiling), Is.True);
        Assert.That(editor.IsMarked(QuantityKind.RestockThreshold), Is.True);
        Assert.That(editor.IsMarked(QuantityKind.SourceFloor), Is.False);
        Assert.That(QuantityRuleEditor.IssueKey(editor.Issue), Is.EqualTo("bus_quantity_issue_restock_above_ceiling"));
    }

    [Test]
    public void Reset_TakesLimitsOfTheSameRuleOnly()
    {
        var editor = Editor();
        editor.Add(QuantityKind.SourceFloor);

        editor.Reset(new AdvancedLogisticsNode("r"));
        Assert.That(editor.Node.IsEmpty, Is.True);
        Assert.Throws<System.ArgumentException>(new System.Action(() => editor.Reset(new AdvancedLogisticsNode("other"))));
    }

    [Test]
    public void Badge_CountsListedLimitsIncludingWaitingOnes()
    {
        Assert.That(QuantityRuleEditor.BadgeOf(new AdvancedLogisticsNode("r")), Is.Null);
        Assert.That(QuantityRuleEditor.BadgeOf(new AdvancedLogisticsNode("r", sourceFloor: QuantityLimit.Of(0),
            transferChunk: QuantityLimit.Pending)), Is.EqualTo("2"));
    }

    [TestCase(QuantityKind.SourceFloor, IOBusKind.Import, "bus_quantity_source_floor_import_desc")]
    [TestCase(QuantityKind.TransferChunk, IOBusKind.Export, "bus_quantity_transfer_chunk_export_desc")]
    public void TextKeys_NameTheLimitAndTheBusDirection(QuantityKind kind, IOBusKind bus, string expected)
    {
        Assert.That(QuantityRuleEditor.DescriptionKey(kind, bus), Is.EqualTo(expected));
        Assert.That(expected, Does.StartWith(QuantityRuleEditor.NameKey(kind)));
    }
}
