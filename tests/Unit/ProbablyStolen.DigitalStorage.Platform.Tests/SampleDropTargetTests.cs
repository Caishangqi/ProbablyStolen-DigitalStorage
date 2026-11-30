using System.Collections.Generic;
using NUnit.Framework;
using ProbablyStolen.DigitalStorage.Platform.Client;

namespace ProbablyStolen.DigitalStorage.Platform.Tests;

public sealed class SampleDropTargetTests
{
    [Test]
    public void Matches_RequiresOriginalSurfaceConfigurationAndPosition()
    {
        var surface = new object();
        var config = new object();
        var release = new SampleDropTarget(surface, config, 2);

        Assert.That(release.Matches(new SampleDropTarget(surface, config, 2)), Is.True);
        Assert.That(release.Matches(new SampleDropTarget(new object(), config, 2)), Is.False);
        Assert.That(release.Matches(new SampleDropTarget(surface, new object(), 2)), Is.False);
        Assert.That(release.Matches(new SampleDropTarget(surface, config, 3)), Is.False);
        Assert.That(release.Matches(null), Is.False);
    }

    [TestCase(false, true, true, "cancel")]
    [TestCase(true, false, true, "cancel,source")]
    [TestCase(true, true, false, "cancel,source,target")]
    [TestCase(true, true, true, "cancel,source,target,sample")]
    public void CompleteRelease_ValidatesCancellationThenSourceAndTargetBeforeSampling(bool cancelled, bool sourceValid,
        bool targetValid, string expected)
    {
        var events = new List<string>();
        bool Track(string step, bool result)
        {
            events.Add(step);
            return result;
        }

        var ended = SampleDropTarget.CompleteRelease(() => Track("cancel", cancelled), () => Track("source", sourceValid),
            () => Track("target", targetValid), _ => events.Add("sample"));

        Assert.That(ended, Is.EqualTo(cancelled));
        Assert.That(string.Join(",", events), Is.EqualTo(expected));
    }

    [TestCase(true, false)]
    [TestCase(false, true)]
    public void CompleteRelease_ChangesDuringCaptureStillInvalidateCommit(bool sourceValidAfterCapture, bool targetValidAfterCapture)
    {
        var sourceValid = true;
        var targetValid = true;
        bool? canCommit = null;

        var ended = SampleDropTarget.CompleteRelease(() => true, () => sourceValid, () => targetValid, validate =>
        {
            sourceValid = sourceValidAfterCapture;
            targetValid = targetValidAfterCapture;
            canCommit = validate();
        });

        Assert.That(ended, Is.True);
        Assert.That(canCommit, Is.False);
    }
}
