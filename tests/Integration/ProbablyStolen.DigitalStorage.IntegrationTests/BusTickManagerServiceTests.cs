using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using ProbablyStolen.DigitalStorage.Api.Integration;
using ProbablyStolen.DigitalStorage.Api.Stacks;
using ProbablyStolen.DigitalStorage.Client.Machines.Bus;
using ProbablyStolen.DigitalStorage.Client.Terminal.Presentation;
using ProbablyStolen.DigitalStorage.Client.Workbench;
using ProbablyStolen.DigitalStorage.Common.Application.Events;
using ProbablyStolen.DigitalStorage.Common.Contracts.Transfers;
using ProbablyStolen.DigitalStorage.Common.Diagnostics;
using ProbablyStolen.DigitalStorage.Common.Domain.Machines.Bus;
using ProbablyStolen.DigitalStorage.Common.Tests.Bus;
using ProbablyStolen.DigitalStorage.Common.Domain.Machines.Bus.Quantity;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage.Partition;
using ProbablyStolen.DigitalStorage.Platform.Content;
using ProbablyStolen.DigitalStorage.Platform.Diagnostics;
using ProbablyStolen.DigitalStorage.Platform.Events;
using ProbablyStolen.DigitalStorage.Platform.Localization;
using ProbablyStolen.DigitalStorage.Platform.Logistics;
using ProbablyStolen.DigitalStorage.Platform.Network;
using ProbablyStolen.DigitalStorage.Platform.Storage;

namespace ProbablyStolen.DigitalStorage.IntegrationTests;

[TestFixture]
public sealed class BusTickManagerServiceTests
{
    [TestCase(false, 0)]
    [TestCase(false, 1)]
    [TestCase(false, 2)]
    [TestCase(true, 0)]
    [TestCase(true, 1)]
    [TestCase(true, 2)]
    public void SaveCopy_PublishesTheCopyOnlyAfterBothWritesSucceed(bool copyRule, int failedWrite)
    {
        using var fixture = new IoPortTransferFixture();
        var targets = CreateTargets();
        using var buses = Create(fixture, targets);
        var part = Attach(buses, targets, fixture, IOBusDefinition.Import, 50, new GameGridInventory(), null, "apple");
        var quantities = new AdvancedLogisticsConfigStore(buses.MarkAll);
        var original = AdvancedLogisticsConfig.Of(new[] { new AdvancedLogisticsNode("apple", targetCeiling: QuantityLimit.Of(5)) });
        Assert.That(quantities.TryCommit(part.Bus, original), Is.True);
        var read = part.ReadConfig(out var tags);
        var ruleChanges = new AdvancedLogisticsRuleChanges(quantities, buses.Transfers, buses.Transfers);
        var draft = new BusDraft(part.Kind, read.Config, false, () => new[] { (0, 0, 0), (1, 1, 0) }, () => "copy",
            (config, copies) => ruleChanges.SaveCopies(part, tags, config, copies));
        draft.Open(0);
        var writes = new List<string>();
        part.Bus.BeforeTagWrite = key =>
        {
            writes.Add(key);
            if (writes.Count == failedWrite) throw new InvalidOperationException("injected write failure");
        };

        var result = copyRule ? draft.DuplicateRule(0) : draft.Duplicate(0);

        if (failedWrite == 0)
        {
            Assert.That(result.Status, Is.EqualTo(DraftAddStatus.Added));
            var saved = part.ReadConfig().Config;
            Assert.That(saved.TryGet(copyRule ? 0 : 1, out var slot), Is.True);
            Assert.That(slot.ItemRules.Select(rule => rule.RuleId), Does.Contain("copy"));
            Assert.That(quantities.Read(part.Bus), Is.EqualTo(original.CopyRules(new[] { ("apple", "copy") })));
            Assert.That(writes, Is.EqualTo(new[] { AdvancedLogisticsConfigStore.Tag, ImportBusTagFormat.Instance.RecordsTag }));
            return;
        }

        Assert.That(result.Status, Is.EqualTo(DraftAddStatus.NotSaved));
        Assert.That(draft.At(1), Is.Null);
        Assert.That(draft.List!.Rules.Select(rule => rule.RuleId), Is.EqualTo(new[] { "apple" }));
        part.ReadConfig(out var actual);
        Assert.That(actual, Is.EqualTo(tags));
        Assert.That(quantities.Read(part.Bus), Is.EqualTo(original));
        Assert.That(writes, Is.EqualTo(failedWrite == 1 ? new[] { AdvancedLogisticsConfigStore.Tag } :
            new[] { AdvancedLogisticsConfigStore.Tag, ImportBusTagFormat.Instance.RecordsTag, AdvancedLogisticsConfigStore.Tag }));
    }

    [TestCase(false)]
    [TestCase(true)]
    public void ConfirmedTerminalOrOverflowStore_WakesItemsAndRoomOnlyInItsOwnNetwork(bool overflow)
    {
        using var fixture = new IoPortTransferFixture();
        var targets = CreateTargets();
        using var buses = Create(fixture, targets);
        using var hooks = IOBusHooks.Attach(buses);
        var terminal = fixture.AddTerminal();
        var source = new GameGridInventory();
        Attach(buses, targets, fixture, IOBusDefinition.Import, 50, source, terminal, "apple", "pear");
        var roomTarget = SmallItemTarget();
        var room = Attach(buses, targets, fixture, IOBusDefinition.Export, 20, roomTarget, terminal, "crate", "apple");
        var itemTarget = SmallItemTarget();
        var items = Attach(buses, targets, fixture, IOBusDefinition.Export, 30, itemTarget, terminal, "pear");
        var disconnected = Attach(buses, targets, fixture, IOBusDefinition.Export, 40, SmallItemTarget(), null, "apple");
        // Put the unrelated bus on the same floor; the connected component, not the floor, determines what wakes.
        var large = Put(terminal, fixture, "crate", width: 2);
        buses.MarkAll(room.Bus);
        buses.MarkAll(items.Bus);
        buses.MarkAll(disconnected.Bus);
        buses.OnFrame();
        Assert.That(room.Results[0].Wait, Is.EqualTo(BusWait.Room));
        Assert.That(items.Results[0].Wait, Is.EqualTo(BusWait.Items));
        Assert.That(disconnected.Results[0].Wait, Is.EqualTo(BusWait.Items));
        var disconnectedRuns = 0;
        targets.Registry.Resolving = key =>
        {
            if (key.Equals(BusTargetKey.NamedInventory("target-40"))) disconnectedRuns++;
        };

        var notifications = 0;
        fixture.Storage.Stored += (snapshot, grid) =>
        {
            Assert.That(grid, Is.SameAs(snapshot.FindGrid(room.Bus)));
            Assert.That(grid, Is.Not.SameAs(snapshot.FindGrid(disconnected.Bus)));
            notifications++;
        };
        var rejected = new GameItem("apple") { Owned = false };
        Offer(rejected, accepted: false);
        buses.OnFrame();
        Assert.That(notifications, Is.Zero);
        Assert.That(roomTarget.childItems, Is.Empty);
        Assert.That(itemTarget.childItems, Is.Empty);

        var apple = new GameItem("apple") { uniqueId = 100 };
        var pear = new GameItem("pear") { uniqueId = 101 };
        Offer(apple, accepted: true);
        Offer(pear, accepted: true);
        Assert.That(notifications, Is.EqualTo(2));
        Assert.That(fixture.Roots(fixture.DriveCell!), Does.Contain(apple).And.Contain(pear));
        Assert.That(roomTarget.childItems, Is.Empty);
        Assert.That(itemTarget.childItems, Is.Empty);

        buses.OnFrame();

        Assert.That(roomTarget.childItems, Is.EqualTo(new[] { apple }));
        Assert.That(room.Results[0].MovedUnits, Is.EqualTo(1));
        Assert.That(room.Results[0].Wait, Is.EqualTo(BusWait.Room));
        Assert.That(itemTarget.childItems, Is.EqualTo(new[] { pear }));
        Assert.That(items.Results[0].MovedUnits, Is.EqualTo(1));
        Assert.That(fixture.Roots(fixture.DriveCell!), Is.EqualTo(new[] { large }));
        Assert.That(disconnectedRuns, Is.Zero);

        void Offer(GameItem item, bool accepted)
        {
            if (overflow)
                Assert.That(IOBusHooks.AfterNativeOverflow(source, item, ranNative: true, nativeReentry: false, nativeHandled: false),
                    Is.EqualTo(accepted));
            else
            {
                source.Place(item);
                Assert.That(fixture.Store(terminal, item).Status,
                    Is.EqualTo(accepted ? TerminalInsertionStatus.Success : TerminalInsertionStatus.Rejected));
            }
        }
    }

    [TestCase(false)]
    [TestCase(true)]
    public void TagChanges_OnlyRetryTheLinkedImportOnceUsingFinalLegality(bool rolledBack)
    {
        using var fixture = new IoPortTransferFixture();
        var targets = CreateTargets();
        using var buses = Create(fixture, targets);
        using var hooks = NativeItemTagHooks.Attach(fixture.Events, () => SaveManager.IsDecoding);
        var terminal = fixture.AddTerminal();
        var source = new GameGridInventory();
        var part = Attach(buses, targets, fixture, IOBusDefinition.Import, 50, source, terminal, "medicine");
        var export = Attach(buses, targets, fixture, IOBusDefinition.Export, 51, source, terminal, "unrelated_stock");
        var unrelated = Attach(buses, targets, fixture, IOBusDefinition.Import, 52, new GameGridInventory(), terminal, "medicine");
        var slot = BusSlotConfig.New(0).With(target: BusTargetKey.NamedInventory("target-50"), itemRules: new[]
        {
            new PartitionRule("legal", 0, null, null, new[]
            {
                new PartitionCondition(PartitionFieldRegistry.Item, PartitionOperator.Is, PartitionValue.Of("medicine")),
                new PartitionCondition(PartitionFieldRegistry.Legality, PartitionOperator.Is, PartitionValue.Of("none"))
            })
        });
        var format = ImportBusTagFormat.Instance;
        part.Bus.ModifyTag(format.RecordsTag, tag => tag.SetString(format.Encode(BusConfig.Of(new[] { slot }))).Enable());
        var medicine = new GameItem("medicine") { uniqueId = 100, RemovalProbe = () => true, CanonicalIdentity = Identity(true) };
        source.Place(medicine);
        buses.MarkAll(part.Bus);
        buses.MarkAll(export.Bus);
        buses.MarkAll(unrelated.Bus);
        buses.OnFrame();
        Assert.That(part.Results[0].HasStuck, Is.False);
        Assert.That(medicine.parentInventory, Is.SameAs(source));

        var reads = 0;
        var exportReads = 0;
        targets.Registry.Resolving = key =>
        {
            if (key.Equals(slot.Target)) reads++;
            else if (key.Equals(BusTargetKey.NamedInventory("target-51"))) exportReads++;
            else Assert.Fail($"Unexpected target lookup: {key}");
        };
        medicine.CanonicalIdentity = Identity(false);
        NativeItemTagHooks.TagWritten(medicine);
        NativeItemTagHooks.TagWritten(medicine);
        if (rolledBack) medicine.CanonicalIdentity = Identity(true);
        Assert.That(reads + exportReads, Is.Zero);
        Assert.That(medicine.parentInventory, Is.SameAs(source));

        buses.OnFrame();
        Assert.That(part.Results[0].MovedUnits, Is.EqualTo(rolledBack ? 0 : 1));
        Assert.That(fixture.Roots(fixture.DriveCell!), Is.EqualTo(rolledBack ? Array.Empty<GameItem>() : new[] { medicine }));
        Assert.That(source.childItems, Is.EqualTo(rolledBack ? new[] { medicine } : Array.Empty<GameItem>()));
        if (rolledBack)
        {
            Assert.That(reads, Is.EqualTo(1));
            Assert.That(exportReads, Is.Zero);
        }
        var settledReads = reads + exportReads;
        buses.OnFrame();
        Assert.That(reads + exportReads, Is.EqualTo(settledReads));

        static ItemKey Identity(bool contraband) => CanonicalIdentityEncoder.Encode(new CanonicalIdentityInput("medicine",
            Array.Empty<string>(), contraband ? new[]
            {
                new CanonicalIdentityTag("CONTRABAND_ITEM_TAG", enabled: true),
                new CanonicalIdentityTag("CONTRABAND_LEVEL", valueString: "CONTRABAND_LEVEL_HIGH")
            } : Array.Empty<CanonicalIdentityTag>(), Array.Empty<CanonicalIdentityFeature>()));
    }

    [Test]
    public void ImportBus_LeavesItsNetworkMachineAndStoresDisconnectedMachineOnTheSameFloor()
    {
        using var fixture = new IoPortTransferFixture();
        var targets = CreateTargets();
        using var buses = Create(fixture, targets);
        var terminal = fixture.AddTerminal();
        terminal.RemovalProbe = () => true;
        var spare = new GameItem(TerminalItem.ItemId) { uniqueId = 142, RemovalProbe = () => true };
        fixture.Grid.Place(spare);
        var bus = Attach(buses, targets, fixture, IOBusDefinition.Import, 55, fixture.Grid, terminal, TerminalItem.ItemId);

        buses.MarkAll(bus.Bus);
        buses.OnFrame();

        Assert.That(terminal.parentInventory, Is.SameAs(fixture.Grid));
        Assert.That(CellPages.CellOfStored(spare, out _), Is.SameAs(fixture.DriveCell));
        Assert.That(bus.Results[0].MovedUnits, Is.EqualTo(1));
    }

    [Test]
    public void LastNightWindow_ImportWakesRoomAndSendsTheNewSmallerItem()
    {
        using var fixture = new IoPortTransferFixture();
        var targets = CreateTargets();
        using var buses = Create(fixture, targets);
        var terminal = fixture.AddTerminal();
        var source = new GameGridInventory();
        Attach(buses, targets, fixture, IOBusDefinition.Import, 50, source, terminal, "apple");
        var target = SmallItemTarget();
        var export = Attach(buses, targets, fixture, IOBusDefinition.Export, 20, target, terminal, "crate", "apple");
        var large = Put(terminal, fixture, "crate", width: 2);
        using var read = fixture.Storage.BeginTerminalRead(terminal);
        foreach (var _ in read.Load()) { }
        Assert.That(read.TryCommit(), Is.True);
        var apple = new GameItem("apple") { uniqueId = 100, RemovalProbe = () => true };
        source.Place(apple);

        buses.OnNightWindow(1);
        Assert.That(export.Results[0].Wait, Is.EqualTo(BusWait.Room));
        Assert.That(apple.parentInventory, Is.SameAs(source));
        Assert.That(read.TryDrain(out var waiting), Is.True);
        Assert.That(waiting, Is.Empty);

        buses.OnNightWindow(3);

        Assert.That(target.childItems, Is.EqualTo(new[] { apple }));
        Assert.That(fixture.Roots(fixture.DriveCell!), Is.EqualTo(new[] { large }));
        Assert.That(read.TryDrain(out var settled), Is.True);
        Assert.That(settled, Is.Empty, "The import and export of the same root settle before publication.");
    }

    [Test]
    public void DaytimeExport_WakesStuckImportsOnlyInItsOwnNetwork()
    {
        using var fixture = new IoPortTransferFixture();
        var targets = CreateTargets();
        using var buses = Create(fixture, targets);
        var terminal = fixture.AddTerminal();
        var stock = Put(terminal, fixture, "apple");
        var target = SmallItemTarget();
        var export = Attach(buses, targets, fixture, IOBusDefinition.Export, 20, target, terminal, "apple");
        var (linked, linkedRoot) = StuckImport(30, terminal);
        var (disconnected, disconnectedRoot) = StuckImport(40, null);
        buses.OnFrame();
        Assert.That(linked.Results[0].HasStuck, Is.True);
        Assert.That(disconnected.Results[0].HasStuck, Is.True);
        linkedRoot.Owned = disconnectedRoot.Owned = true;
        var disconnectedProbes = 0;
        disconnectedRoot.RemovalProbe = () => { disconnectedProbes++; return true; };

        buses.MarkAll(export.Bus);
        buses.OnFrame();

        Assert.That(target.childItems, Is.EqualTo(new[] { stock }));
        Assert.That(fixture.Roots(fixture.DriveCell!), Is.EqualTo(new[] { linkedRoot }));
        Assert.That(disconnectedProbes, Is.Zero);

        (IOBusPart, GameItem) StuckImport(int id, GameItem? adjacent)
        {
            var source = new GameGridInventory();
            var root = new GameItem("pear") { uniqueId = id + 100, Owned = false, RemovalProbe = () => true };
            source.Place(root);
            var part = Attach(buses, targets, fixture, IOBusDefinition.Import, id, source, adjacent, "pear");
            buses.MarkAll(part.Bus);
            return (part, root);
        }
    }

    [TestCase(false, false)]
    [TestCase(false, true)]
    [TestCase(true, false)]
    public void RobotRepairMetal_SilentConsumptionRefillsTheExistingStack(bool overnight, bool amountCallback)
    {
        using var fixture = new IoPortTransferFixture();
        var sources = fixture.Storage.InventoryPolicies;
        ProbablyIndustrialBusTests.ActivatePlugin(sources);
        var targets = new BusTargetResolver(new ModText(), () => 0, sources);
        using var buses = Create(fixture, targets);
        using var hooks = IOBusHooks.Attach(buses);
        var terminal = fixture.AddTerminal();
        var machine = new ProbablyIndustrialBusTests.FurnaceItem(42, "taotie.probably_industrial.robot_unloader");
        var repairGrid = new GameGridInventory { Owner = machine };
        machine.children.Add(repairGrid);
        targets.RegisterDecodedTree(machine);
        ProbablyIndustrial.FurnaceStacks.RegisterInput(repairGrid);
        var stack = new GameItem("metal_ingot") { unitCount = 5 };
        repairGrid.Place(stack);
        var mergeCalls = 0;
        repairGrid.SlotSearch = item => stack.unitCount < 5
            ? new SlotMarker(repairGrid, item, stack) { SetUnitCount = MergeIntoRepairStack }
            : null;
        void MergeIntoRepairStack(GameItem root, int units)
        {
            mergeCalls++;
            Assert.That(buses.Scope.IsActive(IOBusKind.Export), Is.True);
            Assert.That(IOBusHooks.BeforeSetUnitCount(root).Target, Is.Null);
            SetUnitCount(root, units);
            buses.OnFrame();
        }
        Assert.That(targets.TryCreateKey(repairGrid, IOBusKind.Export, out var repairKey, out _), Is.True);
        var export = Attach(buses, fixture, IOBusDefinition.Export, 20, repairKey, terminal, "metal_ingot");
        var deniedImport = Attach(buses, fixture, IOBusDefinition.Import, 21, repairKey, terminal, "metal_ingot");
        var other = new GameGridInventory();
        var otherAttempts = 0;
        other.SlotSearch = _ => { otherAttempts++; return null; };
        var otherExport = Attach(buses, targets, fixture, IOBusDefinition.Export, 22, other, terminal, "metal_ingot");
        Put(terminal, fixture, "metal_ingot");
        Put(terminal, fixture, "metal_ingot");
        if (overnight) buses.OnNightWindow(1);
        else
        {
            buses.MarkAll(export.Bus);
            buses.MarkAll(deniedImport.Bus);
            buses.MarkAll(otherExport.Bus);
            buses.OnFrame();
        }
        Assert.That(export.Results[0].Wait, Is.EqualTo(BusWait.Room));
        var attemptsBeforeConsumption = otherAttempts;

        SetUnitCount(stack, 4);
        if (amountCallback) repairGrid.onSlotChangeAmountItemFunc?.Invoke(stack, repairGrid, null);
        Assert.That(stack.unitCount, Is.EqualTo(4));
        Assert.That(mergeCalls, Is.Zero);
        if (overnight)
        {
            buses.OnNightWindow(2);
            Assert.That(stack.unitCount, Is.EqualTo(4));
            buses.OnNightWindow(3);
        }
        else buses.OnFrame();

        Assert.That(stack.unitCount, Is.EqualTo(5));
        Assert.That(mergeCalls, Is.EqualTo(1));
        Assert.That(stack.parentInventory, Is.SameAs(repairGrid));
        Assert.That(fixture.Roots(fixture.DriveCell!), Has.Length.EqualTo(1));
        Assert.That(deniedImport.Results, Is.Empty);
        Assert.That(otherAttempts, Is.EqualTo(attemptsBeforeConsumption));
        if (!overnight)
        {
            Assert.That(export.Results[0].MovedUnits, Is.EqualTo(1));
            buses.OnFrame();
            Assert.That(export.Results[0].MovedUnits, Is.EqualTo(1));
            Assert.That(mergeCalls, Is.EqualTo(1));
        }
    }

    [Test]
    public void SetUnitCount_QueuesOnlyTheMatchingDirectionAndDoesNoWorkWhenIdle()
    {
        using var fixture = new IoPortTransferFixture();
        var targets = CreateTargets();
        using var buses = Create(fixture, targets);
        using var hooks = IOBusHooks.Attach(buses);
        var terminal = fixture.AddTerminal();
        var target = new GameGridInventory();
        var stack = new GameItem("ore") { unitCount = 5, Owned = false };
        var importAttempts = 0;
        stack.RemovalProbe = () => { importAttempts++; return false; };
        target.Place(stack);
        Put(terminal, fixture, "apple");
        var import = Attach(buses, targets, fixture, IOBusDefinition.Import, 50, target, terminal, "ore");
        var export = Attach(buses, targets, fixture, IOBusDefinition.Export, 51, target, terminal, "apple");
        var exportAttempts = 0;
        target.SlotSearch = _ => { exportAttempts++; return null; };
        var nativeAmountCallbacks = 0;
        target.onSlotChangeAmountItemFunc += (_, _, _) => nativeAmountCallbacks++;
        buses.MarkAll(import.Bus);
        buses.MarkAll(export.Bus);
        buses.OnFrame();
        Assert.That(import.Results[0].HasStuck, Is.True);

        var exportAttemptsBefore = exportAttempts;
        var importAttemptsBefore = importAttempts;
        var readsBefore = target.ChildItemsReads;
        target.RejectChildItemsReads = true;
        for (var frame = 0; frame < 3; frame++) buses.OnFrame();
        target.RejectChildItemsReads = false;
        Assert.That(target.ChildItemsReads, Is.EqualTo(readsBefore));
        Assert.That(exportAttempts, Is.EqualTo(exportAttemptsBefore));

        stack.Owned = true;
        SetUnitCount(stack, 4);
        Assert.That(exportAttempts, Is.EqualTo(exportAttemptsBefore));
        buses.OnFrame();
        Assert.That(exportAttempts, Is.GreaterThan(exportAttemptsBefore));
        Assert.That(importAttempts, Is.EqualTo(importAttemptsBefore));
        Assert.That(stack.parentInventory, Is.SameAs(target));

        exportAttemptsBefore = exportAttempts;
        SetUnitCount(stack, 5);
        Assert.That(importAttempts, Is.EqualTo(importAttemptsBefore));
        buses.OnFrame();
        Assert.That(exportAttempts, Is.EqualTo(exportAttemptsBefore));
        Assert.That(importAttempts, Is.GreaterThan(importAttemptsBefore));
        Assert.That(stack.parentInventory, Is.SameAs(target));
        Assert.That(nativeAmountCallbacks, Is.Zero);
    }

    [TestCase(false, false)]
    [TestCase(false, true)]
    [TestCase(true, false)]
    [TestCase(true, true)]
    public void SetUnitCount_SupersededGridDoesNotWakeTheReplacement(bool night, bool independentWake)
    {
        using var fixture = new IoPortTransferFixture();
        var targets = CreateTargets();
        using var buses = Create(fixture, targets);
        using var hooks = IOBusHooks.Attach(buses);
        var terminal = fixture.AddTerminal();
        var previous = new GameGridInventory { SlotSearch = _ => null };
        var replacement = SmallItemTarget();
        var stack = new GameItem("apple") { unitCount = 5 };
        previous.Place(stack);
        var export = Attach(buses, targets, fixture, IOBusDefinition.Export, 50, previous, terminal, "apple");
        var key = export.ReadConfig().Config.Slots.Single().Target!.Value;
        var apple = Put(terminal, fixture, "apple");
        buses.MarkAll(export.Bus);
        buses.OnFrame();
        Assert.That(export.Results[0].Wait, Is.EqualTo(BusWait.Room));
        if (night) buses.OnNightWindow(1);

        targets.Registry.Targets[key] = replacement;
        SetUnitCount(stack, 4);
        if (independentWake) buses.MarkAll(export.Bus);
        Assert.That(replacement.childItems, Is.Empty);
        if (night) buses.OnNightWindow(3);
        else buses.OnFrame();

        Assert.That(replacement.childItems, Is.EqualTo(independentWake ? new[] { apple } : Array.Empty<GameItem>()));
        Assert.That(stack.parentInventory, Is.SameAs(previous));
        if (!independentWake)
        {
            Assert.That(fixture.Roots(fixture.DriveCell!), Does.Contain(apple));
            var replacementStack = new GameItem("apple") { unitCount = 5 };
            replacement.Place(replacementStack);
            SetUnitCount(replacementStack, 4);
            if (night) buses.OnNightWindow(3);
            else buses.OnFrame();
            Assert.That(replacement.childItems, Does.Contain(apple));
        }
    }

    [TestCase(false)]
    [TestCase(true)]
    public void FirstNightWindow_CoversEarlierCountDecreaseButPreservesAnIndependentWake(bool independentWake)
    {
        using var fixture = new IoPortTransferFixture();
        var targets = CreateTargets();
        using var buses = Create(fixture, targets);
        using var hooks = IOBusHooks.Attach(buses);
        var terminal = fixture.AddTerminal();
        var target = new GameGridInventory();
        var stack = new GameItem("apple") { unitCount = 5 };
        target.Place(stack);
        target.SlotSearch = item => stack.unitCount < 5 ? new SlotMarker(target, item, stack) : null;
        var part = Attach(buses, targets, fixture, IOBusDefinition.Export, 50, target, terminal, "apple");
        Put(terminal, fixture, "apple");
        Put(terminal, fixture, "apple");
        buses.MarkAll(part.Bus);
        buses.OnFrame();
        Assert.That(part.Results[0].Wait, Is.EqualTo(BusWait.Room));

        SetUnitCount(stack, 4);
        if (independentWake) buses.MarkAll(part.Bus);
        Assert.That(stack.unitCount, Is.EqualTo(4));
        buses.OnNightWindow(1);
        Assert.That(stack.unitCount, Is.EqualTo(5));
        Assert.That(fixture.Roots(fixture.DriveCell!), Has.Length.EqualTo(1));
        var visits = 0;
        targets.Registry.Resolving = _ => visits++;

        buses.OnNightWindow(3);

        Assert.That(visits, Is.EqualTo(independentWake ? 1 : 0));
    }

    [TestCase(false)]
    [TestCase(true)]
    public void FirstNightWindow_KeepsNewCountWakeOrLeavesUnvisitedBusQueued(bool interrupted)
    {
        using var fixture = new IoPortTransferFixture();
        var targets = CreateTargets();
        using var buses = Create(fixture, targets);
        using var hooks = IOBusHooks.Attach(buses);
        var terminal = fixture.AddTerminal();
        var first = Attach(buses, targets, fixture, IOBusDefinition.Export, 50, new GameGridInventory(), terminal, "pear");
        var secondGrid = new GameGridInventory { SlotSearch = _ => null };
        var stack = new GameItem("apple") { unitCount = 5 };
        secondGrid.Place(stack);
        var second = Attach(buses, targets, fixture, IOBusDefinition.Export, 51, secondGrid, terminal, "apple");
        Put(terminal, fixture, "apple");
        buses.MarkAll(second.Bus);
        buses.OnFrame();
        SetUnitCount(stack, 4);
        var firstKey = first.ReadConfig().Config.Slots.Single().Target!.Value;
        var secondKey = second.ReadConfig().Config.Slots.Single().Target!.Value;
        targets.Registry.Resolving = key =>
        {
            if (!key.Equals(firstKey)) return;
            if (interrupted) throw new InvalidOperationException();
            SetUnitCount(stack, 3);
        };

        if (interrupted) Assert.Throws<InvalidOperationException>((Action)(() => buses.OnNightWindow(1)));
        else buses.OnNightWindow(1);
        Assert.That(stack.unitCount, Is.EqualTo(interrupted ? 4 : 3));
        var visited = new List<BusTargetKey>();
        targets.Registry.Resolving = visited.Add;
        buses.OnNightWindow(3);

        Assert.That(visited, Is.EqualTo(new[] { secondKey }));
    }

    [TestCase(false)]
    [TestCase(true)]
    public void SetUnitCount_LeavesNativeMutationAloneWhenTheInventoryReadFails(bool failAfter)
    {
        using var fixture = new IoPortTransferFixture();
        var logs = new List<string>();
        using var buses = Create(fixture, CreateTargets(), logs);
        using var hooks = IOBusHooks.Attach(buses);
        var grid = new GameGridInventory();
        var stack = new GameItem("ore") { unitCount = 5 };
        grid.Place(stack);
        buses.Subscriptions.Ensure(grid, new GameItem("export"), 0, BusWatchEvents.RemoveEnd, IOBusKind.Export);

        grid.RejectChildItemsReads = !failAfter;
        var before = IOBusHooks.BeforeSetUnitCount(stack);
        grid.RejectChildItemsReads = true;
        stack.unitCount = 4;
        IOBusHooks.AfterSetUnitCount(stack, before);

        Assert.That(stack.unitCount, Is.EqualTo(4));
        Assert.That(logs.Single(), Does.Contain("bus_unit_count_signal_failed")
            .And.Contain(failAfter ? "after SetUnitCount" : "before SetUnitCount"));
    }

    private static void SetUnitCount(GameItem item, int units)
    {
        var before = IOBusHooks.BeforeSetUnitCount(item);
        item.unitCount = units;
        IOBusHooks.AfterSetUnitCount(item, before);
    }

    [Test]
    public void OnFrame_LaterTransferRetryWakesTheSlotThatExportedItsLastItem()
    {
        using var fixture = new IoPortTransferFixture();
        var targets = CreateTargets();
        using var buses = Create(fixture, targets);
        var terminal = fixture.AddTerminal();
        var target = SmallItemTarget();
        var export = Attach(buses, targets, fixture, IOBusDefinition.Export, 20, target, terminal, "apple");
        var apple = Put(terminal, fixture, "apple");
        using var read = fixture.Storage.BeginTerminalRead(terminal);
        foreach (var _ in read.Load()) { }
        Assert.That(read.TryCommit(), Is.True);
        buses.MarkAll(export.Bus);
        buses.OnFrame();
        buses.OnFrame();
        Assert.That(target.childItems, Is.EqualTo(new[] { apple }));
        Assert.That(export.Results[0].MovedUnits, Is.EqualTo(1));
        Assert.That(export.Results[0].Wait, Is.EqualTo(BusWait.Items));
        Assert.That(read.TryDrain(out var removed), Is.True);
        Assert.That(removed.Single().Entry.Amount, Is.Zero);

        var terminalEvents = 0;
        using var terminalSubscription = fixture.NetworkEvents.Subscribe(_ => terminalEvents++);
        fixture.NetworkEvents.PostTransferRetry();
        buses.OnFrame();

        Assert.That(terminalEvents, Is.Zero);
        Assert.That(read.TryDrain(out var unchanged), Is.True);
        Assert.That(unchanged, Is.Empty);
        Assert.That(export.Results[0].MovedUnits, Is.Zero);
        Assert.That(export.Results[0].Wait, Is.EqualTo(BusWait.Items));
    }

    [Test]
    public void DoBusWork_DefaultDayBatchMovesEightWholeStacks()
    {
        using var fixture = new IoPortTransferFixture();
        var targets = CreateTargets();
        using var buses = Create(fixture, targets);
        var terminal = fixture.AddTerminal();
        var target = new GameGridInventory();
        target.SlotSearch = item => new SlotMarker(target, item, capacity: item.unitCount);
        var export = Attach(buses, targets, fixture, IOBusDefinition.Export, 20, target, terminal, "apple");
        for (var index = 0; index < 9; index++) Put(terminal, fixture, "apple", units: 3);

        var outcome = export.DoBusWork(new[] { 0 }, () => true);

        Assert.That(outcome.Again, Is.EqualTo(new[] { 0 }));
        Assert.That(target.childItems, Has.Count.EqualTo(8));
        Assert.That(target.childItems.Sum(item => item.unitCount), Is.EqualTo(24));
        Assert.That(fixture.Roots(fixture.DriveCell!), Has.Length.EqualTo(1));
    }

    [TestCase(4, 4)]
    [TestCase(0, 1)]
    [TestCase(64, 64)]
    [TestCase(65, 64)]
    public void DoBusWork_ReadsCurrentDayBatchSizeOnNextBatch(int selected, int expected)
    {
        using var fixture = new IoPortTransferFixture();
        var targets = CreateTargets();
        var batchSize = 2;
        using var buses = Create(fixture, targets, readExportBusDayBatchSize: () => batchSize);
        var terminal = fixture.AddTerminal();
        var target = SmallItemTarget();
        var export = Attach(buses, targets, fixture, IOBusDefinition.Export, 20, target, terminal, "apple");
        for (var index = 0; index < 67; index++) Put(terminal, fixture, "apple");

        var first = export.DoBusWork(new[] { 0 }, () => true);
        Assert.That(target.childItems, Has.Count.EqualTo(2));
        Assert.That(first.Again, Is.EqualTo(new[] { 0 }));

        batchSize = selected;
        export.DoBusWork(first.Again, () => true);

        Assert.That(target.childItems, Has.Count.EqualTo(2 + expected));
        Assert.That(fixture.Roots(fixture.DriveCell!), Has.Length.EqualTo(65 - expected));
    }

    [TestCase(1)]
    [TestCase(3)]
    public void OnNightWindow_ExportKeepsItsOwnSixtyFourRootBatch(int window)
    {
        using var fixture = new IoPortTransferFixture();
        var targets = CreateTargets();
        var logs = new List<string>();
        using var buses = Create(fixture, targets, logs, LogVerbosity.Verbose,
            readExportBusDayBatchSize: () => throw new AssertionException("Night read the daytime setting."));
        var terminal = fixture.AddTerminal();
        var target = SmallItemTarget();
        var export = Attach(buses, targets, fixture, IOBusDefinition.Export, 20, target, terminal, "apple");
        for (var index = 0; index < 65; index++) Put(terminal, fixture, "apple");
        buses.MarkAll(export.Bus);

        buses.OnNightWindow(window);

        var firstBatch = logs.First(line => line.Contains("bus_export_perf"));
        Assert.That(firstBatch, Does.Contain("root_budget=64 moved_roots=64"));
        Assert.That(target.childItems, Has.Count.EqualTo(65));
        Assert.That(fixture.Roots(fixture.DriveCell!), Is.Empty);
    }

    [TestCase(false)]
    [TestCase(true)]
    public void OnFrame_ReportsExportTimingOnlyAtVerboseLevel(bool verbose)
    {
        using var fixture = new IoPortTransferFixture();
        var targets = CreateTargets();
        var logs = new List<string>();
        using var buses = Create(fixture, targets, logs, verbose ? LogVerbosity.Verbose : LogVerbosity.Info);
        var terminal = fixture.AddTerminal();
        var target = SmallItemTarget();
        var export = Attach(buses, targets, fixture, IOBusDefinition.Export, 20, target, terminal, "apple");
        var apple = Put(terminal, fixture, "apple");
        buses.MarkAll(export.Bus);
        buses.OnFrame();

        Assert.That(target.childItems, Is.EqualTo(new[] { apple }));
        if (verbose)
        {
            var batch = logs.Single(line => line.Contains("bus_export_perf"));
            Assert.That(batch, Does.Contain("moved_roots=1 moved_units=1"));
            Assert.That(batch, Does.Contain("mount_ms=").And.Contain("stock_ms=").And.Contain("move_ms="));
            Assert.That(batch, Does.Contain("expel_ms=").And.Contain("search_ms=").And.Contain("accept_ms=").And.Contain("return_ms=").And.Contain("skipped_roots=0"));
            var frame = logs.Single(line => line.Contains("bus_frame_perf"));
            Assert.That(frame, Does.Contain("batches=1 slots=1").And.Contain("drain_budget_ms=").And.Contain("item_scans=0 item_scan_ms="));
        }
        else
        {
            Assert.That(logs, Has.None.Contains("bus_export_perf"));
            Assert.That(logs, Has.None.Contains("bus_frame_perf"));
        }
    }

    [Test]
    public void RefusedRoot_StaysInItsCellWhileTheTargetIsUnchanged()
    {
        using var refusal = new RefusedExport();

        refusal.StoreUnrelated();
        refusal.StoreUnrelated();

        Assert.That(refusal.Searches, Is.EqualTo(1));
        Assert.That(refusal.Export.Results[0].Wait, Is.EqualTo(BusWait.Room));
        Assert.That(refusal.Export.Results[0].ReasonKey, Is.EqualTo("bus_export_target_full"));
    }

    [TestCase("removed")]
    [TestCase("rearranged")]
    [TestCase("used")]
    [TestCase("expanded")]
    [TestCase("full_run")]
    [TestCase("night")]
    public void RefusedRoot_IsTriedAgainAfterItsTargetMayHaveRoom(string change)
    {
        using var refusal = new RefusedExport();
        refusal.HasRoom = true;

        switch (change)
        {
            case "removed": refusal.Target.Expel(refusal.Blocker); break;
            case "rearranged": refusal.Blocker.modifiedShape = new GridShape(3, 0); break;
            case "used": refusal.Blocker.unitCount--; break;
            case "expanded": refusal.Target.inventoryShape = new GameItemShape { width = 9, height = 9 }; break;
            case "full_run": refusal.Buses.MarkAll(refusal.Export.Bus); break;
            case "night": refusal.Buses.OnNightWindow(1); break;
        }
        if (change != "night") refusal.StoreUnrelated();

        Assert.That(refusal.Target.childItems, Does.Contain(refusal.Crate));
    }

    [Test]
    public void RefusedRoot_DoesNotHoldBackASmallerStackOfTheSameItem()
    {
        using var refusal = new RefusedExport(units: 5);
        refusal.Fits = item => item.unitCount == 2;
        Assert.That(refusal.Fixture.Roots(refusal.Fixture.DriveCell!), Is.EqualTo(new[] { refusal.Crate }));

        refusal.Crate.unitCount = 2;
        refusal.StoreUnrelated();

        Assert.That(refusal.Searches, Is.EqualTo(2));
    }

    [Test]
    public void TargetThatClosedDuringTheMove_IsNotRememberedAsFull()
    {
        using var refusal = new RefusedExport(closeDuringSearch: true);
        refusal.Target.InsertLocked = false;
        refusal.HasRoom = true;

        refusal.StoreUnrelated();

        Assert.That(refusal.Target.childItems, Does.Contain(refusal.Crate));
    }

    private sealed class RefusedExport : IDisposable
    {
        private readonly GameItem _terminal;
        private int _stored;

        internal RefusedExport(int units = 1, bool closeDuringSearch = false)
        {
            var targets = CreateTargets();
            Buses = Create(Fixture, targets);
            _terminal = Fixture.AddTerminal();
            Target.Place(Blocker);
            Target.SlotSearch = item =>
            {
                Searches++;
                if (closeDuringSearch && Searches == 1) Target.InsertLocked = true;
                return HasRoom || Fits(item) ? new SlotMarker(Target, item, capacity: item.unitCount, shape: new GridShape(5, 5)) : null;
            };
            Export = Attach(Buses, targets, Fixture, IOBusDefinition.Export, 20, Target, _terminal, "crate");
            Crate = Put(_terminal, Fixture, "crate", units: units);
            Buses.MarkAll(Export.Bus);
            Buses.OnFrame();
            Assert.That(Export.Results[0].Wait, Is.EqualTo(BusWait.Room));
            Assert.That(Searches, Is.EqualTo(1));
        }

        internal IoPortTransferFixture Fixture { get; } = new();
        internal BusTickManagerService Buses { get; }
        internal IOBusPart Export { get; }
        internal GameGridInventory Target { get; } = new(4, 4);
        internal GameItem Blocker { get; } = new("blocker") { unitCount = 3 };
        internal GameItem Crate { get; }
        internal bool HasRoom { get; set; }
        internal Func<GameItem, bool> Fits { get; set; } = _ => false;
        internal int Searches { get; private set; }

        /// <summary>Stores another item, which wakes the export slots of the network.</summary>
        internal void StoreUnrelated()
        {
            Put(_terminal, Fixture, $"other-{_stored++}");
            Buses.OnFrame();
        }

        public void Dispose()
        {
            Buses.Dispose();
            Fixture.Dispose();
        }
    }

    private static GameGridInventory SmallItemTarget()
    {
        var target = new GameGridInventory();
        target.SlotSearch = item => item.modifiedShape.globalWidth == 1 ? new SlotMarker(target, item) : null;
        return target;
    }

    private static GameItem Put(GameItem terminal, IoPortTransferFixture fixture, string id, int width = 1, int units = 1)
    {
        var item = new GameItem(id) { modifiedShape = new GridShape(0, 0, globalWidth: width), unitCount = units };
        new GameGridInventory().Place(item);
        Assert.That(fixture.Store(terminal, item).Status, Is.EqualTo(TerminalInsertionStatus.Success));
        return item;
    }

    private static BusTickManagerService Create(IoPortTransferFixture fixture, BusTargetResolver targets,
        List<string>? logs = null, LogVerbosity level = LogVerbosity.Warning, Func<int>? readExportBusDayBatchSize = null,
        IFluidBusStrategy? fluids = null)
    {
        var categories = new LogCategories();
        var category = categories.Register("log_bus_test", null, "bus test", LogVerbosity.Warning, true);
        categories.Freeze();
        var logger = new DiagnosticLogger(categories,
            _ => new LogCategorySettings(true, level), (_, line) => { if (logs == null) Assert.Fail(line); else logs.Add(line); });
        return new BusTickManagerService(new GridNetworkPowerCoordinator { Storage = fixture.Storage }, fixture.Scanner, targets,
            BuiltinBusLayouts.Create(), new CategoryLog(logger, category), fixture.NetworkEvents, fixture.Events,
            fluids ?? new FakeFluidBusStrategy(), TimeSpan.FromMinutes(1), readExportBusDayBatchSize);
    }

    private static BusTargetResolver CreateTargets() => new(new ModText(), () => 0);

    [TestCase(IOBusKind.Import, false)]
    [TestCase(IOBusKind.Export, false)]
    [TestCase(IOBusKind.Export, true)]
    public void InventoryPolicyChange_RevalidatesRegisteredLinksByDirection(IOBusKind kind, bool emptyWhitelist)
    {
        using var fixture = new IoPortTransferFixture();
        var sources = fixture.Storage.InventoryPolicies;
        var targets = new BusTargetResolver(new ModText(), () => 0, sources);
        using var buses = Create(fixture, targets);
        var terminal = fixture.AddTerminal();
        var definition = kind == IOBusKind.Import ? IOBusDefinition.Import : IOBusDefinition.Export;
        var grid = new ProtectedGrid();
        var target = new InventoryTarget(grid, kind == IOBusKind.Import ? InventoryUse.BusImport : InventoryUse.BusExport);
        InventoryPolicyFixture.Freeze(sources, batch => InventoryPolicyFixture.Register(batch, "stock", new InventoryScope("stock",
            inventoryTypeNames: new[] { typeof(ProtectedGrid).FullName! }), () => target, () => target));
        var rules = emptyWhitelist ? Array.Empty<string>() : new[] { "ore" };
        var link = Attach(buses, targets, fixture, definition, 50, grid, terminal, rules);
        var native = Attach(buses, targets, fixture, definition, 51, new GameGridInventory(), terminal, "ore");
        var unknown = Attach(buses, targets, fixture, definition, 52, new DerivedGrid(), terminal, "ore");
        buses.MarkAll(link.Bus);
        buses.MarkAll(native.Bus);
        buses.MarkAll(unknown.Bus);
        buses.OnFrame();
        Assert.That(link.Targets[0], Is.EqualTo(BusTargetStatus.Lost));

        sources.Activate("stock", () => true);
        buses.OnFrame();
        Assert.That(link.Targets[0], Is.EqualTo(BusTargetStatus.Connected));
        Assert.That(unknown.Targets[0], Is.EqualTo(BusTargetStatus.Connected));
        if (emptyWhitelist)
        {
            Assert.That(grid.onSlotRemoveItemEndFunc, Is.Null);
            Assert.That(link.Results.ContainsKey(0), Is.False);
        }

        sources.Withdraw("stock");
        buses.OnFrame();
        Assert.That(link.Targets[0], Is.EqualTo(BusTargetStatus.Lost));
        Assert.That(native.Targets[0], Is.EqualTo(BusTargetStatus.Connected));
    }

    [TestCase(IOBusKind.Import, "v1")]
    [TestCase(IOBusKind.Import, "v2")]
    [TestCase(IOBusKind.Import, "v3")]
    [TestCase(IOBusKind.Import, null)]
    [TestCase(IOBusKind.Import, "v5\nS\tX")]
    [TestCase(IOBusKind.Export, "e9\nprivate content")]
    [TestCase(IOBusKind.Export, "e2\nS\tD\nbroken")]
    public void RecoveryClearsRuntimeStateAndWritesOnlyMainTagAfterDecoding(IOBusKind kind, string? invalid)
    {
        using var fixture = new IoPortTransferFixture();
        var targets = CreateTargets();
        var logs = new List<string>();
        using var buses = Create(fixture, targets, logs);
        var grid = new GameGridInventory();
        var definition = kind == IOBusKind.Import ? IOBusDefinition.Import : IOBusDefinition.Export;
        IBusTagFormat format = kind == IOBusKind.Import ? ImportBusTagFormat.Instance : ExportBusTagFormat.Instance;
        var part = Attach(buses, targets, fixture, definition, 50, grid, fixture.AddTerminal(), "apple");
        var key = BusTargetKey.NamedInventory("target-50");
        buses.MarkAll(part.Bus);
        buses.OnFrame();
        Assert.That(part.Results, Is.Not.Empty);
        Assert.That(grid.onSlotChangeAmountItemFunc, Is.Not.Null);
        Assert.That(buses.Links.LinkedTo(key, kind), Is.Not.Empty);
        var unrelated = part.Bus.state.GetTag("unrelated").SetString("preserved").Enable();
        if (format.SchemaTag is { } schema) part.Bus.state.GetTag(schema).SetInt(3).Enable();
        // Without its text the schema tag alone marks an import bus of an earlier version.
        if (invalid == null) part.Bus.state.dict.Remove(format.RecordsTag);
        else SetPrevious(part, format, invalid);
        var writes = new List<string>();
        part.Bus.BeforeTagWrite = writes.Add;
        var notifications = 0;
        buses.Changed += bus => { if (ReferenceEquals(bus, part.Bus)) notifications++; };
        buses.MarkDirty(part, 0);
        SaveManager.IsDecoding = true;
        try
        {
            var read = part.ReadConfig();
            Assert.That((read.State, read.Config.Count), Is.EqualTo((BusConfigState.RecoveryNeeded, 0)));
            buses.OnFrame();
            buses.OnNightWindow(3);
            Assert.That(writes, Is.Empty);
        }
        finally { SaveManager.IsDecoding = false; }

        buses.OnFrame();

        Assert.That(writes, Is.EqualTo(new[] { format.RecordsTag }));
        Assert.That(part.Bus.state.GetTag(format.RecordsTag).GetString(), Is.EqualTo(format.Encode(BusConfig.Empty)));
        if (invalid != null)
            Assert.That(part.Bus.state.GetTag(format.DataTag).GetString(), Is.EqualTo(invalid), "an earlier version's tag is never written");
        Assert.That(unrelated.GetString(), Is.EqualTo("preserved"));
        if (format.SchemaTag is { } legacy) Assert.That(part.Bus.state.GetTag(legacy).GetInt(), Is.EqualTo(3));
        Assert.That(part.Targets, Is.Empty);
        Assert.That(part.Results, Is.Empty);
        Assert.That(grid.onSlotChangeAmountItemFunc, Is.Null);
        Assert.That(buses.Links.LinkedTo(key, kind), Is.Empty);
        Assert.That(notifications, Is.EqualTo(1));
        Assert.That(logs, Has.Exactly(1).Matches<string>(line => line.Contains("WARNING", StringComparison.OrdinalIgnoreCase) &&
            line.Contains("bus_config_recovered") && line.Contains("instance 50")));
        Assert.That(logs.Single(), Does.Not.Contain("private content"));

        part.ReadConfig(out var tags);
        var slot = BusSlotConfig.New(0).With(target: key, itemRules: new[] { PartitionRule.ForSample("apple", 0, new ItemKey("apple")) });
        Assert.That(part.Save(tags, BusConfig.Of(new[] { slot })), Is.True);
        buses.OnFrame();
        Assert.That(grid.onSlotChangeAmountItemFunc, Is.Not.Null);
        Assert.That(buses.Links.LinkedTo(key, kind), Is.Not.Empty);
    }

    [Test]
    public void RecoveryFailureIsIdleUntilExplicitRetryAndLogsEachOutcomeOnce()
    {
        using var fixture = new IoPortTransferFixture();
        var targets = CreateTargets();
        var logs = new List<string>();
        using var buses = Create(fixture, targets, logs);
        var format = ImportBusTagFormat.Instance;
        var part = Attach(buses, targets, fixture, IOBusDefinition.Import, 50, new GameGridInventory(), null);
        SetPrevious(part, format, "private corrupt text");
        var attempts = 0;
        part.Bus.BeforeTagWrite = _ => { attempts++; throw new InvalidOperationException("private write exception"); };
        part.ReadConfig();
        buses.OnFrame();
        Assert.That(part.ReadConfig(out var tags).Config.Count, Is.Zero);
        Assert.That(part.RecoverySaveFailed(tags), Is.True);
        buses.OnFrame();
        Assert.That(attempts, Is.EqualTo(1));
        Assert.That(part.Save(tags, BusConfig.Of(new[] { BusSlotConfig.New(0) })), Is.False);
        part.RetryConfigRecovery();
        buses.OnFrame();
        Assert.That(attempts, Is.EqualTo(2));
        Assert.That(logs, Has.Count.EqualTo(1));
        Assert.That(logs[0], Does.Contain("bus_config_recovery_failed").And.Not.Contain("private"));

        part.Bus.BeforeTagWrite = null;
        part.RetryConfigRecovery();
        buses.OnFrame();
        Assert.That(part.ReadConfig().State, Is.EqualTo(BusConfigState.Readable));
        Assert.That(logs, Has.Count.EqualTo(2));
    }

    [TestCase(true)]
    [TestCase(false)]
    public void RecoveryRechecksTheLatestSnapshotBeforeWriting(bool newerIsValid)
    {
        using var fixture = new IoPortTransferFixture();
        var targets = CreateTargets();
        var logs = new List<string>();
        using var buses = Create(fixture, targets, logs);
        var part = Attach(buses, targets, fixture, IOBusDefinition.Import, 50, new GameGridInventory(), null);
        var format = ImportBusTagFormat.Instance;
        var tag = SetPrevious(part, format, "v9");
        part.ReadConfig();
        var latest = newerIsValid ? "v4" : "v5\nS\tX";
        tag.SetString(latest);
        var before = part.Bus.TagWrites;

        buses.OnFrame();

        Assert.That(part.Bus.TagWrites - before, Is.EqualTo(newerIsValid ? 0 : 1));
        Assert.That(tag.GetString(), Is.EqualTo(latest));
        Assert.That(BusNativeState.ReadTags(part.Bus, format).HasRecords, Is.EqualTo(!newerIsValid));
        Assert.That(logs.Count, Is.EqualTo(newerIsValid ? 0 : 1));
        if (!newerIsValid) Assert.That(logs[0], Does.Contain(nameof(BusConfigFailure.MalformedLine)));
    }

    [Test]
    public void RecoveryCasConflictSchedulesNewValidSlotsWithoutWriting()
    {
        using var fixture = new IoPortTransferFixture();
        var targets = CreateTargets();
        using var buses = Create(fixture, targets);
        var source = new GameGridInventory();
        var part = Attach(buses, targets, fixture, IOBusDefinition.Import, 50, source, fixture.AddTerminal(), "apple");
        var format = ImportBusTagFormat.Instance;
        var slot = part.ReadConfig().Config.Slots.Single().With(ordinal: 7);
        var latest = LegacyBusText.Import(BusConfig.Of(new[] { slot }));
        var tag = SetPrevious(part, format, "invalid");
        part.ReadConfig();
        var reads = 0;
        tag.ReadString = () =>
        {
            if (++reads == 2) tag.SetString(latest);
            return tag.valueString;
        };
        var writes = part.Bus.TagWrites;
        var item = new GameItem("apple") { uniqueId = 100 };
        source.Place(item);

        buses.OnFrame();

        Assert.That(tag.GetString(), Is.EqualTo(latest));
        Assert.That(part.Bus.TagWrites, Is.EqualTo(writes));
        Assert.That(fixture.Roots(fixture.DriveCell!), Is.EqualTo(new[] { item }));
        Assert.That(part.Results.Keys, Is.EqualTo(new[] { 7 }));
    }

    [Test]
    public void PostLoadConfigMaintenanceCapsChecksAndWritesWithoutBlockingReadyWork()
    {
        using var fixture = new IoPortTransferFixture();
        var targets = CreateTargets();
        var logs = new List<string>();
        using var buses = Create(fixture, targets, logs);
        var terminal = fixture.AddTerminal();
        var ready = Attach(buses, targets, fixture, IOBusDefinition.Import, 49, new GameGridInventory(), terminal, "apple");
        buses.MarkAll(ready.Bus);
        var format = ImportBusTagFormat.Instance;
        var writes = new List<int>();
        var cap = BusTickManagerService.ConfigsPerMaintenancePass;
        var reads = new int[cap + 1];
        var pending = Enumerable.Range(0, cap + 1).Select(index =>
        {
            var part = Attach(buses, targets, fixture, IOBusDefinition.Import, 50 + index, new GameGridInventory(), null);
            var tag = SetPrevious(part, format, "invalid");
            tag.ReadString = () => { reads[index]++; return tag.valueString; };
            part.Bus.BeforeTagWrite = _ => writes.Add(index);
            return part;
        }).ToArray();
        buses.QueuePostLoad();
        buses.NotifyTargetsMayRecover();

        buses.OnFrame();

        // The ready bus takes one maintenance check and still runs its dirty slot in the same frame.
        Assert.That(ready.Results.Keys, Is.EqualTo(new[] { 0 }));
        Assert.That(writes, Is.EqualTo(Enumerable.Range(0, cap - 1)));
        Assert.That(reads.Skip(cap - 1), Is.All.Zero);
        Assert.That(pending.Last().ReadConfig().Config.Count, Is.Zero);
        Assert.That(pending.Last().Results, Is.Empty);

        buses.OnFrame();
        buses.OnFrame();

        Assert.That(writes, Is.EqualTo(Enumerable.Range(0, cap + 1)));
        Assert.That(logs, Has.Count.EqualTo(cap + 1));
    }

    [TestCase(IOBusKind.Import)]
    [TestCase(IOBusKind.Export)]
    public void RestoringTagsBeforeMaintenanceReschedulesWorkRejectedDuringTheChange(IOBusKind kind)
    {
        using var fixture = new IoPortTransferFixture();
        var targets = CreateTargets();
        using var buses = Create(fixture, targets);
        using var hooks = NativeItemTagHooks.Attach(fixture.Events, () => SaveManager.IsDecoding);
        var terminal = fixture.AddTerminal();
        var grid = new GameGridInventory(4, 4);
        grid.SlotSearch = item => new SlotMarker(grid, item);
        var import = kind == IOBusKind.Import;
        var definition = import ? IOBusDefinition.Import : IOBusDefinition.Export;
        var part = Attach(buses, targets, fixture, definition, 50, grid, terminal, "apple");
        var original = part.ReadConfig(out var tags).Config;
        IBusTagFormat format = import ? ImportBusTagFormat.Instance : ExportBusTagFormat.Instance;
        buses.MarkAll(part.Bus);
        for (var index = 0; index < BusTickManagerService.ConfigsPerMaintenancePass; index++)
            buses.QueueConfigMaintenance(Attach(buses, targets, fixture, definition, 51 + index, new GameGridInventory(), null));

        GameItem apple;
        if (import)
        {
            apple = new GameItem("apple") { uniqueId = 100 };
            grid.Place(apple);
        }
        else apple = Put(terminal, fixture, "apple");

        WriteTags(format.Encode(BusConfig.Empty));
        buses.OnFrame();
        Assert.That(part.Results, Is.Empty);
        Assert.That(grid.childItems.Contains(apple), Is.EqualTo(import));

        WriteTags(tags.Records!);
        buses.OnFrame();
        Assert.That(part.Results[0].MovedUnits, Is.EqualTo(1));
        Assert.That(grid.childItems.Contains(apple), Is.EqualTo(!import));
        Assert.That(buses.Links.LinkedTo(original.Slots.Single().Target!.Value, kind), Is.Not.Empty);

        void WriteTags(string text)
        {
            part.Bus.ModifyTag(format.RecordsTag, tag => tag.SetString(text).Enable());
            NativeItemTagHooks.TagWritten(part.Bus);
        }
    }

    [Test]
    public void OverflowProbeBeforePostLoadMaintenanceDoesNotSkipInitialImportScheduling()
    {
        using var fixture = new IoPortTransferFixture();
        var targets = CreateTargets();
        using var buses = Create(fixture, targets);
        var terminal = fixture.AddTerminal();
        var cap = BusTickManagerService.ConfigsPerMaintenancePass;
        for (var index = 0; index < cap; index++)
            Attach(buses, targets, fixture, IOBusDefinition.Import, 50 + index, new GameGridInventory(), null);
        var grid = new GameGridInventory();
        var part = Attach(buses, targets, fixture, IOBusDefinition.Import, 50 + cap, grid, terminal, "apple");
        var target = part.ReadConfig().Config.Slots.Single().Target!.Value;
        var apple = new GameItem("apple") { uniqueId = 100 };
        grid.Place(apple);
        buses.QueuePostLoad();
        buses.OnFrame();
        Assert.That(buses.Links.LinkedTo(target, IOBusKind.Import), Is.Empty);

        var overflow = new GameItem("apple") { uniqueId = 101 };
        Assert.That(buses.RouteOverflow(new GameGridInventory(), overflow), Is.EqualTo(OverflowOutcome.PendingFallback));
        Assert.That(apple.parentInventory, Is.SameAs(grid));

        buses.OnFrame();
        Assert.That(buses.Links.LinkedTo(target, IOBusKind.Import), Is.Not.Empty);
        Assert.That(fixture.Roots(fixture.DriveCell!), Is.EqualTo(new[] { apple }));
    }

    [Test]
    public void BlacklistedRuinedMachineDoesNotSpendTheImportBatchOrCountAsStuck()
    {
        using var fixture = new IoPortTransferFixture();
        var targets = CreateTargets();
        using var buses = Create(fixture, targets);
        var grid = new GameGridInventory();
        var part = Attach(buses, targets, fixture, IOBusDefinition.Import, 50, grid, fixture.AddTerminal(), "ruined_machine_small");
        var read = part.ReadConfig(out var tags);
        Assert.That(part.Save(tags, read.Config.With(read.Config.Slots.Single().With(mode: PartitionMode.Blacklist))), Is.True);
        var excluded = Enumerable.Range(100, ImportBusPart.BatchSize).Select(id => new GameItem("ruined_machine_small")
        {
            uniqueId = id,
            RemovalProbe = () => throw new AssertionException("excluded removal probe"),
        }).ToArray();
        var refused = new GameItem("apple") { uniqueId = 200, RemovalProbe = () => false };
        var allowed = new GameItem("pear") { uniqueId = 201 };
        foreach (var item in excluded) grid.Place(item);
        grid.Place(refused);
        grid.Place(allowed);

        part.DoBusWork(new[] { 0 }, () => true);

        Assert.That(fixture.Roots(fixture.DriveCell!), Is.EqualTo(new[] { allowed }));
        Assert.That(grid.childItems, Is.EqualTo(excluded.Append(refused)));
        Assert.That(part.Results[0].MovedUnits, Is.EqualTo(1));
        Assert.That(part.Results[0].StuckUnits, Is.EqualTo(1));
    }

    [Test]
    public void InputRoundRobinUsesLayoutOrdinalsAfterProgressAndBudgetCuts()
    {
        using var fixture = new IoPortTransferFixture();
        var targets = CreateTargets();
        using var buses = Create(fixture, targets);
        var grid = new GameGridInventory();
        var part = Attach(buses, targets, fixture, IOBusDefinition.Import, 50, grid, fixture.AddTerminal(), "apple");
        var read = part.ReadConfig(out var tags);
        var first = read.Config.Slots.Single();
        var ordinals = new[] { 0, 2, 7, 11 };
        foreach (var ordinal in ordinals.Skip(1))
            targets.Registry.Targets.Add(Target(ordinal), new GameGridInventory());
        var config = BusConfig.Of(ordinals.Select(ordinal => first.With(ordinal: ordinal, target: Target(ordinal))), BusSchedulingMode.RoundRobin);
        Assert.That(part.Save(tags, config), Is.True);
        var visited = new List<BusTargetKey>();
        targets.Registry.Resolving = key => { if (!visited.Contains(key)) visited.Add(key); };

        // A zero-attempt cut leaves the cursor unmoved and returns all marked slots in visit order.
        Assert.That(part.DoBusWork(new[] { 11, 7 }, () => false).Again, Is.EqualTo(new[] { 7, 11 }));
        var checks = 0;
        var cut = part.DoBusWork(new[] { 11, 7, 2 }, () => checks++ == 0);
        Assert.That(visited, Is.EqualTo(new[] { Target(2) }));
        Assert.That(cut.DidWork, Is.False);
        Assert.That(cut.Again, Is.EqualTo(new[] { 7, 11 }));

        // The sparse dirty set changes. A full zero-progress visit leaves the cursor after 2.
        Visit(new[] { 11, 0, 7 }, 7, 11, 0);
        grid.Place(new GameItem("apple") { uniqueId = 100 });
        Visit(new[] { 7, 0 }, 7, 0);
        Visit(new[] { 7, 0, 2 }, 2, 7, 0);
        part.OnLayoutChanged();
        Visit(new[] { 7, 0, 2 }, 0, 2, 7);
        part.ReadConfig(out tags);
        Assert.That(part.Save(tags, config.With(BusSchedulingMode.Default)), Is.True);
        Visit(new[] { 7, 0, 2 }, 7, 0, 2);
        part.ReadConfig(out tags);
        Assert.That(part.Save(tags, config), Is.True);
        Visit(new[] { 7, 0, 2 }, 0, 2, 7);

        BusTargetKey Target(int ordinal) => BusTargetKey.NamedInventory(ordinal == 0 ? "target-50" : $"slot-{ordinal}");
        void Visit(int[] dirty, params int[] expected)
        {
            visited.Clear();
            part.DoBusWork(dirty, () => true);
            Assert.That(visited, Is.EqualTo(expected.Select(Target)));
        }
    }

    [Test]
    public void InputRoundRobinBudgetCutAfterDowngradedSlotKeepsEligibleProgress()
    {
        using var fixture = new IoPortTransferFixture();
        var targets = CreateTargets();
        using var buses = Create(fixture, targets);
        var grid = new GameGridInventory();
        var part = Attach(buses, targets, fixture, IOBusDefinition.Import, 50, grid, fixture.AddTerminal(), "apple");
        var first = part.ReadConfig(out var tags).Config.Slots.Single();
        var retained = new GameGridInventory();
        var ordinals = new[] { 0, 7, 11, 16, 17 };
        foreach (var ordinal in ordinals.Skip(1))
            targets.Registry.Targets.Add(Target(ordinal), ordinal == 16 ? retained : new GameGridInventory());
        var modules = new GameGridInventory();
        var expansion = new GameItem(BusModuleFactory.SlotExpansionId);
        modules.Place(expansion);
        part.Bus.ModuleInventory = modules;
        var config = BusConfig.Of(ordinals.Select(ordinal => first.With(ordinal: ordinal, target: Target(ordinal))), BusSchedulingMode.RoundRobin);
        Assert.That(part.Save(tags, config), Is.True);
        part.DoBusWork(new[] { 16 }, () => true);
        Assert.That(retained.onSlotChangeAmountItemFunc, Is.Not.Null);

        modules.Expel(expansion);
        part.OnLayoutChanged();
        var visited = new List<BusTargetKey>();
        targets.Registry.Resolving = key => visited.Add(key);
        var checks = 0;
        var cut = part.DoBusWork(new[] { 16, 17, 7 }, () => checks++ < 2);
        Assert.That(cut.Again, Is.EqualTo(new[] { 17 }));
        Assert.That(visited, Is.EqualTo(new[] { Target(7) }));
        Assert.That(retained.onSlotChangeAmountItemFunc, Is.Null);
        Assert.That(part.ReadConfig().Config.Slots.Select(slot => slot.Ordinal), Is.EqualTo(ordinals));

        visited.Clear();
        part.DoBusWork(new[] { 7, 17, 0, 11 }, () => true);
        Assert.That(visited, Is.EqualTo(new[] { Target(11), Target(0), Target(7) }));

        BusTargetKey Target(int ordinal) => ordinal == 0 ? first.Target!.Value : BusTargetKey.NamedInventory($"slot-{ordinal}");
    }

    [Test]
    public void InputNightRoundRobinStartsAfterLastSuccessfulConnectionAndKeepsTheLastWindow()
    {
        using var fixture = new IoPortTransferFixture();
        var targets = CreateTargets();
        using var buses = Create(fixture, targets);
        var first = new GameGridInventory();
        var second = new GameGridInventory();
        var part = Attach(buses, targets, fixture, IOBusDefinition.Import, 50, first, fixture.AddTerminal(), "apple");
        var read = part.ReadConfig(out var tags);
        var slot = read.Config.Slots.Single();
        var other = BusTargetKey.NamedInventory("second");
        targets.Registry.Targets.Add(other, second);
        Assert.That(part.Save(tags, BusConfig.Of(new[] { slot, slot.With(ordinal: 3, target: other) }, BusSchedulingMode.RoundRobin)), Is.True);
        var firstItem = new GameItem("apple") { uniqueId = 101 };
        first.Place(firstItem);
        buses.OnNightWindow(1);
        Assert.That(firstItem.parentInventory, Is.SameAs(first));
        buses.OnNightWindow(3);
        Assert.That(fixture.Roots(fixture.DriveCell!), Does.Contain(firstItem));

        var visited = new List<BusTargetKey>();
        targets.Registry.Resolving = key => { if (!visited.Contains(key)) visited.Add(key); };
        buses.OnNightWindow(3);
        Assert.That(visited, Is.EqualTo(new[] { other, slot.Target!.Value }));
    }

    [TestCase(IOBusKind.Import)]
    [TestCase(IOBusKind.Export)]
    public void ValidConfigDuringMoveStopsOldSlotsAndSchedulesCurrentOnes(IOBusKind kind)
    {
        using var fixture = new IoPortTransferFixture();
        var targets = CreateTargets();
        using var buses = Create(fixture, targets);
        using var hooks = NativeItemTagHooks.Attach(fixture.Events, () => SaveManager.IsDecoding);
        var oldGrid = new GameGridInventory(4, 4);
        var newGrid = new GameGridInventory(4, 4);
        newGrid.SlotSearch = item => new SlotMarker(newGrid, item);
        var newKey = BusTargetKey.NamedInventory("new-target");
        targets.Registry.Targets.Add(newKey, newGrid);
        var terminal = fixture.AddTerminal();
        var import = kind == IOBusKind.Import;
        var part = Attach(buses, targets, fixture, import ? IOBusDefinition.Import : IOBusDefinition.Export, 50, oldGrid, terminal, "apple");
        var oldSlot = part.ReadConfig().Config.Slots.Single();
        var newSlot = oldSlot.With(ordinal: 7, target: newKey,
            itemRules: new[] { PartitionRule.ForSample("pear", 0, new ItemKey("pear")) });
        IBusTagFormat format = import ? ImportBusTagFormat.Instance : ExportBusTagFormat.Instance;
        var replacement = format.Encode(BusConfig.Of(new[] { newSlot }));
        var oldAttempts = 0;
        void Replace()
        {
            oldAttempts++;
            part.Bus.ModifyTag(format.RecordsTag, tag => tag.SetString(replacement).Enable());
            NativeItemTagHooks.TagWritten(part.Bus);
            NativeItemTagHooks.TagWritten(part.Bus);
        }

        GameItem first;
        GameItem second;
        GameItem pear;
        if (import)
        {
            first = new GameItem("apple") { uniqueId = 100 };
            second = new GameItem("apple") { uniqueId = 101, modifiedShape = new GridShape(1, 0) };
            oldGrid.Place(first);
            oldGrid.Place(second);
            pear = new GameItem("pear") { uniqueId = 102 };
            newGrid.Place(pear);
            oldGrid.AfterExpel = _ => Replace();
        }
        else
        {
            first = Put(terminal, fixture, "apple");
            second = Put(terminal, fixture, "apple");
            pear = Put(terminal, fixture, "pear");
            oldGrid.SlotSearch = item => { Replace(); return new SlotMarker(oldGrid, item); };
        }

        var writes = part.Bus.TagWrites;
        buses.MarkAll(part.Bus);
        buses.OnFrame();
        Assert.That(oldAttempts, Is.EqualTo(1));
        Assert.That(OldItems(), Does.Contain(first).And.Contain(second));
        Assert.That(newGrid.childItems.Contains(pear), Is.EqualTo(import));
        var notifications = 0;
        buses.Changed += item => { if (ReferenceEquals(part.Bus, item)) notifications++; };

        buses.OnFrame();

        Assert.That(notifications, Is.EqualTo(1));
        Assert.That(oldGrid.onSlotChangeAmountItemFunc, Is.Null);
        Assert.That(newGrid.onSlotChangeAmountItemFunc, Is.Not.Null);
        Assert.That(buses.Links.LinkedTo(oldSlot.Target!.Value, kind), Is.Empty);
        Assert.That(buses.Links.LinkedTo(newKey, kind), Is.Not.Empty);
        Assert.That(part.Results.Keys, Is.EqualTo(new[] { 7 }));
        Assert.That(part.Results[7].MovedUnits, Is.EqualTo(1));
        Assert.That(newGrid.childItems.Contains(pear), Is.EqualTo(!import));
        Assert.That(OldItems(), Does.Contain(first).And.Contain(second));
        Assert.That(part.Bus.TagWrites, Is.EqualTo(writes + 1));

        // Unrelated tag saves do not clear the current result or schedule another run.
        part.Bus.ModifyTag("unrelated", tag => tag.Enable());
        NativeItemTagHooks.TagWritten(part.Bus);
        buses.OnFrame();
        Assert.That(notifications, Is.EqualTo(1));
        Assert.That(part.Results[7].MovedUnits, Is.EqualTo(1));
        Assert.That(oldAttempts, Is.EqualTo(1));

        IEnumerable<GameItem> OldItems() => import ? oldGrid.childItems : fixture.Roots(fixture.DriveCell!);
    }

    [TestCase(IOBusKind.Import)]
    [TestCase(IOBusKind.Export)]
    public void BadConfigDuringMovePreservesOwnershipAndStopsLaterCandidates(IOBusKind kind)
    {
        using var fixture = new IoPortTransferFixture();
        var targets = CreateTargets();
        var logs = new List<string>();
        using var buses = Create(fixture, targets, logs);
        var grid = new GameGridInventory(4, 4);
        var terminal = fixture.AddTerminal();
        var import = kind == IOBusKind.Import;
        var part = Attach(buses, targets, fixture, import ? IOBusDefinition.Import : IOBusDefinition.Export, 50, grid, terminal, "apple");
        IBusTagFormat format = import ? ImportBusTagFormat.Instance : ExportBusTagFormat.Instance;
        void Corrupt() => SetPrevious(part, format, "invalid");
        GameItem first;
        GameItem second;
        if (import)
        {
            first = new GameItem("apple") { uniqueId = 100 };
            second = new GameItem("apple") { uniqueId = 101, modifiedShape = new GridShape(1, 0) };
            grid.Place(first);
            grid.Place(second);
            grid.AfterExpel = _ => Corrupt();
        }
        else
        {
            first = Put(terminal, fixture, "apple");
            second = Put(terminal, fixture, "apple");
            grid.SlotSearch = item => { Corrupt(); return new SlotMarker(grid, item); };
        }

        buses.MarkAll(part.Bus);
        buses.OnFrame();

        Assert.That(import ? grid.childItems.AsEnumerable() : fixture.Roots(fixture.DriveCell!), Is.EquivalentTo(new[] { first, second }));
        Assert.That(import ? fixture.Roots(fixture.DriveCell!) : grid.childItems.AsEnumerable(), Is.Empty);
        Assert.That(part.ReadConfig().State, Is.EqualTo(BusConfigState.RecoveryNeeded));
        buses.OnFrame();
        Assert.That(part.ReadConfig().State, Is.EqualTo(BusConfigState.Readable));
        Assert.That(part.Targets, Is.Empty);
        Assert.That(part.Results, Is.Empty);
    }

    // Leaves the bus as a version before the records tag saved it.
    [TestCase(IOBusKind.Import)]
    [TestCase(IOBusKind.Export)]
    public void SlotTurnedOff_MovesNothingByDayNightOrOverflowUntilItIsTurnedOn(IOBusKind kind)
    {
        using var fixture = new IoPortTransferFixture();
        var targets = CreateTargets();
        using var buses = Create(fixture, targets);
        var terminal = fixture.AddTerminal();
        var import = kind == IOBusKind.Import;
        var grid = import ? new GameGridInventory() : SmallItemTarget();
        var part = Attach(buses, targets, fixture, import ? IOBusDefinition.Import : IOBusDefinition.Export, 50, grid, terminal, "apple");
        Switch(false);
        var apple = import ? new GameItem("apple") { uniqueId = 100 } : Put(terminal, fixture, "apple");
        if (import) grid.Place(apple);
        var home = apple.parentInventory;

        buses.OnFrame();
        buses.OnNightWindow(1);
        buses.OnNightWindow(3);
        buses.OnFrame();
        Assert.That(apple.parentInventory, Is.SameAs(home));
        Assert.That(part.Targets, Is.Empty);
        if (import)
            Assert.That(buses.RouteOverflow(grid, new GameItem("apple") { uniqueId = 101 }), Is.EqualTo(OverflowOutcome.PendingFallback));

        Switch(true);
        buses.OnFrame();
        Assert.That(apple.parentInventory, Is.Not.SameAs(home));
        if (import)
            Assert.That(buses.RouteOverflow(grid, new GameItem("apple") { uniqueId = 102 }), Is.EqualTo(OverflowOutcome.Stored));

        void Switch(bool enabled)
        {
            var config = part.ReadConfig(out var tags).Config;
            Assert.That(part.Save(tags, config.With(config.Slots.Single().With(enabled: enabled))), Is.True);
        }
    }

    private static TagState SetPrevious(IOBusPart part, IBusTagFormat format, string text)
    {
        part.Bus.state.dict.Remove(format.RecordsTag);
        return part.Bus.state.GetTag(format.DataTag).SetString(text).Enable();
    }

    private sealed class ProtectedGrid : GameGridInventory { }
    private sealed class DerivedGrid : GameGridInventory { }

    private static IOBusPart Attach(BusTickManagerService buses, BusTargetResolver targets, IoPortTransferFixture fixture,
        IOBusDefinition definition, int id, GameInventory inventory, GameItem? adjacent, params string[] itemIds)
    {
        var target = BusTargetKey.NamedInventory($"target-{id}");
        targets.Registry.Targets.Add(target, inventory);
        return Attach(buses, fixture, definition, id, target, adjacent, itemIds);
    }

    private static IOBusPart Attach(BusTickManagerService buses, IoPortTransferFixture fixture, IOBusDefinition definition,
        int id, BusTargetKey target, GameItem? adjacent, params string[] itemIds)
    {
        var bus = new GameItem(definition.ItemId) { uniqueId = id };
        fixture.Grid.Place(bus);
        if (adjacent != null) fixture.Grid.Touch(adjacent, bus);
        var rules = itemIds.Select((item, position) => PartitionRule.ForSample(item, position, new ItemKey(item)));
        var slot = BusSlotConfig.New(0).With(target: target, itemRules: rules);
        var format = definition.Kind == IOBusKind.Import ? (IBusTagFormat)ImportBusTagFormat.Instance : ExportBusTagFormat.Instance;
        bus.ModifyTag(format.RecordsTag, tag => tag.SetString(format.Encode(BusConfig.Of(new[] { slot }))).Enable());
        SaveManager.IsDecoding = true;
        try { buses.Attach(bus, definition); }
        finally { SaveManager.IsDecoding = false; }
        return buses.Find(bus)!;
    }
}
