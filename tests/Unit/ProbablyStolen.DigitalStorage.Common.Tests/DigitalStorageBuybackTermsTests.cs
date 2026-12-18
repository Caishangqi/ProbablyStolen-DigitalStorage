using System.Linq;
using NUnit.Framework;
using ProbablyStolen.DigitalStorage.Common.Domain.Commerce;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage;

namespace ProbablyStolen.DigitalStorage.Common.Tests;

[TestFixture]
public sealed class DigitalStorageBuybackTermsTests
{
    [Test]
    public void Terms_UseApprovedPerVisitBudget()
    {
        Assert.That(DigitalStorageBuybackTerms.VisitBudget, Is.EqualTo(800));
    }

    [Test]
    public void BuyingIds_AreExactlyTheStandaloneStorageComponents()
    {
        Assert.That(DigitalStorageBuybackTerms.BuyingIds, Is.EquivalentTo(StorageTier.All.Select(tier => tier.ComponentId)));
        Assert.That(DigitalStorageBuybackTerms.BuyingIds, Does.Not.Contain("digital_storage.item_cell_housing"));
        Assert.That(DigitalStorageBuybackTerms.BuyingIds, Does.Not.Contain("digital_storage.item_storage_cell_64k"));
    }
}
