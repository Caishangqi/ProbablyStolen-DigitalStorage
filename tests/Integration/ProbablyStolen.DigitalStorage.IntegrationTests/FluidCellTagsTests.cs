using NUnit.Framework;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage.Fluids;
using ProbablyStolen.DigitalStorage.Platform.Client;
using ProbablyStolen.DigitalStorage.Platform.Storage;

namespace ProbablyStolen.DigitalStorage.IntegrationTests;

[TestFixture]
public sealed class FluidCellTagsTests
{
    [Test]
    public void UnsafeBindingWriteLeavesPreviousTagAndDoesNotCallNativeWrite()
    {
        var cell = new GameItem(CellFamily.Fluids.CellId(StorageTier.All[0]));
        FluidCellTags.WriteNew(cell);
        var writes = cell.TagWrites;
        var invalid = FluidBucketBinding.None.Bind(0, LayoutDescriptor.MaxPages);
        Assert.That(FluidCellTags.TryWriteBindings(cell, invalid), Is.False);
        Assert.That(cell.TagWrites, Is.EqualTo(writes));
        Assert.That(FluidCellTags.TryReadBindings(cell, out var read), Is.True);
        Assert.That(read, Is.EqualTo(FluidBucketBinding.None));
    }

    [Test]
    public void WriteNewMarksAFluidCellWithTheCurrentFormatAndNoBuckets()
    {
        var cell = new GameItem(CellFamily.Fluids.HousingId);
        Assert.That(FluidCellTags.IsFluid(cell), Is.False);
        Assert.That(FluidCellTags.ReadSchema(cell), Is.Null);
        Assert.That(FluidCellTags.TryReadBindings(cell, out _), Is.False);

        FluidCellTags.WriteNew(cell);

        Assert.That(FluidCellTags.IsFluid(cell), Is.True);
        Assert.That(FluidCellTags.ReadSchema(cell), Is.EqualTo(FluidCellSchema.Current));
        Assert.That(FluidCellTags.TryReadBindings(cell, out var binding), Is.True);
        Assert.That(binding, Is.EqualTo(FluidBucketBinding.None));
        Assert.That(FluidCellTags.HasPartition(cell), Is.False);
    }

    [Test]
    public void AMissingPartitionReadsAsEmptyAndAWrittenOneRoundTrips()
    {
        var cell = new GameItem(CellFamily.Fluids.CellId(StorageTier.All[0]));
        Assert.That(FluidCellTags.TryReadPartition(cell, 9, out var empty), Is.True);
        Assert.That(empty!.IsEmpty, Is.True);

        FluidCellTags.TryWritePartition(cell, FluidPartitionConfig.Empty(9));
        Assert.That(FluidCellTags.HasPartition(cell), Is.False);
        Assert.That(FluidCellTags.TryReadPartition(cell, 9, out var read), Is.True);
        Assert.That(read!.IsEmpty, Is.True);
    }

    [Test]
    public void UnreadableValuesAreReportedAndKept()
    {
        var cell = new GameItem(CellFamily.Fluids.CellId(StorageTier.All[0]));
        cell.ModifyTag(FluidCellTags.PartitionTag, state => state.Enable().SetString("damaged"));
        cell.ModifyTag(FluidCellTags.BindingsTag, state => state.Enable().SetString("1:0|"));

        Assert.That(FluidCellTags.TryReadPartition(cell, 9, out _), Is.False);
        Assert.That(FluidCellTags.HasPartition(cell), Is.True, "an unreadable partition must still block disassembly");
        Assert.That(FluidCellTags.TryReadBindings(cell, out _), Is.False);
        Assert.That(cell.GetTagReadonly(FluidCellTags.PartitionTag).GetString(), Is.EqualTo("damaged"));
        Assert.That(cell.GetTagReadonly(FluidCellTags.BindingsTag).GetString(), Is.EqualTo("1:0|"));
    }

    [Test]
    public void APartitionWithOnlyLostRulesStillCounts()
    {
        var cell = new GameItem(CellFamily.Fluids.CellId(StorageTier.All[0]));
        FluidCellTags.TryWritePartition(cell, FluidPartitionConfig.Empty(9));
        var text = cell.GetTagReadonly(FluidCellTags.PartitionTag).GetString();
        cell.ModifyTag(FluidCellTags.PartitionTag, state => state.Enable().SetString(text + "\n!!\trule\t1\tx"));

        Assert.That(FluidCellTags.TryReadPartition(cell, 9, out var config) && config!.IsEmpty, Is.True);
        Assert.That(FluidCellTags.HasPartition(cell), Is.True);
    }

    [Test]
    public void BindingsRoundTrip()
    {
        var cell = new GameItem(CellFamily.Fluids.CellId(StorageTier.All[0]));
        var binding = FluidBucketBinding.None.Bind(3, 1).Bind(0, 2).Release(0, out _);
        FluidCellTags.TryWriteBindings(cell, binding);
        Assert.That(FluidCellTags.TryReadBindings(cell, out var read), Is.True);
        Assert.That(read, Is.EqualTo(binding));
    }

    [Test]
    public void AssemblyAuditAcceptsAFluidCellOnlyWithItsOwnTier()
    {
        var cell = CellInventoryFixture.Create();
        var tier = StorageTier.All[0];
        cell.identifier = CellFamily.Fluids.CellId(tier);
        Assert.That(BasicCellHandler.Instance.IsAssemblyConsistent(cell), Is.True);
        Assert.That(BasicCellHandler.Instance.IsCell(cell), Is.False, "fluid cells are not mounted as item cells");

        cell.identifier = CellFamily.Fluids.CellId(StorageTier.All[1]);
        Assert.That(BasicCellHandler.Instance.IsAssemblyConsistent(cell), Is.False);

        var component = CellContentWindow.Component(cell)!;
        Assert.That(component.parentInventory.Expel(component), Is.True);
        cell.identifier = CellFamily.Fluids.HousingId;
        Assert.That(BasicCellHandler.Instance.IsAssemblyConsistent(cell), Is.True);
    }

    [Test]
    public void ThePartitionOfAnEarlierVersionIsReadUntilRecordsAreWrittenAndNeverChanged()
    {
        const string Previous = "next=0";
        var cell = new GameItem(CellFamily.Fluids.CellId(StorageTier.All[0]));
        FluidCellTags.WriteNew(cell);
        cell.ModifyTag(FluidCellTags.PreviousPartitionTag, state => state.Enable().SetString(Previous));
        Assert.That(FluidCellTags.TryReadPartition(cell, 9, out var read), Is.True);

        var rule = new FluidRuleSlot(0, System.Array.Empty<FluidCondition>(), "any");
        Assert.That(read!.TryAdd(0, _ => rule, out var edited, out _), Is.True);
        Assert.That(FluidCellTags.TryWritePartition(cell, edited), Is.True);

        Assert.That(cell.GetTagReadonly(FluidCellTags.PreviousPartitionTag).GetString(), Is.EqualTo(Previous));
        Assert.That(FluidCellTags.TryReadPartition(cell, 9, out var current), Is.True);
        Assert.That(current!.Slots, Has.Count.EqualTo(1));
    }
}
