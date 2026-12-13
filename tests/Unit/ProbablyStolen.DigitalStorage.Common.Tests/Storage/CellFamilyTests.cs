using System.Linq;
using NUnit.Framework;
using ProbablyStolen.DigitalStorage.Api.Stacks;
using ProbablyStolen.DigitalStorage.Common.Domain.Machines;
using ProbablyStolen.DigitalStorage.Common.Domain.Recipes;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage.Fluids;

namespace ProbablyStolen.DigitalStorage.Common.Tests.Storage;

[TestFixture]
public sealed class CellFamilyTests
{
    private static readonly StorageCellDisassemblyRecipe Recipe = new(new StorageComponent());

    [Test]
    public void Families_KeepItemIdentitiesAndAddDistinctFluidOnes()
    {
        Assert.That(CellFamily.All, Is.EqualTo(new[] { CellFamily.Items, CellFamily.Fluids }));
        Assert.That(CellFamily.Items.HousingId, Is.EqualTo(StorageCellDisassemblyRecipe.HousingId));
        Assert.That(CellFamily.Fluids.HousingId, Is.EqualTo("digital_storage.item_fluid_cell_housing"));
        Assert.That(CellFamily.Items.KeyType, Is.EqualTo(KeyType.Items()));
        Assert.That(CellFamily.Fluids.KeyType, Is.EqualTo(KeyType.Fluids()));
        foreach (var tier in StorageTier.All)
        {
            Assert.That(CellFamily.Items.CellId(tier), Is.EqualTo(tier.CellId));
            Assert.That(CellFamily.Fluids.CellId(tier), Is.EqualTo("digital_storage.item_fluid_storage_cell_" + tier.Name));
            Assert.That(CellFamily.Fluids.CellId(tier), Is.EqualTo(FluidCellUsage.Of(tier).CellId));
            Assert.That(CellFamily.OfCell(CellFamily.Fluids.CellId(tier)), Is.SameAs(CellFamily.Fluids));
            Assert.That(CellFamily.Fluids.TierOfCell(CellFamily.Fluids.CellId(tier)), Is.SameAs(tier));
            Assert.That(CellFamily.Items.TierOfCell(CellFamily.Fluids.CellId(tier)), Is.Null);
        }

        var all = StorageTier.All.SelectMany(tier => CellFamily.All.Select(family => family.CellId(tier)))
            .Concat(CellFamily.All.Select(family => family.HousingId)).ToArray();
        Assert.That(all.Distinct().Count(), Is.EqualTo(all.Length));
    }

    [Test]
    public void Of_FindsHousingsAndCellsOnly()
    {
        Assert.That(CellFamily.Of(StorageCellDisassemblyRecipe.HousingId), Is.SameAs(CellFamily.Items));
        Assert.That(CellFamily.Of(FluidCellUsage.HousingId), Is.SameAs(CellFamily.Fluids));
        Assert.That(CellFamily.OfHousing(StorageTier.All[0].CellId), Is.Null);
        Assert.That(CellFamily.OfCell(FluidCellUsage.HousingId), Is.Null);
        Assert.That(CellFamily.Of(StorageTier.All[0].ComponentId), Is.Null);
        Assert.That(CellFamily.Of(null), Is.Null);
        Assert.That(CellFamily.Of("digital_storage.item_fluid_storage_cell_128k"), Is.Null);
    }

    [Test]
    public void Recipe_AssemblesSharedComponentsIntoEitherHousing()
    {
        var component = StorageTier.All[2].ComponentId;
        foreach (var family in CellFamily.All)
        {
            Assert.That(Recipe.CanAssemble(family.HousingId, 1, component, 1, 1, 2, false, false), Is.True);
            Assert.That(Recipe.IsHousing(family.HousingId, 1, false), Is.True);
            Assert.That(Recipe.CanAssemble(family.HousingId, 1, component, 1, 1, 2, true, false), Is.False);
            Assert.That(Recipe.CanAssemble(family.HousingId, 1, component, 1, 1, 2, false, true), Is.False);
        }
    }

    [Test]
    public void Recipe_RequiresTheExactTierInAFluidCell()
    {
        foreach (var tier in StorageTier.All)
        {
            var cell = CellFamily.Fluids.CellId(tier);
            Assert.That(Recipe.IsComplete(cell, 1, tier.ComponentId, 1), Is.True);
            foreach (var other in StorageTier.All.Where(other => other != tier))
                Assert.That(Recipe.IsComplete(cell, 1, other.ComponentId, 1), Is.False);
            Assert.That(Recipe.IsComplete(cell, 2, tier.ComponentId, 1), Is.False);
            Assert.That(Recipe.IsComplete(cell, 1, tier.ComponentId, 2), Is.False);
        }
    }

    [Test]
    public void Recipe_RefusesFluidDisassemblyWhileTheCellHoldsLiquidOrRules()
    {
        var tier = StorageTier.All[0];
        var cell = CellFamily.Fluids.CellId(tier);
        Assert.That(Recipe.CanDisassemble(cell, 1, tier.ComponentId, 1, false, false, storageEmpty: true), Is.True);
        Assert.That(Recipe.CanDisassemble(cell, 1, tier.ComponentId, 1, false, false, storageEmpty: false), Is.False);
        Assert.That(Recipe.CanDisassemble(cell, 1, tier.ComponentId, 1, false, false, storageEmpty: true,
            hasRules: true), Is.False);
    }
}
