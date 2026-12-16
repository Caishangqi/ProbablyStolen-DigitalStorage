using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using ProbablyStolen.DigitalStorage.Api.Config;
using ProbablyStolen.DigitalStorage.Api.Networking.Security;
using ProbablyStolen.DigitalStorage.Api.Stacks;
using ProbablyStolen.DigitalStorage.Common.Application.Storage;
using ProbablyStolen.DigitalStorage.Common.Contracts.Storage;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage.Fluids;

namespace ProbablyStolen.DigitalStorage.Common.Tests;

[TestFixture]
public sealed class NetworkStorageFluidOrderTests
{
    private static readonly FluidMixture Water = FluidMixture.Of(FluidKey.Of("water"), FluidKeys.Litre);
    private static IActionSource Source => ActionSource.OfPlayer("tester");

    [Test]
    public void FluidInsertGroups_HighPriorityFirstThenPreferredWithinGroup()
    {
        var storage = new NetworkStorage();
        var low = Mount(storage, "low", -1, preferred: true);
        var plain = Mount(storage, "plain", 0, preferred: false);
        var holding = Mount(storage, "holding", 0, preferred: true);
        var high = Mount(storage, "high", 5, preferred: false);

        var groups = storage.FluidInsertGroups(Water, Source);

        Assert.That(groups, Is.EqualTo(new[] { new[] { high }, new[] { holding, plain }, new[] { low } }));
    }

    [Test]
    public void FluidInsertGroups_KeepsMountOrderInsideEachRound()
    {
        var storage = new NetworkStorage();
        var a = Mount(storage, "a", 0, preferred: false);
        var b = Mount(storage, "b", 0, preferred: true);
        var c = Mount(storage, "c", 0, preferred: false);
        var d = Mount(storage, "d", 0, preferred: true);

        Assert.That(storage.FluidInsertGroups(Water, Source).Single(), Is.EqualTo(new[] { b, d, a, c }));
    }

    [Test]
    public void FluidExtractOrder_LowPriorityFirst()
    {
        var storage = new NetworkStorage();
        var high = Mount(storage, "high", 3, preferred: true);
        var first = Mount(storage, "first", 0, preferred: false);
        var second = Mount(storage, "second", 0, preferred: true);
        var low = Mount(storage, "low", -2, preferred: false);

        Assert.That(storage.FluidExtractOrder(), Is.EqualTo(new[] { low, first, second, high }));
    }

    [Test]
    public void FluidMounts_StayApartFromItemStorage()
    {
        var storage = new NetworkStorage();
        Mount(storage, "fluid", 0, preferred: false);

        Assert.That(storage.ExtractOrder(), Is.Empty);
        Assert.That(storage.FluidExtractOrder(), Has.Count.EqualTo(1));
    }

    [Test]
    public void Mount_NullFluidStorage_Throws()
    {
        Assert.Throws<ArgumentNullException>(new Action(() => new NetworkStorage().Mount((IFluidStorage)null!, 0)));
    }

    private static StubFluidStorage Mount(NetworkStorage storage, string name, int priority, bool preferred)
    {
        var stub = new StubFluidStorage(name, preferred);
        storage.Mount(stub, priority);
        return stub;
    }

    private sealed class StubFluidStorage : IFluidStorage
    {
        private readonly string _name;
        private readonly bool _preferred;

        internal StubFluidStorage(string name, bool preferred)
        {
            _name = name;
            _preferred = preferred;
        }

        public bool IsPreferredStorageFor(FluidMixture what, IActionSource source) => _preferred;

        public FluidInsertResult Insert(FluidMixture offered, long maxAmount, FluidSlotRef? target, bool mayMix,
            Actionable mode, IActionSource source) => throw new NotSupportedException();

        public FluidExtractResult Extract(FluidSlotRef slot, long amount, Actionable mode, IActionSource source) =>
            throw new NotSupportedException();

        public void GetAvailableBuckets(ICollection<FluidBucketView> output)
        {
        }

        public string GetDescription() => _name;

        public override string ToString() => _name;
    }
}
