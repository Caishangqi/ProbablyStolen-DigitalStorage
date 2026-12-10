using System;
using System.Collections.Generic;
using NUnit.Framework;
using ProbablyStolen.DigitalStorage.Client.Ui;

namespace ProbablyStolen.DigitalStorage.Client.Tests.Ui;

internal sealed class UiBuildTransactionTests
{
    [Test]
    public void TryCommit_FlyoutPublicationThrowsRestoresSurfacesAndReleasesOnlyCandidate()
    {
        var identity = new UiBuildContext(Guid.NewGuid(), 1, 1);
        var coordinator = new UiFrameCommitCoordinator(() => identity);
        var events = new List<string>();
        var current = new UiBuildTransaction(identity, events.Add);
        current.Own(() => events.Add("dispose current"));
        current.Ready(() => { });
        coordinator.TryCommit(current);
        var candidate = new UiBuildTransaction(identity, events.Add);
        candidate.Abandon(() => events.Add("restore focus"));
        candidate.Abandon(() => events.Add("discard body"));
        candidate.Own(() => events.Add("dispose candidate dock"));
        candidate.Ready(() =>
        {
            candidate.Apply(() => events.Add("fit body"), () => events.Add("restore geometry"));
            candidate.Apply(() => events.Add("hide current dock"), () => events.Add("restore current dock"));
            candidate.Apply(() => throw new InvalidOperationException(), () => events.Add("hide candidate flyout"));
        });

        Assert.Throws<InvalidOperationException>((Action)(() => { coordinator.TryCommit(candidate); }));

        Assert.That(coordinator.Active, Is.SameAs(current));
        Assert.That(events, Is.EqualTo(new[]
        {
            "fit body", "hide current dock", "hide candidate flyout", "restore current dock", "restore geometry",
            "dispose candidate dock", "discard body", "restore focus"
        }));
    }

    [Test]
    public void TryCommit_StaleSessionAfterApplyRestoresBeforeDisposal()
    {
        var window = Guid.NewGuid();
        var identity = new UiBuildContext(window, 1, 1);
        var coordinator = new UiFrameCommitCoordinator(() => identity);
        var events = new List<string>();
        var candidate = new UiBuildTransaction(identity, events.Add);
        candidate.Abandon(() => events.Add("discard"));
        candidate.Ready(() => candidate.Apply(() => identity = new UiBuildContext(window, 2, 1), () => events.Add("restore")),
            () => events.Add("complete"));

        Assert.That(coordinator.TryCommit(candidate, () => events.Add("publish")), Is.False);
        Assert.That(coordinator.Active, Is.Null);
        Assert.That(events, Is.EqualTo(new[] { "restore", "discard" }));
    }

    [TestCase(false)]
    [TestCase(true)]
    public void TryCommit_ControllerHomePreparationFailureKeepsBodyAndDockAndSkipsFunnel(bool failDuringFit)
    {
        var identity = new UiBuildContext(Guid.NewGuid(), 1, 1);
        var coordinator = new UiFrameCommitCoordinator(() => identity);
        var body = "old body";
        var dock = "old dock";
        var funnels = 0;
        var current = new UiBuildTransaction(identity, _ => { });
        current.Own(() => dock = "released");
        current.Ready(() => { });
        coordinator.TryCommit(current);
        var candidate = new UiBuildTransaction(identity, _ => { });
        candidate.OnPublished(() => funnels++);
        candidate.Ready(() => candidate.Apply(() =>
        {
            if (!failDuringFit) throw new InvalidOperationException("Controller build failed.");
            body = "candidate body";
            throw new InvalidOperationException("Controller fit failed.");
        }, () => body = "old body"));

        Assert.Throws<InvalidOperationException>((Action)(() => coordinator.TryCommit(candidate)));

        Assert.That(coordinator.Active, Is.SameAs(current));
        Assert.That(body, Is.EqualTo("old body"));
        Assert.That(dock, Is.EqualTo("old dock"));
        Assert.That(funnels, Is.Zero);
    }

    [Test]
    public void TryCommit_PublishedOwnershipTransfersOnlyAfterNavigationPublishes()
    {
        var identity = new UiBuildContext(Guid.NewGuid(), 1, 1);
        var events = new List<string>();
        var transaction = new UiBuildTransaction(identity, events.Add);
        transaction.OnPublished(() => events.Add("transfer candidate"));
        transaction.Ready(() => events.Add("prepare surface"));
        transaction.Commit();

        Assert.That(events, Is.EqualTo(new[] { "prepare surface" }));
        transaction.Complete();
        Assert.That(events, Is.EqualTo(new[] { "prepare surface", "transfer candidate" }));
    }

    [Test]
    public void TryCommit_TransfersBodyAndKeepsDockUntilClose()
    {
        var identity = new UiBuildContext(Guid.NewGuid(), 1, 1);
        var coordinator = new UiFrameCommitCoordinator(() => identity);
        var events = new List<string>();
        var candidate = new UiBuildTransaction(identity, events.Add);
        candidate.Abandon(() => events.Add("discard body"));
        candidate.Own(() => events.Add("release dock"));
        candidate.Ready(() => events.Add("layout"), () => events.Add("transfer body"));

        Assert.That(coordinator.TryCommit(candidate, () => events.Add("publish navigation")), Is.True);
        coordinator.Close();
        candidate.Dispose();

        Assert.That(events, Is.EqualTo(new[] { "layout", "publish navigation", "transfer body", "release dock" }));
    }
}
