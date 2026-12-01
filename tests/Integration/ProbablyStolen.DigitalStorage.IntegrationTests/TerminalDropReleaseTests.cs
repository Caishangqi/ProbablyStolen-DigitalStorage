using System;
using NUnit.Framework;
using ProbablyStolen.DigitalStorage.Platform.Client;

namespace ProbablyStolen.DigitalStorage.IntegrationTests;

[TestFixture]
public sealed class TerminalDropReleaseTests
{
    [TestCase("terminal")]
    [TestCase("frame")]
    public void CancelOwned_TerminalContentOrFrame_ConsumesEvenWhenCancellationReturnsFalse(string target)
    {
        var consumed = false;
        var calls = 0;
        TerminalDropRelease.CancelOwned(target, () => { calls++; return false; }, ref consumed);

        Assert.That(consumed, Is.True);
        Assert.That(calls, Is.EqualTo(1));
    }

    [Test]
    public void CancelOwned_CancellationThrows_StillConsumes()
    {
        var consumed = false;
        Action cancel = () => TerminalDropRelease.CancelOwned("frame",
            () => throw new InvalidOperationException(), ref consumed);
        Assert.Throws<InvalidOperationException>(cancel);

        Assert.That(consumed, Is.True);
    }

    [TestCase("native")]
    [TestCase("blocked")]
    [TestCase("outside")]
    [TestCase("no_hit")]
    [TestCase("no_event_system")]
    public void CancelOwned_NonterminalHit_LeavesReleaseToNative(string target)
    {
        var consumed = false;
        TerminalDropRelease.CancelOwned(target, () => throw new AssertionException("Unexpected cancellation."), ref consumed);

        Assert.That(consumed, Is.False);
    }
}
