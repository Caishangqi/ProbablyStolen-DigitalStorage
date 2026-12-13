using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using NUnit.Framework;
using ProbablyStolen.DigitalStorage.Api.Stacks;
using ProbablyStolen.DigitalStorage.Client.Terminal.Presentation;
using ProbablyStolen.DigitalStorage.Client.Terminal.Search;
using ProbablyStolen.DigitalStorage.Platform.Client.Terminal.Features.StorageTerminal;

namespace ProbablyStolen.DigitalStorage.Client.Tests;

[TestFixture, NonParallelizable]
internal sealed class TerminalFirstLayoutTests
{
    [TestCase(TerminalSortOrder.Name, TerminalSortDirection.Ascending)]
    [TestCase(TerminalSortOrder.Name, TerminalSortDirection.Descending)]
    [TestCase(TerminalSortOrder.Amount, TerminalSortDirection.Ascending)]
    [TestCase(TerminalSortOrder.Amount, TerminalSortDirection.Descending)]
    public void TryFinish_IdentityBuild_MatchesMainProjectionAndKeepsRefreshState(TerminalSortOrder order,
        TerminalSortDirection direction)
    {
        var entries = Enumerable.Range(0, TerminalFirstLayout.MinimumEntries).Select(index => Entry(index)).Reverse().ToArray();
        var main = new StorageMenu();
        main.SetSort(order, direction);
        var mainUsesGroups = false;
        main.SetPlan(new StorageViewPlan(null, items => Project(items, mainUsesGroups)));
        main.BroadcastChanges(new TerminalInventorySnapshot(true, entries));
        Action<CancellationToken>? run = null;
        using var job = Start(entries, (_, work) => { run = work; return true; }, order, direction);
        entries[0] = Entry(300);
        run!(default);
        Assert.That(job!.TryFinish(0, out var result), Is.True);
        var menu = result!.Menu!;
        Assert.That(menu, Is.Not.Null);

        var liveCalls = 0;
        var usesGroups = false;
        IReadOnlyList<ProjectedGroup> Live(IReadOnlyList<TerminalEntry> items)
        {
            liveCalls++;
            return Project(items, usesGroups);
        }

        Assert.That(liveCalls, Is.Zero);
        AssertEquivalent(main, menu);
        var mainPage = Page(main);
        var page = Page(menu);
        Assert.That(page.ScrollRow, Is.EqualTo(2));
        Assert.That(page.ScrollRow, Is.EqualTo(mainPage.ScrollRow));
        Assert.That(page.MaxScroll, Is.EqualTo(mainPage.MaxScroll));
        Assert.That(page.Slots.Select(slot => slot.Group?.Id), Is.EqualTo(mainPage.Slots.Select(slot => slot.Group?.Id)));
        Assert.That(page.Entries.Select(group => group.Id), Is.EqualTo(mainPage.Entries.Select(group => group.Id)));

        var refreshed = new TerminalInventorySnapshot(true, new[] { Entry(2, 19), Entry(4), Entry(300) });
        main.BroadcastChanges(refreshed);
        menu.BroadcastChanges(refreshed);
        Assert.That(liveCalls, Is.Zero);
        AssertEquivalent(main, menu);

        mainUsesGroups = usesGroups = true;
        main.SetPlan(new StorageViewPlan(null, items => Project(items, mainUsesGroups)));
        menu.SetPlan(new StorageViewPlan(null, Live));
        Assert.That(liveCalls, Is.EqualTo(1));
        Assert.That(menu.GetEntries().Single().IsMixed, Is.True);
        AssertEquivalent(main, menu);
        Assert.That(job.TryFinish(0, out result), Is.True);
        Assert.That(result, Is.Null);
    }

    [TestCase(TerminalSortOrder.Name)]
    [TestCase(TerminalSortOrder.Amount)]
    public void TryFinish_DetachedProjection_GroupsAsTheMainThreadAndBindsTheLiveProjectionWithoutGroupingAgain(
        TerminalSortOrder order)
    {
        var entries = Enumerable.Range(0, TerminalFirstLayout.MinimumEntries).Select(index => Entry(index)).ToArray();
        var main = new StorageMenu();
        main.SetSort(order, TerminalSortDirection.Ascending);
        main.SetPlan(new StorageViewPlan(null, ByThree));
        main.BroadcastChanges(new TerminalInventorySnapshot(true, entries));
        using var job = Start(entries, (_, work) => { work(default); return true; }, order, project: ByThree);
        Assert.That(job!.TryFinish(0, out var result), Is.True);
        var menu = result!.Menu!;
        var liveCalls = 0;

        menu.BindPlan(new StorageViewPlan(null, items =>
        {
            liveCalls++;
            return ByThree(items);
        }));

        Assert.That(liveCalls, Is.Zero);
        AssertEquivalent(main, menu);
        Assert.That(menu.GetEntries().Count, Is.EqualTo(main.GetEntries().Count));
        var refreshed = new TerminalInventorySnapshot(true, entries.Take(10).ToArray());
        main.BroadcastChanges(refreshed);
        menu.BroadcastChanges(refreshed);
        Assert.That(liveCalls, Is.EqualTo(1), "Later refreshes group with the bound projection.");
        AssertEquivalent(main, menu);

        static IReadOnlyList<ProjectedGroup> ByThree(IReadOnlyList<TerminalEntry> items) => items
            .GroupBy(item => int.Parse(item.Item.Components[0].Value, System.Globalization.CultureInfo.InvariantCulture) / 3)
            .Select(group => new ProjectedGroup("g" + group.Key, group.ToArray())).ToArray();
    }

    [TestCase(false)]
    [TestCase(true)]
    public void TryStart_QueueRejectionOrException_LeavesMainPathAvailable(bool throws)
    {
        using var refused = Start(new[] { Entry(0) }, (_, _) => throws
            ? throw new InvalidOperationException("Queue unavailable.") : false);
        Assert.That(refused, Is.Null);
        using var next = Start(new[] { Entry(1) }, (_, work) => { work(default); return true; });
        Assert.That(next, Is.Not.Null);
    }

    [TestCase(false)]
    [TestCase(true)]
    public void TryFinish_MissingDelegateOrDisposedAttempt_DiscardsLateWork(bool disposed)
    {
        Action<CancellationToken>? run = null;
        using var job = Start(new[] { Entry(0) }, (_, work) => { run = work; return true; });
        try
        {
            Assert.That(job!.TryFinish(0, out _), Is.False);
            if (disposed) job.Dispose();
            Assert.That(job.TryFinish(disposed ? 0 : Stopwatch.Frequency, out var result), Is.True);
            Assert.That(result, Is.Null);
            var submissions = 0;
            using var blocked = Start(new[] { Entry(1) }, (_, _) => { submissions++; return false; });
            Assert.That(submissions, Is.Zero);
            Assert.That(blocked, Is.Null);
        }
        finally { run!(default); }

        Assert.That(job!.TryFinish(0, out var late), Is.True);
        Assert.That(late, Is.Null);
        using var next = Start(new[] { Entry(1) }, (_, work) => { work(default); return true; });
        Assert.That(next, Is.Not.Null);
    }

    [TestCase(false)]
    [TestCase(true)]
    public void TryFinish_CancelledModToken_RejectsResult(bool cancelledBeforeWork)
    {
        using var cancellation = new CancellationTokenSource();
        if (cancelledBeforeWork) cancellation.Cancel();
        using var job = Start(new[] { Entry(0) }, (_, work) => { work(cancellation.Token); return true; });
        Assert.That(job!.TryFinish(0, out var result), Is.True);
        Assert.That(result!.IsCancelled, Is.EqualTo(cancelledBeforeWork));
        if (!cancelledBeforeWork) Assert.That(result.Menu, Is.Not.Null);
        cancellation.Cancel();
        Assert.That(result.IsCancelled, Is.True);
        Assert.That(result.Menu, Is.Null);
    }

    [Test]
    public void TryFinish_FailedBuild_DoesNotExposePartialMenu()
    {
        using var job = Start(new[] { Entry(0), Entry(0) }, (_, work) => { work(default); return true; });
        Assert.That(job!.TryFinish(0, out var result), Is.True);
        Assert.That(result!.IsCancelled, Is.False);
        Assert.That(result.Menu, Is.Null);
    }

    [Test]
    public void TryFinish_WithPartitionList_ShowsOnlyListedEntries()
    {
        var entries = new[] { Entry(0), Entry(1), Entry(2) };
        var listed = entries[1].Key;
        using var job = Start(entries, (_, work) => { work(default); return true; }, filter: entry => entry.Key.Equals(listed));

        Assert.That(job!.TryFinish(0, out var result), Is.True);
        Assert.That(result!.Menu!.GetEntries().Select(group => group.Representative.Key), Is.EqualTo(new[] { listed }));
    }

    [Test]
    public void BuildSnapshot_CancellationCheckpoint_DoesNotReturnPartialMenu()
    {
        var entries = new[] { Entry(0), Entry(1) };
        var checks = 0;
        Action build = () => StorageMenu.BuildSnapshot(new TerminalInventorySnapshot(true, entries), TerminalSortOrder.Name,
            TerminalSortDirection.Ascending, StorageViewPlan.Identity, _ => true, () => { if (++checks == 8) throw new OperationCanceledException(); });
        Assert.That(build, Throws.TypeOf<OperationCanceledException>());
    }

    private static TerminalFirstLayout? Start(IReadOnlyList<TerminalEntry> entries,
        Func<string, Action<CancellationToken>, bool> schedule, TerminalSortOrder order = TerminalSortOrder.Name,
        TerminalSortDirection direction = TerminalSortDirection.Ascending,
        Func<IReadOnlyList<TerminalEntry>, IReadOnlyList<ProjectedGroup>>? project = null,
        Func<TerminalEntry, bool>? filter = null) =>
        TerminalFirstLayout.TryStart(entries, false, order, direction, new StorageViewPlan(filter, project), _ => true, 0,
            "test", schedule);

    private static TerminalEntry Entry(int index, long? amount = null)
    {
        var key = ItemKey.Of("sample", "index", index.ToString(System.Globalization.CultureInfo.InvariantCulture));
        var name = index % 3 == 0 ? "SAMPLE" : "sample";
        var total = amount ?? index % 5 + 1;
        var tags = new[] { index % 2 == 0 ? "visible" : "hidden" };
        var entry = new TerminalEntry(key, total, name, "sprite", document: new SearchDocument(name, key.Identifier, tags), totalUnits: total * 4);
        tags[0] = "changed";
        return entry;
    }

    private static IReadOnlyList<ProjectedGroup> Project(IReadOnlyList<TerminalEntry> entries, bool mixed) =>
        mixed && entries.Count > 0 ? new[] { new ProjectedGroup("merged", entries) } : IdentityProjection.Project(entries);

    private static StorageScreenPage Page(StorageMenu menu)
    {
        var screen = new StorageScreen(columns: 4, rows: 2);
        screen.SetSearchText("#visible");
        screen.SetEntriesInOrder(menu.GetEntries());
        screen.SetScroll(2);
        return screen.GetPage();
    }

    private static void AssertEquivalent(StorageMenu expected, StorageMenu actual)
    {
        Assert.That(actual.GetLinkState(), Is.EqualTo(expected.GetLinkState()));
        var expectedGroups = expected.GetEntries();
        var actualGroups = actual.GetEntries();
        Assert.That(actualGroups.Select(group => (group.Id, group.Total, group.TotalUnits)),
            Is.EqualTo(expectedGroups.Select(group => (group.Id, group.Total, group.TotalUnits))));
        for (var i = 0; i < expectedGroups.Count; i++)
        {
            Assert.That(actualGroups[i].Members.Select(member => (member.Key, member.Serial, member.Amount, member.TotalUnits)),
                Is.EqualTo(expectedGroups[i].Members.Select(member => (member.Key, member.Serial, member.Amount, member.TotalUnits))));
            foreach (var member in expectedGroups[i].Members)
            {
                Assert.That(actual.GetSerial(member.Key), Is.EqualTo(expected.GetSerial(member.Key)));
                Assert.That(actual.GetStackBySerial(member.Serial), Is.EqualTo(member.Key));
            }
        }
    }
}
