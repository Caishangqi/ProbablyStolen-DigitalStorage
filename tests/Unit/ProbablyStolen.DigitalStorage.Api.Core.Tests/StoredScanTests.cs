using System;
using System.Threading;
using NUnit.Framework;
using ProbablyStolen.DigitalStorage.Api.Storage;

namespace ProbablyStolen.DigitalStorage.Api.Core.Tests;

[TestFixture]
public sealed class StoredScanTests
{
    [Test]
    public void Current_OutsideEveryScope_IsPresence() => Assert.That(StoredScan.Current, Is.EqualTo(StoredScanKind.Presence));

    [Test]
    public void InnermostScope_Wins_AndEndingItRestoresTheOuter()
    {
        using (StoredScan.Simulation())
        {
            Assert.That(StoredScan.Current, Is.EqualTo(StoredScanKind.Simulation));
            using (StoredScan.Presence()) Assert.That(StoredScan.Current, Is.EqualTo(StoredScanKind.Presence));
            Assert.That(StoredScan.Current, Is.EqualTo(StoredScanKind.Simulation));
        }

        Assert.That(StoredScan.Current, Is.EqualTo(StoredScanKind.Presence));
    }

    [Test]
    public void EndingAnOuterScope_EndsScopesLeftOpenInsideIt()
    {
        var outer = StoredScan.Presence();
        StoredScan.Simulation();
        var inner = StoredScan.Simulation();

        outer.Dispose();
        Assert.That(StoredScan.Current, Is.EqualTo(StoredScanKind.Presence));

        using (StoredScan.Simulation())
        {
            inner.Dispose();
            Assert.That(StoredScan.Current, Is.EqualTo(StoredScanKind.Simulation), "A scope already ended does nothing.");
        }
    }

    [Test]
    public void ScopeEndedByItsOuterScope_LeavesNewerScopesAtItsDepth()
    {
        var outer = StoredScan.Simulation();
        var inner = StoredScan.Presence();
        outer.Dispose();

        using (StoredScan.Presence())
        using (StoredScan.Simulation())
        {
            inner.Dispose();
            Assert.That(StoredScan.Current, Is.EqualTo(StoredScanKind.Simulation));
        }

        Assert.That(StoredScan.Current, Is.EqualTo(StoredScanKind.Presence));
    }

    [Test]
    public void Dispose_Twice_EndsOnlyOnce()
    {
        using (StoredScan.Simulation())
        {
            var inner = StoredScan.Presence();
            inner.Dispose();
            using (StoredScan.Presence())
            {
                inner.Dispose();
                Assert.That(StoredScan.Current, Is.EqualTo(StoredScanKind.Presence));
            }
        }
    }

    [Test]
    public void Scopes_BelongToTheirThread()
    {
        var other = StoredScanKind.Simulation;
        using (StoredScan.Simulation())
        {
            var thread = new Thread(() => other = StoredScan.Current);
            thread.Start();
            thread.Join();
        }

        Assert.That(other, Is.EqualTo(StoredScanKind.Presence));
    }

    [Test]
    public void Enter_UnknownKind_Throws() =>
        Assert.Throws<ArgumentOutOfRangeException>((Action)(() => StoredScan.Enter((StoredScanKind)7)));
}
