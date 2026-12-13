using System.Linq;
using NUnit.Framework;
using ProbablyStolen.DigitalStorage.Api.Stacks;
using ProbablyStolen.DigitalStorage.Client.Terminal.Presentation;

namespace ProbablyStolen.DigitalStorage.Client.Tests.Terminal;

[TestFixture]
public sealed class RepoKeyTypeTests
{
    private Repo _repo = null!;

    [SetUp]
    public void Build()
    {
        _repo = new Repo();
        _repo.HandleUpdate(true, new[]
        {
            new GridInventoryEntry(1, new FluidBucketKey(7, 0), 500, displayName: "acid", spriteKey: "items|unknown"),
            Item(2, "zucchini"), Item(3, "apple"),
        });
    }

    [Test]
    public void NamesSortAcrossKeyTypes()
    {
        Assert.That(Ids(), Is.EqualTo(new[] { "fluid_bucket:7:0", "apple", "zucchini" }));
    }

    [Test]
    public void AmountsCompareInDisplayUnits()
    {
        _repo.HandleUpdate(true, new[]
        {
            new GridInventoryEntry(1, new FluidBucketKey(7, 0), 2 * FluidKeys.Litre, displayName: "acid", spriteKey: "items|unknown"),
            new GridInventoryEntry(2, new ItemKey("apple"), 3, displayName: "apple", spriteKey: "items|unknown"),
            new GridInventoryEntry(3, new ItemKey("zucchini"), 1, displayName: "zucchini", spriteKey: "items|unknown"),
        });

        _repo.SetSort(TerminalSortOrder.Amount, TerminalSortDirection.Ascending);

        Assert.That(Ids(), Is.EqualTo(new[] { "zucchini", "fluid_bucket:7:0", "apple" }));
    }

    [Test]
    public void SetKeyTypes_HidesOtherTypesWithoutDroppingThem()
    {
        _repo.SetKeyTypes(type => type == KeyType.Fluids());

        Assert.That(Ids(), Is.EqualTo(new[] { "fluid_bucket:7:0" }));
        Assert.That(_repo.GetAllEntries(), Has.Count.EqualTo(3));
        _repo.SetKeyTypes(_ => true);
        Assert.That(Ids(), Has.Length.EqualTo(3));
    }

    [Test]
    public void IncrementalUpdates_RespectTheTypeFilter()
    {
        _repo.SetKeyTypes(type => type == KeyType.Items());

        _repo.HandleUpdate(false, new[] { new GridInventoryEntry(4, new FluidBucketKey(7, 1), 20, displayName: "oil", spriteKey: "items|unknown") });

        Assert.That(Ids(), Is.EqualTo(new[] { "apple", "zucchini" }));
    }

    [Test]
    public void ProjectionSeesOnlyItems()
    {
        var projected = 0;
        _repo.SetPlan(new StorageViewPlan(null, entries =>
        {
            projected += entries.Count;
            return entries.Select(entry => new ProjectedGroup(entry.Item.Identifier, new[] { entry })).ToArray();
        }));

        Assert.That(projected, Is.EqualTo(2), "Fluid entries never reach item projections.");
        Assert.That(Ids(), Is.EqualTo(new[] { "fluid_bucket:7:0", "apple", "zucchini" }));
    }

    private string[] Ids() => _repo.GetView().Select(group => group.Representative.Key.GetId()).ToArray();

    private static GridInventoryEntry Item(long serial, string id) =>
        new(serial, new ItemKey(id), 1, displayName: id, spriteKey: "items|unknown");
}
