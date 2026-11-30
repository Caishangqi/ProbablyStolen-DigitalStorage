using System;
using System.Collections.Generic;
using NUnit.Framework;
using ProbablyStolen.DigitalStorage.Common.Domain.Machines.Bus;
using ProbablyStolen.DigitalStorage.Platform.Logistics;
using ProbablyStolen.DigitalStorage.Platform.Storage;

namespace ProbablyStolen.DigitalStorage.IntegrationTests;

[TestFixture]
public sealed class ImportBusOverflowRouterTests
{
    [TestCase(true, false, true, false)]
    [TestCase(false, false, false, false)]
    [TestCase(true, true, false, false)]
    [TestCase(true, false, false, true)]
    public void CanOffer_OnlyOriginalNonReentrantRefusalEntersDigitalRouting(bool ranNative, bool reentry, bool handled, bool expected) =>
        Assert.That(ImportBusOverflowRouter.CanOffer(ranNative, reentry, handled), Is.EqualTo(expected));

    [Test]
    public void LinksSource_RequiresExplicitLinkToSameInventoryInstance()
    {
        var source = new GameGridInventory { identifier = "output" };
        var replacement = new GameGridInventory { identifier = source.identifier };
        var unlinked = ImportBusSlotConfig.New(0);
        var target = BusTargetKey.Item(17, 2);
        var linked = unlinked.With(target: target, keep: 5);

        Assert.That(ImportBusOverflowRouter.LinksSource(unlinked, source, _ => source), Is.False);
        Assert.That(ImportBusOverflowRouter.LinksSource(linked, source, _ => replacement), Is.False);
        Assert.That(ImportBusOverflowRouter.LinksSource(linked, source, _ => null), Is.False);
        Assert.That(ImportBusOverflowRouter.LinksSource(linked, source, key => key == target ? source : null), Is.True);
    }

    [TestCase(false)]
    [TestCase(true)]
    public void Route_RefusalsContinueInIdAndSlotOrder_StopsAtFirstTerminalOutcome(bool unsafeRemainder)
    {
        var offers = new List<(int, int)>();
        var terminal = unsafeRemainder ? OverflowOutcome.StoppedUnsafe : OverflowOutcome.Stored;

        var outcome = ImportBusOverflowRouter.Route(new[] { 12, 7, 21 }, id => id,
            id => id == 7 ? new[] { 5, 2 } : new[] { 1 }, (id, ordinal) =>
            {
                offers.Add((id, ordinal));
                return id == 12 ? terminal : OverflowOutcome.PendingFallback;
            });

        Assert.That(offers, Is.EqualTo(new[] { (7, 2), (7, 5), (12, 1) }));
        Assert.That(outcome, Is.EqualTo(terminal));
        Assert.That(ImportBusOverflowRouter.StopsFallback(outcome), Is.True);
    }

    [Test]
    public void Route_NoOffersAccepted_LeavesCallerFallbackEnabled()
    {
        var outcome = ImportBusOverflowRouter.Route(new[] { 7, 12 }, id => id,
            id => id == 7 ? Array.Empty<int>() : new[] { 1 }, (_, _) => OverflowOutcome.PendingFallback);

        Assert.That(outcome, Is.EqualTo(OverflowOutcome.PendingFallback));
        Assert.That(ImportBusOverflowRouter.StopsFallback(outcome), Is.False);
    }
}
