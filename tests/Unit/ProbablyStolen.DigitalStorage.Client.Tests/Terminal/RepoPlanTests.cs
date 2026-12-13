using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using ProbablyStolen.DigitalStorage.Api.Stacks;
using ProbablyStolen.DigitalStorage.Client.Terminal.Presentation;

namespace ProbablyStolen.DigitalStorage.Client.Tests.Terminal;

[TestFixture]
public sealed class RepoPlanTests
{
    private Repo _repo = null!;

    [SetUp]
    public void Build()
    {
        _repo = new Repo();
        _repo.HandleUpdate(true, new[] { Update(1, "apple", 2), Update(2, "avocado", 3), Update(3, "banana", 4) });
    }

    [Test]
    public void Filter_ShowsOnlyListedEntries()
    {
        _repo.SetPlan(Listing("apple", "banana"));

        Assert.That(Ids(), Is.EqualTo(new[] { "apple", "banana" }));
        Assert.That(_repo.GetAllEntries(), Has.Count.EqualTo(3), "Filtering hides entries; it does not drop them.");
        _repo.SetPlan(StorageViewPlan.Identity);
        Assert.That(Ids(), Is.EqualTo(new[] { "apple", "avocado", "banana" }));
    }

    [Test]
    public void IncrementalUpdates_RespectTheFilter()
    {
        _repo.SetPlan(Listing("apple", "cherry"));

        _repo.HandleUpdate(false, new[] { Update(4, "cherry", 1), Update(5, "date", 1), new GridInventoryEntry(1, null, 7) });

        Assert.That(Ids(), Is.EqualTo(new[] { "apple", "cherry" }));
        Assert.That(_repo.GetView()[0].Total, Is.EqualTo(7));
        _repo.HandleUpdate(false, new[] { new GridInventoryEntry(1, null, 0) });
        Assert.That(Ids(), Is.EqualTo(new[] { "cherry" }));
    }

    [Test]
    public void Projection_GroupsOnlyListedMembers()
    {
        var repo = new Repo();
        repo.HandleUpdate(true, new[] { Variant(1, "fresh", 2), Variant(2, "stolen", 3) });
        repo.SetPlan(new StorageViewPlan(null, ByIdentifier));
        Assert.That(repo.GetView().Single().Total, Is.EqualTo(5));

        repo.SetPlan(new StorageViewPlan(entry => Name(entry) == "apple|fresh", ByIdentifier));

        var group = repo.GetView().Single();
        Assert.That(group.Members.Select(Name), Is.EqualTo(new[] { "apple|fresh" }));
        Assert.That(group.Total, Is.EqualTo(2));
    }

    [Test]
    public void SwitchingWhilePaused_ShowsTheNewSetWithoutOldPlaceholders()
    {
        _repo.SetPaused(true);
        _repo.SetPlan(Listing("banana"));

        Assert.That(Ids(), Is.EqualTo(new[] { "banana" }));
        _repo.HandleUpdate(false, new[] { new GridInventoryEntry(3, null, 0) });
        Assert.That(_repo.GetView().Single().Total, Is.Zero, "Pause still keeps the slot of a removed listed entry.");
    }

    [Test]
    public void StorageMenu_PassesThePlanToItsRepository()
    {
        var menu = new StorageMenu();
        menu.BroadcastChanges(new TerminalInventorySnapshot(true,
            new[] { new TerminalEntry(new ItemKey("apple"), 1, "apple", "items|unknown"),
                new TerminalEntry(new ItemKey("banana"), 1, "banana", "items|unknown") }));
        menu.SetPlan(Listing("banana"));

        Assert.That(menu.GetEntries().Select(group => group.Representative.Item.Identifier), Is.EqualTo(new[] { "banana" }));
    }

    private IEnumerable<string> Ids() => _repo.GetView().Select(group => group.Representative.Item.Identifier).ToArray();

    private static StorageViewPlan Listing(params string[] ids)
    {
        var listed = new HashSet<string>(ids, StringComparer.Ordinal);
        return new StorageViewPlan(entry => listed.Contains(Name(entry)), null);
    }

    private static IReadOnlyList<ProjectedGroup> ByIdentifier(IReadOnlyList<TerminalEntry> entries) => entries
        .GroupBy(entry => entry.Item.Identifier)
        .Select(group => new ProjectedGroup(group.Key, group.ToArray())).ToArray();

    private static GridInventoryEntry Variant(long serial, string state, long amount) =>
        new(serial, new ItemKey("apple", new[] { new KeyValuePair<string, string>("state", state) }), amount,
            displayName: "apple", spriteKey: "items|unknown");

    private static string Name(TerminalEntry entry) =>
        entry.Item.Identifier + string.Concat(entry.Item.Components.Select(component => "|" + component.Value));

    private static GridInventoryEntry Update(long serial, string id, long amount) =>
        new(serial, new ItemKey(id), amount, displayName: id, spriteKey: "items|unknown");
}
