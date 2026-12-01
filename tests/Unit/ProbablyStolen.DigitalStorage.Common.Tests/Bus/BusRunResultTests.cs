using NUnit.Framework;
using ProbablyStolen.DigitalStorage.Common.Contracts.Transfers;

namespace ProbablyStolen.DigitalStorage.Common.Tests.Bus;

[TestFixture]
public sealed class BusRunResultTests
{
    [Test]
    public void Results_WithTheSameCountsAndReason_AreEqual()
    {
        Assert.That(new BusRunResult(3, 1, "full"), Is.EqualTo(new BusRunResult(3, 1, "full")));
        Assert.That(new BusRunResult(3, 1, "full"), Is.Not.EqualTo(new BusRunResult(3, 1, "refused")));
        Assert.That(new BusRunResult(3, 1, null), Is.Not.EqualTo(new BusRunResult(2, 1, null)));
        Assert.That(new BusRunResult(-1, -1, null), Is.EqualTo(BusRunResult.Nothing), "Negative counts are clamped to zero.");
    }

    [Test]
    public void Wait_IsPartOfEqualityAndDefaultsToNone()
    {
        Assert.That(new BusRunResult(0, 0, null).Wait, Is.EqualTo(BusWait.None));
        Assert.That(new BusRunResult(0, 0, null, BusWait.Items), Is.EqualTo(new BusRunResult(0, 0, null, BusWait.Items)));
        Assert.That(new BusRunResult(0, 0, null, BusWait.Items), Is.Not.EqualTo(new BusRunResult(0, 0, null, BusWait.Room)));
        Assert.That(new BusRunResult(0, 0, null, BusWait.Room), Is.Not.EqualTo(BusRunResult.Nothing));
    }

    [Test]
    public void HasStuck_IsTrueOnlyWhenItemsStayed()
    {
        Assert.That(new BusRunResult(5, 0, null).HasStuck, Is.False);
        Assert.That(new BusRunResult(0, 2, "full").HasStuck, Is.True);
    }
}
