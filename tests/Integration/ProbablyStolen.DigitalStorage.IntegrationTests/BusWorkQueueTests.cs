using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using ProbablyStolen.DigitalStorage.Platform.Logistics;

namespace ProbablyStolen.DigitalStorage.IntegrationTests;

[TestFixture]
public sealed class BusWorkQueueTests
{
    private sealed class Bus
    {
        internal Bus(string name) => Name = name;
        internal string Name { get; }
        public override string ToString() => Name;
    }

    private static readonly IReadOnlyList<int> Nothing = Array.Empty<int>();

    [Test]
    public void MarkingTheSameSlotTwice_RunsItOnce()
    {
        var queue = new BusWorkQueue<Bus>();
        var a = new Bus("a");
        queue.Mark(a, 3);
        queue.Mark(a, 3);
        queue.Mark(a, 1);
        var runs = new List<(Bus, int[])>();

        queue.Drain(() => true, (bus, slots) => { runs.Add((bus, slots.ToArray())); return Nothing; });

        Assert.That(runs, Has.Count.EqualTo(1));
        Assert.That(runs[0].Item2, Is.EqualTo(new[] { 3, 1 }));
        Assert.That(queue.IsEmpty, Is.True);
    }

    [Test]
    public void Buses_RunInTheOrderTheyWereFirstMarked()
    {
        var queue = new BusWorkQueue<Bus>();
        var (a, b) = (new Bus("a"), new Bus("b"));
        queue.Mark(b, 0);
        queue.Mark(a, 0);
        queue.Mark(b, 1);
        var order = new List<string>();

        queue.Drain(() => true, (bus, _) => { order.Add(bus.Name); return Nothing; });

        Assert.That(order, Is.EqualTo(new[] { "b", "a" }));
    }

    [Test]
    public void SlotsReturnedByWork_WaitBehindBusesAlreadyQueued()
    {
        var queue = new BusWorkQueue<Bus>();
        var (a, b) = (new Bus("a"), new Bus("b"));
        queue.Mark(a, 0);
        queue.Mark(b, 0);
        var order = new List<string>();
        var again = true;

        queue.Drain(() => order.Count < 3, (bus, slots) =>
        {
            order.Add(bus.Name);
            if (bus == a && again)
            {
                again = false;
                return slots;
            }
            return Nothing;
        });

        Assert.That(order, Is.EqualTo(new[] { "a", "b", "a" }));
        Assert.That(queue.IsEmpty, Is.True);
    }

    [Test]
    public void WithoutTime_NothingRunsAndEverythingStaysMarked()
    {
        var queue = new BusWorkQueue<Bus>();
        var a = new Bus("a");
        queue.Mark(a, 2);

        queue.Drain(() => false, (_, _) => throw new AssertionException("ran without time"));

        var delivered = new List<int>();
        queue.Drain(() => true, (_, slots) => { delivered.AddRange(slots); return Nothing; });
        Assert.That(delivered, Is.EqualTo(new[] { 2 }));
    }

    [Test]
    public void RemovedBus_IsSkipped()
    {
        var queue = new BusWorkQueue<Bus>();
        var (a, b) = (new Bus("a"), new Bus("b"));
        queue.Mark(a, 0);
        queue.Mark(b, 0);
        queue.Remove(a);
        var order = new List<string>();

        queue.Drain(() => true, (bus, _) => { order.Add(bus.Name); return Nothing; });

        Assert.That(order, Is.EqualTo(new[] { "b" }));
    }

    [Test]
    public void RemovedAndRemarkedBus_TakesItsNewPlaceInTheQueue()
    {
        var queue = new BusWorkQueue<Bus>();
        var (a, b) = (new Bus("a"), new Bus("b"));
        queue.Mark(a, 0);
        queue.Mark(b, 0);
        queue.Remove(a);
        queue.Mark(a, 2);
        var delivered = new List<(Bus, int)>();

        queue.Drain(() => true, (bus, slots) => { delivered.Add((bus, slots.Single())); return Nothing; });

        Assert.That(delivered, Is.EqualTo(new[] { (b, 0), (a, 2) }));
    }

    [Test]
    public void Take_ReturnsAndForgetsTheBusSlots()
    {
        var queue = new BusWorkQueue<Bus>();
        var a = new Bus("a");
        queue.Mark(a, 4);
        queue.Mark(a, 2);

        Assert.That(queue.Take(a), Is.EqualTo(new[] { 4, 2 }));
        Assert.That(queue.Take(a), Is.Empty);
        Assert.That(queue.IsEmpty, Is.True);
    }
}
