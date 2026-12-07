using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using NUnit.Framework;
using ProbablyStolen.DigitalStorage.Api;
using ProbablyStolen.DigitalStorage.Api.Client;
using ProbablyStolen.DigitalStorage.Api.Config;
using ProbablyStolen.DigitalStorage.Api.Integration;
using ProbablyStolen.DigitalStorage.Api.Networking;
using ProbablyStolen.DigitalStorage.Api.Networking.Energy;
using ProbablyStolen.DigitalStorage.Api.Networking.Security;
using ProbablyStolen.DigitalStorage.Api.Networking.Storage;
using ProbablyStolen.DigitalStorage.Api.Stacks;
using ProbablyStolen.DigitalStorage.Api.Storage;
using ProbablyStolen.DigitalStorage.Compat.ShopAssist;
using ProbablyStolen.DigitalStorage.Platform.Api;
using ProbablyStolen.DigitalStorage.Platform.Storage;
using ShopAssist;

namespace ProbablyStolen.DigitalStorage.IntegrationTests;

[NonParallelizable]
internal sealed class ShopAssistStockingTests
{
    [TearDown]
    public void ClearContext()
    {
        PlayerStore.Instance = null;
        EmporiumEntry.Instance = null!;
        SupplyContainers.SetOwner(null);
        PatchProcessor.MethodBody = null;
        PatchProcessor.OriginalInstructions = null;
    }

    [Test]
    public void RegisterSettings_DefaultsOnWithoutMarkingVersionsVerified()
    {
        var plugin = new ShopAssistPlugin();
        var options = new OptionsRecorder();
        plugin.RegisterSettings(options);

        Assert.That(plugin.VerifiedVersions, Is.Empty);
        Assert.That(plugin.CanEnableByDefault(), Is.True);
        Assert.That(((IIntegrationVersionPolicy)plugin).SupportsVersion("changed"), Is.True);
        Assert.That(plugin.RequiredModId, Is.EqualTo("loyce_shop_assist"));
        Assert.That(options.Defaults, Is.EqualTo(new Dictionary<string, bool> { ["auto"] = true, ["stacks"] = true, ["contents"] = false }));
    }

    [TestCase(false)]
    [TestCase(true)]
    public void Register_MissingOrDriftedCallChain_RequestsNoPatches(bool drift)
    {
        var registration = new Registration();
        PatchProcessor.MethodBody = method => method.Name == "Place" && !drift ?
            Array.Empty<KeyValuePair<System.Reflection.Emit.OpCode, object>>() : ShopAssistIlFixture.Calls(method);

        new ShopAssistPlugin().Register(registration);

        Assert.That(registration.Failure, Does.Contain(drift ? "anchors" : "chain"));
        Assert.That(registration.Patches, Is.Zero);
        Assert.That(registration.Log.Lines.Single(), Does.Contain("unverified"));
    }

    [Test]
    public void Unique_RejectsMissingAmbiguousAndMismatchedMembers()
    {
        var owner = typeof(SupplyContainerBook);
        var method = AccessTools.Method(owner, "Contains");
        Assert.That(ShopAssistMemberShape.Unique(new[] { method }, "Contains", owner, false, typeof(bool), typeof(GameItem)), Is.EqualTo(method));
        Assert.That(ShopAssistMemberShape.Unique(new[] { method, method }, "Contains", owner, false, typeof(bool), typeof(GameItem)), Is.Null);
        Assert.That(ShopAssistMemberShape.Unique(new[] { method }, "Missing", owner, false, typeof(bool), typeof(GameItem)), Is.Null);
        Assert.That(ShopAssistMemberShape.Unique(new[] { method }, "Contains", owner, true, typeof(bool), typeof(GameItem)), Is.Null);
        Assert.That(ShopAssistMemberShape.Unique(new[] { method }, "Contains", owner, false, typeof(bool), typeof(object)), Is.Null);
    }

    [Test]
    public void Prepare_ContinuesAcrossFramesAndDeduplicatesRoots()
    {
        var fixture = new Fixture();
        for (var i = 0; i < 65; i++) fixture.Root("part", 1);
        var cheapest = fixture.Root("part", 0);
        fixture.Network.Roots.Add(cheapest);

        Assert.That(fixture.Stocking.Prepare(fixture.Game, false, false), Is.False);
        Assert.That(fixture.Game.PlacementPending, Is.True);
        Assert.That(fixture.Stocking.HasWork(fixture.Game), Is.False);
        Assert.That(fixture.FinishPreparation(), Is.GreaterThanOrEqualTo(1));
        Assert.That(fixture.Try(out var moved), Is.SameAs(cheapest));
        Assert.That(moved, Is.EqualTo(1));
        Assert.That(fixture.Try(out moved), Is.Null);
        Assert.That(moved, Is.Zero);
        Assert.That(fixture.Network.Applied, Is.EqualTo(1));
        Assert.That(fixture.Game.Native, Is.Empty);
        Assert.That(fixture.Game.Items, Is.Empty);
    }

    [TestCase(3, false, 3)]
    [TestCase(4, true, 5)]
    public void TryDigital_MergesOrderAndPrefersPhysicalInterestTies(long digitalPrice, bool physicalFirst, long physicalPrice)
    {
        var fixture = new Fixture();
        var digital = fixture.Root("part", digitalPrice);
        var physical = new GameItem("part") { NegotiatedValue = physicalPrice };
        fixture.Game.Physical.Add(fixture.Game.PhysicalRow(physical));
        if (physicalFirst) Settings.Current.StockingOrder = StockingPriority.HighestPrice;
        fixture.FinishPreparation();

        var selected = fixture.Try(out var moved);

        Assert.That(selected, Is.Null);
        Assert.That(moved, Is.EqualTo(0));
        Assert.That(fixture.Network.Applied, Is.Zero);
        Assert.That(fixture.Game.Physical, Has.Count.EqualTo(1));
        Assert.That(fixture.Game.Cursor, Is.Zero);
        Settings.Current.StockingOrder = StockingPriority.LowestPrice;
        physical.NegotiatedValue = 10;
        fixture.Game.Physical[0].Price = 10;
        fixture.Stocking.Invalidate();
        fixture.FinishPreparation();
        Assert.That(fixture.Try(out moved), Is.SameAs(digital));
        Assert.That(moved, Is.EqualTo(1));
    }

    [TestCase(false)]
    [TestCase(true)]
    public void Prepare_ReserveCountsOnlyDigitalItemsAndUsesTypeAndVariant(bool variant)
    {
        var fixture = new Fixture();
        var digital = fixture.Root("part", 1);
        digital.name = "variant";
        var physical = new GameItem("part") { unitCount = 40, name = "variant" };
        fixture.Game.PhysicalRow(physical).InStock = true;
        Settings.Current.Reserves[variant ? "variant" : "part"] = 1;

        fixture.FinishPreparation();

        Assert.That(fixture.Stocking.HasWork(fixture.Game), Is.False);
        Assert.That(new SaleRules(fixture.Game.Items, null).MaxRemovable(fixture.Game.Items.Single(), Settings.Current), Is.EqualTo(39));
        Assert.That(digital.unitCount, Is.EqualTo(1));
    }

    [TestCase("count")]
    [TestCase("price")]
    [TestCase("network")]
    [TestCase("customer")]
    [TestCase("reserve")]
    [TestCase("budget")]
    public void TryDigital_RefusesChangedCommitFacts(string change)
    {
        var fixture = new Fixture();
        fixture.Game.Client.useClientBudget = true;
        var root = fixture.Root("part", 10);
        fixture.FinishPreparation();
        switch (change)
        {
            case "count": root.unitCount++; break;
            case "price": root.NegotiatedValue++; break;
            case "network": fixture.Network.Readable = false; break;
            case "customer": fixture.Game.Store.currentClientInstance = new StoreClientInstance(new StoreClient()); break;
            case "reserve": Settings.Current.Reserves[root.identifier] = 1; break;
            case "budget": fixture.Game.Client.Budget = 0; break;
        }

        Assert.That(fixture.Try(out var moved), Is.Null);
        Assert.That(moved, Is.Zero);
        Assert.That(fixture.Network.Applied, Is.Zero);
    }

    [TestCase(false, false, 1, false, false, true)]
    [TestCase(false, false, 2, false, false, false)]
    [TestCase(false, true, 2, false, false, true)]
    [TestCase(false, true, 2, true, false, false)]
    [TestCase(true, false, 1, false, false, false)]
    [TestCase(true, true, 1, false, true, false)]
    [TestCase(true, true, 1, false, false, true)]
    public void Prepare_ObservesRootModeAndContainerProtections(bool contents, bool optInOrFill, int units,
        bool variety, bool pin, bool offer)
    {
        var fixture = new Fixture();
        fixture.Policy = new ShopAssistPlacementPolicy(true, true, contents && optInOrFill);
        fixture.Game.AutoFillBudget = !contents && optInOrFill;
        fixture.Game.Client.isRequireVariety = variety;
        var root = fixture.Root("part", 1, units);
        if (contents)
        {
            var page = new GameSlotInventory { Owner = root };
            root.Slots.Add(page);
            var child = new GameItem("inside");
            if (pin) child.ModifyTag("PINNED_TAG", tag => tag.Enable());
            page.Place(child);
        }
        fixture.FinishPreparation(budgetRun: fixture.Game.AutoFillBudget);

        Assert.That(fixture.Stocking.HasWork(fixture.Game), Is.EqualTo(offer));
        if (offer)
        {
            Assert.That(fixture.Try(out var moved), Is.SameAs(root));
            Assert.That(moved, Is.EqualTo(units));
            Assert.That(fixture.Counter.childItems, Is.EqualTo(new[] { root }));
        }
    }

    [Test]
    public void TryDigital_RefusalAdvancesAndUncertainStopsUntilOwnershipConfirmed()
    {
        var fixture = new Fixture();
        fixture.Root("refused", 1);
        var uncertain = fixture.Root("uncertain", 2);
        var source = uncertain.parentInventory;
        fixture.Root("next", 3);
        fixture.Network.Move = root => root.identifier == "refused" ? DirectRootOutcome.Refused : DirectRootOutcome.Uncertain;
        fixture.FinishPreparation();

        Assert.That(fixture.Try(out var moved), Is.Null);
        Assert.That(moved, Is.Zero);
        Assert.That(fixture.Game.Refusals, Has.Count.EqualTo(1));
        fixture.Network.BeforeMove = root => root.parentInventory.Expel(root);
        fixture.FinishPreparation();
        Assert.That(fixture.Try(out moved), Is.Null);
        Assert.That(moved, Is.EqualTo(-1));
        Assert.That(fixture.Stocking.HasWork(fixture.Game), Is.False);
        fixture.Stocking.Invalidate();
        fixture.FinishPreparation();
        Assert.That(fixture.Stocking.HasWork(fixture.Game), Is.False);
        source.Place(uncertain);
        fixture.FinishPreparation();
        Assert.That(fixture.Stocking.HasWork(fixture.Game), Is.True);
        Assert.That(fixture.Runtime.Access.Opened, Is.EqualTo(fixture.Runtime.Access.Closed));
    }

    [TestCase(false, true)]
    [TestCase(true, false)]
    public void Prepare_AutomaticRequiresBothSwitches(bool digital, bool upstream)
    {
        var fixture = new Fixture { Policy = new ShopAssistPlacementPolicy(digital, true, false) };
        Settings.Current.AutoPlace = upstream;
        fixture.Root("part", 1);
        fixture.FinishPreparation(auto: true);
        Assert.That(fixture.Stocking.HasWork(fixture.Game), Is.False);
        fixture.FinishPreparation();
        Assert.That(fixture.Stocking.HasWork(fixture.Game), Is.True);
    }

    [TestCase(false)]
    [TestCase(true)]
    public void Prepare_CollectivelyReservedContentsAreNotOffered(bool variant)
    {
        var fixture = new Fixture { Policy = new ShopAssistPlacementPolicy(true, true, true) };
        var container = fixture.Root("container", 1);
        AddContents(container, new GameItem("part") { name = "variant" });
        AddContents(container, new GameItem("part") { name = "variant" });
        Settings.Current.Reserves[variant ? "variant" : "part"] = 1;

        fixture.FinishPreparation();

        Assert.That(fixture.Stocking.HasWork(fixture.Game), Is.False);
    }

    [TestCase("search-reserve")]
    [TestCase("detached-reserve")]
    [TestCase("descendant-forbidden")]
    [TestCase("descendant-registered")]
    [TestCase("descendant-ownership")]
    [TestCase("root-registered")]
    [TestCase("root-ownership")]
    [TestCase("source-offline")]
    [TestCase("source-ownership")]
    [TestCase("counter-budget")]
    public void TryDigital_FacadeRechecksPermissionsAfterSearchAndRemoval(string change)
    {
        using var native = new IoPortTransferFixture();
        var fixture = new Fixture(native) { Policy = new ShopAssistPlacementPolicy(true, true, true) };
        fixture.Game.Client.useClientBudget = true;
        var root = fixture.Root("part", 10);
        GameItem? spare = null;
        GameItem? child = null;
        if (change.EndsWith("reserve", StringComparison.Ordinal))
        {
            Settings.Current.Reserves["part"] = 1;
            spare = fixture.Root("part", 20);
        }
        if (change.StartsWith("descendant", StringComparison.Ordinal))
        {
            child = new GameItem("inside");
            AddContents(root, child);
        }
        var page = (GameGridInventory)root.parentInventory;
        fixture.Counter.SlotSearch = item =>
        {
            if (change == "search-reserve" && spare?.parentInventory != null) spare.parentInventory.Expel(spare);
            if (change == "counter-budget" && item.parentInventory == null) fixture.Game.Client.Budget = 5;
            return new SlotMarker(fixture.Counter, item, capacity: item.unitCount);
        };
        page.AfterExpel = item =>
        {
            if (!ReferenceEquals(root, item)) return;
            switch (change)
            {
                case "detached-reserve": spare!.parentInventory.Expel(spare); break;
                case "descendant-forbidden": child!.ModifyTag("FORBIDDEN", tag => tag.Enable()); break;
                case "descendant-registered": child!.ModifyTag("REGISTERED", tag => tag.Enable()); break;
                case "descendant-ownership": child!.Owned = false; break;
                case "root-registered": root.ModifyTag("REGISTERED", tag => tag.Enable()); break;
                case "root-ownership": root.Owned = false; break;
                case "source-offline": native.Powered = false; break;
                case "source-ownership": native.DriveCell!.Owned = false; break;
            }
        };
        fixture.FinishPreparation();

        Assert.That(fixture.Try(out _), Is.Null);
        Assert.That(root.parentInventory, Is.SameAs(page));
        Assert.That(root.unitCount, Is.EqualTo(1));
        Assert.That(fixture.Counter.childItems, Is.Empty);
        Assert.That(fixture.Stocking.AllowsPhysical(fixture.Game, root), Is.False);
    }

    [Test]
    public void TryDigital_ASelectedRootMovedToPhysicalStockCannotFallThroughToNativePlacement()
    {
        using var native = new IoPortTransferFixture();
        var fixture = new Fixture(native);
        var root = fixture.Root("part", 1);
        var ordinaryShelf = new GameGridInventory();
        fixture.FinishPreparation();
        fixture.Counter.SlotSearch = item =>
        {
            ordinaryShelf.Place(item);
            return new SlotMarker(fixture.Counter, item, capacity: item.unitCount);
        };

        Assert.That(fixture.Try(out var moved), Is.Null);
        Assert.That(moved, Is.Zero);
        Assert.That(root.parentInventory, Is.SameAs(ordinaryShelf));
        Assert.That(fixture.Stocking.AllowsPhysical(fixture.Game, root), Is.False);
        Assert.That(fixture.Counter.childItems, Is.Empty);
    }

    [Test]
    public void TryDigital_CellMovedBetweenBaysDuringFirstSearchDoesNotOfferRoot()
    {
        using var native = new IoPortTransferFixture();
        var fixture = new Fixture(native);
        var root = fixture.Root("part", 1);
        var cell = native.DriveCell!;
        var page = root.parentInventory;
        var drive = cell.parentInventory.GetParentItem();
        var otherBay = new GameSlotInventory { Owner = drive };
        drive.Slots.Add(otherBay);
        fixture.FinishPreparation();
        fixture.Counter.SlotSearch = item =>
        {
            otherBay.Place(cell);
            return new SlotMarker(fixture.Counter, item, capacity: item.unitCount);
        };

        Assert.That(fixture.Try(out var moved), Is.Null);
        Assert.That(moved, Is.Zero);
        Assert.That(cell.parentInventory, Is.SameAs(otherBay));
        Assert.That(root.parentInventory, Is.SameAs(page));
        Assert.That(fixture.Counter.childItems, Is.Empty);
        Assert.That(fixture.Stocking.AllowsPhysical(fixture.Game, root), Is.False);
    }

    [Test]
    public void TryDigital_OverBudgetRootMovedByCounterCallbackIsNotExpelledFromWrongSlot()
    {
        using var native = new IoPortTransferFixture();
        var fixture = new Fixture(native);
        fixture.Game.Client.useClientBudget = true;
        fixture.Game.Client.Budget = 10;
        var root = fixture.Root("part", 10);
        fixture.Counter.AfterAccept = item =>
        {
            item.NegotiatedValue = 11;
            item.modifiedShape = item.modifiedShape with { minX = 1 };
        };
        var expelled = 0;
        fixture.Counter.AfterExpel = _ => expelled++;
        fixture.FinishPreparation();

        Assert.That(fixture.Try(out var moved), Is.Null);
        Assert.That(moved, Is.EqualTo(-1));
        Assert.That(root.parentInventory, Is.SameAs(fixture.Counter));
        Assert.That(root.unitCount, Is.EqualTo(1));
        Assert.That(expelled, Is.Zero);
        fixture.Stocking.Invalidate();
        fixture.FinishPreparation();
        Assert.That(fixture.Stocking.HasWork(fixture.Game), Is.False);
    }

    [TestCase(15, 1, true)]
    [TestCase(16, 1, false)]
    [TestCase(7, 2, true)]
    [TestCase(8, 2, false)]
    public void TryDigital_FacadeUsesActualCounterValueForWholePlacement(long counterPrice, int units, bool fits)
    {
        using var native = new IoPortTransferFixture();
        var fixture = new Fixture(native);
        fixture.Game.Client.useClientBudget = true;
        fixture.Game.Client.Budget = 15;
        fixture.Game.AutoFillBudget = true;
        var root = fixture.Root("part", 5, units);
        var source = root.parentInventory;
        fixture.Counter.AfterAccept = item => item.NegotiatedValue = counterPrice;
        fixture.Counter.AfterExpel = item => item.NegotiatedValue = 5;
        fixture.FinishPreparation(budgetRun: true);

        Assert.That(fixture.Try(out var done), Is.SameAs(fits ? root : null));
        Assert.That(done, Is.EqualTo(fits ? units : 0));
        Assert.That(root.parentInventory, Is.SameAs(fits ? fixture.Counter : source));
        Assert.That(root.unitCount, Is.EqualTo(units));
        Assert.That(root.NegotiatedValue, Is.EqualTo(fits ? counterPrice : 5));
    }

    [TestCase(5, false, true)]
    [TestCase(4, false, false)]
    [TestCase(5, true, false)]
    public void TryDigital_FacadeBudgetedMergeRequiresWholeBudgetAndPredictableAmountPath(int remaining, bool callback, bool fits)
    {
        using var native = new IoPortTransferFixture();
        var fixture = new Fixture(native);
        fixture.Game.Client.useClientBudget = true;
        fixture.Game.Client.Budget = 3 + remaining;
        fixture.Game.AutoFillBudget = true;
        var root = fixture.Root("part", 3, id: 0);
        var stack = new GameItemElement("part")
        {
            NegotiatedValue = 3,
            mayStackItemFunc = (_, _) => true,
            maxSlotAmountItemFunc = (_, _, _) => 10
        };
        root.mayStackItemFunc = (_, _) => true;
        fixture.Counter.Place(stack);
        fixture.Game.PhysicalRow(stack);
        fixture.Counter.SlotSearch = item => new SlotMarker(fixture.Counter, item, stack, item.unitCount);
        // A callback is free to change negotiation state. The whole merge is refused before touching either stack.
        if (callback) fixture.Counter.onSlotChangeAmountItemFunc = (item, _, _) => item.NegotiatedValue++;
        if (remaining < 5) root.unitCount = 2;
        fixture.FinishPreparation(budgetRun: true);

        Assert.That(fixture.Try(out var done), Is.SameAs(fits ? stack : null));
        Assert.That(done, Is.EqualTo(fits ? 1 : 0));
        Assert.That(stack.unitCount, Is.EqualTo(fits ? 2 : 1));
        Assert.That(root.unitCount, Is.EqualTo(fits ? 0 : remaining < 5 ? 2 : 1));
    }

    [Test]
    public void TryDigital_FacadeDisputeBlocksUntilOriginalSlotAndIdentityReturn()
    {
        using var native = new IoPortTransferFixture();
        var fixture = new Fixture(native);
        var root = fixture.Root("part", 1);
        var page = (GameGridInventory)root.parentInventory;
        var original = root.modifiedShape;
        page.AfterExpel = item => { item.modifiedShape = original with { minX = 1 }; page.Place(item); };
        fixture.FinishPreparation();

        Assert.That(fixture.Try(out var moved), Is.Null);
        Assert.That(moved, Is.EqualTo(-1));
        fixture.Stocking.Invalidate();
        fixture.FinishPreparation();
        Assert.That(fixture.Stocking.HasWork(fixture.Game), Is.False);
        Assert.That(fixture.Stocking.AllowsPhysical(fixture.Game, root), Is.False);
        root.modifiedShape = original;
        var identity = StorageService.Identify(root);
        root.CanonicalIdentity = ItemKey.Of(root.identifier, "test", "changed");
        fixture.FinishPreparation();
        Assert.That(fixture.Stocking.HasWork(fixture.Game), Is.False);
        root.CanonicalIdentity = identity;
        page.AfterExpel = null;
        fixture.FinishPreparation();
        Assert.That(fixture.Try(out moved), Is.SameAs(root));
        Assert.That(moved, Is.EqualTo(1));
    }

    [Test]
    public void TryDigital_LargeStockVisitsAtMostTwoTreesPerRootAndAttemptsOneCommitPerStep()
    {
        const int roots = 513;
        var fixture = new Fixture();
        for (var index = 0; index < roots; index++) fixture.Root("part", 1);
        fixture.Network.RefuseDetached = true;
        fixture.FinishPreparation();
        fixture.Game.StockReads = 0;
        fixture.Network.ListReads = 0;

        Assert.That(fixture.Try(out var done), Is.Null);
        Assert.That(done, Is.Zero);
        Assert.That(fixture.Game.StockReads, Is.EqualTo(2 * roots));
        Assert.That(fixture.Network.ListReads, Is.EqualTo(2));
        Assert.That(fixture.Stocking.ShouldYield(fixture.Game), Is.True);
        Assert.That(fixture.Try(out _), Is.Null);
        Assert.That(fixture.Network.Applied, Is.EqualTo(1));
        Assert.That(fixture.Network.ListReads, Is.EqualTo(2));
        fixture.FinishPreparation();
        Assert.That(fixture.Network.ListReads, Is.EqualTo(2));
        Assert.That(fixture.Stocking.ShouldYield(fixture.Game), Is.False);
    }

    private static void AddContents(GameItem root, GameItem child)
    {
        var page = new GameSlotInventory { Owner = root };
        root.Slots.Add(page);
        page.Place(child);
    }

    private sealed class Fixture
    {
        internal readonly FullGame Game = new();
        internal readonly NetworkDouble Network = new();
        internal readonly RuntimeDouble Runtime;
        internal readonly ShopAssistStocking Stocking;
        internal ShopAssistPlacementPolicy Policy = new(true, true, false);

        private readonly IoPortTransferFixture? _native;

        internal Fixture(IoPortTransferFixture? native = null)
        {
            _native = native;
            PatchProcessor.MethodBody = ShopAssistIlFixture.Calls;
            Settings.Current = new Options();
            var scope = native?.Grid ?? new GameGridInventory();
            Game.Entry = EmporiumEntry.Instance = new EmporiumEntry(scope, new GameGridInventory { Visible = true });
            Game.Store = PlayerStore.Instance = new PlayerStore();
            Game.Client = new StoreClient();
            Game.Store.currentClientInstance = new StoreClientInstance(Game.Client);
            SupplyContainers.SetOwner(Game.Store);
            Runtime = new RuntimeDouble(scope, Network);
            if (native != null)
            {
                Network.Owner = native.DriveCell!.parentInventory.GetParentItem();
                var terminal = native.AddTerminal();
                var access = new ExternalAccessScope(item => CellPages.CellOfStored(item, out _), _ => true,
                    native.Storage.Compact, () => 0, () => true, _ => { });
                Network.Facade = new NetworkStorageFacade(native.Storage, terminal, access, new ApiThread(), _ => { }, () => { }, () => true);
            }
            Counter.SlotSearch = item => new SlotMarker(Counter, item, capacity: item.unitCount);
            Stocking = new ShopAssistStocking(new ShopAssistTargets(), Runtime, new RecordingIntegrationLog(), () => Policy);
        }

        internal GameGridInventory Counter => Game.Entry.backInvinvElement;

        internal GameItem Root(string identifier, long price, int units = 1, int id = 501)
        {
            var root = new GameItemElement(identifier) { NegotiatedValue = price, unitCount = units };
            root.RemovalProbe = () => ReferenceEquals(root.parentInventory, Counter) || Runtime.Access.IsOpen;
            if (_native == null)
            {
                var cell = new GameItem("test_cell");
                var bay = new GameSlotInventory { Owner = Network.Owner };
                Network.Owner.Slots.Add(bay);
                bay.Place(cell);
                new GameGridInventory { Owner = cell }.Place(root);
            }
            else _native.AddRoot(_native.DriveCell!, id, root);
            Network.Roots.Add(root);
            return root;
        }

        internal int FinishPreparation(bool auto = false, bool budgetRun = false)
        {
            for (var frames = 0; frames < 100; frames++)
                if (Stocking.Prepare(Game, auto, budgetRun)) return frames;
            throw new InvalidOperationException("incremental preparation did not finish");
        }

        internal GameItem? Try(out int moved)
        {
            Stocking.TryDigital(Game, out var root, out moved, out _);
            return root;
        }
    }

    private sealed class NetworkDouble : IGrid, IGridNode, IStorageService, IStorage, IDirectWholeRootExtraction, IGridControllerIdentity
    {
        internal readonly List<GameItem> Roots = new();
        internal Func<GameItem, DirectRootOutcome>? Move;
        internal Action<GameItem>? BeforeMove;
        internal int Applied;
        internal int ListReads;
        internal bool RefuseDetached;
        internal IStorage? Facade;
        internal bool Readable = true;
        public bool IsOnline => true;
        public IGrid Grid => this;
        public GameItem Owner { get; set; } = new("test_drive");
        public GameItem Controller { get; } = new("test_controller");
        public IStorageService GetStorageService() => this;
        public IEnergyService GetEnergyService() => throw new NotSupportedException();
        public IStorage GetInventory() => Facade ?? this;
        public KeyCounter? GetCachedInventory() => throw new NotSupportedException();

        public StorageStatus GetStoredRoots(ICollection<GameItem> output)
        {
            ListReads++;
            if (!Readable) return StorageStatus.Unavailable;
            foreach (var root in Roots)
                if (root.parentInventory != null) output.Add(root);
            return StorageStatus.Done;
        }

        public DirectRootOutcome ExtractWholeRoot(GameItem root, int units, GameGridInventory destination, SlotMarker slot,
            Actionable mode, IActionSource source, Func<bool, bool> stillAuthorized, Func<GameItem, bool> canMerge,
            Func<GameItem, bool> acceptPlaced, bool budgeted, Func<bool> sameContents, out Func<bool>? restored)
        {
            Assert.That(mode, Is.EqualTo(Actionable.Modulate));
            var page = root.parentInventory;
            var shape = root.modifiedShape;
            restored = () => ReferenceEquals(root.parentInventory, page) && root.modifiedShape == shape && root.unitCount == units && sameContents();
            if (!stillAuthorized(false)) return DirectRootOutcome.Refused;
            Applied++;
            if (RefuseDetached)
            {
                page.Expel(root);
                Assert.That(stillAuthorized(true), Is.True);
                page.Place(root);
                return DirectRootOutcome.Refused;
            }
            BeforeMove?.Invoke(root);
            var outcome = Move?.Invoke(root) ?? DirectRootOutcome.Moved;
            if (outcome == DirectRootOutcome.Moved)
            {
                destination.Place(root);
                Roots.RemoveAll(item => ReferenceEquals(item, root));
            }
            return outcome;
        }

        public bool IsPreferredStorageFor(ItemKey what, IActionSource source) => throw new NotSupportedException();
        public StorageResult Insert(GameItem root, int units, Actionable mode, IActionSource source) => throw new NotSupportedException();
        public StorageResult Extract(ItemKey what, long amount, GameGridInventory destination, Actionable mode, IActionSource source) => throw new NotSupportedException();
        public StorageResult ExtractRoot(GameItem root, int units, GameGridInventory destination, Actionable mode, IActionSource source) => throw new NotSupportedException();
        public StorageStatus GetAvailableStacks(KeyCounter output) => throw new NotSupportedException();
        public string GetDescription() => "synthetic shop stock";
    }

    private sealed class RuntimeDouble : IDigitalStorageRuntime, IGridHelper
    {
        private readonly GraphNodeStorage _scope;
        private readonly NetworkDouble _network;

        internal RuntimeDouble(GraphNodeStorage scope, NetworkDouble network) => (_scope, _network) = (scope, network);
        internal ExternalAccessDouble Access { get; } = new();
        public IGridHelper Grids => this;
        public IExternalAccess ExternalAccess => Access;
        public ISlotMetricsProvider SlotMetrics => throw new NotSupportedException();
        public IReadOnlyList<IGrid> FindOnlineGrids(GraphNodeStorage scope) => ReferenceEquals(scope, _scope) ? new[] { _network } : Array.Empty<IGrid>();
        public bool TryGetNode(GameItem item, out IGridNode? node)
        {
            node = ReferenceEquals(item, _network.Owner) ? _network : null;
            return node != null;
        }
        public bool TryGetNodeOfStored(GameItem storedRoot, out IGridNode? node)
        {
            Assert.That(Access.IsOpen, Is.False);
            node = _network.Roots.Contains(storedRoot) ? _network : null;
            return node != null;
        }
    }

    private sealed class ExternalAccessDouble : IExternalAccess, IDisposable
    {
        internal int Opened;
        internal int Closed;
        public bool IsOpen => Opened != Closed;
        public bool IsBatching => false;
        public IDisposable Open(IActionSource source)
        {
            Opened++;
            return this;
        }
        public IDisposable Batch(IActionSource source) => throw new NotSupportedException();
        public void Dispose() => Closed++;
    }

    private sealed class OptionsRecorder : IIntegrationConfig
    {
        internal readonly Dictionary<string, bool> Defaults = new();
        public IIntegrationOption<bool> DefineBool(string key, bool defaultValue, string labelKey, string tooltipKey)
        {
            Defaults.Add(key, defaultValue);
            return new Flag(defaultValue);
        }
        public IIntegrationOption<int> DefineInt(string key, int defaultValue, int min, int max, string labelKey, string tooltipKey) =>
            throw new NotSupportedException();
    }

    private sealed class Flag : IIntegrationOption<bool>
    {
        internal Flag(bool value) => Value = value;
        public bool Value { get; }
    }

    internal sealed class Registration : IIntegrationRegistration
    {
        internal int Patches;
        internal string? Failure;
        internal Func<string?>? Verification;
        internal RecordingIntegrationLog Log { get; } = new();
        public string DetectedModVersion => "1.4.9";
        public IDigitalStorageRuntime Runtime => throw new NotSupportedException();
        IIntegrationLog IIntegrationRegistration.Log => Log;
        public void Patch(MethodBase? target, MethodInfo? prefix = null, MethodInfo? postfix = null, MethodInfo? transpiler = null,
            MethodInfo? finalizer = null) => Patches++;
        public void Verify(Func<string?> check) => Verification = check;
        public void Fail(string reason) => Failure = reason;
    }
}
