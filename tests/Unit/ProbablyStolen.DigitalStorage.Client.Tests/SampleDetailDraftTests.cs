using System;
using System.Linq;
using NUnit.Framework;
using ProbablyStolen.DigitalStorage.Api.Stacks;
using ProbablyStolen.DigitalStorage.Client.Workbench;
using ProbablyStolen.DigitalStorage.Common.Domain.Machines.Bus;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage.Partition;

namespace ProbablyStolen.DigitalStorage.Client.Tests;

[TestFixture]
public sealed class SampleDetailDraftTests
{
    private static ItemKey Fruit(string sprite) => CanonicalIdentityEncoder.Encode(new CanonicalIdentityInput(
        "nutrifruit", new[] { "TYPE_FOOD" }, Array.Empty<CanonicalIdentityTag>(), Array.Empty<CanonicalIdentityFeature>(),
        spriteAtlasPath: "Items/items_hydroponic_plant", spritePath: sprite));

    private static PartitionDraft Draft()
    {
        var next = 0;
        return new PartitionDraft(PartitionConfig.Empty, 8, 4, () => $"id{next++}");
    }

    [Test]
    public void PlainDrop_KeepsOnlyTheIdentifier()
    {
        var draft = Draft();

        var result = draft.AddSample(Fruit("nutrifruit_l"), 0, detailed: false);

        Assert.That(draft.At(result.Slot)!.Conditions.Select(condition => condition.FieldId), Is.EqualTo(new[] { "item" }));
    }

    [Test]
    public void DetailedDrop_KeepsTheSuggestedDetailsAndFindsTheSameRuleAgain()
    {
        var draft = Draft();
        var large = Fruit("nutrifruit_l");

        var first = draft.AddSample(large, 0, detailed: true);
        var again = draft.AddSample(large, 3, detailed: true);
        var small = draft.AddSample(Fruit("nutrifruit_s"), 3, detailed: true);

        Assert.That(draft.At(first.Slot)!.Conditions.Select(condition => condition.FieldId),
            Is.EqualTo(new[] { "item", "legality", "stolen" }));
        Assert.That((again.Status, again.Slot), Is.EqualTo((DraftAddStatus.Duplicate, first.Slot)));
        Assert.That((small.Status, small.Slot), Is.EqualTo((DraftAddStatus.Duplicate, first.Slot)));
    }

    [Test]
    public void RuleDraft_AddsDetailsAndSkipsDuplicateConditions()
    {
        var sample = Fruit("nutrifruit_l");
        var rule = new RuleDraft(PartitionRule.ForSample("r", 0, sample), CanonicalAttributeSource.Instance.Read(sample));
        var details = SampleConditions.For(sample, CanonicalAttributeSource.Instance).Select(entry => entry.Condition).ToList();

        Assert.That(rule.AddConditions(details), Is.EqualTo(details.Count - 1), "The identifier is already there.");
        Assert.That(rule.AddConditions(details), Is.Zero);
        Assert.That(rule.Rows.Select(row => row.Field.Id), Does.Not.Contain("sprite"));
        Assert.That(rule.Validate(), Is.Null);
    }

    [TestCase(false, DraftAddStatus.Full, -1)]
    [TestCase(true, DraftAddStatus.Duplicate, 0)]
    public void PreviewDetailedDrop_UsesTheSameLandingAsCommitWhenFull(bool existingDetailed, DraftAddStatus status, int slot)
    {
        var draft = new PartitionDraft(PartitionConfig.Empty, 1, 1, () => "id");
        var sample = Fruit("nutrifruit_l");
        draft.AddSample(sample, 0, existingDetailed);

        var preview = draft.PreviewSample(sample, 0, detailed: true);
        var added = draft.AddSample(sample, 0, detailed: true);

        Assert.That((preview.Status, preview.Slot), Is.EqualTo((status, slot)));
        Assert.That((added.Status, added.Slot), Is.EqualTo((preview.Status, preview.Slot)));
        Assert.That(draft.Rules, Has.Count.EqualTo(1));
    }

    [Test]
    public void IdOnlySample_KeepsItsPictureThroughCopyAndEdit()
    {
        var draft = Draft();
        var sample = new ItemKey("sample");
        var sprite = new BusSpriteReference(BusSpriteKind.Atlas, "items", "base");
        var layer = new BusAppearanceLayer(sprite, 0, 0, 16, 16, 0, false, false, 1, 1, 1, 1);
        var icon = BusSlotAppearance.Create(new[] { layer })!;

        var added = draft.AddSample(sample, 0, detailed: true, icon: icon);
        var copy = draft.Duplicate(added.Slot);
        var rule = draft.At(copy.Slot)!;
        var detail = new RuleDraft(rule, CanonicalAttributeSource.Instance.Read(sample)) { Name = "Copy" };
        draft.Replace(detail.Complete());
        draft.Move(copy.Slot, 4);

        Assert.That(draft.At(added.Slot)!.Icon, Is.SameAs(icon));
        Assert.That(draft.At(4)!.Icon, Is.SameAs(icon));
        Assert.That(draft.At(4)!.Conditions.Select(condition => condition.FieldId), Is.EqualTo(new[] { "item" }));
    }
}
