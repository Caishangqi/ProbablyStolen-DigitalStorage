using System;
using System.Linq;
using NUnit.Framework;
using ProbablyStolen.DigitalStorage.Common.Application.Transfers;
using ProbablyStolen.DigitalStorage.Common.Domain.Machines.Bus;

namespace ProbablyStolen.DigitalStorage.Common.Tests.Bus;

[TestFixture]
public sealed class BusSchedulerTests
{
    [Test]
    public void Default_AlwaysStartsFromTheFirst()
    {
        Assert.That(BusScheduler.Order(BusSchedulingMode.Default, 4, 3, new Random(1)), Is.EqualTo(new[] { 0, 1, 2, 3 }));
    }

    [Test]
    public void RoundRobin_StartsAtTheCursorAndWraps()
    {
        Assert.That(BusScheduler.Order(BusSchedulingMode.RoundRobin, 4, 2, new Random(1)), Is.EqualTo(new[] { 2, 3, 0, 1 }));
        Assert.That(BusScheduler.Order(BusSchedulingMode.RoundRobin, 3, 7, new Random(1)), Is.EqualTo(new[] { 1, 2, 0 }),
            "A cursor left from a longer list wraps into the current one.");
    }

    [Test]
    public void Random_VisitsEveryEntryOnceFromARandomStart()
    {
        var starts = Enumerable.Range(0, 50).Select(seed =>
        {
            var order = BusScheduler.Order(BusSchedulingMode.Random, 5, 0, new Random(seed));
            Assert.That(order.OrderBy(index => index), Is.EqualTo(new[] { 0, 1, 2, 3, 4 }));
            return order[0];
        }).Distinct().Count();

        Assert.That(starts, Is.GreaterThan(1));
    }

    [Test]
    public void Random_WithTheSameSeed_IsRepeatable()
    {
        Assert.That(BusScheduler.Order(BusSchedulingMode.Random, 6, 0, new Random(42)),
            Is.EqualTo(BusScheduler.Order(BusSchedulingMode.Random, 6, 0, new Random(42))));
    }

    [Test]
    public void EmptyList_HasNoOrder()
    {
        Assert.That(BusScheduler.Order(BusSchedulingMode.RoundRobin, 0, 3, new Random(1)), Is.Empty);
        Assert.That(BusScheduler.Advance(BusSchedulingMode.RoundRobin, 3, 2, 0, true), Is.Zero);
    }

    [Test]
    public void Advance_MovesOnlyARoundRobinRunThatDidWork()
    {
        Assert.That(BusScheduler.Advance(BusSchedulingMode.RoundRobin, 1, 2, 4, didWork: true), Is.EqualTo(3));
        Assert.That(BusScheduler.Advance(BusSchedulingMode.RoundRobin, 3, 2, 4, didWork: true), Is.EqualTo(1));
        Assert.That(BusScheduler.Advance(BusSchedulingMode.RoundRobin, 1, 2, 4, didWork: false), Is.EqualTo(1));
        Assert.That(BusScheduler.Advance(BusSchedulingMode.Default, 1, 2, 4, didWork: true), Is.EqualTo(1));
        Assert.That(BusScheduler.Advance(BusSchedulingMode.Random, 1, 2, 4, didWork: true), Is.EqualTo(1));
    }

    [Test]
    public void Advance_KeepsTheCursorInsideAShrunkList()
    {
        Assert.That(BusScheduler.Advance(BusSchedulingMode.RoundRobin, 9, 0, 4, didWork: false), Is.EqualTo(1));
    }

    [Test]
    public void Cursor_KeepsOnePositionPerSlotAndResets()
    {
        var cursor = new BusScheduleCursor { Slot = 2 };
        cursor.SetEntry(5, 3);

        Assert.That((cursor.Slot, cursor.EntryOf(5), cursor.EntryOf(6)), Is.EqualTo((2, 3, 0)));
        cursor.Reset();
        Assert.That((cursor.Slot, cursor.EntryOf(5)), Is.EqualTo((0, 0)));
    }
}
