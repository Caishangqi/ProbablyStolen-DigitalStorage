using System;
using NUnit.Framework;
using ProbablyStolen.DigitalStorage.Api.Stacks;
using ProbablyStolen.DigitalStorage.Platform.Storage;

namespace ProbablyStolen.DigitalStorage.IntegrationTests;

[TestFixture]
public sealed class DetachedOverflowRootTests
{
    [TestCase(false)]
    [TestCase(true)]
    public void StoreOverflow_WholeRemainderReachedPage_CountsStoreEvenIfCallbackThrew(bool fault)
    {
        using var fixture = new IoPortTransferFixture();
        var cell = fixture.DriveCell!;
        var target = fixture.Pages(cell)[1];
        var root = Remainder();
        var itemCallbackRanAfterPlacement = false;
        root.Item.onSlotAddItemFunc += (item, grid, _) =>
            itemCallbackRanAfterPlacement = ReferenceEquals(item.parentInventory, grid) && grid.childItems.Contains(item);
        if (fault) target.AfterAccept = _ => throw new InvalidOperationException("after placement");

        Assert.That(fixture.StoreOverflow(root), Is.EqualTo(OverflowOutcome.Stored));

        Assert.That(itemCallbackRanAfterPlacement, Is.True);
        Assert.That(target.childItems, Is.EqualTo(new[] { root.Item }));
        Assert.That(root.Item.parentInventory, Is.SameAs(target));
        Assert.That(root.Item.uniqueId, Is.EqualTo(42));
        Assert.That(root.Item.unitCount, Is.EqualTo(3));
        Assert.That(root.Error != null, Is.EqualTo(fault));
    }

    [TestCase(false)]
    [TestCase(true)]
    public void StoreOverflow_RefusalOrFaultBeforePlacement_RestoresRemainderForFallback(bool fault)
    {
        using var fixture = new IoPortTransferFixture();
        var target = fixture.Pages(fixture.DriveCell!)[1];
        var root = Remainder();
        var original = root.Item.modifiedShape;
        if (fault) target.BeforeAccept = _ => throw new InvalidOperationException("before placement");
        else target.PlacementProbe = _ => false;

        Assert.That(fixture.StoreOverflow(root), Is.EqualTo(OverflowOutcome.PendingFallback));

        Assert.That(target.childItems, Is.Empty);
        Assert.That(root.Item.parentInventory, Is.Null);
        Assert.That(root.Item.modifiedShape, Is.EqualTo(original));
        Assert.That(root.Item.unitCount, Is.EqualTo(3));
        Assert.That(root.Item.uniqueId, Is.EqualTo(42));
        Assert.That(root.Error != null, Is.EqualTo(fault));
    }

    [TestCase("external owner")]
    [TestCase("changed units")]
    [TestCase("changed identity")]
    [TestCase("changed shape")]
    [TestCase("missing shape")]
    [TestCase("destroyed")]
    [TestCase("missing membership")]
    public void StoreOverflow_NativeCallbackChangesRemainder_StopsWithoutClaimingStore(string change)
    {
        using var fixture = new IoPortTransferFixture();
        var target = fixture.Pages(fixture.DriveCell!)[1];
        var root = Remainder();
        var external = new GameGridInventory();
        target.AfterAccept = item =>
        {
            switch (change)
            {
                case "external owner": external.Place(item); break;
                case "changed units": item.unitCount--; break;
                case "changed identity": item.identifier = "other"; break;
                case "changed shape": item.modifiedShape = item.modifiedShape with { cell = 2 }; break;
                case "missing shape": item.modifiedShape = null!; break;
                case "destroyed": ((GameItemElement)item).Destroyed = true; break;
                case "missing membership": target.childItems.Remove(item); break;
            }
        };

        Assert.That(fixture.StoreOverflow(root), Is.EqualTo(OverflowOutcome.StoppedUnsafe));
        Assert.That(root.Observe(), Is.EqualTo(OverflowOutcome.StoppedUnsafe));
        if (change == "external owner") Assert.That(root.Item.parentInventory, Is.SameAs(external));
    }

    [TestCase(false)]
    [TestCase(true)]
    public void StoreOverflow_InventoryPreAddCallbackCouldChangeParent_LeavesRemainderToNativeCaller(bool installedDuringProbe)
    {
        using var fixture = new IoPortTransferFixture();
        var target = fixture.Pages(fixture.DriveCell!)[1];
        var external = new GameGridInventory();
        var root = Remainder();
        var callbackCount = 0;
        Action<GameItem, GameInventory, object?> callback = (item, _, _) =>
        {
            callbackCount++;
            external.Place(item);
        };
        if (installedDuringProbe)
        {
            target.PlacementProbe = _ =>
            {
                target.onSlotAddItemFunc = callback;
                return true;
            };
        }
        else target.onSlotAddItemFunc = callback;

        Assert.That(fixture.StoreOverflow(root), Is.EqualTo(OverflowOutcome.PendingFallback));

        Assert.That(callbackCount, Is.Zero);
        Assert.That(target.childItems, Is.Empty);
        Assert.That(external.childItems, Is.Empty);
        Assert.That(root.Item.parentInventory, Is.Null);
        Assert.That(root.Item.modifiedShape, Is.EqualTo(new GridShape(3, 4, flipped: true, orientation: 2)));
    }

    [Test]
    public void StoreOverflow_ItemPostAddCallbackMovesRoot_DoesNotClaimStoreOrFallback()
    {
        using var fixture = new IoPortTransferFixture();
        var target = fixture.Pages(fixture.DriveCell!)[1];
        var external = new GameGridInventory();
        var root = Remainder();
        root.Item.onSlotAddItemFunc += (item, _, _) => external.Place(item);

        Assert.That(fixture.StoreOverflow(root), Is.EqualTo(OverflowOutcome.StoppedUnsafe));

        Assert.That(target.childItems, Is.Empty);
        Assert.That(external.childItems, Is.EqualTo(new[] { root.Item }));
        Assert.That(root.Item.parentInventory, Is.SameAs(external));
    }

    [Test]
    public void StoreOverflow_IdentityCannotBeVerified_DoesNotOfferRoot()
    {
        using var fixture = new IoPortTransferFixture();
        var root = Remainder(_ => null);

        Assert.That(fixture.StoreOverflow(root), Is.EqualTo(OverflowOutcome.PendingFallback));
        Assert.That(root.Item.parentInventory, Is.Null);
        Assert.That(fixture.Pages(fixture.DriveCell!)[1].childItems, Is.Empty);
    }

    [Test]
    public void StoreOverflow_IdentityReadFailsAfterPlacement_DoesNotClaimSuccessfulStore()
    {
        using var fixture = new IoPortTransferFixture();
        var identity = new Func<GameItem, ItemKey?>(DetachedOverflowRoot.ReadIdentity);
        var root = Remainder(item => item.parentInventory == null ? identity(item) : null);

        Assert.That(fixture.StoreOverflow(root), Is.EqualTo(OverflowOutcome.StoppedUnsafe));
        Assert.That(fixture.Pages(fixture.DriveCell!)[1].childItems, Does.Contain(root.Item));
        Assert.That(root.Item.parentInventory, Is.SameAs(fixture.Pages(fixture.DriveCell!)[1]));
        Assert.That(root.Error, Is.Not.Null);
    }

    [Test]
    public void StoreOverflow_OfflineNetwork_LeavesNativeRemainderAvailable()
    {
        using var fixture = new IoPortTransferFixture();
        fixture.Grid.Separate(fixture.Controller);
        var root = Remainder();

        Assert.That(fixture.StoreOverflow(root), Is.EqualTo(OverflowOutcome.PendingFallback));
        Assert.That(root.Item.parentInventory, Is.Null);
        Assert.That(root.Item.unitCount, Is.EqualTo(3));
    }

    private static DetachedOverflowRoot Remainder(Func<GameItem, ItemKey?>? identify = null)
    {
        var item = new GameItemElement("test.material")
        {
            uniqueId = 42,
            unitCount = 3,
            modifiedShape = new GridShape(3, 4, flipped: true, orientation: 2)
        };
        var root = new DetachedOverflowRoot(item, identify ?? DetachedOverflowRoot.ReadIdentity);
        root.Identify();
        return root;
    }
}
