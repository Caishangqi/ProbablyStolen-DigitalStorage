using System.Collections.Generic;
using NUnit.Framework;
using ProbablyStolen.DigitalStorage.Client.Interaction.Slots;

namespace ProbablyStolen.DigitalStorage.Client.Tests.Slots;

[TestFixture]
public sealed class SlotGridOpsTests
{
    [Test]
    public void NearestFreeByGrid_PrefersTheClosestThenTheSmallerSlot()
    {
        Assert.That(SlotGridOps.NearestFree(5, new HashSet<int> { 5 }, 16, 4), Is.EqualTo(1));
        Assert.That(SlotGridOps.NearestFree(5, new HashSet<int> { 1, 4, 5 }, 16, 4), Is.EqualTo(6));
        Assert.That(SlotGridOps.NearestFree(0, new HashSet<int> { 0, 1 }, 2, 4), Is.EqualTo(-1));
    }

    [Test]
    public void NearestFreeByCoordinates_UsesPositionsNotOrdinals()
    {
        var slots = new[] { (0, 0, -1), (1, 1, -1), (2, 4, 0), (3, -1, 0), (7, 1, 4) };

        Assert.That(SlotGridOps.NearestFree((0, -1), slots, new HashSet<int> { 0 }), Is.EqualTo(1));
        Assert.That(SlotGridOps.NearestFree((-1, 1), slots, new HashSet<int> { 0 }), Is.EqualTo(3));
        Assert.That(SlotGridOps.NearestFree((1, 3), slots, new HashSet<int> { 0, 1, 2, 3 }), Is.EqualTo(7));
        Assert.That(SlotGridOps.NearestFree((1, 3), slots, new HashSet<int> { 0, 1, 2, 3, 7 }), Is.EqualTo(-1));
    }

    [Test]
    public void NearestFreeByCoordinates_BreaksTiesBySmallerOrdinal()
    {
        var slots = new[] { (9, 1, 0), (4, -1, 0) };

        Assert.That(SlotGridOps.NearestFree((0, 0), slots, new HashSet<int>()), Is.EqualTo(4));
    }
}
