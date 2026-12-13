using System;
using NUnit.Framework;
using ProbablyStolen.DigitalStorage.Api.Stacks;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage.Fluids;
using ProbablyStolen.DigitalStorage.Platform.Behaviors;
using ProbablyStolen.DigitalStorage.Platform.Native;

namespace ProbablyStolen.DigitalStorage.Platform.Tests;

[TestFixture]
internal sealed class ContainerItemStrategiesTests
{
    private StubStrategy _fluids = null!;

    [SetUp]
    public void SetUp()
    {
        ContainerItemStrategies.Remove(FluidContainerItemStrategy.Instance);
        _fluids = new StubStrategy(KeyType.Fluids());
    }

    [TearDown]
    public void TearDown() => ContainerItemStrategies.Remove(_fluids);

    [TestCase(NativeLiquidContainer.Usable, true, ContainerRefusal.None)]
    [TestCase(NativeLiquidContainer.Usable, false, ContainerRefusal.NotOwned)]
    [TestCase(NativeLiquidContainer.None, true, ContainerRefusal.NotContainer)]
    [TestCase(NativeLiquidContainer.Wine, true, ContainerRefusal.Wine)]
    [TestCase(NativeLiquidContainer.Filter, true, ContainerRefusal.Filter)]
    [TestCase(NativeLiquidContainer.Dropper, true, ContainerRefusal.Dropper)]
    [TestCase(NativeLiquidContainer.Pipette, true, ContainerRefusal.Pipette)]
    public void Judge_AcceptsOnlyOwnedOrdinaryContainers(NativeLiquidContainer kind, bool usable, ContainerRefusal expected) =>
        Assert.That(FluidContainerItemStrategy.Judge(kind, usable), Is.EqualTo(expected));

    [Test]
    public void FluidStrategy_HandlesTheFluidKeyType() =>
        Assert.That(FluidContainerItemStrategy.Instance.KeyType, Is.SameAs(KeyType.Fluids()));

    [Test]
    public void Register_MakesTheTypeSupported()
    {
        Assert.That(ContainerItemStrategies.IsTypeSupported(KeyType.Fluids()), Is.False);
        ContainerItemStrategies.Register(_fluids);
        Assert.That(ContainerItemStrategies.IsTypeSupported(KeyType.Fluids()), Is.True);
        Assert.That(ContainerItemStrategies.IsTypeSupported(KeyType.Items()), Is.False);
        Assert.That(ContainerItemStrategies.GetSupportedKeyTypes(), Is.EqualTo(new[] { KeyType.Fluids() }));
    }

    [Test]
    public void Register_IgnoresTheSameStrategyAndRefusesASecondOneForTheType()
    {
        ContainerItemStrategies.Register(_fluids);
        ContainerItemStrategies.Register(_fluids);
        Assert.That(ContainerItemStrategies.GetSupportedKeyTypes(), Has.Count.EqualTo(1));
        Assert.Throws<InvalidOperationException>(new Action(() =>
            ContainerItemStrategies.Register(new StubStrategy(KeyType.Fluids()))));
    }

    [Test]
    public void Remove_DropsSupport()
    {
        ContainerItemStrategies.Register(_fluids);
        Assert.That(ContainerItemStrategies.Remove(_fluids), Is.True);
        Assert.That(ContainerItemStrategies.IsTypeSupported(KeyType.Fluids()), Is.False);
        Assert.That(ContainerItemStrategies.GetSupportedKeyTypes(), Is.Empty);
    }

    private sealed class StubStrategy : IContainerItemStrategy
    {
        internal StubStrategy(KeyType type) => KeyType = type;

        public KeyType KeyType { get; }

        public FluidMixture? GetContainedStack(GameItem item) => null;

        public ContainerItemContext? FindCarriedContext(GameItem item, out ContainerRefusal refusal)
        {
            refusal = ContainerRefusal.NotContainer;
            return null;
        }

        public void PlayFillSound(GameItem item)
        {
        }

        public void PlayEmptySound(GameItem item)
        {
        }
    }
}
