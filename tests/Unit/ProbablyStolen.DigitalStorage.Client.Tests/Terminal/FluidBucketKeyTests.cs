using System;
using System.Linq;
using NUnit.Framework;
using ProbablyStolen.DigitalStorage.Api.Stacks;
using ProbablyStolen.DigitalStorage.Client.Terminal.Presentation;

namespace ProbablyStolen.DigitalStorage.Client.Tests.Terminal;

[TestFixture]
public sealed class FluidBucketKeyTests
{
    [Test]
    public void Key_BelongsToFluidsAndIdentifiesCellAndSlot()
    {
        var key = new FluidBucketKey(3, 7);

        Assert.That(key.GetKeyType(), Is.SameAs(KeyType.Fluids()));
        Assert.That(KeyType.Fluids().Contains(key), Is.True);
        Assert.That(KeyType.Items().Contains(key), Is.False);
        Assert.That(key.GetId(), Is.EqualTo("fluid_bucket:3:7"));
        Assert.That(key, Is.EqualTo(new FluidBucketKey(3, 7)));
        Assert.That(key, Is.Not.EqualTo(new FluidBucketKey(3, 8)));
        Assert.That(key, Is.Not.EqualTo(new FluidBucketKey(4, 7)));
    }

    [Test]
    public void Key_NegativeSlot_Throws()
    {
        Assert.Throws<ArgumentOutOfRangeException>(new Action(() => _ = new FluidBucketKey(1, -1)));
    }

    [Test]
    public void Entry_HoldsBucketKeyAndRefusesItemAccess()
    {
        var entry = new TerminalEntry(new FluidBucketKey(1, 0), 1, "Water", "fluid");

        Assert.That(entry.Document, Is.Not.Null);
        Assert.Throws<InvalidOperationException>(new Action(() => _ = entry.Item));
    }

    [Test]
    public void Menu_AssignsSerialsToBucketsAndItemsAlike()
    {
        var helper = new IncrementalUpdateHelper();
        var bucket = new FluidBucketKey(1, 0);
        var item = new ItemKey("apple");

        var bucketSerial = helper.GetOrAssignSerial(bucket);
        var itemSerial = helper.GetOrAssignSerial(item);

        Assert.That(bucketSerial, Is.Not.EqualTo(itemSerial));
        Assert.That(helper.GetBySerial(bucketSerial), Is.EqualTo(bucket));
        Assert.That(helper.GetSerial(new FluidBucketKey(1, 0)), Is.EqualTo(bucketSerial));
    }

    [Test]
    public void IdentityGroup_SeparatesBucketsOfDifferentCells()
    {
        var first = new TerminalEntry(new FluidBucketKey(1, 0), 1, "Water", "fluid");
        var second = new TerminalEntry(new FluidBucketKey(2, 0), 1, "Water", "fluid");

        var groups = IdentityProjection.Project(new[] { first, second });

        Assert.That(groups.Select(group => group.Id).Distinct().Count(), Is.EqualTo(2));
    }
}
