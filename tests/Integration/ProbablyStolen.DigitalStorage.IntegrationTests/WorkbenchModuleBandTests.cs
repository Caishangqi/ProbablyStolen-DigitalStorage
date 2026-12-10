using NUnit.Framework;
using ProbablyStolen.DigitalStorage.Platform.Client;

namespace ProbablyStolen.DigitalStorage.IntegrationTests;

internal sealed class WorkbenchModuleBandTests
{
    [TestCase(false, false, true, true)]
    [TestCase(false, true, true, false)]
    [TestCase(true, false, true, false)]
    [TestCase(false, false, false, false)]
    public void Press_TracksOnlyEmptySlotsAndWorkbenchWhitespace(bool dragSurface, bool overItem, bool onBandSurface, bool tracked)
    {
        var band = new WorkbenchBandScope<object, object>();
        var window = new object();
        var bay = new object();
        Assert.That(band.TryBegin(window, bay, dragSurface, overItem, onBandSurface), Is.EqualTo(tracked));
        Assert.That(band.Candidate(window, bay, true), Is.SameAs(tracked ? bay : null));
    }

    [Test]
    public void Candidate_OnlyOffersTheOriginalWindowAndUnobscuredMount()
    {
        var band = new WorkbenchBandScope<object, object>();
        var window = new object();
        var bay = new object();
        band.TryBegin(window, bay, dragSurface: false, overItem: false, onBandSurface: true);

        Assert.That(band.Candidate(new object(), bay, true), Is.Null);
        Assert.That(band.Candidate(window, bay, true), Is.SameAs(bay));
        Assert.That(band.Candidate(window, new object(), true), Is.Null);
        Assert.That(band.Candidate(window, bay, false), Is.Null);
        Assert.That(band.Window, Is.SameAs(window), "The native gesture can still be cancelled using its origin.");
        band.Clear(window);
        Assert.That(band.Candidate(window, bay, true), Is.Null);
    }
}
