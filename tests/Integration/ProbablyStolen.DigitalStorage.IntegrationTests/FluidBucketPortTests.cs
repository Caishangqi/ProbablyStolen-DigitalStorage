using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using NUnit.Framework;
using ProbablyStolen.DigitalStorage.Api.Config;
using ProbablyStolen.DigitalStorage.Api.Networking.Security;
using ProbablyStolen.DigitalStorage.Api.Stacks;
using ProbablyStolen.DigitalStorage.Common.Application.Events;
using ProbablyStolen.DigitalStorage.Common.Application.Storage;
using ProbablyStolen.DigitalStorage.Common.Application.Transfers;
using ProbablyStolen.DigitalStorage.Common.Contracts.Storage;
using ProbablyStolen.DigitalStorage.Common.Diagnostics;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage.Fluids;
using ProbablyStolen.DigitalStorage.Common.Ports;
using ProbablyStolen.DigitalStorage.Platform.Content;
using ProbablyStolen.DigitalStorage.Platform.Diagnostics;
using ProbablyStolen.DigitalStorage.Platform.Storage;

namespace ProbablyStolen.DigitalStorage.IntegrationTests;

[TestFixture]
[NonParallelizable]
internal sealed class FluidBucketPortTests
{
    private static readonly StorageTier Tier = StorageTier.All[0];
    private static readonly IActionSource Source = ActionSource.OfPlayer("test");
    private static readonly FluidKey Water = FluidKey.Of("water");
    private static readonly FluidKey Alcohol = FluidKey.Of("alcohol");
    private static readonly FluidMixture Sample = FluidMixture.Of(new Dictionary<FluidKey, long> { [Water] = 301, [Alcohol] = 101 });
    private static readonly FluidPartitionConfig Partition = FluidPartitionConfig.Of(9, new[] { (0, Rule(0)), (1, Rule(1)) }, 2);

    [TestCase("write", false, false)]
    [TestCase("readback", false, false)]
    [TestCase("readback", true, false)]
    [TestCase("readback", false, true)]
    public void Deposit_BindingSetupFails_RefundsEachComponentAndOnlyRemovesVerifiedEmptyTail(string fault,
        bool failRollback, bool unknownContents)
    {
        using var events = new CellEvents();
        var cell = NewCell();
        var existing = AddBucket(cell, Sample);
        var before = FluidBucketBinding.None.Bind(0, 1);
        Assert.That(FluidCellTags.TryWriteBindings(cell, before), Is.True);
        var tail = NewBucket();
        var writes = 0;
        var badRead = false;
        cell.BeforeTagWrite = key =>
        {
            if (key != FluidCellTags.BindingsTag) return;
            writes++;
            if ((writes == 1 && fault == "write") || (writes == 2 && failRollback)) throw new InvalidOperationException("injected tag write");
            badRead = writes == 1;
            if (writes == 1 && unknownContents) tail.TestUnknownLiquid = true;
        };
        cell.ReadTag = (key, value) =>
        {
            if (key != FluidCellTags.BindingsTag || !badRead) return value;
            badRead = false;
            return value.SetString("invalid readback");
        };
        var endpoint = new Container(Sample);
        var version = events.Baseline(cell);
        var (scene, target) = Open(cell, endpoint, () => tail);

        var result = Deposit(scene, target);

        Assert.That(writes, Is.EqualTo(2));
        Assert.That(endpoint.Contents, Is.EqualTo(Sample));
        foreach (var key in Sample.Keys)
            Assert.That(endpoint.Contents.Get(key) + existing.TestLiquid.Get(key) + tail.TestLiquid.Get(key), Is.EqualTo(2 * Sample.Get(key)));
        var protect = failRollback || unknownContents;
        Assert.That(result.Outcome, Is.EqualTo(protect ? FluidTransferOutcome.Uncertain : FluidTransferOutcome.Restored));
        Assert.That(result.CellChanged, Is.EqualTo(protect));
        Assert.That(CellHealth.Get(cell).Status, Is.EqualTo(protect ? CellHealthStatus.Protected : CellHealthStatus.Available));
        Assert.That(CellInventoryFixture.Tabs(cell).count, Is.EqualTo(protect ? 3 : 2));
        Assert.That(FluidCellTags.TryReadBindings(cell, out var actual), Is.True);
        Assert.That(actual, Is.EqualTo(failRollback ? before.Bind(1, 2) : before));
        Assert.That(FluidBucketPort.BucketOn(cell, 1), Is.SameAs(existing));
        Assert.That(FluidBucketPort.BucketOn(cell, 2), Is.SameAs(protect ? tail : null));
        Assert.That(tail.Destroyed, Is.EqualTo(!protect));
        events.AssertChanges(cell, version, protect ? 1 : 0);
        if (protect) CellHealth.Set(cell, CellHealthState.Available, notify: false);
    }

    [Test]
    public void Deposit_LayoutWriteFailsAfterAttachment_RestoresOriginalPageSetAndSource()
    {
        using var events = new CellEvents();
        var cell = NewCell();
        var existing = AddBucket(cell, Sample);
        var binding = FluidBucketBinding.None.Bind(0, 1);
        Assert.That(FluidCellTags.TryWriteBindings(cell, binding), Is.True);
        Assert.That(CellTags.TryReadLayout(cell, out var layout), Is.True);
        var sawAttachedPage = false;
        cell.BeforeTagWrite = key =>
        {
            if (key != CellTags.LayoutTag) return;
            sawAttachedPage = CellInventoryFixture.Tabs(cell).count == 3;
            throw new InvalidOperationException("injected layout write failure");
        };
        var tail = NewBucket();
        var endpoint = new Container(Sample);
        var version = events.Baseline(cell);
        var (scene, target) = Open(cell, endpoint, () => tail);

        var result = Deposit(scene, target);

        Assert.That(sawAttachedPage, Is.True);
        Assert.That(result.Outcome, Is.EqualTo(FluidTransferOutcome.Restored));
        Assert.That(endpoint.Contents, Is.EqualTo(Sample));
        Assert.That(existing.TestLiquid, Is.EqualTo(Sample));
        Assert.That(tail.TestLiquid.IsEmpty && tail.Destroyed, Is.True);
        Assert.That(CellInventoryFixture.Tabs(cell).count, Is.EqualTo(2));
        Assert.That(CellTags.HasLayout(cell, layout!) && CellPages.IsComplete(cell), Is.True);
        Assert.That(FluidCellTags.TryReadBindings(cell, out var actual) && binding.Equals(actual), Is.True);
        Assert.That(FluidBucketPort.BucketOn(cell, 1), Is.SameAs(existing));
        Assert.That(CellHealth.Get(cell).Status, Is.EqualTo(CellHealthStatus.Available));
        events.AssertChanges(cell, version, 0);
    }

    [Test]
    public void Deposit_NonTargetBucketBecomesUnreadableAfterDebit_RefundsSourceAndProtectsCell()
    {
        using var events = new CellEvents();
        var cell = NewCell();
        var existing = AddBucket(cell, Sample);
        var binding = FluidBucketBinding.None.Bind(0, 1);
        Assert.That(FluidCellTags.TryWriteBindings(cell, binding), Is.True);
        var endpoint = new Container(Sample) { AfterWrite = () => existing.TestUnknownLiquid = true };
        var version = events.Baseline(cell);
        var (scene, target) = Open(cell, endpoint, () => throw new InvalidOperationException("unexpected allocation"));

        var result = Deposit(scene, target);

        Assert.That(existing.TestUnknownLiquid, Is.True);
        Assert.That(result.Outcome, Is.EqualTo(FluidTransferOutcome.Uncertain));
        Assert.That(endpoint.Contents, Is.EqualTo(Sample));
        Assert.That(existing.TestLiquid, Is.EqualTo(Sample));
        Assert.That(CellInventoryFixture.Tabs(cell).count, Is.EqualTo(2));
        Assert.That(FluidCellTags.TryReadBindings(cell, out var actual) && binding.Equals(actual), Is.True);
        Assert.That(CellHealth.Get(cell).Status, Is.EqualTo(CellHealthStatus.Protected));
        events.AssertChanges(cell, version, 1);
        CellHealth.Set(cell, CellHealthState.Available, notify: false);
    }

    [TestCase(true)]
    [TestCase(false)]
    public void Deposit_OnlySettledCellChangesAdvanceRevision(bool containerFault)
    {
        using var events = new CellEvents();
        var cell = NewCell();
        var endpoint = new Container(Sample) { FaultDebitAndRestore = containerFault };
        var version = events.Baseline(cell);
        var (scene, target) = Open(cell, endpoint, NewBucket);

        var result = Deposit(scene, target);

        Assert.That(result.Outcome, Is.EqualTo(containerFault ? FluidTransferOutcome.Uncertain : FluidTransferOutcome.Moved));
        Assert.That(result.CellChanged, Is.EqualTo(!containerFault));
        Assert.That(CellHealth.Get(cell).Status, Is.EqualTo(CellHealthStatus.Available));
        Assert.That(CellInventoryFixture.Tabs(cell).count, Is.EqualTo(containerFault ? 1 : 2));
        if (!containerFault) Assert.That(FluidBucketPort.BucketOn(cell, 1)!.TestLiquid, Is.EqualTo(Sample));
        events.AssertChanges(cell, version, containerFault ? 0 : 1);
    }

    [Test]
    public void Deposit_LiquidWriteThrowsAfterApplying_DoesNotRefund()
    {
        using var events = new CellEvents();
        var cell = NewCell();
        var bucket = NewBucket();
        bucket.AfterTestLiquidWrite = () => throw new InvalidOperationException("injected failure after liquid write");
        var endpoint = new Container(Sample);
        var version = events.Baseline(cell);
        var (scene, target) = Open(cell, endpoint, () => bucket);

        var result = Deposit(scene, target);

        Assert.That(result.Outcome, Is.EqualTo(FluidTransferOutcome.Uncertain));
        Assert.That(endpoint.Contents, Is.EqualTo(FluidMixture.Empty));
        Assert.That(bucket.TestLiquid, Is.EqualTo(Sample));
        Assert.That(CellHealth.Get(cell).Status, Is.EqualTo(CellHealthStatus.Protected));
        events.AssertChanges(cell, version, 1);
        CellHealth.Set(cell, CellHealthState.Available, notify: false);
    }

    [Test]
    public void Deposit_UsesNewBindingAfterAnEarlierRead()
    {
        var cell = NewCell();
        var first = AddBucket(cell, Sample);
        var second = AddBucket(cell, Sample);
        var before = FluidBucketBinding.None.Bind(0, 1).Bind(1, 2);
        Assert.That(FluidCellTags.TryWriteBindings(cell, before), Is.True);
        var (scene, target) = Open(cell, new Container(Sample), NewBucket);
        var views = new List<FluidBucketView>();
        scene.Cells[0].Storage.GetAvailableBuckets(views);
        Assert.That(views, Has.Count.EqualTo(2));

        var latest = FluidBucketBinding.None.Bind(0, 2).Bind(1, 1);
        Assert.That(FluidCellTags.TryWriteBindings(cell, latest), Is.True);
        var result = Deposit(scene, target);

        Assert.That(result.Outcome, Is.EqualTo(FluidTransferOutcome.Moved));
        Assert.That(first.TestLiquid.SameAmounts(Sample.Plus(Sample)), Is.True);
        Assert.That(second.TestLiquid, Is.EqualTo(Sample));
        Assert.That(FluidCellTags.TryReadBindings(cell, out var actual), Is.True);
        Assert.That(actual, Is.EqualTo(latest));
    }

    [Test]
    public void GetCellInventory_PreviewExcludesInvalidCellWithoutChangingHealthOrRevisions()
    {
        using var events = new CellEvents();
        var cell = NewCell();
        var handler = FluidCellHandler.Instance;
        var diagnostics = Diagnostics();
        Assert.That(handler.GetCellInventory(cell, new CellMountContext(diagnostics)), Is.Not.Null);
        cell.ModifyTag(FluidCellTags.BindingsTag, tag => tag.Enable().SetString("invalid"));
        var version = events.Baseline(cell);

        Assert.That(handler.GetCellInventory(cell, new CellMountContext(diagnostics)), Is.Null);
        Assert.That(CellHealth.Get(cell).Status, Is.EqualTo(CellHealthStatus.Available));
        events.AssertChanges(cell, version, 0);

        var commit = new CellMountContext(diagnostics, protectInvalidFluidRecord: true);
        Assert.That(handler.GetCellInventory(cell, commit), Is.Null);
        Assert.That(handler.GetCellInventory(cell, commit), Is.Null);
        Assert.That(CellHealth.Get(cell).Status, Is.EqualTo(CellHealthStatus.Protected));
        events.AssertChanges(cell, version, 1);
        CellHealth.Set(cell, CellHealthState.Available, notify: false);
    }

    [Test]
    public void ReadAll_LargeCellParsesBindingsOncePerPassAndDoesNotReuseAnOldSnapshot()
    {
        const int count = FluidPartitionCodec.MaxSlotLines;
        var cell = NewCell();
        var partition = FluidPartitionConfig.Of(count, Enumerable.Range(0, count).Select(index => (index, Rule(index))), count);
        var geometry = PageGeometry.Bucket(new BoundingSize(1, 2));
        var tabs = CellInventoryFixture.Tabs(cell);
        for (var index = 0; index < count; index++)
            CellPages.AddPage(tabs, geometry).Place(NewBucket(Sample));
        Assert.That(LayoutDescriptor.TryParse($"A;B1x2*{count}", out var layout), Is.True);
        CellTags.WriteLayout(cell, layout!);
        var bindings = string.Join(";", Enumerable.Range(0, count).Select(index => $"{index}:{index + 1}")) + "|";
        cell.ModifyTag(FluidCellTags.BindingsTag, tag => tag.Enable().SetString(bindings));
        var parses = 0;
        cell.ReadTag = (key, value) => { if (key == FluidCellTags.BindingsTag) parses++; return value; };

        var watch = Stopwatch.StartNew();
        Assert.That(FluidCellTags.TryReadBindings(cell, out var binding), Is.True);
        Assert.That(FluidCellAudit.Check(FluidCellSchema.Current, partition, binding, FluidBucketPort.ReadFacts(cell, layout!)), Is.Null);
        TestContext.Progress.WriteLine($"Synthetic audit of {count} bucket pages: {watch.Elapsed.TotalMilliseconds:F1} ms, {parses} binding parses.");
        Assert.That(parses, Is.EqualTo(1));

        parses = 0;
        var storage = new FluidCellInventory(FluidCellUsage.Of(Tier), partition, new FluidBucketPort(cell, NewBucket, Diagnostics()),
            CellWriteState.Writable);
        var read = new List<FluidBucketView>();
        storage.GetAvailableBuckets(read);
        Assert.That(read, Has.Count.EqualTo(count));
        Assert.That(parses, Is.EqualTo(1));
        cell.ModifyTag(FluidCellTags.BindingsTag, tag => tag.Enable().SetString("invalid"));
        var result = storage.Insert(Sample, Sample.Total, new FluidSlotRef(0), mayMix: true, Actionable.Modulate, Source);
        Assert.That(result.Reason, Is.EqualTo(FluidStoreReason.Uncertain));
        Assert.That(result.LiquidWriteUncertain, Is.False);
        Assert.That(FluidBucketPort.BucketOn(cell, 1)!.TestLiquid, Is.EqualTo(Sample));
    }

    [Test]
    public void Inventory_SlotBeyondOneBucket_KeepsItsBucketsOnSeveralPagesAndReleasesTheLastOne()
    {
        const long litre = FluidKeys.Litre;
        var cell = NewCell();
        var usage = FluidCellUsage.Of(StorageTier.All[StorageTier.All.Count - 1]);
        var storage = new FluidCellInventory(usage, Partition, new FluidBucketPort(cell, NewBucket, Diagnostics()), CellWriteState.Writable);
        var offered = FluidMixture.Of(new Dictionary<FluidKey, long> { [Water] = 1_875 * litre, [Alcohol] = 625 * litre });
        var slot = new FluidSlotRef(0);

        var stored = storage.Insert(offered, offered.Total, slot, mayMix: true, Actionable.Modulate, Source);

        Assert.That((stored.Inserted, stored.Reason), Is.EqualTo((offered.Total, FluidStoreReason.None)));
        Assert.That(FluidCellTags.TryReadBindings(cell, out var binding) ? binding!.Format() : null, Is.EqualTo("0:1,2|"));
        Assert.That(FluidBucketPort.BucketOn(cell, 1)!.TestLiquid.Total, Is.EqualTo(1_250 * litre));
        Assert.That(FluidBucketPort.BucketOn(cell, 2)!.TestLiquid.Total, Is.EqualTo(1_250 * litre));
        Assert.That(FluidCellRestore.Check(cell), Is.Null);

        var taken = storage.Extract(slot, 1_000 * litre, Actionable.Modulate, Source);

        Assert.That((taken.Extracted, taken.Reason), Is.EqualTo((1_000 * litre, FluidStoreReason.None)));
        Assert.That(FluidCellTags.TryReadBindings(cell, out binding) ? binding!.Format() : null, Is.EqualTo("0:1|2"));
        Assert.That(FluidBucketPort.BucketOn(cell, 1)!.TestLiquid.Total, Is.EqualTo(1_500 * litre));
        Assert.That(FluidBucketPort.BucketOn(cell, 2)!.TestLiquid.IsEmpty, Is.True);
        Assert.That(taken.Moved.Plus(FluidBucketPort.BucketOn(cell, 1)!.TestLiquid).SameAmounts(offered), Is.True);
        Assert.That(FluidCellRestore.Check(cell), Is.Null);
    }

    [Test]
    public void Inventory_ReleaseWithASpareKept_RemovesThePageAndRenumbersLaterPages()
    {
        const long litre = FluidKeys.Litre;
        var cell = NewCell();
        var usage = FluidCellUsage.Of(StorageTier.All[StorageTier.All.Count - 1]);
        var storage = new FluidCellInventory(usage, Partition, new FluidBucketPort(cell, NewBucket, Diagnostics()), CellWriteState.Writable);
        var offered = FluidMixture.Of(new Dictionary<FluidKey, long> { [Water] = 1_875 * litre, [Alcohol] = 625 * litre });
        string? Bindings() => FluidCellTags.TryReadBindings(cell, out var binding) ? binding!.Format() : null;

        Assert.That(storage.Insert(offered, offered.Total, new FluidSlotRef(0), mayMix: true, Actionable.Modulate, Source).Reason,
            Is.EqualTo(FluidStoreReason.None));
        Assert.That(storage.Insert(offered, offered.Total, new FluidSlotRef(1), mayMix: true, Actionable.Modulate, Source).Reason,
            Is.EqualTo(FluidStoreReason.None));
        Assert.That(storage.Extract(new FluidSlotRef(1), 1_000 * litre, Actionable.Modulate, Source).Reason, Is.EqualTo(FluidStoreReason.None));
        Assert.That(Bindings(), Is.EqualTo("0:1,2;1:3|4"));

        var taken = storage.Extract(new FluidSlotRef(0), 1_000 * litre, Actionable.Modulate, Source);

        Assert.That((taken.Extracted, taken.Reason), Is.EqualTo((1_000 * litre, FluidStoreReason.None)));
        Assert.That(Bindings(), Is.EqualTo("0:1;1:2|3"));
        Assert.That(CellPages.Pages(cell).Count, Is.EqualTo(4));
        Assert.That(FluidBucketPort.BucketOn(cell, 1)!.TestLiquid.Total, Is.EqualTo(1_500 * litre));
        Assert.That(FluidBucketPort.BucketOn(cell, 2)!.TestLiquid.Total, Is.EqualTo(1_500 * litre));
        Assert.That(FluidBucketPort.BucketOn(cell, 3)!.TestLiquid.IsEmpty, Is.True);
        Assert.That(FluidCellRestore.Check(cell), Is.Null);
    }

    private static FluidRuleSlot Rule(int id) => FluidRuleSlot.FromSample(id, Sample, "mix");

    private static GameItem NewCell()
    {
        var cell = CellInventoryFixture.Create();
        cell.identifier = CellFamily.Fluids.CellId(Tier);
        FluidCellTags.WriteNew(cell);
        Assert.That(FluidCellTags.TryWritePartition(cell, Partition), Is.True);
        return cell;
    }

    private static GameItem AddBucket(GameItem cell, FluidMixture mixture)
    {
        Assert.That(CellPages.TryAppendBucketPage(cell, PageGeometry.Bucket(new BoundingSize(1, 2))), Is.True);
        var bucket = NewBucket(mixture);
        CellPages.PageAt(cell, CellInventoryFixture.Tabs(cell).count - 1)!.Place(bucket);
        return bucket;
    }

    private static GameItemElement NewBucket() => NewBucket(FluidMixture.Empty);

    private static GameItemElement NewBucket(FluidMixture mixture) =>
        new(FluidBucketItem.ItemId) { AllowDetachedDestroy = true, TestLiquid = mixture };

    private static (FluidTransferScene Scene, FluidBucketTarget Target) Open(GameItem cell, Container endpoint, Func<GameItem> create)
    {
        var token = FluidCellTokens.Of(cell);
        var inventory = new FluidCellInventory(FluidCellUsage.Of(Tier), Partition, new FluidBucketPort(cell, create, Diagnostics()),
            CellWriteState.Writable);
        return (new FluidTransferScene(true, endpoint, new[] { new FluidCellMount(token, inventory, 0) }, FluidCellSettlement.Guard),
            new FluidBucketTarget(token, new FluidSlotRef(1)));
    }

    private static FluidTransferResult Deposit(FluidTransferScene scene, FluidBucketTarget target) =>
        FluidCellSettlement.Execute(new FluidTransferService(new FluidOperationLedger(), Source),
            new FluidTransferRequest(1, FluidTransferKind.Deposit, target, Sample.Total), scene);

    private static CellDiagnostics Diagnostics()
    {
        var categories = new LogCategories();
        var category = categories.Register("log_cell", null, "cell", LogVerbosity.Warning, true);
        categories.Freeze();
        return new CellDiagnostics(new DiagnosticLogger(categories, _ => new LogCategorySettings(false, LogVerbosity.Warning), (_, _) => { }), category);
    }

    private sealed class Container : IFluidEndpoint
    {
        private int _writes;
        internal Container(FluidMixture contents) => Contents = contents;
        internal FluidMixture Contents { get; private set; }
        internal bool FaultDebitAndRestore { get; init; }
        internal Action? AfterWrite { get; init; }
        public FluidMixture Read() => Contents;
        public long GetCapacity() => 50_000_000;
        public FluidWriteOutcome Write(FluidMixture next)
        {
            if (FaultDebitAndRestore && _writes++ > 0) return FluidWriteOutcome.Refused;
            Contents = next;
            AfterWrite?.Invoke();
            return FaultDebitAndRestore ? FluidWriteOutcome.Mismatch : FluidWriteOutcome.Written;
        }
    }

    private sealed class CellEvents : IDisposable
    {
        private readonly StorageEventBus _bus = new(error => Assert.Fail(error));
        private readonly StorageEventBus? _previous = CellChangeEvents.Bus;
        private readonly IDisposable _subscription;
        private readonly List<GameItem> _events = new();

        internal CellEvents()
        {
            CellChangeEvents.Bus = _bus;
            _subscription = _bus.Subscribe<CellContentsChanged>(change => _events.Add(change.Cell));
        }

        internal (long Cell, long Global) Baseline(GameItem cell)
        {
            _events.Clear();
            return (BasicCellHandler.Instance.Version(cell), FluidCellTokens.Revision);
        }

        internal void AssertChanges(GameItem cell, (long Cell, long Global) before, int count)
        {
            Assert.That(_events, Is.EqualTo(Enumerable.Repeat(cell, count)));
            Assert.That(BasicCellHandler.Instance.Version(cell), Is.EqualTo(before.Cell + count));
            Assert.That(FluidCellTokens.Revision, Is.EqualTo(before.Global + count));
        }

        public void Dispose()
        {
            _subscription.Dispose();
            CellChangeEvents.Bus = _previous;
            _bus.Dispose();
        }
    }
}
