using NUnit.Framework;
using ProbablyStolen.DigitalStorage.Platform.Logistics;

namespace ProbablyStolen.DigitalStorage.Platform.Tests;

[TestFixture]
public sealed class BusInventoryEligibilityTests
{
    private class DerivedSlotInventory : GameSlotInventory
    {
    }

    private sealed class ForwardingProxySlotInventory : DerivedSlotInventory
    {
        public override bool UncheckedAccept(GameItem item) => false;
    }

    [Test]
    public void IsSupportedInventoryType_AcceptsOnlyConcreteGridAndSlotInventories()
    {
        Assert.That(BusInventoryEligibility.IsSupportedInventoryType(typeof(GameGridInventory)), Is.True);
        Assert.That(BusInventoryEligibility.IsSupportedInventoryType(typeof(GameSlotInventory)), Is.True);
        Assert.That(BusInventoryEligibility.IsSupportedInventoryType(typeof(GameGridScrollableInventory)), Is.False);
        Assert.That(BusInventoryEligibility.IsSupportedInventoryType(typeof(DerivedSlotInventory)), Is.False);
        Assert.That(BusInventoryEligibility.IsSupportedInventoryType(typeof(ForwardingProxySlotInventory)), Is.False);
        Assert.That(BusInventoryEligibility.IsSupportedInventoryType(null), Is.False);
    }
}
