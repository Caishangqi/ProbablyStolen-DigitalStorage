using NUnit.Framework;
using ProbablyStolen.DigitalStorage.Common.Domain.Machines.Bus;
using ProbablyStolen.DigitalStorage.Platform.Logistics;

namespace ProbablyStolen.DigitalStorage.Platform.Tests;

[TestFixture]
public sealed class BusInventoryEligibilityTests
{
    [TestCase(IOBusKind.Import)]
    [TestCase(IOBusKind.Export)]
    public void TryValidate_MissingInventoryRefusesBeforeInspectingTheGame(IOBusKind kind)
    {
        Assert.That(BusInventoryEligibility.TryValidate(null, kind, null, out var refusal, out var loss), Is.False);
        Assert.That(refusal, Is.EqualTo("bus_refuse_not_grid"));
        Assert.That(loss, Is.EqualTo(BusTargetLoss.NotGrid));
    }
}
