using System;
using System.Collections.Generic;
using NUnit.Framework;
using ProbablyStolen.DigitalStorage.Common.Domain.Machines.Bus;
using ProbablyStolen.DigitalStorage.Platform.Localization;
using ProbablyStolen.DigitalStorage.Platform.Logistics;

namespace ProbablyStolen.DigitalStorage.IntegrationTests;

[TestFixture]
public sealed class LiveItemIndexTests
{
    private readonly List<GameItem> _shop = new();
    private LiveItemIndex _index = null!;

    [SetUp]
    public void SetUp()
    {
        _shop.Clear();
        _index = new LiveItemIndex(() => _shop);
    }

    [Test]
    public void DecodedItem_IsFoundWithoutScanningEvenAfterItMoves()
    {
        var machine = Placed(7);
        _index.Register(machine);
        AssertFinds(7, machine);

        new GameGridInventory().Place(machine);
        _index.AllowRescan();

        AssertFinds(7, machine);
        Assert.That(_index.ScanCount, Is.Zero);
    }

    [Test]
    public void OneScan_IndexesEveryItemForLaterLookups()
    {
        _shop.AddRange(new[] { Placed(7), Placed(8) });

        AssertFinds(7, _shop[0]);
        _index.AllowRescan();
        AssertFinds(8, _shop[1]);

        Assert.That(_index.ScanCount, Is.EqualTo(1));
    }

    [Test]
    public void MissingItem_IsScannedForOnceUntilARescanIsAllowed()
    {
        Assert.That(_index.TryFind(7, out _), Is.False);
        Assert.That(_index.TryFind(8, out _), Is.False);
        Assert.That(_index.ScanCount, Is.EqualTo(1));

        _shop.Add(Placed(7));
        Assert.That(_index.TryFind(7, out _), Is.False);
        _index.AllowRescan();

        AssertFinds(7, _shop[0]);
        Assert.That(_index.ScanCount, Is.EqualTo(2));
    }

    [Test]
    public void LaterScans_RunOnlyWhileTheItemIsMissing()
    {
        var machine = Placed(7);
        var laterScans = 0;
        var index = new LiveItemIndex(() => new[] { machine }, () => { laterScans++; return Array.Empty<GameItem>(); });

        Assert.That(index.TryFind(7, out _), Is.True);
        Assert.That(laterScans, Is.Zero);
        Assert.That(index.TryFind(8, out _), Is.False);
        Assert.That(laterScans, Is.EqualTo(1));
    }

    [Test]
    public void DestroyedOrRenumberedItem_IsNotReturned()
    {
        var destroyed = new GameItemElement("machine") { uniqueId = 7 };
        var renumbered = Placed(8);
        new GameGridInventory().Place(destroyed);
        _index.Register(destroyed);
        _index.Register(renumbered);

        destroyed.Destroyed = true;
        renumbered.uniqueId = 9;

        Assert.That(_index.TryFind(7, out _), Is.False);
        Assert.That(_index.TryFind(8, out _), Is.False);
    }

    [Test]
    public void DecodedCopy_DoesNotReplaceThePlacedOriginal()
    {
        var original = Placed(7);
        _index.Register(original);
        _index.Register(new GameItem("copy") { uniqueId = 7 });
        _index.Register(In(new GameItem("crate"), 7));

        AssertFinds(7, original);
        Assert.That(_index.ScanCount, Is.Zero);
    }

    [Test]
    public void PlacedReplacement_WinsOverTheOriginalThatWasTakenOut()
    {
        var original = Placed(7);
        _index.Register(original);
        original.parentInventory.Expel(original);
        _shop.Add(Placed(7));

        AssertFinds(7, _shop[0]);
    }

    [Test]
    public void CarriedItem_IsStillFoundAfterOneScan()
    {
        var carried = new GameItem("machine") { uniqueId = 7 };
        _index.Register(carried);

        AssertFinds(7, carried);
        AssertFinds(7, carried);
        Assert.That(_index.ScanCount, Is.EqualTo(1));
    }

    [Test]
    public void Clear_ForgetsThePreviousSave()
    {
        _index.Register(Placed(7));
        _index.Clear();

        Assert.That(_index.TryFind(7, out _), Is.False);
        Assert.That(_index.ScanCount, Is.EqualTo(1));
    }

    [Test]
    public void LinkingAMachine_IndexesItSoTheTargetNeedsNoScan()
    {
        var resolver = new BusTargetResolver(new ModText(), () => 0);
        var machine = new ProbablyIndustrialBusTests.FurnaceItem(42);
        new GameGridInventory().Place(machine);
        var grid = new GameGridInventory { Owner = machine };
        machine.children.Add(grid);

        Assert.That(resolver.TryCreateKey(grid, IOBusKind.Import, out var key, out _), Is.True);
        Assert.That(resolver.TryResolve(key, IOBusKind.Import, out var found, out _), Is.True);

        Assert.That(found, Is.SameAs(grid));
        Assert.That(resolver.Registry.Items.ScanCount, Is.Zero);
    }

    private void AssertFinds(int id, GameItem expected)
    {
        Assert.That(_index.TryFind(id, out var item), Is.True);
        Assert.That(item, Is.SameAs(expected));
    }

    private static GameItem Placed(int id)
    {
        var item = new GameItem("machine") { uniqueId = id };
        new GameGridInventory().Place(item);
        return item;
    }

    private static GameItem In(GameItem owner, int id)
    {
        var item = new GameItem("machine") { uniqueId = id };
        new GameGridInventory { Owner = owner }.Place(item);
        return item;
    }
}
