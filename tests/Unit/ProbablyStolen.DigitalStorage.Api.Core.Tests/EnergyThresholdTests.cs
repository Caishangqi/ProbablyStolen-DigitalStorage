using System.Collections.Generic;
using NUnit.Framework;
using ProbablyStolen.DigitalStorage.Api.Networking.Energy;

namespace ProbablyStolen.DigitalStorage.Api.Core.Tests;

[TestFixture]
public sealed class EnergyThresholdTests
{
    [Test]
    public void OrdersByLevelThenWatcher()
    {
        var watcher = new Watcher();

        Assert.That(new EnergyThreshold(5, watcher).CompareTo(new EnergyThreshold(10, watcher)), Is.LessThan(0));
        Assert.That(new EnergyThreshold(5, int.MinValue).CompareTo(new EnergyThreshold(5, watcher)), Is.LessThan(0));
        Assert.That(new EnergyThreshold(5, int.MaxValue).CompareTo(new EnergyThreshold(5, watcher)), Is.GreaterThan(0));
    }

    [Test]
    public void EqualityIsLevelAndSameWatcher()
    {
        var one = new Watcher();
        var other = new Watcher();

        Assert.That(new EnergyThreshold(5, one), Is.EqualTo(new EnergyThreshold(5, one)));
        Assert.That(new EnergyThreshold(5, one), Is.Not.EqualTo(new EnergyThreshold(5, other)));
        Assert.That(new EnergyThreshold(5, one), Is.Not.EqualTo(new EnergyThreshold(6, one)));
        Assert.That(new EnergyThreshold(5, one).GetHashCode(), Is.EqualTo(new EnergyThreshold(5, one).GetHashCode()));
        Assert.That(new EnergyThreshold(5, 0).GetEnergyWatcher(), Is.Null);
    }

    [Test]
    public void BoundsSelectEveryWatcherAtTheirLevels()
    {
        var set = new SortedSet<EnergyThreshold>
        {
            new(4, new Watcher()), new(5, new Watcher()), new(5, new Watcher()), new(9, new Watcher())
        };

        var view = set.GetViewBetween(new EnergyThreshold(5, int.MinValue), new EnergyThreshold(9, int.MaxValue));

        Assert.That(view, Has.Count.EqualTo(3));
    }

    [Test]
    public void DistinctWatchersAtOneLevelNeverCompareEqual()
    {
        var set = new SortedSet<EnergyThreshold>();
        for (var index = 0; index < 1000; index++) Assert.That(set.Add(new EnergyThreshold(5, new Watcher())), Is.True);

        Assert.That(set, Has.Count.EqualTo(1000));
    }

    private sealed class Watcher : IEnergyWatcher
    {
        public bool Add(double amount) => true;

        public bool Remove(double amount) => true;

        public void Reset()
        {
        }
    }
}
