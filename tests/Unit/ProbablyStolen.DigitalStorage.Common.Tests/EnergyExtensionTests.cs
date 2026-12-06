using System;
using System.Collections.Generic;
using NUnit.Framework;
using ProbablyStolen.DigitalStorage.Api.Config;
using ProbablyStolen.DigitalStorage.Api.Networking.Energy;
using ProbablyStolen.DigitalStorage.Common.Domain.Network.Energy;

namespace ProbablyStolen.DigitalStorage.Common.Tests;

[TestFixture]
public sealed class EnergyExtensionTests
{
    [Test]
    public void Watchers_TellEachWatcherOncePerCheckWhenALevelIsPassed()
    {
        var watchers = new EnergyWatchers();
        var energy = new FakeEnergy { Stored = 100 };
        var node = new Node();
        var watcher = watchers.Add(node);
        Assert.That(node.Watcher, Is.SameAs(watcher));
        Assert.That(watcher.Add(50), Is.True);
        Assert.That(watcher.Add(50), Is.False);
        Assert.That(watcher.Add(60), Is.True);

        watchers.Check(energy);
        Assert.That(node.Passes, Is.Zero, "the first check only records the level");
        energy.Stored = 40;
        watchers.Check(energy);
        Assert.That(node.Passes, Is.EqualTo(1));
        energy.Stored = 45;
        watchers.Check(energy);
        Assert.That(node.Passes, Is.EqualTo(1));
        energy.Stored = 50;
        watchers.Check(energy);
        Assert.That(node.Passes, Is.EqualTo(2), "reaching a level counts as passing it");
    }

    [Test]
    public void Watchers_RemovedOrResetLevelsAreNotReported()
    {
        var watchers = new EnergyWatchers();
        var energy = new FakeEnergy { Stored = 0 };
        var node = new Node();
        var watcher = watchers.Add(node);
        watcher.Add(10);
        watcher.Add(20);
        watchers.Check(energy);

        Assert.That(watcher.Remove(10), Is.True);
        Assert.That(watcher.Remove(10), Is.False);
        watcher.Reset();
        energy.Stored = 30;
        watchers.Check(energy);

        Assert.That(node.Passes, Is.Zero);
        Assert.Throws<ArgumentOutOfRangeException>(new Action(() => watcher.Add(-1)));
    }

    [Test]
    public void Watchers_ReplacedWatcherStopsReporting()
    {
        var watchers = new EnergyWatchers();
        var energy = new FakeEnergy { Stored = 0 };
        var node = new Node();
        var old = watchers.Add(node);
        old.Add(10);
        watchers.Check(energy);

        watchers.Add(node);
        Assert.That(old.Add(5), Is.False);
        energy.Stored = 30;
        watchers.Check(energy);

        Assert.That(node.Passes, Is.Zero);
    }

    [Test]
    public void Generators_OnlyTheStrongestCountsAndStaysUntilBeaten()
    {
        var generators = new PassiveGenerators();
        var weak = new Generator(2);
        var strong = new Generator(5);
        var equal = new Generator(5);
        generators.Add(weak);
        generators.Add(strong);
        generators.Add(equal);

        generators.OnCycleStart();

        Assert.That(weak.IsSuppressed(), Is.True);
        Assert.That(strong.IsSuppressed(), Is.False);
        Assert.That(equal.IsSuppressed(), Is.True, "an equal rate does not replace the current generator");
        var energy = new FakeEnergy();
        Assert.That(generators.OnCycleEnd(energy), Is.EqualTo(5));
        Assert.That(energy.Stored, Is.EqualTo(5));

        generators.Remove(strong);
        generators.OnCycleStart();
        Assert.That(weak.IsSuppressed() ^ equal.IsSuppressed(), Is.True);
        Assert.That(equal.IsSuppressed(), Is.False);
    }

    [Test]
    public void Generators_WithoutGeneratorsStoreNothing()
    {
        var generators = new PassiveGenerators();
        generators.OnCycleStart();

        Assert.That(generators.OnCycleEnd(new FakeEnergy()), Is.Zero);
    }

    [Test]
    public void Sink_PassesNativeEnergyToTheNetworkAndRefusesOtherUnits()
    {
        var energy = new FakeEnergy { Room = 30 };
        var sink = new ExternalPowerSink(() => energy);

        Assert.That(sink.InjectExternalPower(PowerUnit.Native, 50, Actionable.Modulate), Is.EqualTo(20));
        Assert.That(energy.Stored, Is.EqualTo(30));
        Assert.That(sink.GetExternalPowerDemand(PowerUnit.Native, 100), Is.Zero);
        Assert.That(sink.GetMaxPower(), Is.Zero);
        Assert.That(sink.IsPublicPowerStorage(), Is.False);
        Assert.That(sink.GetPowerFlow(), Is.EqualTo(AccessRestriction.Write));
        Assert.That(new ExternalPowerSink(() => null).InjectExternalPower(PowerUnit.Native, 7, Actionable.Modulate),
            Is.EqualTo(7));
    }

    private sealed class Node : IEnergyWatcherNode
    {
        internal IEnergyWatcher? Watcher { get; private set; }

        internal int Passes { get; private set; }

        public void UpdateWatcher(IEnergyWatcher watcher) => Watcher = watcher;

        public void OnThresholdPass(IEnergyService energy) => Passes++;
    }

    private sealed class Generator : IPassiveEnergyGenerator
    {
        private readonly double _rate;
        private bool _suppressed;

        internal Generator(double rate) => _rate = rate;

        public double GetRate() => _rate;

        public void SetSuppressed(bool suppressed) => _suppressed = suppressed;

        public bool IsSuppressed() => _suppressed;
    }

    private sealed class FakeEnergy : IEnergyService
    {
        internal double Stored { get; set; }

        internal double Room { get; set; } = double.MaxValue;

        public double ExtractPower(double amount, Actionable mode, PowerMultiplier multiplier) => 0;

        public double GetIdlePowerUsage() => 0;

        public double GetChannelPowerUsage() => 0;

        public double GetAvgPowerUsage() => 0;

        public double GetAvgPowerInjection() => 0;

        public bool IsNetworkPowered() => true;

        public double InjectPower(double amount, Actionable mode)
        {
            var stored = Math.Min(amount, Room);
            if (mode == Actionable.Modulate)
            {
                Stored += stored;
                Room -= stored;
            }

            return amount - stored;
        }

        public double GetStoredPower() => Stored;

        public double GetMaxStoredPower() => Stored + Room;

        public double GetEnergyDemand(double maxRequired) => Math.Min(maxRequired, Room);
    }
}
