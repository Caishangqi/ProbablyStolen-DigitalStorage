using NUnit.Framework;
using ProbablyStolen.DigitalStorage.Api.Stacks;

namespace ProbablyStolen.DigitalStorage.Api.Core.Tests;

[TestFixture]
public sealed class KeyTypeTests
{
    [Test]
    public void GetAll_ListsItemsThenFluids()
    {
        Assert.That(KeyTypes.GetAll(), Is.EqualTo(new KeyType[] { KeyType.Items(), KeyType.Fluids() }));
        Assert.That(KeyTypes.Get("items"), Is.SameAs(KeyType.Items()));
        Assert.That(KeyTypes.Get("fluids"), Is.SameAs(KeyType.Fluids()));
        Assert.That(KeyTypes.Get("energy"), Is.Null);
    }

    [Test]
    public void Contains_UsesTheKeysOwnType()
    {
        var item = new ItemKey("item.apple");
        var fluid = FluidKey.Of("water");

        Assert.That(KeyType.Items().Contains(item), Is.True);
        Assert.That(KeyType.Items().Contains(fluid), Is.False);
        Assert.That(KeyType.Fluids().Contains(fluid), Is.True);
        Assert.That(KeyType.Fluids().Contains(null), Is.False);
        Assert.That(KeyType.Fluids().Contains(new DisplayOnlyFluidKey()), Is.True);
    }

    [Test]
    public void TryCast_ReturnsTheKeyOnlyForItsType()
    {
        var fluid = FluidKey.Of("water");

        Assert.That(KeyType.Fluids().TryCast<FluidKey>(fluid), Is.SameAs(fluid));
        Assert.That(KeyType.Items().TryCast<FluidKey>(fluid), Is.Null);
        Assert.That(KeyType.Fluids().TryCast<FluidKey>(new DisplayOnlyFluidKey()), Is.Null);
    }

    [Test]
    public void Units_MatchTheStorageModel()
    {
        Assert.That(KeyType.Items().GetAmountPerByte(), Is.EqualTo(8));
        Assert.That(KeyType.Items().GetUnitSymbol(), Is.Empty);
        Assert.That(KeyType.Fluids().GetAmountPerByte(), Is.EqualTo(100_000));
        Assert.That(KeyType.Fluids().GetAmountPerUnit(), Is.EqualTo(1_000_000));
        Assert.That(KeyType.Fluids().GetAmountPerOperation(), Is.EqualTo(1_000));
        Assert.That(FluidKey.Of("water").GetUnitSymbol(), Is.EqualTo("L"));
    }

    [Test]
    public void Matches_ComparesTheStackKey()
    {
        var water = FluidKey.Of("water");

        Assert.That(water.Matches(new GenericStack(FluidKey.Of("water"), 5)), Is.True);
        Assert.That(water.Matches(new GenericStack(FluidKey.Of("alcohol"), 5)), Is.False);
        Assert.That(water.Matches(null), Is.False);
        Assert.That(new GenericStack(water, 5), Is.EqualTo(new GenericStack(FluidKey.Of("water"), 5)));
    }

    private sealed class DisplayOnlyFluidKey : Key
    {
        public override KeyType GetKeyType() => KeyType.Fluids();

        public override string GetPrimaryKey() => "bucket";

        public override string GetId() => "bucket";
    }
}
