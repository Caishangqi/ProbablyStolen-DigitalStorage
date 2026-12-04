using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using ProbablyStolen.DigitalStorage.Api.Integration;
using ProbablyStolen.DigitalStorage.Api.Stacks;
using ProbablyStolen.DigitalStorage.Client.Terminal.Presentation;
using ProbablyStolen.DigitalStorage.Platform.Client;
using ProbablyStolen.DigitalStorage.Platform.Storage;

namespace ProbablyStolen.DigitalStorage.IntegrationTests;

[TestFixture]
public sealed class NativeInventorySourceTransferTests
{
    [Test]
    public void PreviewAndMixedCommit_LeaveTheSourceUntouchedUntilExactUnitsAreStored()
    {
        using var fixture = new IoPortTransferFixture();
        var terminal = fixture.AddTerminal();
        var source = new GameGridInventory();
        var root = Stock(source, 3);
        var ordinary = new GameItem("other.material") { uniqueId = 51 };
        source.Place(ordinary);
        var adapter = new Source(root);
        fixture.Storage.InventorySources.Activate("stock", adapter);

        var preview = fixture.Storage.StoreRefusals(terminal, new[] { root }, amount: 2);

        Assert.That(preview, Is.EqualTo(new string?[] { null }));
        Assert.That(root.unitCount, Is.EqualTo(3));
        Assert.That(fixture.Roots(fixture.DriveCell!), Is.Empty);
        Assert.That(adapter.Drafts.Single().IsDestroyed(), Is.True);

        var result = fixture.Storage.Store(terminal, new[] { root, ordinary }, operation: null);

        Assert.That(result.Status, Is.EqualTo(TerminalInsertionStatus.Success));
        Assert.That(result.StoredAmount, Is.EqualTo(4));
        Assert.That(source.childItems, Is.Empty);
        Assert.That(fixture.Roots(fixture.DriveCell!), Does.Contain(root));
        Assert.That(fixture.Roots(fixture.DriveCell!), Does.Contain(ordinary));
        Assert.That(fixture.Roots(fixture.DriveCell!).Select(item => item.unitCount), Is.All.EqualTo(1));
    }

    [Test]
    public void PartialDrag_CapsTheTransferToTheRequestedUnits()
    {
        using var fixture = new IoPortTransferFixture();
        var terminal = fixture.AddTerminal();
        var home = new GameGridInventory();
        var root = Stock(home, 5);
        fixture.Storage.InventorySources.Activate("stock", new Source(root));

        var result = fixture.Storage.Store(terminal, new[] { root }, operation: null, amount: 2);

        Assert.That(result.StoredAmount, Is.EqualTo(2));
        Assert.That(root.unitCount, Is.EqualTo(3));
        Assert.That(root.parentInventory, Is.SameAs(home));
    }

    [Test]
    public void GroupDrag_HonorsLiveRemovalLimitAndReportsRemainingStock()
    {
        using var fixture = new IoPortTransferFixture();
        var terminal = fixture.AddTerminal();
        var home = new GameGridInventory();
        var root = Stock(home, 5);
        root.RemovalLimit = 2;
        fixture.Storage.InventorySources.Activate("stock", new Source(root));

        var result = fixture.Storage.Store(terminal, new[] { root }, operation: null);

        Assert.That(result.StoredAmount, Is.EqualTo(2));
        Assert.That(result.MessageKey, Is.EqualTo("terminal_storage_inserted_partial"));
        Assert.That(root.unitCount, Is.EqualTo(3));
        Assert.That(root.parentInventory, Is.SameAs(home));
    }

    [Test]
    public void CapacityRefusal_LeavesTheUncommittedRemainderInPlace()
    {
        using var fixture = new IoPortTransferFixture();
        var terminal = fixture.AddTerminal();
        var home = new GameGridInventory();
        var root = Stock(home, 9);
        var existing = fixture.AddRoot(fixture.DriveCell!, 52);
        existing.unitCount = 4087;
        var adapter = new Source(root);
        fixture.Storage.InventorySources.Activate("stock", adapter);

        var result = fixture.Storage.Store(terminal, new[] { root }, operation: null);

        Assert.That(result.StoredAmount, Is.EqualTo(1));
        Assert.That(result.MessageKey, Is.EqualTo("terminal_storage_inserted_partial"));
        Assert.That(root.unitCount, Is.EqualTo(8));
        Assert.That(root.parentInventory, Is.SameAs(home));
        Assert.That(adapter.Drafts.Count(draft => draft.IsDestroyed()), Is.EqualTo(1));
    }

    [TestCase(false)]
    [TestCase(true)]
    public void RemovalCallbackCannotOverwriteAChangedSourceCount(bool throws)
    {
        using var fixture = new IoPortTransferFixture();
        var terminal = fixture.AddTerminal();
        var home = new GameGridInventory();
        var root = Stock(home, 5);
        var adapter = new Source(root);
        root.RemovalProbe = () =>
        {
            if (adapter.Drafts.Count == 0) return true;
            root.unitCount = 3;
            if (throws) throw new InvalidOperationException("injected removal callback failure");
            return true;
        };
        fixture.Storage.InventorySources.Activate("stock", adapter);

        var result = fixture.Storage.Store(terminal, new[] { root }, operation: null);

        Assert.That(result.Status, Is.EqualTo(throws ? TerminalInsertionStatus.Failed : TerminalInsertionStatus.Rejected));
        Assert.That(result.StoredAmount, Is.Zero);
        Assert.That(root.unitCount, Is.EqualTo(3));
        Assert.That(adapter.Drafts.Single().IsDestroyed(), Is.True);
        Assert.That(fixture.Roots(fixture.DriveCell!), Is.Empty);
    }

    [TestCase(false, false)]
    [TestCase(true, false)]
    [TestCase(false, true)]
    [TestCase(true, true)]
    public void RelocatedDraftIsFundedAndReclaimedBeforeRefund(bool throws, bool placementProbe)
    {
        using var fixture = new IoPortTransferFixture();
        var terminal = fixture.AddTerminal();
        var home = new GameGridInventory();
        var alternate = new GameGridInventory();
        var root = Stock(home, 5);
        var adapter = new Source(root);
        var existing = fixture.AddRoot(fixture.DriveCell!, 52);
        var observedCount = 0;
        void Relocate(GameItem draft)
        {
            observedCount = root.unitCount;
            alternate.Place(draft);
            if (throws) throw new InvalidOperationException("relocated during acceptance");
        }
        if (placementProbe)
            ((GameGridInventory)existing.parentInventory).PlacementProbe = draft => { Relocate(draft); return true; };
        else existing.parentInventory.AfterAccept = Relocate;
        fixture.Storage.InventorySources.Activate("stock", adapter);

        var result = fixture.Storage.Store(terminal, new[] { root }, operation: null, amount: 1);

        Assert.That(result.Status, Is.EqualTo(TerminalInsertionStatus.Failed));
        Assert.That(observedCount, Is.EqualTo(4));
        Assert.That(root.unitCount, Is.EqualTo(5));
        Assert.That(adapter.Drafts.Single().IsDestroyed(), Is.True);
        Assert.That(alternate.childItems, Is.Empty);
        Assert.That(fixture.Roots(fixture.DriveCell!), Is.EqualTo(new[] { existing }));
    }

    [Test]
    public void AConsumedDraftDoesNotRefundThePaidUnit()
    {
        using var fixture = new IoPortTransferFixture();
        var terminal = fixture.AddTerminal();
        var root = Stock(new GameGridInventory(), 5);
        var receiver = Stock(new GameGridInventory(), 2);
        var existing = fixture.AddRoot(fixture.DriveCell!, 52);
        existing.parentInventory.AfterAccept = draft =>
        {
            receiver.unitCount += draft.unitCount;
            draft.unitCount = 0;
            draft.parentInventory.Expel(draft);
        };
        fixture.Storage.InventorySources.Activate("stock", new Source(root));

        var result = fixture.Storage.Store(terminal, new[] { root }, operation: null, amount: 1);

        Assert.That(result.Status, Is.EqualTo(TerminalInsertionStatus.Failed));
        Assert.That(root.unitCount, Is.EqualTo(4));
        Assert.That(receiver.unitCount, Is.EqualTo(3));
        Assert.That(fixture.Roots(fixture.DriveCell!), Is.EqualTo(new[] { existing }));
    }

    [Test]
    public void ReclaimCallbackCannotOverwriteASecondSourceChange()
    {
        using var fixture = new IoPortTransferFixture();
        var terminal = fixture.AddTerminal();
        var root = Stock(new GameGridInventory(), 5);
        var alternate = new GameGridInventory();
        var existing = fixture.AddRoot(fixture.DriveCell!, 52);
        existing.parentInventory.AfterAccept = alternate.Place;
        alternate.AfterExpel = _ => root.unitCount--;
        fixture.Storage.InventorySources.Activate("stock", new Source(root));

        var result = fixture.Storage.Store(terminal, new[] { root }, operation: null, amount: 1);

        Assert.That(result.Status, Is.EqualTo(TerminalInsertionStatus.Failed));
        Assert.That(root.unitCount, Is.EqualTo(3));
        Assert.That(alternate.childItems.Single().unitCount, Is.EqualTo(1));
    }

    [Test]
    public void ARunRolloverDoesNotRefundByTouchingTheOldOwners()
    {
        using var fixture = new IoPortTransferFixture();
        var terminal = fixture.AddTerminal();
        var root = Stock(new GameGridInventory(), 5);
        var alternate = new GameGridInventory();
        var existing = fixture.AddRoot(fixture.DriveCell!, 52);
        existing.parentInventory.AfterAccept = draft =>
        {
            alternate.Place(draft);
            fixture.Storage.InventorySources.AdvanceRun();
        };
        fixture.Storage.InventorySources.Activate("stock", new Source(root));

        var result = fixture.Storage.Store(terminal, new[] { root }, operation: null, amount: 1);

        Assert.That(result.Status, Is.EqualTo(TerminalInsertionStatus.Failed));
        Assert.That(root.unitCount, Is.EqualTo(4));
        Assert.That(alternate.childItems.Single().unitCount, Is.EqualTo(1));
    }

    [Test]
    public void PlacementProbeRefundsTheDetachedDraftToTheLiveSourceCount()
    {
        using var fixture = new IoPortTransferFixture();
        var terminal = fixture.AddTerminal();
        var root = Stock(new GameGridInventory(), 5);
        var elsewhere = new GameGridInventory();
        var existing = fixture.AddRoot(fixture.DriveCell!, 52);
        var source = new Source(root);
        ((GameGridInventory)existing.parentInventory).PlacementProbe = _ =>
        {
            root.unitCount--;
            Stock(elsewhere, 1);
            return true;
        };
        fixture.Storage.InventorySources.Activate("stock", source);

        var result = fixture.Storage.Store(terminal, new[] { root }, operation: null, amount: 1);

        Assert.That(result.StoredAmount, Is.Zero);
        Assert.That(root.unitCount, Is.EqualTo(4));
        Assert.That(elsewhere.childItems.Single().unitCount, Is.EqualTo(1));
        Assert.That(source.Drafts.Single().IsDestroyed(), Is.True);
        Assert.That(fixture.Roots(fixture.DriveCell!), Is.EqualTo(new[] { existing }));
    }

    [Test]
    public void PlacementCallback_CannotMountTheDraftBeforeSettlement()
    {
        using var fixture = new IoPortTransferFixture();
        var terminal = fixture.AddTerminal();
        var root = Stock(new GameGridInventory(), 3);
        var cell = fixture.DriveCell!;
        var existing = fixture.AddRoot(cell, 52);
        var observedOnline = new List<bool>();
        existing.parentInventory.AfterAccept = _ => observedOnline.Add(fixture.Storage.Mount(terminal).Network.Online);
        fixture.Storage.InventorySources.Activate("stock", new Source(root));

        var result = fixture.Storage.Store(terminal, new[] { root }, operation: null, amount: 1);

        Assert.That(result.StoredAmount, Is.EqualTo(1));
        Assert.That(observedOnline, Is.EqualTo(new[] { false }));
        Assert.That(fixture.Storage.Mount(terminal).Network.Online, Is.True);
    }

    [Test]
    public void RefreshFailureKeepsTheConfirmedPaidUnit()
    {
        using var fixture = new IoPortTransferFixture();
        var terminal = fixture.AddTerminal();
        var root = Stock(new GameGridInventory(), 3);
        root.OnValidate = () => throw new InvalidOperationException("after debit and placement");
        fixture.Storage.InventorySources.Activate("stock", new Source(root));

        var result = fixture.Storage.Store(terminal, new[] { root }, operation: null, amount: 1);

        Assert.That(result.Status, Is.EqualTo(TerminalInsertionStatus.Failed));
        Assert.That(result.StoredAmount, Is.EqualTo(1));
        Assert.That(root.unitCount, Is.EqualTo(2));
        Assert.That(fixture.Roots(fixture.DriveCell!).Single().unitCount, Is.EqualTo(1));
    }

    [Test]
    public void RefreshFailureAfterRefundStopsTheBatchWithTheSourceRestored()
    {
        using var fixture = new IoPortTransferFixture();
        var terminal = fixture.AddTerminal();
        var root = Stock(new GameGridInventory(), 3);
        var existing = fixture.AddRoot(fixture.DriveCell!, 52);
        existing.unitCount = 4088;
        root.OnValidate = () => throw new InvalidOperationException("after refund");
        var adapter = new Source(root);
        fixture.Storage.InventorySources.Activate("stock", adapter);

        var result = fixture.Storage.Store(terminal, new[] { root }, operation: null, amount: 1);

        Assert.That(result.Status, Is.EqualTo(TerminalInsertionStatus.Failed));
        Assert.That(result.StoredAmount, Is.Zero);
        Assert.That(root.unitCount, Is.EqualTo(3));
        Assert.That(adapter.Drafts.Single().IsDestroyed(), Is.True);
        Assert.That(fixture.Roots(fixture.DriveCell!), Is.EqualTo(new[] { existing }));
    }

    [Test]
    public void StateMismatch_RefusesTheClaimedStockWithoutWholeStackFallback()
    {
        using var fixture = new IoPortTransferFixture();
        var terminal = fixture.AddTerminal();
        var home = new GameGridInventory();
        var root = Stock(home, 3);
        var adapter = new Source(root) { Mismatch = true };
        fixture.Storage.InventorySources.Activate("stock", adapter);

        var result = fixture.Storage.Store(terminal, new[] { root }, operation: null);

        Assert.That(result.Status, Is.EqualTo(TerminalInsertionStatus.Rejected));
        Assert.That(result.MessageKey, Is.EqualTo("terminal_storage_source_identity"));
        Assert.That(root.unitCount, Is.EqualTo(3));
        Assert.That(root.parentInventory, Is.SameAs(home));
        Assert.That(adapter.Drafts.Single().IsDestroyed(), Is.True);
    }

    [TestCase("paid")]
    [TestCase("other_pile")]
    [TestCase("last")]
    [TestCase("throws_after_debit")]
    [TestCase("throws_before_debit")]
    [TestCase("unresolved")]
    public void PublishedOffer_RequiresTheExactBackingDebit(string outcome)
    {
        using var fixture = new IoPortTransferFixture();
        var terminal = fixture.AddTerminal();
        var port = new GameGridInventory();
        var stock = new GameGridInventory();
        var offer = Stock(port, 1);
        var backing = Stock(stock, outcome == "last" ? 1 : 6);
        var otherPile = Stock(stock, 6);
        var link = new Offer(backing, stock);
        var adapter = new Source(offer) { Offer = link, OfferReadable = outcome != "unresolved" };
        if (outcome == "throws_before_debit") port.BeforeExpel = _ => throw new InvalidOperationException("before debit");
        port.AfterExpel = _ =>
        {
            link.IsLinked = false;
            link.WasWithdrawn = true;
            if (outcome == "other_pile") otherPile.unitCount--;
            else if (outcome == "last")
            {
                stock.Expel(backing);
                ((GameItemElement)backing).Destroyed = true;
            }
            else backing.unitCount--;
            if (outcome == "throws_after_debit") throw new InvalidOperationException("after debit");
        };
        fixture.Storage.InventorySources.Activate("stock", adapter);

        var result = fixture.Storage.Store(terminal, new[] { offer }, operation: null);

        var stored = outcome is "paid" or "last";
        Assert.That(result.StoredAmount, Is.EqualTo(stored ? 1 : 0));
        Assert.That(fixture.Roots(fixture.DriveCell!), Is.EqualTo(stored ? new[] { offer } : Array.Empty<GameItem>()));
        if (outcome is "throws_after_debit" or "throws_before_debit" or "unresolved")
            Assert.That(offer.parentInventory, Is.SameAs(port));
        if (outcome == "other_pile")
        {
            Assert.That(result.Status, Is.EqualTo(TerminalInsertionStatus.Failed));
            Assert.That(backing.unitCount, Is.EqualTo(6));
            Assert.That(otherPile.unitCount, Is.EqualTo(5));
        }
        if (outcome == "throws_after_debit") Assert.That(backing.unitCount, Is.EqualTo(5));
    }

    [TestCase("grid", false)]
    [TestCase("grid", true)]
    [TestCase("identity", false)]
    [TestCase("identity", true)]
    [TestCase("provider", false)]
    [TestCase("provider", true)]
    [TestCase("link", false)]
    [TestCase("link", true)]
    public void BusBatchRevalidatesAChangedLaterCandidate(string mutation, bool originallyClaimed)
    {
        using var fixture = new IoPortTransferFixture();
        var terminal = fixture.AddTerminal();
        var home = new GameGridInventory();
        var other = new GameGridInventory();
        var first = Stock(home, 1);
        var later = Stock(home, 1);
        later.uniqueId++;
        var source = new Source(later);
        var catalog = fixture.Storage.InventorySources;
        if (originallyClaimed) catalog.Activate("stock", source);
        var linked = true;
        var existing = fixture.AddRoot(fixture.DriveCell!, 55);
        existing.parentInventory.AfterAccept = item =>
        {
            if (!ReferenceEquals(item, first)) return;
            switch (mutation)
            {
                case "grid": other.Place(later); break;
                case "identity": later.CanonicalIdentity = ItemKey.Of(later.identifier, "quality", "changed"); break;
                case "provider":
                    if (originallyClaimed) catalog.Withdraw("stock");
                    else catalog.Activate("stock", source);
                    break;
                case "link": linked = false; break;
            }
        };
        var requests = new Dictionary<GameItem, StorageService.ImportRequest>();
        foreach (var item in new[] { first, later })
        {
            var claim = catalog.Inspect(item, automated: true);
            requests.Add(item, new StorageService.ImportRequest(1, claim, home,
                StorageService.ImportIdentity(item, home, claim), () => linked));
        }

        var result = fixture.Storage.Store(terminal, new[] { first, later }, operation: null, imports: requests);

        Assert.That(result.StoredAmount, Is.EqualTo(1));
        Assert.That(fixture.Roots(fixture.DriveCell!), Is.EquivalentTo(new[] { existing, first }));
        Assert.That(later.parentInventory, Is.SameAs(mutation == "grid" ? other : home));
        Assert.That(later.unitCount, Is.EqualTo(1));
    }

    [Test]
    public void LinkChangeDuringNativeRemovalReturnsTheWholeRootBeforeCellAttachment()
    {
        using var fixture = new IoPortTransferFixture();
        var terminal = fixture.AddTerminal();
        var home = new GameGridInventory();
        var root = Stock(home, 1);
        var linked = true;
        home.AfterExpel = _ => linked = false;
        var requests = new Dictionary<GameItem, StorageService.ImportRequest>
        {
            [root] = new(1, default, home, new ItemKey(root.identifier), () => linked)
        };

        var result = fixture.Storage.Store(terminal, new[] { root }, operation: null, imports: requests);

        Assert.That(result.StoredAmount, Is.Zero);
        Assert.That(fixture.Roots(fixture.DriveCell!), Is.Empty);
        Assert.That(root.parentInventory, Is.SameAs(home));
    }

    [TestCase(1, false)]
    [TestCase(1, true)]
    [TestCase(5, false)]
    public void ConcurrentProviderClaimStopsImportAtPlacementOrAttachment(int count, bool duringDetach)
    {
        using var fixture = new IoPortTransferFixture();
        var terminal = fixture.AddTerminal();
        var home = new GameGridInventory();
        var root = Stock(home, count);
        var existing = fixture.AddRoot(fixture.DriveCell!, 52);
        var catalog = fixture.Storage.InventorySources;
        var source = new Source(root);
        catalog.Activate("stock", source);
        var claim = catalog.Inspect(root, automated: true);
        void AddClaim() => catalog.Activate("other", new Source(root));
        if (duringDetach) home.AfterExpel = _ => AddClaim();
        else ((GameGridInventory)existing.parentInventory).PlacementProbe = _ => { AddClaim(); return true; };
        var requests = new Dictionary<GameItem, StorageService.ImportRequest>
        {
            [root] = new(1, claim, home, StorageService.ImportIdentity(root, home, claim))
        };

        var result = fixture.Storage.Store(terminal, new[] { root }, operation: null, imports: requests);

        Assert.That(result.StoredAmount, Is.Zero);
        Assert.That(root.unitCount, Is.EqualTo(count));
        Assert.That(root.parentInventory, Is.SameAs(home));
        Assert.That(fixture.Roots(fixture.DriveCell!), Is.EqualTo(new[] { existing }));
        Assert.That(source.Drafts.All(draft => draft.IsDestroyed()), Is.True);
    }

    [Test]
    public void WindowDispatchChoosesOnlyOneRouteAcrossActivationAndWithdrawal()
    {
        using var fixture = new IoPortTransferFixture();
        var root = Stock(new GameGridInventory(), 3);
        var ordinary = Stock(new GameGridInventory(), 1);
        var catalog = fixture.Storage.InventorySources;
        var source = new Source(root);
        var calls = new List<string>();
        TerminalDropCallbacks<GameItem> Route(string name) => new(_ => calls.Add(name), (_, _) => calls.Add(name),
            (_, _) => new[] { name });
        var legacy = Route("legacy");
        var managed = Route("managed");
        TerminalDropCallbacks<GameItem> Select(params GameItem[] selection) =>
            TerminalDropCallbacks<GameItem>.Select(legacy, managed, catalog.SelectTerminalDrop(selection))!;

        Select(root).Single!(root, 2);
        catalog.Activate("stock", source);
        var firstActivation = catalog.Inspect(root, automated: false);
        Assert.That(Select(root).Refusals!(new[] { root }, 2), Is.EqualTo(new[] { "managed" }));
        Select(ordinary, root).Selection!(new[] { ordinary, root });
        Select(ordinary).Single!(ordinary, 1);
        catalog.Withdraw("stock");
        Select(root).Single!(root, 2);
        catalog.Activate("stock", source);
        Assert.That(catalog.IsActive(firstActivation), Is.False);
        Select(root).Single!(root, 2);

        Assert.That(calls, Is.EqualTo(new[] { "legacy", "managed", "legacy", "legacy", "managed" }));
    }

    [Test]
    public void FaultFromPreviousActivationDoesNotWithdrawItsReplacement()
    {
        using var fixture = new IoPortTransferFixture();
        var root = Stock(new GameGridInventory(), 3);
        var catalog = fixture.Storage.InventorySources;
        var source = new Source(root);
        var faults = new List<string>();
        catalog.Bind((_, reason, _) => faults.Add(reason));
        catalog.Activate("stock", source);
        source.Inspecting = () =>
        {
            source.Inspecting = null;
            catalog.Withdraw("stock");
            catalog.Activate("stock", source);
            throw new InvalidOperationException("from superseded activation");
        };

        Assert.That(catalog.SelectTerminalDrop(new[] { root }), Is.Null);
        Assert.That(faults, Is.Empty);
        Assert.That(catalog.SelectTerminalDrop(new[] { root }), Is.True);
    }

    private static GameItem Stock(GameGridInventory home, int units)
    {
        var root = new GameItemElement("test.material") { uniqueId = 50, unitCount = units, RemovalProbe = () => true };
        home.Place(root);
        return root;
    }

    private sealed class Offer : INativeStockOffer
    {
        internal Offer(GameItem backing, GameInventory stock) => (BackingRoot, BackingInventory) = (backing, stock);
        public GameItem BackingRoot { get; }
        public GameInventory BackingInventory { get; }
        public bool IsLinked { get; set; } = true;
        public bool WasWithdrawn { get; set; }
    }

    private sealed class Source : INativeStockOfferSource
    {
        private readonly GameItem _root;
        internal Source(GameItem root) => _root = root;
        internal List<GameItemElement> Drafts { get; } = new();
        internal bool Mismatch { get; set; }
        internal INativeStockOffer? Offer { get; set; }
        internal bool OfferReadable { get; set; } = true;
        internal Action? Inspecting { get; set; }
        public bool IsImportInventory(GameInventory inventory) => false;
        public NativeSourceTransfer GetTransfer(GameItem root, bool automated)
        {
            if (!ReferenceEquals(root, _root)) return NativeSourceTransfer.NoMatch;
            Inspecting?.Invoke();
            return root.unitCount > 1 ? NativeSourceTransfer.Singles : NativeSourceTransfer.Whole;
        }
        public int? GetImportStock(GameInventory inventory, string itemId) => null;
        public bool TryReadOffer(GameItem item, out INativeStockOffer? offer)
        {
            offer = Offer;
            return OfferReadable;
        }
        public IDisposable Reserve(GameItem root) => new Reservation();

        public GameItem CreateUnit(GameItem root)
        {
            var draft = new GameItemElement(root.identifier)
            {
                uniqueId = 100 + Drafts.Count,
                AllowDetachedDestroy = true,
                CanonicalIdentity = Mismatch ? ItemKey.Of(root.identifier, "quality", "changed") : root.CanonicalIdentity
            };
            Drafts.Add(draft);
            return draft;
        }

        private sealed class Reservation : IDisposable
        {
            public void Dispose() { }
        }
    }
}
