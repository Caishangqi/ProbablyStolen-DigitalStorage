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

        queue.Drain(() => true, (bus, slots, _) => { runs.Add((bus, slots.ToArray())); return Nothing; });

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

        queue.Drain(() => true, (bus, _, _) => { order.Add(bus.Name); return Nothing; });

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

        queue.Drain(() => order.Count < 3, (bus, slots, _) =>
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

        queue.Drain(() => false, (_, _, _) => throw new AssertionException("ran without time"));

        var delivered = new List<int>();
        queue.Drain(() => true, (_, slots, _) => { delivered.AddRange(slots); return Nothing; });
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

        queue.Drain(() => true, (bus, _, _) => { order.Add(bus.Name); return Nothing; });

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

        queue.Drain(() => true, (bus, slots, _) => { delivered.Add((bus, slots.Single())); return Nothing; });

        Assert.That(delivered, Is.EqualTo(new[] { (b, 0), (a, 2) }));
    }

    [TestCase(false)]
    [TestCase(true)]
    public void RemoveCountWakes_KeepsUnconditionalMarksInEitherOrder(bool countFirst)
    {
        var queue = new BusWorkQueue<Bus>();
        var bus = new Bus("bus");
        var grid = new GameGridInventory();
        queue.Mark(bus, 0, grid);
        queue.Mark(bus, 1, countFirst ? grid : null);
        queue.Mark(bus, 1, countFirst ? null : grid);
        queue.Mark(bus, 2);

        queue.RemoveCountWakes(bus, new[] { 0, 1, 2 }, queue.CountWakeVersion);

        Assert.That(queue.Take(bus, out var countSources), Is.EqualTo(new[] { 1, 2 }));
        Assert.That(countSources, Is.Null);
    }

    [Test]
    public void Drain_ContinuedCountWakeKeepsItsSourceUnlessMarkedAgainDuringWork()
    {
        var queue = new BusWorkQueue<Bus>();
        var bus = new Bus("bus");
        var oldGrid = new GameGridInventory();
        var newGrid = new GameGridInventory();
        queue.Mark(bus, 0, oldGrid);
        queue.Mark(bus, 1, oldGrid);
        queue.Mark(bus, 2, oldGrid);
        var runs = 0;

        queue.Drain(() => runs == 0, (part, slots, _) =>
        {
            runs++;
            queue.Mark(part, 0, newGrid);
            queue.Mark(part, 2);
            return slots;
        });

        Assert.That(queue.Take(bus, out var sources), Is.EqualTo(new[] { 0, 2, 1 }));
        Assert.That(sources![0].Grid, Is.SameAs(newGrid));
        Assert.That(sources[1].Grid, Is.SameAs(oldGrid));
        Assert.That(sources.ContainsKey(2), Is.False);
    }

    [Test]
    public void Take_ReturnsAndForgetsTheBusSlots()
    {
        var queue = new BusWorkQueue<Bus>();
        var a = new Bus("a");
        queue.Mark(a, 4);
        queue.Mark(a, 2);

        Assert.That(queue.Take(a, out _), Is.EqualTo(new[] { 4, 2 }));
        Assert.That(queue.Take(a, out _), Is.Empty);
        Assert.That(queue.IsEmpty, Is.True);
    }
}
