using ProbablyStolen.DigitalStorage.Api.Networking.Energy;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using NUnit.Framework;
using ProbablyStolen.DigitalStorage.Api;
using ProbablyStolen.DigitalStorage.Api.Config;
using ProbablyStolen.DigitalStorage.Api.Integration;
using ProbablyStolen.DigitalStorage.Api.Networking;
using ProbablyStolen.DigitalStorage.Api.Networking.Security;
using ProbablyStolen.DigitalStorage.Api.Networking.Storage;
using ProbablyStolen.DigitalStorage.Api.Stacks;
using ProbablyStolen.DigitalStorage.Api.Storage;
using ProbablyStolen.DigitalStorage.Compat.DsStocking;
using ProbablyStolen.DigitalStorage.Platform.Integration;

namespace ProbablyStolen.DigitalStorage.IntegrationTests;

/// <summary>Exercises DS Stocking Helper runs through the bridge with an in-memory storage network.</summary>
[TestFixture]
public sealed class DsStockingBridgeTests
{
    private FakeNetwork _network = null!;
    private FakeRuntime _runtime = null!;
    private GameGridInventory _page = null!;
    private GameGridInventory _counter = null!;
    private GameItem _drive = null!;
    private GameGridInventory _store = null!;

    private RecordingIntegrationLog _log = null!;

    [SetUp]
    public void SetUp()
    {
        GraphUtils.NativeTransfers.Clear();
        GraphUtils.NativeRemaining = 0;
        global::DsStocking.KeepRules.HasWhitelist = false;
        _log = new RecordingIntegrationLog();
        _drive = new GameItem("digital_storage.storage_drive");
        var cell = new GameItem("digital_storage.cell_1k");
        new GameGridInventory { Owner = _drive }.Place(cell);
        _page = new GameGridInventory { Owner = cell };
        _counter = new GameGridInventory();
        _store = new GameGridInventory();
        _network = new FakeNetwork(_drive);
        _runtime = new FakeRuntime(_network);
        DsStockingPatches.OfferStacks = () => true;
        DsStockingBridge.Attach(_runtime, _log);
        EmporiumEntry.Instance = new EmporiumEntry(_store);
        Assert.That(DsStockingPatches.Resolve(DsStockingTargets.SourcesMethods()), Is.Null);
    }

    [TearDown]
    public void TearDown()
    {
        DsStockingBridge.Attach(null);
        EmporiumEntry.Instance = null;
        PatchProcessor.MethodBody = null;
    }

    private GameItem Stored(string id, int units)
    {
        var item = new GameItem(id) { unitCount = units };
        _page.Place(item);
        _network.Stored.Add(item);
        return item;
    }

    private long Units => _network.Stored.Sum(item => item.unitCount) + _counter.childItems.Sum(item => item.unitCount);

    private void BeginRunWithOffer()
    {
        DsStockingPatches.RunPrefix();
        DsStockingPatches.AddNetworkGoods(new List<global::DsStocking.Found>());
    }

    [TestCase("0.4.9", true)]
    [TestCase("0.4.10", false)]
    [TestCase("0.6.4", true)]
    [TestCase("1.0.0", true)]
    [TestCase("2.0.0", true)]
    [TestCase("0.6.4-preview", true)]
    [TestCase("", true)]
    public void AnyVersion_UsesTheMemberProbeAndWarnsOnlyWhenUnverified(string version, bool warn)
    {
        var plugin = new DsStockingPlugin();
        var registration = new IntegrationRegistration(version, _runtime, plugin.PluginUid, _log);
        PatchProcessor.MethodBody = _ => Array.Empty<KeyValuePair<OpCode, object>>();

        Assert.That(((IIntegrationVersionPolicy)plugin).SupportsVersion(version), Is.True);
        plugin.Register(registration);

        Assert.That(_log.Lines.Any(line => line.StartsWith("ds_stocking_version_unverified ", StringComparison.Ordinal)), Is.EqualTo(warn));
        Assert.That(registration.Failure, Is.EqualTo("the stocking calls do not match the resolved methods"));
        Assert.That(registration.Patches, Is.Empty);
    }

    [TestCase(true, false, false)]
    [TestCase(true, true, true)]
    [TestCase(false, false, false)]
    [TestCase(true, true, false)]
    public void StockingRegistration_PatchesEachStockingScanAndKeepsTheWaterRefillScanNative(
        bool hasBarterTransfer, bool refillsWater, bool hasRefillScan)
    {
        var stocker = DsStockingTargets.StockerMethods();
        var notify = DsStockingTargets.RunAndNotify(stocker)!;
        var run = DsStockingTargets.Run(stocker)!;
        var putUp = DsStockingTargets.PutUp(stocker)!;
        var sendBack = DsStockingTargets.SendBack(stocker)!;
        var putBack = DsStockingTargets.PutBack(stocker)!;
        Assert.That(DsStockingTargets.TryRunBarter(stocker, out var barter), Is.True);
        var reserves = DsStockingTargets.ApplyReserves(stocker, typeof(global::DsStocking.Stocker.Candidate))!;
        var scan = DsStockingPatches.FoundScan!;
        var transfer = AccessTools.Method(typeof(GraphUtils), nameof(GraphUtils.TryAcceptAll));
        var water = AccessTools.Method(typeof(global::DsStocking.WaterChain), nameof(global::DsStocking.WaterChain.TryPrepare));
        var runCalls = new List<MethodInfo> { barter!, water, scan, reserves, putUp };
        if (refillsWater) runCalls.Add(water);
        if (hasRefillScan) runCalls.Add(scan);
        var instructions = new Dictionary<MethodBase, MethodInfo[]>
        {
            [notify] = new[] { run },
            [run] = runCalls.ToArray(),
            [putUp] = new[] { transfer, sendBack },
            [sendBack] = new[] { transfer, putBack },
            [barter!] = hasBarterTransfer ? new[] { scan, transfer } : new[] { scan }
        };
        PatchProcessor.MethodBody = method => instructions[method].Select(call => new KeyValuePair<OpCode, object>(OpCodes.Call, call));
        var plugin = new DsStockingPlugin();
        var registration = new IntegrationRegistration(refillsWater ? "0.7.6" : "0.7.1", _runtime, plugin.PluginUid, _log);

        plugin.Register(registration);

        if (refillsWater && !hasRefillScan)
        {
            Assert.That(registration.Failure, Is.EqualTo("purchase_scan_mismatch"));
            Assert.That(registration.Patches, Is.Empty);
            return;
        }
        if (!hasBarterTransfer)
        {
            Assert.That(registration.Failure, Does.Contain("barter scan or transfer"));
            Assert.That(registration.Patches, Is.Empty);
            return;
        }

        Assert.That(registration.Failure, Is.Null);
        Assert.That(registration.Patches.Single(patch => Equals(patch.Target, barter)).Transpiler,
            Is.EqualTo(DsStockingPatches.AddNetworkGoodsToScanMethod));
        Assert.That(registration.Patches.Single(patch => Equals(patch.Target, reserves)).Transpiler,
            Is.EqualTo(DsStockingPatches.RespectWholeStacksInReservesMethod));
        var waterPatch = registration.Patches.SingleOrDefault(patch => Equals(patch.Target, water));
        if (refillsWater)
        {
            Assert.That(waterPatch?.Prefix, Is.EqualTo(DsStockingPatches.WaterPreparationPrefixMethod));
            Assert.That(waterPatch?.Finalizer, Is.EqualTo(DsStockingPatches.WaterPreparationFinalizerMethod));
        }
        else Assert.That(waterPatch, Is.Null);
        Assert.That(registration.Checks.Select(verify => verify()), Has.Some.Contains("barter"));

        var barterCode = DsStockingPatches.AddNetworkGoodsToScan(new[]
        {
            new CodeInstruction(OpCodes.Call, scan), new CodeInstruction(OpCodes.Call, transfer)
        }, barter!).ToArray();
        var reserveCode = DsStockingPatches.RespectWholeStacksInReserves(ReserveInstructions(), reserves).ToArray();
        var putUpCode = DsStockingPatches.RedirectTransfers(new[] { new CodeInstruction(OpCodes.Call, transfer) }, putUp).ToArray();
        var runCode = DsStockingPatches.AddNetworkGoodsToScan(runCalls.Select(method => new CodeInstruction(OpCodes.Call, method)), run)
            .ToArray();
        DsStockingPatches.RedirectTransfers(new[] { new CodeInstruction(OpCodes.Call, transfer) }, sendBack).ToArray();

        var primary = runCalls.IndexOf(scan);
        Assert.That(runCode[primary + 1].opcode, Is.EqualTo(OpCodes.Dup));
        Assert.That(runCode[primary + 2].operand, Is.EqualTo(AccessTools.Method(typeof(DsStockingPatches), nameof(DsStockingPatches.AddNetworkGoods))));
        Assert.That(runCode.Where(instruction => instruction.opcode == OpCodes.Call)
            .Select(instruction => instruction.operand).Where(operand => !Equals(operand, runCode[primary + 2].operand)),
            Is.EqualTo(runCalls));
        Assert.That(((MethodInfo)barterCode[2].operand!).Name, Is.EqualTo(nameof(DsStockingPatches.AddBarterNetworkGoods)));
        Assert.That(((MethodInfo)barterCode[3].operand!).Name, Is.EqualTo(nameof(DsStockingBridge.TryAcceptBarter)));
        Assert.That(reserveCode[3].opcode, Is.EqualTo(OpCodes.Ldloc_0));
        Assert.That(((MethodInfo)reserveCode[4].operand!).Name, Is.EqualTo(nameof(DsStockingPatches.ReserveAllowance)));
        Assert.That(putUpCode[0].opcode, Is.EqualTo(OpCodes.Ldarg_0));
        Assert.That(putUpCode[1].operand, Is.EqualTo(DsStockingTargets.MaxSellUnits()));
        Assert.That(((MethodInfo)putUpCode[2].operand!).Name, Is.EqualTo(nameof(DsStockingBridge.TryAcceptPurchase)));
        Assert.That(registration.Checks.Select(verify => verify()), Is.All.Null);
    }

    [Test]
    public void ReserveRewrite_RejectsAUnitCapWhoseResultDoesNotReachTheAllocation()
    {
        var reserves = DsStockingTargets.ApplyReserves(DsStockingTargets.StockerMethods(), typeof(global::DsStocking.Stocker.Candidate))!;
        Assert.That(DsStockingPatches.Resolve(DsStockingTargets.SourcesMethods(), maxSellUnits: DsStockingTargets.MaxSellUnits()), Is.Null);
        var instructions = ReserveInstructions();
        instructions[^1].operand = DsStockingTargets.CandidateUnits();

        var rewritten = DsStockingPatches.RespectWholeStacksInReserves(instructions, reserves).ToArray();

        Assert.That(rewritten[3].opcode, Is.EqualTo(OpCodes.Call));
        Assert.That(DsStockingPatches.RewrittenIn(reserves).Calls, Is.Zero);
    }

    private static CodeInstruction[] ReserveInstructions() => new CodeInstruction[]
    {
        new(OpCodes.Ldloc_0), new(OpCodes.Ldfld, DsStockingTargets.CandidateUnits()), new(OpCodes.Ldloc_1),
        new(OpCodes.Call, ((Func<int, int, int>)Math.Min).Method), new(OpCodes.Stloc_2),
        new(OpCodes.Ldloc_1), new(OpCodes.Ldloc_2), new(OpCodes.Sub), new(OpCodes.Stloc_1),
        new(OpCodes.Ldloc_0), new(OpCodes.Ldfld, DsStockingTargets.CandidateUnits()), new(OpCodes.Ldloc_2),
        new(OpCodes.Sub), new(OpCodes.Stloc_3), new(OpCodes.Ldloc_0), new(OpCodes.Ldloc_2),
        new(OpCodes.Stfld, DsStockingTargets.MaxSellUnits())
    };

    [Test]
    public void MerchantWaterCandidateScan_UsesInitialDigitalScanAndLeavesRefillCandidatesNative()
    {
        var stocker = DsStockingTargets.StockerMethods();
        var notify = DsStockingTargets.RunAndNotify(stocker)!;
        var run = DsStockingTargets.Run(stocker)!;
        var putUp = DsStockingTargets.PutUp(stocker)!;
        var sendBack = DsStockingTargets.SendBack(stocker)!;
        var putBack = DsStockingTargets.PutBack(stocker)!;
        Assert.That(DsStockingTargets.TryRunBarter(stocker, out var barter), Is.True);
        Assert.That(barter, Is.Not.Null);
        var reserves = DsStockingTargets.ApplyReserves(stocker, typeof(global::DsStocking.Stocker.Candidate))!;
        var collect = DsStockingTargets.Collect(DsStockingTargets.SourcesMethods(), typeof(global::DsStocking.Found))!;
        var water = AccessTools.Method(typeof(global::DsStocking.WaterChain), nameof(global::DsStocking.WaterChain.TryPrepare))!;
        var merchantWater = DsStockingTargets.MerchantWaterCandidates(stocker, typeof(global::DsStocking.Stocker.Candidate))!;
        var runCalls = new[] { barter!, collect, putUp, water, merchantWater, reserves };
        var instructions = new Dictionary<MethodBase, MethodInfo[]>
        {
            [notify] = new[] { run },
            [run] = runCalls,
            [putUp] = new[] { sendBack },
            [sendBack] = new[] { putBack },
            [putBack] = Array.Empty<MethodInfo>(),
            [barter!] = new[] { collect, DsStockingTargets.CalledMethod(OpCodes.Call, AccessTools.Method(typeof(GraphUtils), nameof(GraphUtils.TryAcceptAll)))! },
            [reserves] = Array.Empty<MethodInfo>(),
            [merchantWater] = new[] { collect }
        };
        PatchProcessor.MethodBody = method => instructions[method]
            .Select(call => new KeyValuePair<OpCode, object>(OpCodes.Call, call));
        var registration = new IntegrationRegistration("0.8.0", _runtime, "digital_storage:ds_stocking", _log);

        new DsStockingPlugin().Register(registration);

        Assert.That(registration.Failure, Is.Null);
        var runPatch = registration.Patches.Single(patch => Equals(patch.Target, run));
        Assert.That(runPatch.Transpiler, Is.EqualTo(DsStockingPatches.AddNetworkGoodsToScanMethod));
        Assert.That(registration.Patches.Any(patch => Equals(patch.Target, merchantWater)), Is.False,
            "The helper builds candidates only for bottles produced by water preparation.");
        Assert.That(registration.Patches.Single(patch => Equals(patch.Target, water)).Prefix,
            Is.EqualTo(DsStockingPatches.WaterPreparationPrefixMethod));

        var runInstructions = runCalls.Select(call => new CodeInstruction(OpCodes.Call, call));
        var code = DsStockingPatches.AddNetworkGoodsToScan(runInstructions, run).ToArray();
        var scanIndex = Array.FindIndex(code, instruction => instruction.Calls(collect));

        Assert.That(DsStockingPatches.RewrittenIn(run).Scans, Is.EqualTo(1));
        Assert.That(code[scanIndex + 2].operand, Is.EqualTo(AccessTools.Method(typeof(DsStockingPatches), nameof(DsStockingPatches.AddNetworkGoods))));
        Assert.That(DsStockingPatches.RewrittenIn(merchantWater).Scans, Is.Zero);
    }

    [Test]
    public void PurchaseRewrite_LeavesAnUnrecognizedOrChangedScanUnpatched()
    {
        var stocker = DsStockingTargets.StockerMethods();
        var run = DsStockingTargets.Run(stocker)!;
        var putUp = DsStockingTargets.PutUp(stocker)!;
        Assert.That(DsStockingPatches.Resolve(DsStockingTargets.SourcesMethods(), purchase: putUp), Is.Null);
        var scan = DsStockingPatches.FoundScan!;
        var water = AccessTools.Method(typeof(global::DsStocking.WaterChain), nameof(global::DsStocking.WaterChain.TryPrepare));
        Assert.That(DsStockingPatches.ResolvePurchaseScan(new[] { scan, putUp, water, scan }
            .Select(call => new KeyValuePair<OpCode, object>(OpCodes.Call, call))), Is.True);

        foreach (var calls in new[] { new[] { scan, scan, putUp }, new[] { scan, putUp, scan }, new[] { putUp, water, scan } })
        {
            var code = calls.Select(method => new CodeInstruction(OpCodes.Call, method)).ToArray();
            Assert.That(DsStockingPatches.AddNetworkGoodsToScan(code, run), Is.EqualTo(code));
            Assert.That(DsStockingPatches.RewrittenIn(run).Scans, Is.Zero);
        }
    }

    [Test]
    public void Barter_OffersOnlySingleRootsAndUsesWholeRootExtraction()
    {
        var single = Stored("item.apple", 1);
        var stack = Stored("item.pear", 3);
        var candidates = new List<global::DsStocking.Found> { new() { Item = stack } };
        DsStockingPatches.RunPrefix();

        DsStockingPatches.AddBarterNetworkGoods(candidates);

        Assert.That(candidates.Select(candidate => candidate.Item), Is.EqualTo(new[] { single }));
        Assert.That(DsStockingBridge.TryAcceptBarter(_counter, stack, 1), Is.EqualTo(1));
        Assert.That(DsStockingBridge.TryAcceptBarter(_counter, single, 1), Is.Zero);
        Assert.That(_network.Calls, Is.EqualTo(new[] { "extract item.apple x1" }));
        Assert.That(GraphUtils.NativeTransfers, Is.Empty);
        Assert.That(Units, Is.EqualTo(4));
    }

    [Test]
    public void PurchaseReserve_RejectsAStackThatExceedsTheCandidateAllowance()
    {
        var stack = Stored("item.pear", 3);
        BeginRunWithOffer();

        Assert.That(DsStockingBridge.TryAcceptPurchase(_counter, stack, 1, maxSellUnits: 2), Is.EqualTo(1));
        Assert.That(DsStockingBridge.TryAcceptBarter(_counter, stack, 1), Is.EqualTo(1));
        Assert.That(_network.Calls, Is.Empty);
        Assert.That(stack.parentInventory, Is.SameAs(_page));
        Assert.That(DsStockingBridge.TryAcceptPurchase(_counter, stack, 1, maxSellUnits: 3), Is.Zero);
        Assert.That(_network.Calls, Is.EqualTo(new[] { "extract item.pear x3" }));
        Assert.That(GraphUtils.NativeTransfers, Is.Empty);
    }

    [Test]
    public void PurchaseReserve_LeavesTheQuotaForOrdinaryGoodsWhenANetworkStackCannotMoveWhole()
    {
        var stack = Stored("item.pear", 5);
        var native = new GameItem(stack.identifier) { unitCount = 2 };
        var reservedCandidate = new global::DsStocking.Stocker.Candidate { F = new global::DsStocking.Found { Item = stack } };
        var nativeCandidate = new global::DsStocking.Stocker.Candidate { F = new global::DsStocking.Found { Item = native } };
        Assert.That(DsStockingPatches.Resolve(DsStockingTargets.SourcesMethods(),
            maxSellUnits: DsStockingTargets.MaxSellUnits()), Is.Null);
        BeginRunWithOffer();
        var available = stack.unitCount + native.unitCount - 3;

        var stackQuota = DsStockingPatches.ReserveAllowance(stack.unitCount, available, reservedCandidate);
        var nativeQuota = DsStockingPatches.ReserveAllowance(native.unitCount, available - stackQuota, nativeCandidate);

        Assert.That(stackQuota, Is.Zero);
        Assert.That(nativeQuota, Is.EqualTo(2));
        Assert.That(DsStockingPatches.ReserveAllowance(native.unitCount, 1, nativeCandidate), Is.EqualTo(1));
        Assert.That(_network.Calls, Is.Empty);
    }

    [TestCase(false)]
    [TestCase(true)]
    public void SourceWhitelist_RequiresAnAllowedAncestorForBothTransactionKinds(bool barter)
    {
        global::DsStocking.KeepRules.HasWhitelist = true;
        var allowed = Stored("item.pear", 1);
        _drive.ModifyTag("STOCKING_WHITELIST", tag => tag.Enable());
        var excluded = new GameItem("item.apple");
        var otherDrive = new GameItem("another_drive");
        var otherCell = new GameItem("another_cell");
        new GameSlotInventory { Owner = otherDrive }.Place(otherCell);
        new GameGridInventory { Owner = otherCell }.Place(excluded);
        _network.Stored.Add(excluded);
        var candidates = new List<global::DsStocking.Found> { new() { Item = excluded, Block = "outside whitelist" } };
        DsStockingPatches.RunPrefix();

        if (barter) DsStockingPatches.AddBarterNetworkGoods(candidates);
        else DsStockingPatches.AddNetworkGoods(candidates);

        Assert.That(candidates.Select(candidate => candidate.Item), Is.EqualTo(new[] { allowed }));
        Assert.That(RunsMachineCheck(excluded), Is.True);
        Assert.That(DsStockingBridge.TryAcceptAll(_counter, excluded, 1), Is.EqualTo(1));
        Assert.That(GraphUtils.NativeTransfers, Is.Empty);
    }

    [TestCase(false)]
    [TestCase(true)]
    public void SlotProhibition_UsesTheExactInventoryAndTakesPrecedenceOverWhitelisting(bool useRow)
    {
        var excluded = Stored("item.pear", 1);
        var originalBay = new GameSlotInventory { Owner = _drive, identifier = "bay_1" };
        originalBay.Place(_page.Owner!);
        var otherBay = new GameGridInventory { Owner = _drive, identifier = "bay_2" };
        var otherCell = new GameItem("another_cell");
        otherBay.Place(otherCell);
        var allowed = new GameItem("item.apple");
        new GameGridInventory { Owner = otherCell }.Place(allowed);
        _network.Stored.Add(allowed);
        var modules = new MachineryPanel { content = new MachineryIntake { content = otherBay } };
        _drive.ModifyTag("MACHINE", tag => tag.Enable());
        var wrapper = new StockingInventories { Inventories = { originalBay, otherBay } };
        _drive.contentWindow = new PixelWindow
        {
            childElement = useRow ? new MachineryPanelRow { Component = originalBay, Modules = modules } : wrapper
        };
        global::DsStocking.KeepRules.HasWhitelist = true;
        _drive.ModifyTag("STOCKING_WHITELIST", tag => tag.Enable());
        _drive.ModifyTag("deny_slot/bay_1", tag => tag.Enable());
        var candidates = new List<global::DsStocking.Found> { new() { Item = excluded } };
        DsStockingPatches.RunPrefix();

        DsStockingPatches.AddNetworkGoods(candidates);

        Assert.That(candidates.Select(candidate => candidate.Item), Is.EqualTo(new[] { allowed }));
        Assert.That(RunsMachineCheck(excluded), Is.True);
        Assert.That(DsStockingBridge.TryAcceptAll(_counter, excluded, 1), Is.EqualTo(1));
        Assert.That(GraphUtils.NativeTransfers, Is.Empty);
    }

    [Test]
    public void OutsideARun_EveryCallStaysNative_AndNoGoodsAreOffered()
    {
        var item = Stored("item.apple", 1);
        GraphUtils.NativeRemaining = 1;

        var remaining = DsStockingBridge.TryAcceptAll(_counter, item, 1);

        Assert.That(remaining, Is.EqualTo(1));
        Assert.That(GraphUtils.NativeTransfers, Has.Count.EqualTo(1));
        Assert.That(_network.Calls, Is.Empty);
        Assert.That(DsStockingBridge.StoredGoods(_store), Is.Empty);
        Assert.That(DsStockingBridge.TryPutBack(item, out _), Is.False);
    }

    [Test]
    public void ARun_OpensExternalAccessOnlyOnceAndAfterItsStockingScan()
    {
        Stored("item.apple", 1);
        var candidates = new List<global::DsStocking.Found>();
        DsStockingBridge.BeginRun();
        Assert.That(DsStockingBridge.IsRunning, Is.True);
        Assert.That(_runtime.Access.IsOpen, Is.False, "Water preparation runs before the stocking scan.");

        DsStockingPatches.AddNetworkGoods(candidates);
        Assert.That(_runtime.Access.IsOpen, Is.True, "DS Stocking Helper's removal checks see stored roots.");
        DsStockingPatches.AddNetworkGoods(candidates);
        DsStockingBridge.EndRun();

        Assert.That(DsStockingBridge.IsRunning, Is.False);
        Assert.That(_runtime.Access.IsOpen, Is.False);
        Assert.That(_runtime.Access.Opened, Is.EqualTo(1));
    }

    [TestCase(false)]
    [TestCase(true)]
    public void WaterPreparation_PausesRemovalAndPreservesTheRunAndItsBatch(bool borrowBatch)
    {
        using var foreignBatch = borrowBatch ? _runtime.Access.Batch(ActionSource.OfMod("other")) : null;
        var item = Stored("item.apple", 1);
        var candidates = new List<global::DsStocking.Found>();
        DsStockingBridge.BeginRun(deferCompaction: true);
        DsStockingPatches.WaterPreparationPrefix(out var beforeScan);
        Assert.That(beforeScan, Is.False);
        DsStockingPatches.WaterPreparationFinalizer(beforeScan, null);
        Assert.That(_runtime.Access.IsOpen, Is.False);

        DsStockingPatches.AddNetworkGoods(candidates);
        Assert.That(_runtime.Access.IsOpen, Is.True);
        Assert.That(_runtime.Access.IsBatching, Is.True);
        DsStockingPatches.WaterPreparationPrefix(out var duringRun);
        Assert.That(duringRun, Is.True);
        Assert.That(_runtime.Access.IsOpen, Is.False);
        Assert.That(_runtime.Access.IsBatching, Is.True);
        Assert.That(DsStockingBridge.WasOfferedThisRun(item), Is.True);

        var upstreamError = new InvalidOperationException();
        Assert.That(DsStockingPatches.WaterPreparationFinalizer(duringRun, upstreamError), Is.SameAs(upstreamError));
        Assert.That(_runtime.Access.IsOpen, Is.True);
        Assert.That(_runtime.Access.Opened, Is.EqualTo(2));
        Assert.That(_runtime.Access.Batches, Is.EqualTo(1));
        DsStockingPatches.RunFinalizer(upstreamError);
        Assert.That(_runtime.Access.IsOpen, Is.False);
        Assert.That(_runtime.Access.IsBatching, Is.EqualTo(borrowBatch));
        Assert.That(DsStockingBridge.WasOfferedThisRun(item), Is.False);
    }

    [Test]
    public void InARun_StoredGoodsAreOffered_WithTheDriveAsTheirHolder()
    {
        var apple = Stored("item.apple", 1);
        var pears = Stored("item.pear", 5);

        DsStockingBridge.BeginRun();
        var goods = DsStockingBridge.StoredGoods(_store);
        DsStockingBridge.EndRun();

        Assert.That(goods.Select(entry => entry.Root), Is.EqualTo(new[] { apple, pears }));
        Assert.That(goods.Select(entry => entry.Holder), Is.All.SameAs(_drive));
        Assert.That(_network.Scopes, Is.EqualTo(new[] { _store }));
    }

    [Test]
    public void WithStacksOff_OnlySingleItemsAreOfferedEvenWhenTheNativeScanFoundAStack()
    {
        var apple = Stored("item.apple", 1);
        var stack = Stored("item.pear", 5);
        var candidates = new List<global::DsStocking.Found> { new() { Item = stack } };
        DsStockingPatches.OfferStacks = () => false;
        DsStockingPatches.RunPrefix();

        DsStockingPatches.AddNetworkGoods(candidates);

        Assert.That(candidates.Select(candidate => candidate.Item), Is.EqualTo(new[] { apple }));
        Assert.That(RunsMachineCheck(stack), Is.True);
        Assert.That(DsStockingBridge.TryAcceptAll(_counter, stack, 1), Is.EqualTo(1));
        Assert.That(_network.Calls, Is.Empty);
        Assert.That(GraphUtils.NativeTransfers, Is.Empty);
    }

    [Test]
    public void NativeMachineRefusal_IsReplacedOnlyForTheExactNetworkRoot_AndTransfersOnce()
    {
        var item = new EqualByIdentifierItem("item.apple");
        _page.Place(item);
        _network.Stored.Add(item);
        var realIngredient = new EqualByIdentifierItem(item.identifier);
        var ordinaryGoods = new EqualByIdentifierItem(item.identifier);
        var ingredient = new global::DsStocking.Found { Item = realIngredient, Block = "ingredient" };
        var blocked = new global::DsStocking.Found { Item = item, Block = "machine slot" };
        var candidates = new List<global::DsStocking.Found> { blocked, ingredient, blocked };
        DsStockingPatches.RunPrefix();

        DsStockingPatches.AddNetworkGoods(candidates);

        Assert.That(candidates, Has.Count.EqualTo(2));
        Assert.That(candidates[1], Is.SameAs(ingredient));
        Assert.That(ingredient.Block, Is.EqualTo("ingredient"));
        var replacement = candidates[0];
        Assert.That(replacement, Is.Not.SameAs(blocked));
        Assert.That(replacement.Item, Is.SameAs(item));
        Assert.That(replacement.Holder, Is.SameAs(_drive));
        Assert.That(replacement.Block, Is.Null);
        Assert.That(RunsMachineCheck(item), Is.False);
        Assert.That(RunsMachineCheck(realIngredient), Is.True);
        Assert.That(DsStockingBridge.TryAcceptAll(_counter, ordinaryGoods, 1), Is.Zero);
        Assert.That(GraphUtils.NativeTransfers.Single().Item, Is.SameAs(ordinaryGoods));
        Assert.That(DsStockingBridge.TryAcceptAll(_counter, item, 1), Is.Zero);
        Assert.That(_network.Calls, Is.EqualTo(new[] { "extract item.apple x1" }));
        Assert.That(GraphUtils.NativeTransfers, Has.Count.EqualTo(1));
        Assert.That(Units, Is.EqualTo(1));
    }

    [Test]
    public void MachineWorkingReason_OnlySkipsExactRootsSuccessfullyOfferedDuringTheRun()
    {
        var apple = new EqualByIdentifierItem("item.apple");
        _page.Place(apple);
        _network.Stored.Add(apple);
        var pear = new GameItem("item.pear");
        var plum = Stored("item.plum", 1);
        var candidates = new AddOnceList { new global::DsStocking.Found { Item = pear } };
        candidates.ExistingCount = candidates.Count;
        DsStockingPatches.RunPrefix();

        DsStockingPatches.AddNetworkGoods(candidates);

        Assert.That(candidates, Has.Count.EqualTo(2));
        Assert.That(((global::DsStocking.Found)candidates[1]!).Item, Is.SameAs(apple));
        Assert.That(RunsMachineCheck(apple), Is.False);
        Assert.That(RunsMachineCheck(new EqualByIdentifierItem(apple.identifier)), Is.True);
        Assert.That(RunsMachineCheck(pear), Is.True, "A candidate supplied by the upstream scan keeps the check.");
        Assert.That(RunsMachineCheck(plum), Is.True, "The candidate list rejected this root.");
    }

    [TestCase(false)]
    [TestCase(true)]
    public void MachineWorkingReason_FinalizerClearsOfferedRootsEvenWhenTheRunThrows(bool throws)
    {
        var item = Stored("item.pear", 1);
        BeginRunWithOffer();
        Assert.That(RunsMachineCheck(item), Is.False);
        var error = throws ? new InvalidOperationException() : null;

        Assert.That(DsStockingPatches.RunFinalizer(error), Is.SameAs(error));

        Assert.That(RunsMachineCheck(item), Is.True);
        DsStockingPatches.RunPrefix();
        Assert.That(RunsMachineCheck(item), Is.True);
    }

    private static bool RunsMachineCheck(GameItem item)
    {
        string? result = "untouched";
        var runOriginal = DsStockingPatches.MachineWorkingReasonPrefix(item, ref result);
        Assert.That(result, Is.EqualTo(runOriginal ? "untouched" : null));
        return runOriginal;
    }

    private sealed class AddOnceList : ArrayList
    {
        internal int ExistingCount { get; set; }

        public override int Add(object? value) => Count <= ExistingCount
            ? base.Add(value) : throw new InvalidOperationException("candidate append failed");
    }

    private sealed class EqualByIdentifierItem : GameItem
    {
        internal EqualByIdentifierItem(string id) : base(id) { }

        public override bool Equals(object? other) => other is EqualByIdentifierItem item && identifier == item.identifier;

        public override int GetHashCode() => StringComparer.Ordinal.GetHashCode(identifier);
    }

    [Test]
    public void AnUnreadableNetwork_OffersNothing_AndIsLogged()
    {
        Stored("item.apple", 1);
        _network.ListStatus = StorageStatus.Unavailable;

        DsStockingBridge.BeginRun();
        var goods = DsStockingBridge.StoredGoods(_store);
        DsStockingBridge.EndRun();

        Assert.That(goods, Is.Empty);
        Assert.That(_log.Lines, Has.Some.Contains("Unavailable"));
    }

    [TestCase("kept")]
    [TestCase("keep_rule_error")]
    public void ProtectedOrUnreadableContainer_DoesNotOfferItsRoots(string containerId)
    {
        var cell = new GameItem(containerId);
        var page = new GameGridInventory { Owner = cell };
        var blocked = new GameItem("item.apple");
        page.Place(blocked);
        _network.Stored.Add(blocked);
        var allowed = Stored("item.pear", 1);
        var candidates = new List<global::DsStocking.Found> { new() { Item = blocked, Block = "machine slot" } };
        DsStockingPatches.RunPrefix();

        DsStockingPatches.AddNetworkGoods(candidates);

        Assert.That(candidates.Select(candidate => candidate.Item), Is.EqualTo(new[] { allowed }));
        Assert.That(RunsMachineCheck(blocked), Is.True);
    }

    [TestCase("PINNED_TAG")]
    [TestCase("LOCKED_TAG")]
    [TestCase("DISPLAY_ONLY_TAG")]
    public void ProtectedRoot_IsNeverOfferedThroughTheNativeCandidate(string tag)
    {
        var item = Stored("item.apple", 1);
        item.ModifyTag(tag, value => value.Enable());
        var candidates = new List<global::DsStocking.Found> { new() { Item = item, Block = "machine slot" } };
        DsStockingPatches.RunPrefix();

        DsStockingPatches.AddNetworkGoods(candidates);

        Assert.That(candidates, Is.Empty);
        Assert.That(RunsMachineCheck(item), Is.True);
        Assert.That(DsStockingBridge.TryAcceptAll(_counter, item, 1), Is.EqualTo(1));
        Assert.That(_network.Calls, Is.Empty);
        Assert.That(GraphUtils.NativeTransfers, Is.Empty);
    }

    [TestCase("window")]
    [TestCase("lock")]
    [TestCase("showcase")]
    [TestCase("backpack")]
    public void ProtectedAncestor_IsNeverOfferedThroughTheNativeCandidate(string protection)
    {
        var container = new GameItem("container");
        var inventory = new GameGridInventory { Owner = container };
        inventory.Place(_drive);
        switch (protection)
        {
            case "window": container.contentWindow = new PixelWindow { isLocked = true }; break;
            case "lock":
                container.ModifyTag("LOCKED_CONTAINER_TAG", value => value.Enable());
                container.ModifyTag("LOCK_STATUS", value => value.Enable());
                break;
            case "showcase": EmporiumEntry.Instance.showcaseElement = inventory; break;
            case "backpack": EmporiumEntry.Instance.selectedBackpack = container; break;
        }

        var item = Stored("item.apple", 1);
        var candidates = new List<global::DsStocking.Found> { new() { Item = item } };
        DsStockingPatches.RunPrefix();

        DsStockingPatches.AddNetworkGoods(candidates);

        Assert.That(candidates, Is.Empty);
        Assert.That(RunsMachineCheck(item), Is.True);
    }

    [Test]
    public void UnreadableStoredRoot_FailsClosedEvenWhenFoundByTheNativeScan()
    {
        var item = Stored("item.apple", 1);
        _network.ListStatus = StorageStatus.Unavailable;
        var candidates = new List<global::DsStocking.Found> { new() { Item = item } };
        DsStockingPatches.RunPrefix();

        DsStockingPatches.AddNetworkGoods(candidates);

        Assert.That(RunsMachineCheck(item), Is.True);
        Assert.That(DsStockingBridge.TryAcceptAll(_counter, item, 1), Is.EqualTo(1));
        Assert.That(_network.Calls, Is.Empty);
        Assert.That(GraphUtils.NativeTransfers, Is.Empty);
    }

    [Test]
    public void ShortCounterAcceptance_LeavesTheWholeStackInStorage()
    {
        var item = Stored("item.pear", 5);
        _network.CounterCapacity = 1;
        BeginRunWithOffer();

        var remaining = DsStockingBridge.TryAcceptAll(_counter, item, 1);

        Assert.That(remaining, Is.EqualTo(1));
        Assert.That(GraphUtils.NativeTransfers, Is.Empty);
        Assert.That(_network.Calls, Is.Empty);
        Assert.That(item.parentInventory, Is.SameAs(_page));
        Assert.That(_counter.childItems, Is.Empty);
        Assert.That(Units, Is.EqualTo(5));
        Assert.That(DsStockingBridge.TryPutBack(item, out _), Is.False);
    }

    [Test]
    public void AnOfferedRootThatLosesItsNetwork_DoesNotMoveNatively()
    {
        var item = Stored("item.pear", 5);
        BeginRunWithOffer();
        _network.Stored.Remove(item);

        var remaining = DsStockingBridge.TryAcceptAll(_counter, item, 1);

        Assert.That(remaining, Is.EqualTo(1));
        Assert.That(GraphUtils.NativeTransfers, Is.Empty);
        Assert.That(item.parentInventory, Is.SameAs(_page));
    }

    [Test]
    public void OneUnitOfAStack_MovesTheWholeRootThroughTheApi()
    {
        var item = Stored("item.pear", 5);
        var before = Units;

        BeginRunWithOffer();
        var remaining = DsStockingBridge.TryAcceptAll(_counter, item, 1);
        DsStockingBridge.EndRun();

        Assert.That(remaining, Is.Zero, "More units moved than asked, so none are missing.");
        Assert.That(_network.Calls, Is.EqualTo(new[] { "extract item.pear x5" }));
        Assert.That(GraphUtils.NativeTransfers, Is.Empty, "A stored root never moves natively.");
        Assert.That(item.parentInventory, Is.SameAs(_counter));
        Assert.That(Units, Is.EqualTo(before));
    }

    [Test]
    public void SendingBackATakenStack_ReturnsTheWholeRootToItsNetwork()
    {
        var item = Stored("item.pear", 5);
        var before = Units;
        BeginRunWithOffer();
        DsStockingBridge.TryAcceptAll(_counter, item, 1);

        var remaining = DsStockingBridge.TryAcceptAll(_counter, item, 5);
        DsStockingBridge.EndRun();

        Assert.That(remaining, Is.Zero);
        Assert.That(_network.Calls.Last(), Is.EqualTo("insert item.pear x5"));
        Assert.That(_network.Stored, Does.Contain(item));
        Assert.That(GraphUtils.NativeTransfers, Is.Empty);
        Assert.That(Units, Is.EqualTo(before));
    }

    [Test]
    public void SendingBackPartOfATakenStack_LeavesItOnTheCounter()
    {
        var item = Stored("item.pear", 5);
        BeginRunWithOffer();
        DsStockingBridge.TryAcceptAll(_counter, item, 1);

        var remaining = DsStockingBridge.TryAcceptAll(_counter, item, 2);
        DsStockingBridge.EndRun();

        Assert.That(remaining, Is.EqualTo(2));
        Assert.That(item.parentInventory, Is.SameAs(_counter));
        Assert.That(_network.Calls, Has.None.StartsWith("insert"));
        Assert.That(GraphUtils.NativeTransfers, Is.Empty);
    }

    [Test]
    public void PuttingBackATakenItem_ReturnsItToItsNetwork_InsteadOfItsOldSlot()
    {
        var item = Stored("item.apple", 1);
        var before = Units;
        BeginRunWithOffer();
        DsStockingBridge.TryAcceptAll(_counter, item, 1);

        var handled = DsStockingBridge.TryPutBack(item, out var returned);
        DsStockingBridge.EndRun();

        Assert.That(handled, Is.True);
        Assert.That(returned, Is.True);
        Assert.That(_network.Stored, Does.Contain(item));
        Assert.That(Units, Is.EqualTo(before));
    }

    [Test]
    public void PuttingBackAnItemNotTakenThisRun_KeepsDsStockingHelpersOwnReturn()
    {
        var loose = new GameItem("item.apple");
        _counter.Place(loose);

        DsStockingBridge.BeginRun();
        var handled = DsStockingBridge.TryPutBack(loose, out _);
        DsStockingBridge.EndRun();

        Assert.That(handled, Is.False);
        Assert.That(_network.Calls, Is.Empty);
    }

    [Test]
    public void ARefusedReturn_LeavesTheItemOnTheCounter_AndIsLogged()
    {
        var item = Stored("item.apple", 1);
        BeginRunWithOffer();
        DsStockingBridge.TryAcceptAll(_counter, item, 1);
        _network.RefuseInsert = true;

        DsStockingBridge.TryPutBack(item, out var returned);
        var remaining = DsStockingBridge.TryAcceptAll(_counter, item, 1);
        DsStockingBridge.EndRun();

        Assert.That(returned, Is.False);
        Assert.That(remaining, Is.EqualTo(1));
        Assert.That(item.parentInventory, Is.SameAs(_counter));
        Assert.That(GraphUtils.NativeTransfers, Is.Empty);
        Assert.That(_log.Lines, Has.Some.Contains("could not return"));
    }

    [Test]
    public void AMergedStackSentBackToASourcePage_NeverMovesNatively()
    {
        var item = Stored("item.pear", 2);
        var merged = new GameItem("item.pear") { unitCount = 5 };
        BeginRunWithOffer();
        DsStockingBridge.TryAcceptAll(_counter, item, 1);
        _counter.Place(merged);

        var remaining = DsStockingBridge.TryAcceptAll(_page, merged, 2);
        DsStockingBridge.EndRun();

        Assert.That(remaining, Is.EqualTo(2));
        Assert.That(GraphUtils.NativeTransfers, Is.Empty);
    }

    [Test]
    public void ItemsOutsideTheNetwork_StayNativeInARun()
    {
        var loose = new GameItem("item.apple") { unitCount = 2 };
        new GameGridInventory().Place(loose);

        DsStockingBridge.BeginRun();
        var remaining = DsStockingBridge.TryAcceptAll(_counter, loose, 1);
        DsStockingBridge.EndRun();

        Assert.That(remaining, Is.Zero);
        Assert.That(GraphUtils.NativeTransfers, Has.Count.EqualTo(1));
        Assert.That(_network.Calls, Is.Empty);
    }

    [Test]
    public void AnOfflineNetwork_MovesNothing()
    {
        var item = Stored("item.apple", 1);
        _network.Offline = true;

        DsStockingBridge.BeginRun();
        var remaining = DsStockingBridge.TryAcceptAll(_counter, item, 1);
        DsStockingBridge.EndRun();

        Assert.That(remaining, Is.EqualTo(1));
        Assert.That(item.parentInventory, Is.SameAs(_page));
        Assert.That(GraphUtils.NativeTransfers, Is.Empty);
    }

    [Test]
    public void AThrowingNetwork_MovesNothing_AndLogs()
    {
        var item = Stored("item.apple", 1);
        _network.Throw = true;

        BeginRunWithOffer();
        var remaining = DsStockingBridge.TryAcceptAll(_counter, item, 1);
        DsStockingBridge.EndRun();

        Assert.That(remaining, Is.EqualTo(1));
        Assert.That(item.parentInventory, Is.SameAs(_page));
        Assert.That(_log.Lines, Has.Some.Contains("failed"));
        Assert.That(_runtime.Access.IsOpen, Is.False);
    }

    [Test]
    public void TakenRoots_DoNotOutliveTheRun()
    {
        var item = Stored("item.apple", 1);
        BeginRunWithOffer();
        DsStockingBridge.TryAcceptAll(_counter, item, 1);
        DsStockingBridge.EndRun();
        GraphUtils.NativeRemaining = 1;

        DsStockingBridge.BeginRun();
        var handled = DsStockingBridge.TryPutBack(item, out _);
        var remaining = DsStockingBridge.TryAcceptAll(_page, item, 1);
        DsStockingBridge.EndRun();

        Assert.That(handled, Is.False, "An item on the counter after its run belongs to the player.");
        Assert.That(remaining, Is.EqualTo(1));
        Assert.That(_network.Calls, Has.None.StartsWith("insert"));
    }

    [Test]
    public void WithoutARuntime_ARunChangesNothing()
    {
        DsStockingBridge.Attach(null);

        DsStockingBridge.BeginRun();

        Assert.That(DsStockingBridge.IsRunning, Is.False);
        Assert.That(DsStockingBridge.StoredGoods(_store), Is.Empty);
    }

    private sealed class FakeNetwork : IStorage, IWholeRootExtraction, IStorageService, IGrid, IGridNode
    {
        internal FakeNetwork(GameItem owner) => Owner = owner;

        internal List<GameItem> Stored { get; } = new();

        internal List<string> Calls { get; } = new();

        internal List<GraphNodeStorage> Scopes { get; } = new();

        internal bool Offline { get; set; }

        internal bool Throw { get; set; }

        internal bool RefuseInsert { get; set; }

        internal int CounterCapacity { get; set; } = int.MaxValue;

        internal StorageStatus ListStatus { get; set; } = StorageStatus.Done;

        public bool IsOnline => !Offline;

        public IGrid Grid => this;

        public GameItem Owner { get; }

        public IStorageService GetStorageService() => this;

        public IEnergyService GetEnergyService() => throw new NotSupportedException();

        public IStorage GetInventory() => this;

        public KeyCounter? GetCachedInventory() => new();

        public bool IsPreferredStorageFor(ItemKey what, IActionSource source) => false;

        public StorageResult Insert(GameItem root, int units, Actionable mode, IActionSource source)
        {
            Assert.That(source.ModId, Is.EqualTo("ds_stocking"));
            if (Offline) return StorageResult.None(StorageStatus.Unavailable);
            if (RefuseInsert || units != root.unitCount) return StorageResult.None(StorageStatus.Rejected);
            Calls.Add($"insert {root.identifier} x{units}");
            Stored.Add(root);
            root.parentInventory?.childItems.Remove(root);
            root.parentInventory = null;
            return new StorageResult(units, StorageStatus.Done);
        }

        public StorageResult Extract(ItemKey what, long amount, GameGridInventory destination, Actionable mode,
            IActionSource source) => throw new NotSupportedException("The bridge only moves chosen roots.");

        public StorageResult ExtractRoot(GameItem root, int units, GameGridInventory destination, Actionable mode,
            IActionSource source) => throw new NotSupportedException("The bridge requires whole-root acceptance.");

        public StorageResult ExtractWholeRoot(GameItem root, GameGridInventory destination, Actionable mode,
            IActionSource source)
        {
            Assert.That(mode, Is.EqualTo(Actionable.Modulate));
            if (Throw) throw new InvalidOperationException("boom");
            if (Offline) return StorageResult.None(StorageStatus.Unavailable);
            if (!Stored.Contains(root)) return StorageResult.None(StorageStatus.NotStored);
            if (CounterCapacity < root.unitCount) return StorageResult.None(StorageStatus.Rejected);
            Calls.Add($"extract {root.identifier} x{root.unitCount}");
            Stored.Remove(root);
            destination.Place(root);
            return new StorageResult(root.unitCount, StorageStatus.Done);
        }

        public StorageStatus GetAvailableStacks(KeyCounter output) => StorageStatus.Done;

        public StorageStatus GetStoredRoots(ICollection<GameItem> output)
        {
            if (ListStatus != StorageStatus.Done) return ListStatus;
            foreach (var root in Stored) output.Add(root);
            return StorageStatus.Done;
        }

        public string GetDescription() => "fake network";
    }

    private sealed class FakeGrids : IGridHelper
    {
        private readonly FakeNetwork _network;

        internal FakeGrids(FakeNetwork network) => _network = network;

        public bool TryGetNode(GameItem item, out IGridNode? node)
        {
            node = null;
            return false;
        }

        public bool TryGetNodeOfStored(GameItem storedRoot, out IGridNode? node)
        {
            node = _network.Stored.Any(root => ReferenceEquals(root, storedRoot)) ? _network : null;
            return node != null;
        }

        public IReadOnlyList<IGrid> FindOnlineGrids(GraphNodeStorage scope)
        {
            _network.Scopes.Add(scope);
            return _network.Offline ? Array.Empty<IGrid>() : new IGrid[] { _network };
        }
    }

    private sealed class FakeAccess : IExternalAccess
    {
        private int _depth;

        internal int Opened { get; private set; }

        public bool IsOpen => _depth > 0;

        public IDisposable Open(IActionSource source)
        {
            Assert.That(source.ModId, Is.EqualTo("ds_stocking"));
            _depth++;
            Opened++;
            return new Closer(() => _depth--);
        }

        internal int Batches { get; private set; }

        public bool IsBatching { get; private set; }

        public IDisposable Batch(IActionSource source)
        {
            Assert.That(IsBatching, Is.False);
            Batches++;
            IsBatching = true;
            return new Closer(() => IsBatching = false);
        }

        private sealed class Closer : IDisposable
        {
            private Action? _close;

            internal Closer(Action close) => _close = close;

            public void Dispose()
            {
                _close?.Invoke();
                _close = null;
            }
        }
    }

    private sealed class FakeRuntime : IDigitalStorageRuntime
    {
        internal FakeRuntime(FakeNetwork network)
        {
            Grids = new FakeGrids(network);
        }

        internal FakeAccess Access { get; } = new();

        public IGridHelper Grids { get; }

        public IExternalAccess ExternalAccess => Access;

    }
}
