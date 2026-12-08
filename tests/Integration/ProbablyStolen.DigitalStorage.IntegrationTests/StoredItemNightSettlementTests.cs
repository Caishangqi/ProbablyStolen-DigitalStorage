using System;
using System.Collections.Generic;
using NUnit.Framework;
using ProbablyStolen.DigitalStorage.Platform.Storage;

namespace ProbablyStolen.DigitalStorage.IntegrationTests;

[TestFixture]
internal sealed class StoredItemNightSettlementTests
{
    private readonly List<string> _events = new();
    private readonly List<Exception> _failed = new();
    private readonly List<GameItem> _stored = new();
    private Action<GameItem> _settle = null!;
    private Action _walk = null!;
    private StoredItemNightSettlement _night = null!;

    [SetUp]
    public void SetUp()
    {
        _events.Clear();
        _failed.Clear();
        _stored.Clear();
        _settle = item => _events.Add("settle " + item.identifier);
        _walk = () => _night.LeftOutCollector()?.AddRange(_stored);
        _night = new StoredItemNightSettlement(() => _walk(), item => _settle(item),
            item => _events.Add("report " + item.identifier), () => _events.Add("reconcile"), _failed.Add);
    }

    [Test]
    public void Night_SettlesWhatItsOwnWalkLeftOut_BeforeTheSecondWindow_AndChecksBeforeTheLast()
    {
        _stored.Add(new GameItem("stolen_watch"));
        _night.OnNightBegin();
        _night.OnWindowStarting(1);
        Assert.That(_night.LeftOutCollector(), Is.Null, "Other walks collect nothing.");
        Assert.That(_events, Is.Empty);

        _night.OnWindowStarting(2);
        Assert.That(_night.LeftOutCollector(), Is.Null);
        _night.OnWindowStarting(3);
        _night.OnNightEnd();

        Assert.That(_events, Is.EqualTo(new[] { "settle stolen_watch", "report stolen_watch", "reconcile" }));
    }

    [Test]
    public void Windows_OutsideTheNight_DoNothing()
    {
        _stored.Add(new GameItem("stolen_watch"));

        _night.OnWindowStarting(2);
        _night.OnWindowStarting(3);
        _night.OnNightBegin();
        _night.OnNightEnd();
        _night.OnWindowStarting(2);

        Assert.That(_events, Is.Empty);
    }

    [Test]
    public void NestedWalks_SettleEachItemOnce()
    {
        var watch = new GameItem("stolen_watch");
        _stored.Add(watch);
        _walk = () =>
        {
            _night.LeftOutCollector()!.Add(watch);
            _night.LeftOutCollector()!.Add(watch);
        };
        _night.OnNightBegin();

        _night.OnWindowStarting(2);

        Assert.That(_events, Is.EqualTo(new[] { "settle stolen_watch", "report stolen_watch" }));
    }

    [Test]
    public void Settle_ThatThrows_ReportsAndSettlesTheRest()
    {
        var broken = new GameItem("broken");
        _stored.Add(broken);
        _stored.Add(new GameItem("stolen_watch"));
        _settle = item =>
        {
            if (ReferenceEquals(item, broken)) throw new InvalidOperationException("unreadable");
            _events.Add("settle " + item.identifier);
        };
        _night.OnNightBegin();

        _night.OnWindowStarting(2);

        Assert.That(_failed, Has.Count.EqualTo(1));
        Assert.That(_events, Is.EqualTo(new[] { "settle stolen_watch", "report stolen_watch" }));
    }

    [Test]
    public void Walk_ThatThrows_SettlesNothingAndKeepsTheNightGoing()
    {
        _stored.Add(new GameItem("stolen_watch"));
        _walk = () =>
        {
            _night.LeftOutCollector()!.AddRange(_stored);
            throw new InvalidOperationException("walk failed");
        };
        _night.OnNightBegin();

        _night.OnWindowStarting(2);

        Assert.That(_failed, Has.Count.EqualTo(1));
        Assert.That(_events, Is.Empty);
        Assert.That(_night.LeftOutCollector(), Is.Null);
    }
}
