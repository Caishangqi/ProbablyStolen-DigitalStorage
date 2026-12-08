using ProbablyStolen.DigitalStorage.Api.Networking.Energy;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection.Emit;
using HarmonyLib;
using NUnit.Framework;
using ProbablyStolen.DigitalStorage.Api;
using ProbablyStolen.DigitalStorage.Api.Client;
using ProbablyStolen.DigitalStorage.Api.Config;
using ProbablyStolen.DigitalStorage.Api.Integration;
using ProbablyStolen.DigitalStorage.Api.Networking;
using ProbablyStolen.DigitalStorage.Api.Networking.Security;
using ProbablyStolen.DigitalStorage.Api.Networking.Storage;
using ProbablyStolen.DigitalStorage.Api.Stacks;
using ProbablyStolen.DigitalStorage.Api.Storage;
using ProbablyStolen.DigitalStorage.Compat.NightRun;
using ProbablyStolen.DigitalStorage.Platform.Integration;
using static ProbablyStolen.DigitalStorage.Compat.NightRun.NightRunReturns;

namespace ProbablyStolen.DigitalStorage.IntegrationTests;

[TestFixture]
internal sealed class NightRunReturnsTests
{
    private readonly GameGridInventory _carried = new();
    private readonly GameItem _drive = new("drive");
    private readonly GameItem _cell = new("cell");
    private readonly GameItem _otherDrive = new("drive");
    private readonly GameItem _otherCell = new("cell") { name = "Other cell" };
    private FakeNetwork _network = null!;
    private FakeNetwork _otherNode = null!;
    private FakeRuntime _runtime = null!;
    private FakeLog _log = null!;
    private NightRunReturns _returns = null!;
    private EmporiumEntry _previousStore = null!;
    private EmporiumEntry _store = null!;
    private GameGridInventory _page = null!;
    private GameGridInventory _otherPage = null!;

    [SetUp]
    public void SetUp()
    {
        new GameSlotInventory() { Owner = _drive }.Place(_cell);
        new GameSlotInventory() { Owner = _otherDrive }.Place(_otherCell);
        _page = MarkedPage(_cell);
        _otherPage = MarkedPage(_otherCell);
        var controller = new GameItem("controller");
        _network = new FakeNetwork(_drive, controller);
        _otherNode = new FakeNetwork(_otherDrive, controller);
        _runtime = new FakeRuntime(new FakeGrids(_network, _otherNode));
        _log = new FakeLog();
        _returns = new NightRunReturns(_runtime, _log);
        _carried.childItems.Clear();
        _previousStore = EmporiumEntry.Instance;
        _store = new EmporiumEntry(_carried);
        EmporiumEntry.Instance = _store;
        NightRunPatches.Returns = _returns;
        GraphUtils.NativeTransfers.Clear();
    }

    [TearDown]
    public void TearDown()
    {
        EmporiumEntry.Instance = _previousStore;
        NightRunPatches.Returns = null;
        NightRunPatches.ForgetNativeOrigin = null;
        NightRunPatches.ProtectFromGroundLoss = null;
        NightRunPatches.SendToStore = null;
        NightRunPatches.NoteName = null;
        NightRunPatches.Lost = null;
    }

    [Test]
    public void ReturnUsesTheWholeRootAndLetsTheOriginalNetworkChooseAnotherCell()
    {
        var root = Taken();
        _network.Transfer = (item, units) =>
        {
            Assert.That(item, Is.SameAs(root));
            _otherPage.Place(item);
            return new StorageResult(units, StorageStatus.Done);
        };
        var forgotten = new List<GameItem>();
        NightRunPatches.ForgetNativeOrigin = forgotten.Add;

        string? where = null;
        var result = false;
        Assert.That(NightRunPatches.TryOriginPrefix(root, ref where, ref result), Is.False);
        Assert.That(result, Is.True);
        Assert.That(where, Is.EqualTo(_otherCell.name));
        Assert.That(forgotten.Single(), Is.SameAs(root));
        Assert.That(root.unitCount, Is.EqualTo(3));
        Assert.That(root.parentInventory, Is.SameAs(_otherPage));
        _carried.Place(root);
        Assert.That(_returns.TryReturn(root, out _), Is.EqualTo(OriginResult.Native));
        Assert.That(_network.InsertCount, Is.EqualTo(1));
    }

    [TestCase("offline")]
    [TestCase("different-controller")]
    [TestCase("different-drive")]
    [TestCase("different-cell")]
    [TestCase("quantity")]
    [TestCase("unknown-network")]
    public void AnUnverifiableOriginAllowsOrdinaryFallbackWithoutInsertion(string condition)
    {
        var root = Taken();
        switch (condition)
        {
            case "offline": _network.IsOnline = false; break;
            case "different-controller": _network.Controller = new GameItem("controller"); break;
            case "different-drive": new GameSlotInventory() { Owner = _otherDrive }.Place(_cell); break;
            case "different-cell":
                var bay = _cell.parentInventory;
                bay.Expel(_cell);
                bay.Place(new GameItem("cell"));
                break;
            case "quantity": root.unitCount--; break;
            case "unknown-network": _runtime.Lookup.LookupFailed = true; break;
        }
        Assert.That(_returns.TryReturn(root, out var where), Is.EqualTo(OriginResult.Fallback));
        Assert.That(where, Is.Null);
        Assert.That(root.parentInventory, Is.SameAs(_carried));
        Assert.That(_network.InsertCount, Is.Zero);
        Assert.That(_returns.IsHeld(root), Is.False);
    }

    [TestCase("temporary-gear")]
    [TestCase("ground")]
    [TestCase("detached")]
    [TestCase("backpack-slot-root")]
    public void CleanupInventoriesKeepTheirOwnReturnWithoutDigitalInsertion(string location)
    {
        var root = Taken();
        switch (location)
        {
            case "temporary-gear": new GameSlotInventory().Place(root); break;
            case "ground": _store.afterhourInventory.Place(root); break;
            case "detached": _carried.Expel(root); break;
            case "backpack-slot-root": _store.afterhourPocketSlotInvBackpack.Place(root); break;
        }
        Assert.That(_returns.TryReturn(root, out _), Is.EqualTo(OriginResult.Fallback));
        Assert.That(_network.InsertCount, Is.Zero);
        ConfigureFallback();
        Assert.That(NightRunPatches.GuardedSendToStore<TestKind>(root, _ => false, true, out _), Is.EqualTo(TestKind.Store));
    }

    [Test]
    public void ATrackedRootInsideTheEquippedBackpackCanReturn()
    {
        var backpack = new GameItem("backpack");
        _store.afterhourPocketSlotInvBackpack.Place(backpack);
        var backpackGrid = ChildGridOf(backpack);
        var inside = Taken();
        backpackGrid.Place(inside);
        _network.Transfer = (root, units) =>
        {
            _otherPage.Place(root);
            return new StorageResult(units, StorageStatus.Done);
        };
        Assert.That(_returns.TryReturn(inside, out _), Is.EqualTo(OriginResult.Done));
        Assert.That(inside.parentInventory, Is.SameAs(_otherPage));
    }

    [Test]
    public void AnEqualRootAndNestedChildHaveNoProvenance()
    {
        var root = Taken();
        var sameId = new SameIdItem(root.identifier);
        _carried.Place(sameId);
        _page.Place(root);
        var nested = ChildGridOf(root);
        var child = new GameItem("child");
        nested.Place(child);
        _returns.Remember(child);
        _carried.Place(child);
        Assert.That(_returns.TryReturn(sameId, out _), Is.EqualTo(OriginResult.Native));
        Assert.That(_returns.TryReturn(child, out _), Is.EqualTo(OriginResult.Native));
        Assert.That(_network.InsertCount, Is.Zero);
    }

    [TestCase(StorageStatus.Rejected)]
    [TestCase(StorageStatus.Unavailable)]
    public void RefusalWithTheOriginalPlacementAllowsNativeFallback(StorageStatus refusal)
    {
        var root = Taken();
        _network.Transfer = (_, _) => StorageResult.None(refusal);
        Assert.That(_returns.TryReturn(root, out _), Is.EqualTo(OriginResult.Fallback));
        Assert.That(_returns.IsHeld(root), Is.False);
        Assert.That(_network.InsertCount, Is.EqualTo(1));
        Assert.That(root.parentInventory, Is.SameAs(_carried));
        ConfigureFallback();
        Assert.That(NightRunPatches.GuardedSendToStore<TestKind>(root, _ => false, false, out var where), Is.EqualTo(TestKind.Store));
        Assert.That(where, Is.EqualTo("ordinary"));
    }

    [TestCase(StorageStatus.Done, 2, false)]
    [TestCase(StorageStatus.Done, 3, false)]
    [TestCase(StorageStatus.Partial, 1, false)]
    [TestCase(StorageStatus.Rejected, 0, true)]
    [TestCase(StorageStatus.Done, 3, true)]
    public void AnInconsistentTransferNeverReportsSuccessOrMovesAgain(StorageStatus status, int units, bool detach)
    {
        var root = Taken();
        _network.Transfer = (item, _) =>
        {
            if (detach) _carried.Expel(item);
            return new StorageResult(units, status);
        };
        ConfigureFallback();
        Assert.That(_returns.TryReturn(root, out var where), Is.EqualTo(OriginResult.Stop));
        Assert.That(where, Is.Null);
        Assert.That(_log.Warnings, Does.Contain("nightrun_return_uncertain"));
        Assert.That(_returns.TryReturn(root, out _), Is.EqualTo(OriginResult.Stop));
        Assert.That(NightRunPatches.GuardedSendToStore<TestKind>(root, _ => false, true, out var suppressed), Is.EqualTo(TestKind.Lost));
        var notes = new List<string>();
        NightRunPatches.NoteName = (NightRunPatches.NoteNameCall<TestKind>)((name, _, _) => notes.Add(name));
        NightRunPatches.GuardedNoteName("uncertain", TestKind.Lost, suppressed);
        NightRunPatches.GuardedNoteName("ordinary", TestKind.Lost, null);
        Assert.That(notes, Is.EqualTo(new[] { "ordinary" }));
        var stopped = Assert.Catch((Action)(() =>
            NightRunPatches.GuardedRestoreSendToStore<TestKind>(root, _ => false, false, out _)));
        var restoreResult = "unexpected";
        Assert.That(NightRunPatches.RestoreFinalizer(stopped, ref restoreResult), Is.Null);
        Assert.That(restoreResult, Is.EqualTo("没放回去"));
        Assert.That(_network.InsertCount, Is.EqualTo(1));
        Assert.That(GraphUtils.NativeTransfers, Is.Empty);
    }

    [TestCase(false)]
    [TestCase(true)]
    public void DoneRequiresExclusiveOwnershipInTheOriginalNetwork(bool duplicateSource)
    {
        var root = Taken();
        if (!duplicateSource) _otherNode.Controller = new GameItem("controller");
        _network.Transfer = (item, units) =>
        {
            _otherPage.Place(item);
            if (duplicateSource) _carried.childItems.Add(item);
            return new StorageResult(units, StorageStatus.Done);
        };
        Assert.That(_returns.TryReturn(root, out var where), Is.EqualTo(OriginResult.Stop));
        Assert.That(where, Is.Null);
        Assert.That(_returns.IsHeld(root), Is.True);
        Assert.That(_returns.TryReturn(root, out _), Is.EqualTo(OriginResult.Stop));
        Assert.That(_network.InsertCount, Is.EqualTo(1));
    }

    [TestCase(false)]
    [TestCase(true)]
    public void ThrowingStorageUsesFallbackOnlyIfTheSourceStillOwnsTheWholeItem(bool changesPlacement)
    {
        var root = Taken();
        _network.Transfer = (item, _) =>
        {
            if (changesPlacement) item.modifiedShape = new GridShape(5, 5);
            throw new InvalidOperationException();
        };
        Assert.That(_returns.TryReturn(root, out var where), Is.EqualTo(changesPlacement ? OriginResult.Stop : OriginResult.Fallback));
        Assert.That(where, Is.Null);
        Assert.That(_returns.IsHeld(root), Is.EqualTo(changesPlacement));
        Assert.That(root.parentInventory, Is.SameAs(_carried));
    }

    [Test]
    public void ForgetAndTripCleanupRemoveProvenance()
    {
        var forgotten = Taken();
        var second = Taken();
        NightRunPatches.ForgetPostfix(forgotten);
        Assert.That(_returns.TryReturn(forgotten, out _), Is.EqualTo(OriginResult.Native));
        NightRunPatches.ClearPostfix();
        Assert.That(_returns.TryReturn(second, out _), Is.EqualTo(OriginResult.Native));
        Assert.That(_network.InsertCount, Is.Zero);
    }

    [Test]
    public void ShelfKeepsDirectRootsAndGroundLossSkipsTheirDescendantsWhenEnabled()
    {
        var root = Taken();
        _page.Place(root);
        var nested = ChildGridOf(root);
        var child = new GameItem("child");
        nested.Place(child);
        var ordinary = new GameItem("ordinary");
        _carried.Place(ordinary);
        var shelf = new List<GameItem> { root, child, ordinary, _cell };
        NightRunPatches.InMainPostfix(shelf);
        Assert.That(shelf, Is.EqualTo(new[] { root, ordinary, _cell }));

        var protect = true;
        NightRunPatches.ProtectFromGroundLoss = () => protect;
        var result = true;
        Assert.That(NightRunPatches.InContainerGridPrefix(root, ref result), Is.False);
        Assert.That(result, Is.False);
        Assert.That(NightRunPatches.InContainerGridPrefix(child, ref result), Is.False);
        Assert.That(NightRunPatches.InContainerGridPrefix(ordinary, ref result), Is.True);
        Assert.That(NightRunPatches.InContainerGridPrefix(_cell, ref result), Is.True);
        protect = false;
        Assert.That(NightRunPatches.InContainerGridPrefix(root, ref result), Is.True);
    }

    [Test]
    public void NativeOriginGuardsBlockRetiredPagesAndNestedDestinationsDespiteMissingOrSameIdOrigins()
    {
        var root = Taken();
        var nested = ChildGridOf(root);
        _page.Place(root);
        var loose = new SameIdItem(root.identifier);
        _carried.Place(loose);
        var result = true;
        Assert.That(NightRunPatches.TryPlaceAtPrefix(loose, nested, ref result), Is.False);
        Assert.That(result, Is.False);
        _page.Owner = null;
        Assert.That(NightRunPatches.GuardedAcceptAll(_page, loose, -1), Is.EqualTo(loose.unitCount));
        Assert.That(NightRunPatches.GuardedAcceptAll(nested, loose, 1), Is.EqualTo(1));
        Assert.That(GraphUtils.NativeTransfers, Is.Empty);
        Assert.That(NightRunPatches.TryPlaceAtPrefix(loose, _carried, ref result), Is.True);
    }

    [Test]
    public void PageRecognitionHandlesCyclesAndFindsAnAncestorThroughAnotherParent()
    {
        var first = new GameGridInventory { overrideLockInsert = true };
        var second = new GameGridInventory();
        first.parents.Add(second);
        second.parents.Add(first);
        Assert.That(CellPageIdentity.IsAtOrUnderPage(first), Is.False);
        second.parents.Add(_page);
        Assert.That(CellPageIdentity.IsAtOrUnderPage(first), Is.True);
    }

    [Test]
    public void TheOriginAndFallbackTranspilersReplaceOnlyTheirCheckedCalls()
    {
        var nativeAccept = NightRunPatches.NativeAcceptAll!;
        var send = NightRunTargets.SendToStoreTarget()!;
        var note = NightRunTargets.NoteNameTarget(send.ReturnType)!;
        var ordinary = new CodeInstruction(System.Reflection.Emit.OpCodes.Nop);
        var originCode = new CodeInstruction(System.Reflection.Emit.OpCodes.Call, nativeAccept);
        var moveCode = new CodeInstruction(System.Reflection.Emit.OpCodes.Call, send);
        var noteCode = new CodeInstruction(System.Reflection.Emit.OpCodes.Call, note);

        var origin = NightRunPatches.GuardOriginAccept(new[] { ordinary, originCode }).ToArray();
        var move = NightRunPatches.GuardMoveFallback(new[] { ordinary, moveCode, noteCode }).ToArray();
        var restore = NightRunPatches.GuardRestoreFallback(new[] { ordinary, moveCode, noteCode }).ToArray();

        Assert.That(origin.Select(code => code.operand), Is.EqualTo(new object?[] { null,
            AccessTools.Method(typeof(NightRunPatches), nameof(NightRunPatches.GuardedAcceptAll)) }));
        Assert.That(move.Skip(1).Select(code => ((System.Reflection.MethodInfo)code.operand!).Name), Is.EqualTo(new[]
        {
            nameof(NightRunPatches.GuardedSendToStore), nameof(NightRunPatches.GuardedNoteName)
        }));
        Assert.That(((System.Reflection.MethodInfo)restore[1].operand!).Name, Is.EqualTo(nameof(NightRunPatches.GuardedRestoreSendToStore)));
        Assert.That(restore[2].operand, Is.EqualTo(note));
        Assert.That(moveCode.operand, Is.EqualTo(send));
        Assert.That(originCode.operand, Is.EqualTo(nativeAccept));
        Assert.Throws<InvalidOperationException>((Action)(() => NightRunPatches.GuardOriginAccept(new[] { originCode, originCode })));
    }

    [Test]
    public void PluginRegistersAllTargetsAndReadsTheCurrentSettingAcrossRuntimeScopes()
    {
        PatchProcessor.OriginalInstructions = global::NightRun.CallSites.Read;
        try
        {
            var plugin = new NightRunPlugin();
            var config = new FakeConfig();
            plugin.RegisterSettings(config);
            var registration = new IntegrationRegistration("0.1.8.1", _runtime, plugin.PluginUid, _log);
            Assert.That(plugin.VerifiedVersions, Is.Empty);
            Assert.That(plugin.CanEnableByDefault(), Is.True);
            plugin.Register(registration);
            Assert.That(registration.Failure, Is.Null);
            Assert.That(registration.Patches, Has.Count.EqualTo(11));
            Assert.That(registration.Patches.Select(patch => patch.Target), Is.Unique);

            plugin.OnRuntimeAvailable(_runtime);
            var root = new GameItem("root");
            _page.Place(root);
            NightRunPatches.RememberPostfix(root);
            var result = true;
            Assert.That(NightRunPatches.InContainerGridPrefix(root, ref result), Is.False);
            config.Value = false;
            Assert.That(NightRunPatches.InContainerGridPrefix(root, ref result), Is.True);
            plugin.OnRuntimeUnavailable();
            Assert.That(NightRunPatches.Returns, Is.Null);
            plugin.OnRuntimeAvailable(_runtime);
            _carried.Place(root);
            Assert.That(NightRunPatches.Returns!.TryReturn(root, out _), Is.EqualTo(OriginResult.Native));
            plugin.OnRuntimeUnavailable();
        }
        finally
        {
            PatchProcessor.OriginalInstructions = null;
        }
    }

    [TestCase("0.1.8.1", false)]
    [TestCase("0.2.2.3", false)]
    [TestCase("9.0.1", true)]
    [TestCase("", true)]
    [TestCase("unparseable", true)]
    public void VersionOnlyAffectsWarningsWhenTargetsMatch(string version, bool warns)
    {
        PatchProcessor.OriginalInstructions = global::NightRun.CallSites.Read;
        try
        {
            var plugin = new NightRunPlugin();
            var registration = new IntegrationRegistration(version, _runtime, plugin.PluginUid, _log);
            Assert.That(((IIntegrationVersionPolicy)plugin).SupportsVersion(version), Is.True);
            plugin.Register(registration);
            Assert.That(registration.Failure, Is.Null);
            Assert.That(registration.Patches, Has.Count.EqualTo(11));
            Assert.That(_log.Warnings.Contains("nightrun_version_unverified"), Is.EqualTo(warns));
        }
        finally
        {
            PatchProcessor.OriginalInstructions = null;
        }
    }

    [TestCase(typeof(global::NightRun.HomeReturn.Kind), 4)]
    [TestCase(typeof(NewKind), 5)]
    public void LostReturnCodeUsesTheNamedField(Type enumType, int expected)
    {
        var lost = NightRunTargets.FindLost(enumType);
        Assert.That(lost, Is.EqualTo(Enum.ToObject(enumType, expected)));
    }

    [TestCase(typeof(MissingKind))]
    [TestCase(typeof(AliasedKind))]
    public void MissingOrAmbiguousLostFieldIsRejected(Type enumType) =>
        Assert.That(NightRunTargets.FindLost(enumType), Is.Null);

    private enum NewKind { Origin, Store, Stay, Crate, Counter, Lost }
    private enum MissingKind { Origin, Store }
    private enum AliasedKind { Origin, Store, Lost = Store }

    [TestCase("0.1.8.1")]
    [TestCase("9.0.1")]
    public void MissingCallFailsBindingAndQueuesNoPartialPatches(string version)
    {
        PatchProcessor.OriginalInstructions = method => method.Name == nameof(global::NightRun.GameBridge.ReturnStrays)
            ? new List<CodeInstruction>() : global::NightRun.CallSites.Read(method);
        try
        {
            var plugin = new NightRunPlugin();
            var registration = new IntegrationRegistration(version, _runtime, plugin.PluginUid, _log);
            Assert.That(plugin.CanEnableByDefault(), Is.True);
            plugin.Register(registration);
            Assert.That(registration.Failure, Is.EqualTo("nightrun_fallback_calls"));
            Assert.That(registration.BindingFailure, Is.True);
            Assert.That(registration.Patches, Is.Empty);
        }
        finally
        {
            PatchProcessor.OriginalInstructions = null;
        }
    }

    [TestCase("<SweepToStore>b__0", "constant")]
    [TestCase("<SweepToStore>b__0", "destination")]
    [TestCase("<SweepToStore>b__0", "overwrite")]
    [TestCase(nameof(global::NightRun.GameBridge.ReturnStrays), "constant")]
    [TestCase(nameof(global::NightRun.GameBridge.ReturnStrays), "destination")]
    [TestCase(nameof(global::NightRun.GameBridge.ReturnStrays), "overwrite")]
    [TestCase(nameof(global::NightRun.StoreShelf.Restore), "bypass")]
    public void InvalidFallbackFlowFailsBindingEvenWhenCallsMatch(string caller, string change)
    {
        PatchProcessor.OriginalInstructions = method =>
        {
            var codes = global::NightRun.CallSites.Read(method);
            if (method.Name != caller) return codes;
            if (change == "bypass")
            {
                var jump = new CodeInstruction(OpCodes.Br_S, codes[^1].labels.Single());
                jump.labels.AddRange(codes[4].labels);
                codes[4].labels.Clear();
                codes.Insert(4, jump);
                return codes;
            }

            var branch = codes.FindIndex(code => code.opcode == OpCodes.Beq_S);
            if (change == "destination") codes[branch].operand = codes[1].operand;
            else if (change == "constant") codes[branch - 1].opcode = OpCodes.Ldc_I4_5;
            else codes.InsertRange(branch - 2, new[] { new CodeInstruction(OpCodes.Ldc_I4_0), new CodeInstruction(OpCodes.Stloc_0) });
            return codes;
        };
        try
        {
            var plugin = new NightRunPlugin();
            var registration = new IntegrationRegistration("9.0.1", _runtime, plugin.PluginUid, _log);
            plugin.Register(registration);
            Assert.That(registration.Failure, Is.EqualTo("nightrun_fallback_calls"));
            Assert.That(registration.BindingFailure, Is.True);
            Assert.That(registration.Patches, Is.Empty);
        }
        finally
        {
            PatchProcessor.OriginalInstructions = null;
        }
    }

    private sealed class FakeConfig : IIntegrationConfig, IIntegrationOption<bool>
    {
        public bool Value { get; set; }

        public IIntegrationOption<bool> DefineBool(string key, bool defaultValue, string labelKey, string tooltipKey)
        {
            Assert.That(key, Is.EqualTo("protect_stored_items_from_ground_loss"));
            Assert.That(labelKey, Is.EqualTo("integration_nightrun_protect_stored_items"));
            Assert.That(tooltipKey, Is.EqualTo("integration_nightrun_protect_stored_items_desc"));
            Assert.That(defaultValue, Is.True);
            Value = defaultValue;
            return this;
        }

        public IIntegrationOption<int> DefineInt(string key, int defaultValue, int min, int max, string labelKey, string tooltipKey) =>
            throw new NotSupportedException();
    }

    private GameItem Taken()
    {
        var root = new SameIdItem("root") { unitCount = 3 };
        _page.Place(root);
        _returns.Remember(root);
        _carried.Place(root);
        return root;
    }

    internal static GameGridInventory MarkedPage(GameItem cell)
    {
        var tabs = new MachineryTabs();
        var page = ProbablyStolen.DigitalStorage.Platform.Storage.CellPages.AddPage(tabs,
            ProbablyStolen.DigitalStorage.Common.Domain.Storage.PageGeometry.Anchor);
        page.Owner = cell;
        return page;
    }

    private static GameGridInventory ChildGridOf(GameItem root)
    {
        var grid = new GameGridInventory { Owner = root };
        grid.parents.Add(root);
        return grid;
    }

    private static void ConfigureFallback()
    {
        NightRunPatches.Lost = TestKind.Lost;
        NightRunPatches.SendToStore = (NightRunPatches.SendToStoreCall<TestKind>)((GameItem _, Func<GameItem, bool> _, bool _, out string? where) =>
        {
            where = "ordinary";
            return TestKind.Store;
        });
    }

    private enum TestKind { Store, Lost }

    private sealed class SameIdItem : GameItem
    {
        internal SameIdItem(string id) : base(id) { }
        public override bool Equals(object? other) => other is SameIdItem item && item.identifier == identifier;
        public override int GetHashCode() => StringComparer.Ordinal.GetHashCode(identifier);
    }

    private sealed class FakeNetwork : IGrid, IGridNode, IGridControllerIdentity, IStorageService, IStorage
    {
        internal FakeNetwork(GameItem drive, GameItem controller)
        {
            Owner = drive;
            Controller = controller;
        }

        internal Func<GameItem, int, StorageResult> Transfer { get; set; } = (_, _) => throw new InvalidOperationException();
        internal int InsertCount { get; private set; }
        public GameItem Owner { get; }
        public GameItem? Controller { get; set; }
        public bool IsOnline { get; set; } = true;
        public IGrid Grid => this;
        public IStorageService GetStorageService() => this;

        public IEnergyService GetEnergyService() => throw new NotSupportedException();
        public IStorage GetInventory() => this;
        public StorageResult Insert(GameItem root, int units, Actionable mode, IActionSource source)
        {
            Assert.That(mode, Is.EqualTo(Actionable.Modulate));
            Assert.That(source.ModId, Is.EqualTo("nightrun"));
            InsertCount++;
            return Transfer(root, units);
        }
        public StorageResult Extract(ItemKey what, long amount, GameGridInventory destination, Actionable mode, IActionSource source) => throw new NotSupportedException();
        public StorageResult ExtractRoot(GameItem root, int units, GameGridInventory destination, Actionable mode, IActionSource source) => throw new NotSupportedException();
        public bool IsPreferredStorageFor(ItemKey what, IActionSource source) => throw new NotSupportedException();
        public KeyCounter? GetCachedInventory() => throw new NotSupportedException();
        public StorageStatus GetAvailableStacks(KeyCounter output) => throw new NotSupportedException();
        public StorageStatus GetStoredRoots(ICollection<GameItem> output) => throw new NotSupportedException();
        public string GetDescription() => throw new NotSupportedException();
    }

    private sealed class FakeGrids : IGridHelper
    {
        private readonly FakeNetwork[] _networks;
        internal FakeGrids(params FakeNetwork[] networks) => _networks = networks;
        internal bool LookupFailed { get; set; }
        public bool TryGetNode(GameItem item, out IGridNode? node)
        {
            if (LookupFailed) throw new InvalidOperationException();
            node = _networks.SingleOrDefault(network => ReferenceEquals(network.Owner, item));
            return node != null;
        }
        public bool TryGetNodeOfStored(GameItem root, out IGridNode? node)
        {
            node = null;
            return CellPageIdentity.IsPage(root.parentInventory) && root.parentInventory.GetParentItem()?.parentInventory?.GetParentItem() is { } drive &&
                TryGetNode(drive, out node);
        }
        public IReadOnlyList<IGrid> FindOnlineGrids(GraphNodeStorage scope) => throw new NotSupportedException();
    }

    private sealed class FakeRuntime : IDigitalStorageRuntime
    {
        internal FakeRuntime(FakeGrids grids) => Lookup = grids;
        internal FakeGrids Lookup { get; }
        public IGridHelper Grids => Lookup;
        public IExternalAccess ExternalAccess => throw new NotSupportedException();
        public ISlotMetricsProvider SlotMetrics => throw new NotSupportedException();
    }

    private sealed class FakeLog : IIntegrationLog
    {
        internal List<string> Warnings { get; } = new();
        public void Info(string eventName, string text) => throw new NotSupportedException();
        public void Warning(string eventName, string text) => Warnings.Add(eventName);
    }
}
