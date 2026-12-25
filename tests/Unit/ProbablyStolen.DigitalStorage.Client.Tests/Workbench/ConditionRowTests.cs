using System;
using System.Linq;
using NUnit.Framework;
using ProbablyStolen.DigitalStorage.Api.Stacks;
using ProbablyStolen.DigitalStorage.Client.Workbench;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage.Partition;

namespace ProbablyStolen.DigitalStorage.Client.Tests.Workbench;

[TestFixture]
public sealed class ConditionRowTests
{
    private const string Tag = "tag:CURRENT_PART_CAFFEINE";

    [TestCase(PartitionOperator.Is, PartitionOperator.Eq)]
    [TestCase(PartitionOperator.IsNot, PartitionOperator.Ne)]
    public void EditInput_SwitchesTagEqualityWithItsPolarity(PartitionOperator textOp, PartitionOperator numberOp)
    {
        var draft = Draft(textOp, PartitionValue.Of("0012"));
        var row = draft.Rows.Single();
        draft.Name = "Rename only";
        draft.ChangeField(draft.Rows[0].Id, Tag);
        Assert.That(draft.EditInput(draft.Rows[0].Id, "0012"), Is.False);
        Assert.That(draft.Copy().Complete().Conditions[0], Is.EqualTo(new PartitionCondition(Tag, textOp, PartitionValue.Of("0012"))));

        draft.EditInput(draft.Rows[0].Id, "  +0013  ");
        Assert.That((row.Operator, row.Target), Is.EqualTo((numberOp, PartitionValue.Of(13))));
        Assert.That(row.OperatorChoices(), Does.Contain(PartitionOperator.Range));

        draft.EditInput(draft.Rows[0].Id, " coffee ");
        Assert.That((row.Operator, row.Target), Is.EqualTo((textOp, PartitionValue.Of("coffee"))));
        Assert.That(row.InputText(), Is.EqualTo(draft.Complete().Conditions[0].Target!.Text));
        Assert.That(draft.Copy().Rows[0].InputText(), Is.EqualTo("coffee"));
        Assert.That(row.OperatorChoices(), Is.EqualTo(new[] { PartitionOperator.Is, PartitionOperator.IsNot }));
    }

    [TestCase("  +0012  ")]
    [TestCase("  café  ")]
    [TestCase(" be\0an ")]
    public void EditInput_UnchangedLegacyTextSurvivesOtherEditsAndRedraw(string text)
    {
        var draft = Draft(PartitionOperator.Is, PartitionValue.Of(text));
        var original = draft.Complete().Conditions[0];
        draft.ChangeField(draft.Rows[0].Id, Tag);
        Assert.That(draft.EditInput(draft.Rows[0].Id, text), Is.False);
        draft.AddCondition(PartitionFieldRegistry.Heat);
        draft.EditInput(draft.Rows[1].Id, "8");

        var copy = draft.Copy();
        Assert.That(copy.Rows[0].InputText(), Is.EqualTo(text));
        Assert.That(copy.Complete().Conditions[0], Is.EqualTo(original));
    }

    [TestCase(PartitionOperator.Gt)]
    [TestCase(PartitionOperator.Range)]
    public void EditInput_MalformedNumericTagKeepsOperatorAndCanReturnToEquality(PartitionOperator ordered)
    {
        var draft = Draft(PartitionOperator.Eq, PartitionValue.Of(12));
        draft.SetOperator(draft.Rows[0].Id, ordered);
        if (ordered == PartitionOperator.Range) draft.EditInput(draft.Rows[0].Id, "16", upper: true);
        var lastValid = draft.Complete();
        draft.EditInput(draft.Rows[0].Id, " 12 mL ");
        var copy = draft.Copy();
        var row = copy.Rows.Single();

        Assert.That(row.Operator, Is.EqualTo(ordered));
        Assert.That(row.InputText(), Is.EqualTo(" 12 mL "));
        Assert.That(row.OperatorChoices(), Is.EquivalentTo(new[] { PartitionOperator.Is, PartitionOperator.IsNot, ordered }));
        Assert.That(row.NumericInputError(row.InputText(), row.InputText(upper: true)), Is.EqualTo("partition_input_number_invalid"));
        Assert.That(copy.Validate(), Is.Not.Null);
        Assert.Throws<InvalidOperationException>(new Action(() => copy.Complete()));
        Assert.That(lastValid.Conditions[0].Target, Is.EqualTo(PartitionValue.Of(12)));

        copy.SetOperator(copy.Rows[0].Id, PartitionOperator.IsNot);
        Assert.That(copy.Complete().Conditions[0], Is.EqualTo(new PartitionCondition(Tag, PartitionOperator.IsNot, PartitionValue.Of("12 mL"))));
        Assert.That(row.InputText(), Is.EqualTo("12 mL"));
        Assert.That(row.InputText(upper: true), Is.Empty);
        Assert.That(row.NumericInputError(row.InputText(), null), Is.Null);
        Assert.That(draft.Rows[0].Operator, Is.EqualTo(ordered));
    }

    [TestCase(Tag)]
    [TestCase(PartitionFieldRegistry.Heat)]
    public void EditInput_RangeErrorsClearWhenBothBoundsBecomeValid(string field)
    {
        var draft = Draft(PartitionOperator.Eq, PartitionValue.Of(12), field);
        draft.SetOperator(draft.Rows[0].Id, PartitionOperator.Range);
        var row = draft.Rows[0];
        Assert.That(row.NumericInputError("12", "", upper: true), Is.EqualTo("partition_input_number_required"));
        Assert.That(row.NumericInputError("12", "1.5", upper: true), Is.EqualTo("partition_input_number_invalid"));
        Assert.That(draft.Validate(), Is.EqualTo(PartitionIssue.MissingValue));

        draft.EditInput(draft.Rows[0].Id, "11", upper: true);
        Assert.That(row.NumericInputError("12", "11"), Is.EqualTo("partition_input_range_reversed"));
        Assert.That(draft.Validate(), Is.EqualTo(PartitionIssue.InvalidValue));
        draft.EditInput(draft.Rows[0].Id, " 0012 ", upper: true);
        Assert.That(row.NumericInputError("12", " 0012 ", upper: true), Is.Null);
        Assert.That(draft.Complete().Conditions.Single().Upper, Is.EqualTo(PartitionValue.Of(12)));
    }

    [Test]
    public void AddAndSwitchField_UseTheSameTypedSampleTargetAsCopyDetails()
    {
        var item = CanonicalIdentityEncoder.Encode(new CanonicalIdentityInput("bottle", Array.Empty<string>(),
            new[] { new CanonicalIdentityTag("CURRENT_PART_CAFFEINE", enabled: true) }, Array.Empty<CanonicalIdentityFeature>()));
        var source = CanonicalAttributeSource.Instance;
        var draft = new RuleDraft(PartitionRule.ForSample("id", 0, item), source.Read(item));
        var sampleCondition = SampleConditions.For(item, source).Single(entry => entry.Condition.FieldId == Tag).Condition;

        Assert.That(sampleCondition, Is.EqualTo(new PartitionCondition(Tag, PartitionOperator.Eq, PartitionValue.Of(0))));
        Assert.That(draft.AddCondition(Tag).ToCondition(), Is.EqualTo(sampleCondition));
        draft.ChangeField(draft.Rows[0].Id, Tag);
        Assert.That(draft.Rows[0].ToCondition(), Is.EqualTo(sampleCondition));
        Assert.That(draft.AddConditions(new[] { sampleCondition }), Is.Zero);
    }

    [Test]
    public void Summary_FormatsTheTagKeyAndItsNumericBounds()
    {
        var draft = Draft(PartitionOperator.Eq, PartitionValue.Of(12));
        draft.SetOperator(draft.Rows[0].Id, PartitionOperator.Range);
        draft.EditInput(draft.Rows[0].Id, "14", upper: true);
        var summary = RuleSummary.Describe(draft.Complete(), (key, args) => $"{key}({string.Join(",", args)})", (_, value) => value.ToString());

        Assert.That(summary, Is.EqualTo("partition_summary_range(partition_field_tag(CURRENT_PART_CAFFEINE),12,14)"));
    }

    private static RuleDraft Draft(PartitionOperator op, PartitionValue target, string field = Tag) =>
        new(new PartitionRule("id", 0, null, null, new[] { new PartitionCondition(field, op, target) }), null);
}
