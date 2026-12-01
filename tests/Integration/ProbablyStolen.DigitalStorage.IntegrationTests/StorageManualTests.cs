using System;
using System.Collections.Generic;
using NUnit.Framework;
using ProbablyStolen.DigitalStorage.Platform.Client;
using ProbablyStolen.DigitalStorage.Platform.Content;

namespace ProbablyStolen.DigitalStorage.IntegrationTests;

[TestFixture]
public sealed class StorageManualTests
{
    [Test]
    public void FindActionPage_ChapterMoved_UsesNewPosition()
    {
        var before = new[] { "toc", "storage_cells", "terminal" };
        var after = new[] { "toc", "terminal", "storage_cells" };
        Assert.That(ManualPageRouting.FindActionPage(before, "goto:storage_cells"), Is.EqualTo(1));
        Assert.That(ManualPageRouting.FindActionPage(after, "goto:storage_cells"), Is.EqualTo(2));
        Assert.That(ManualPageRouting.FindActionPage(after, "goto:toc"), Is.Zero);
    }

    [TestCase("goto:missing")]
    [TestCase("goto:storage_cells")]
    [TestCase("goto:")]
    [TestCase("flip_right")]
    public void FindActionPage_InvalidTarget_LeavesPageUnchanged(string action)
    {
        var pages = new[] { "toc", "storage_cells", "storage_cells" };
        Assert.That(ManualPageRouting.FindActionPage(pages, action), Is.EqualTo(-1));
    }

    [Test]
    public void Offer_VisitsEligibleOnlyAfterUnlockOrWithoutGate_OffersOncePerVisit()
    {
        var unlocked = false;
        var offers = 0;
        var distribution = new ManualDistribution(() => true, () => true, () => offers++, () => true,
            _ => Assert.Fail(), (_, _) => Assert.Fail());

        distribution.Offer(() => unlocked);
        Assert.That(offers, Is.Zero);
        distribution.Offer();
        unlocked = true;
        distribution.Offer(() => unlocked);
        distribution.Offer(() => unlocked);
        Assert.That(offers, Is.EqualTo(3));
    }

    [TestCase(false, true)]
    [TestCase(true, false)]
    public void Distribute_MissingFactoryOrBook_GivesNoItem(bool ownsFactory, bool bookLoaded)
    {
        var notices = new List<string>();
        var distribution = new ManualDistribution(() => ownsFactory, () => bookLoaded, () => Assert.Fail(),
            () => throw new AssertionException("No item should be made."), notices.Add, (_, _) => Assert.Fail());

        distribution.Offer();
        distribution.GrantStarter();
        Assert.That(notices, Is.EqualTo(new[] { "digital_storage_manual_unavailable" }));
    }

    [TestCase(true, null)]
    [TestCase(false, "digital_storage_manual_reward_full")]
    public void GrantStarter_SuccessOrFullInventory_AttemptsOnce(bool fits, string? expectedNotice)
    {
        var attempts = 0;
        string? notice = null;
        var distribution = new ManualDistribution(() => true, () => true, () => Assert.Fail(), () =>
        {
            attempts++;
            return fits;
        }, key => notice = key, (_, _) => Assert.Fail());

        distribution.GrantStarter();
        Assert.That(attempts, Is.EqualTo(1));
        Assert.That(notice, Is.EqualTo(expectedNotice));
    }

    [Test]
    public void GrantStarter_GrantAndNoticeThrow_ReportsFailuresWithoutInterruptingOtherRewards()
    {
        var errors = new List<string>();
        var distribution = new ManualDistribution(() => true, () => true, () => Assert.Fail(),
            () => throw new InvalidOperationException(), _ => throw new InvalidOperationException(),
            (key, _) => errors.Add(key));

        distribution.GrantStarter();
        Assert.That(errors, Is.EqualTo(new[] { "manual_reward_failed", "manual_notice_failed" }));
    }
}
