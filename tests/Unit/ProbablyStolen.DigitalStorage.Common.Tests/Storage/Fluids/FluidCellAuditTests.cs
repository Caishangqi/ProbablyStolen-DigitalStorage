using NUnit.Framework;
using ProbablyStolen.DigitalStorage.Api.Stacks;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage.Fluids;

namespace ProbablyStolen.DigitalStorage.Common.Tests.Storage.Fluids;

[TestFixture]
public sealed class FluidCellAuditTests
{
    private static readonly FluidPageFacts Anchor = new(PageKind.Anchor, 0, false, false, 0, 0);

    private static FluidPageFacts Bucket(long volume = 0, long capacity = FluidBucketCapacity.Initial,
        bool unknown = false) => new(PageKind.Bucket, 1, true, unknown, capacity, volume);

    // A partition with slots 0 to count - 1, each holding water.
    /// <summary>Gets a binding whose only bucket is the spare on <paramref name="page"/>.</summary>
    private static FluidBucketBinding Spare(int page) => FluidBucketBinding.None.Bind(0, page).Release(0, out _);

    private static FluidPartitionConfig Partition(int count)
    {
        var config = FluidPartitionConfig.Empty(9);
        for (var index = 0; index < count; index++)
            Assert.That(config.TryAdd(index, id => FluidRuleSlot.FromSample(id, FluidMixture.Of(FluidKey.Of("water"), 1_000), "water"),
                out config, out _), Is.True);
        return config;
    }

    [Test]
    public void ANewEmptyCellChecksOut()
    {
        Assert.That(FluidCellAudit.Check(FluidCellSchema.Current, FluidPartitionConfig.Empty(9), FluidBucketBinding.None,
            new[] { Anchor }), Is.Null);
    }

    [Test]
    public void BoundBucketsAndASpareCheckOut()
    {
        var binding = FluidBucketBinding.None.Bind(0, 1).Bind(1, 2).Release(1, out _);
        Assert.That(FluidCellAudit.Check(FluidCellSchema.Current, Partition(1), binding,
            new[] { Anchor, Bucket(volume: 1_000), Bucket() }), Is.Null);
    }

    [Test]
    public void ASlotWithSeveralBucketsChecksOut()
    {
        var binding = FluidBucketBinding.None.Bind(0, 1).Bind(0, 2);
        Assert.That(FluidCellAudit.Check(FluidCellSchema.Current, Partition(1), binding,
            new[] { Anchor, Bucket(volume: 1_000), Bucket(volume: 1_000) }), Is.Null);
    }

    [TestCase(null)]
    [TestCase(0)]
    [TestCase(2)]
    public void AnUnknownFormatIsReported(int? schema)
    {
        Assert.That(FluidCellAudit.Check(schema, FluidPartitionConfig.Empty(9), FluidBucketBinding.None, new[] { Anchor }),
            Is.EqualTo(FluidAuditFailure.UnknownSchema));
    }

    [Test]
    public void UnreadableTagsAreReported()
    {
        Assert.That(FluidCellAudit.Check(1, null, FluidBucketBinding.None, new[] { Anchor }),
            Is.EqualTo(FluidAuditFailure.PartitionUnreadable));
        Assert.That(FluidCellAudit.Check(1, FluidPartitionConfig.Empty(9), null, new[] { Anchor }),
            Is.EqualTo(FluidAuditFailure.BindingsUnreadable));
    }

    [Test]
    public void ItemsOnTheAnchorOrOnOtherPagesAreReported()
    {
        var config = FluidPartitionConfig.Empty(9);
        Assert.That(FluidCellAudit.Check(1, config, FluidBucketBinding.None,
            new[] { new FluidPageFacts(PageKind.Anchor, 1, false, false, 0, 0) }), Is.EqualTo(FluidAuditFailure.UnexpectedPage));
        Assert.That(FluidCellAudit.Check(1, config, FluidBucketBinding.None,
            new[] { Anchor, new FluidPageFacts(PageKind.Strip, 0, false, false, 0, 0) }), Is.EqualTo(FluidAuditFailure.UnexpectedPage));
    }

    [Test]
    public void ABucketPageWithoutExactlyOneBucketIsReported()
    {
        var binding = Spare(1);
        var config = FluidPartitionConfig.Empty(9);
        Assert.That(FluidCellAudit.Check(1, config, binding,
            new[] { Anchor, new FluidPageFacts(PageKind.Bucket, 0, false, false, 0, 0) }), Is.EqualTo(FluidAuditFailure.BucketMissing));
        Assert.That(FluidCellAudit.Check(1, config, binding,
            new[] { Anchor, new FluidPageFacts(PageKind.Bucket, 2, false, false, 0, 0) }), Is.EqualTo(FluidAuditFailure.BucketMissing));
        Assert.That(FluidCellAudit.Check(1, config, binding,
            new[] { Anchor, new FluidPageFacts(PageKind.Bucket, 1, false, false, 0, 0) }), Is.EqualTo(FluidAuditFailure.BucketMissing));
    }

    [Test]
    public void BindingsMustNameEachBucketPageOnce()
    {
        var config = Partition(1);
        // An unbound bucket page.
        Assert.That(FluidCellAudit.Check(1, config, FluidBucketBinding.None, new[] { Anchor, Bucket() }),
            Is.EqualTo(FluidAuditFailure.BindingMismatch));
        // A binding past the last page.
        Assert.That(FluidCellAudit.Check(1, config, FluidBucketBinding.None.Bind(0, 2), new[] { Anchor, Bucket() }),
            Is.EqualTo(FluidAuditFailure.BindingMismatch));
    }

    [Test]
    public void ABindingForASlotOutsideThePartitionIsReported()
    {
        Assert.That(FluidCellAudit.Check(1, FluidPartitionConfig.Empty(9), FluidBucketBinding.None.Bind(4, 1),
            new[] { Anchor, Bucket(volume: 10) }), Is.EqualTo(FluidAuditFailure.UnknownSlot));
    }

    [Test]
    public void ASpareHoldingLiquidIsReported()
    {
        Assert.That(FluidCellAudit.Check(1, FluidPartitionConfig.Empty(9), Spare(1),
            new[] { Anchor, Bucket(volume: 1) }), Is.EqualTo(FluidAuditFailure.SpareNotEmpty));
    }

    [Test]
    public void UnknownLiquidsAndBadCapacitiesAreReported()
    {
        var binding = FluidBucketBinding.None.Bind(0, 1);
        var config = Partition(1);
        Assert.That(FluidCellAudit.Check(1, config, binding, new[] { Anchor, Bucket(volume: 5, unknown: true) }),
            Is.EqualTo(FluidAuditFailure.UnknownLiquid));
        Assert.That(FluidCellAudit.Check(1, config, binding, new[] { Anchor, Bucket(volume: 5, capacity: 0) }),
            Is.EqualTo(FluidAuditFailure.InvalidCapacity));
        Assert.That(FluidCellAudit.Check(1, config, binding,
            new[] { Anchor, Bucket(volume: 5, capacity: FluidBucketCapacity.SafeMaximum + 1) }),
            Is.EqualTo(FluidAuditFailure.InvalidCapacity));
        Assert.That(FluidCellAudit.Check(1, config, binding, new[] { Anchor, Bucket(volume: 11, capacity: 10) }),
            Is.EqualTo(FluidAuditFailure.InvalidCapacity));
    }
}
