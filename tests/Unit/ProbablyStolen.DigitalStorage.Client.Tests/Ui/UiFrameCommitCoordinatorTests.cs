using System;
using NUnit.Framework;
using ProbablyStolen.DigitalStorage.Client.Ui;

namespace ProbablyStolen.DigitalStorage.Client.Tests.Ui;

[TestFixture]
public sealed class UiFrameCommitCoordinatorTests
{
    [Test]
    public void TryCommit_StaleCandidate_DisposesCandidateAndKeepsActivePage()
    {
        var current = Context(1);
        var coordinator = new UiFrameCommitCoordinator(() => current);
        var active = new PreparedPage(Context(1));
        Assert.That(coordinator.TryCommit(active), Is.True);

        var stale = new PreparedPage(Context(0));
        Assert.That(coordinator.TryCommit(stale), Is.False);

        Assert.That(coordinator.Active, Is.SameAs(active));
        Assert.That(stale.Disposed, Is.True);
        Assert.That(active.Disposed, Is.False);
    }

    [Test]
    public void TryCommit_ValidCandidateCommitsBeforeReleasingPreviousPage()
    {
        var coordinator = new UiFrameCommitCoordinator(() => Context(1));
        var first = new PreparedPage(Context(1));
        var second = new PreparedPage(Context(1));
        Assert.That(coordinator.TryCommit(first), Is.True);

        Assert.That(coordinator.TryCommit(second), Is.True);

        Assert.That(second.Committed, Is.True);
        Assert.That(first.Disposed, Is.True);
        Assert.That(coordinator.Active, Is.SameAs(second));
    }

    [Test]
    public void TryCommit_PartialFailureRollsBackCandidateAndKeepsPreviousPageActive()
    {
        var coordinator = new UiFrameCommitCoordinator(() => Context(1));
        var active = new PreparedPage(Context(1));
        Assert.That(coordinator.TryCommit(active), Is.True);
        var failed = new PreparedPage(Context(1)) { ThrowAfterPublish = true };

        Assert.Throws<InvalidOperationException>((Action)(() => { coordinator.TryCommit(failed); }));

        Assert.That(failed.RollbackCount, Is.EqualTo(1));
        Assert.That(failed.Published, Is.False);
        Assert.That(failed.Disposed, Is.True);
        Assert.That(active.Disposed, Is.False);
        Assert.That(coordinator.Active, Is.SameAs(active));
    }

    private static readonly Guid WindowId = Guid.NewGuid();
    private static UiBuildContext Context(long generation) => new UiBuildContext(WindowId, 0, generation);

    private sealed class PreparedPage : IUiPreparedPage
    {
        public PreparedPage(UiBuildContext context) => Context = context;
        public UiBuildContext Context { get; }
        public bool IsValid => true;
        public bool Committed { get; private set; }
        public bool Disposed { get; private set; }
        public bool ThrowAfterPublish { get; init; }
        public bool Published { get; private set; }
        public int RollbackCount { get; private set; }

        public void Commit()
        {
            Published = true;
            if (ThrowAfterPublish) throw new InvalidOperationException("publish failed");
            Committed = true;
        }

        public void Rollback()
        {
            RollbackCount++;
            Published = false;
        }

        public void Complete() { }

        public void Dispose() => Disposed = true;
    }
}
