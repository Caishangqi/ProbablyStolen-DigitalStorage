using NUnit.Framework;
using ProbablyStolen.DigitalStorage.Common.Contracts.Transfers;

namespace ProbablyStolen.DigitalStorage.Common.Tests.Bus;

[TestFixture]
public sealed class ImportBusRunResultTests
{
    [Test]
    public void Results_WithTheSameCountsAndReason_AreEqual()
    {
        Assert.That(new ImportBusRunResult(3, 1, "full"), Is.EqualTo(new ImportBusRunResult(3, 1, "full")));
        Assert.That(new ImportBusRunResult(3, 1, "full"), Is.Not.EqualTo(new ImportBusRunResult(3, 1, "refused")));
        Assert.That(new ImportBusRunResult(3, 1, null), Is.Not.EqualTo(new ImportBusRunResult(2, 1, null)));
        Assert.That(new ImportBusRunResult(-1, -1, null), Is.EqualTo(ImportBusRunResult.Nothing), "Negative counts are clamped to zero.");
    }

    [Test]
    public void HasStuck_IsTrueOnlyWhenItemsStayed()
    {
        Assert.That(new ImportBusRunResult(5, 0, null).HasStuck, Is.False);
        Assert.That(new ImportBusRunResult(0, 2, "full").HasStuck, Is.True);
    }
}
