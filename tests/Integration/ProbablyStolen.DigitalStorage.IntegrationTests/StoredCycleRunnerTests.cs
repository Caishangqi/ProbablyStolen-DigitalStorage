using System;
using System.Collections.Generic;
using NUnit.Framework;
using ProbablyStolen.DigitalStorage.Api.Content;
using ProbablyStolen.DigitalStorage.Common.Application.Events;
using ProbablyStolen.DigitalStorage.Platform.Storage;

namespace ProbablyStolen.DigitalStorage.IntegrationTests;

[TestFixture]
internal sealed class StoredCycleRunnerTests
{
    private readonly List<string> _events = new();
    private readonly List<(string Id, Exception Error)> _failed = new();
    private readonly List<GameItem> _frozen = new();
    private readonly List<string> _busErrors = new();
    private Func<IReadOnlyList<GameItem>> _walk = null!;
    private StorageEventBus _bus = null!;
    private IDisposable _hooks = null!;
    private StoredCycleRunner _runner = null!;

    [SetUp]
    public void SetUp()
    {
        _events.Clear();
        _failed.Clear();
        _frozen.Clear();
        _busErrors.Clear();
        _walk = () => _frozen;
        _bus = new StorageEventBus(_busErrors.Add);
        _hooks = NightPassHooks.Attach(_bus);
        _runner = new StoredCycleRunner(_bus, () => _walk(), item => _events.Add("report " + item.identifier),
            () => _events.Add("reconcile"), (id, error) => _failed.Add((id, error)));
    }

    [TearDown]
    public void TearDown()
    {
        _runner.Dispose();
        _hooks.Dispose();
        _bus.Dispose();
        Assert.That(_busErrors, Is.Empty);
    }

    [Test]
    public void Night_RunsEachPhaseBeforeItsWindow_AndChecksBeforeTheLast()
    {
        _frozen.Add(new GameItem("stolen_watch"));
        Publish(("b:late", Action(StoredCyclePhase.Late, "late")), ("a:main", Action(StoredCyclePhase.Main, "main")));

        RunNight();

        Assert.That(_events, Is.EqualTo(new[]
        {
            "main stolen_watch", "report stolen_watch", "late stolen_watch", "report stolen_watch", "reconcile"
        }));
    }

    [Test]
    public void ActionsInOnePhase_RunInIdOrder_AndReportEachItemOnce()
    {
        _frozen.Add(new GameItem("bread"));
        Publish(("z:second", Action(StoredCyclePhase.Main, "second")), ("a:first", Action(StoredCyclePhase.Main, "first")));

        RunNight();

        Assert.That(_events, Is.EqualTo(new[] { "first bread", "second bread", "report bread", "reconcile" }));
    }

    [Test]
    public void ActionThatDoesNotApply_LeavesTheItemUnreported()
    {
        _frozen.Add(new GameItem("bread"));
        Publish(("a:main", new StoredCycleAction(StoredCyclePhase.Main, item => _events.Add("ran " + item.identifier),
            item => item.identifier != "bread")));

        RunNight();

        Assert.That(_events, Is.EqualTo(new[] { "reconcile" }));
    }

    [Test]
    public void PhaseWithoutActions_DoesNotWalkTheStore()
    {
        var walks = 0;
        _walk = () => { walks++; return _frozen; };
        Publish(("a:main", Action(StoredCyclePhase.Main, "main")));

        RunNight();

        Assert.That(walks, Is.EqualTo(1));
    }

    [Test]
    public void Windows_OutsideTheNight_DoNothing()
    {
        _frozen.Add(new GameItem("stolen_watch"));
        Publish(("a:main", Action(StoredCyclePhase.Main, "main")));

        NightPassHooks.OnWindowStarting(2);
        NightPassHooks.OnWindowStarting(3);
        NightPassHooks.OnNightBegin();
        NightPassHooks.OnNightEnd();
        NightPassHooks.OnWindowStarting(2);

        Assert.That(_events, Is.Empty);
    }

    [Test]
    public void ActionThatThrows_IsReported_AndTheItemIsStillChecked()
    {
        var broken = new GameItem("broken");
        _frozen.Add(broken);
        _frozen.Add(new GameItem("stolen_watch"));
        Publish(("a:main", new StoredCycleAction(StoredCyclePhase.Main, item =>
        {
            if (ReferenceEquals(item, broken)) throw new InvalidOperationException("unreadable");
            _events.Add("main " + item.identifier);
        })));

        RunNight();

        Assert.That(_failed, Has.Count.EqualTo(1));
        Assert.That(_failed[0].Id, Is.EqualTo("a:main"));
        Assert.That(_events, Is.EqualTo(new[] { "report broken", "main stolen_watch", "report stolen_watch", "reconcile" }));
    }

    [Test]
    public void WalkThatThrows_RunsNothing_AndKeepsTheNightGoing()
    {
        _walk = () => throw new InvalidOperationException("walk failed");
        Publish(("a:main", Action(StoredCyclePhase.Main, "main")));

        RunNight();

        Assert.That(_failed, Has.Count.EqualTo(1));
        Assert.That(_failed[0].Id, Is.Empty);
        Assert.That(_events, Is.EqualTo(new[] { "reconcile" }));
    }

    [Test]
    public void WindowFinished_IsPostedWithTheNightFlag()
    {
        var finished = new List<(int, bool)>();
        using var subscription = _bus.Subscribe<ProbablyStolen.DigitalStorage.Platform.Events.HopperWindowFinished>(
            window => finished.Add((window.Window, window.DuringNight)));

        NightPassHooks.OnWindowFinished(1);
        NightPassHooks.OnNightBegin();
        NightPassHooks.OnWindowFinished(2);
        NightPassHooks.OnNightEnd();

        Assert.That(finished, Is.EqualTo(new[] { (1, false), (2, true) }));
    }

    private StoredCycleAction Action(StoredCyclePhase phase, string name) =>
        new(phase, item => _events.Add(name + " " + item.identifier));

    private void Publish(params (string Id, StoredCycleAction Action)[] actions)
    {
        var entries = new List<KeyValuePair<string, StoredCycleAction>>();
        foreach (var (id, action) in actions) entries.Add(new KeyValuePair<string, StoredCycleAction>(id, action));
        _runner.Publish(entries);
    }

    private static void RunNight()
    {
        NightPassHooks.OnNightBegin();
        for (var window = 1; window <= 3; window++)
        {
            NightPassHooks.OnWindowStarting(window);
            NightPassHooks.OnWindowFinished(window);
        }

        NightPassHooks.OnNightEnd();
    }
}
