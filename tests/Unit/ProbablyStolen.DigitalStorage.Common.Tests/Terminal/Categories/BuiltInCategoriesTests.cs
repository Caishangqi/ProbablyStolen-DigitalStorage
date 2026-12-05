using System.Linq;
using NUnit.Framework;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage.Partition;
using ProbablyStolen.DigitalStorage.Common.Domain.Terminal.Categories;

namespace ProbablyStolen.DigitalStorage.Common.Tests.Terminal.Categories;

[TestFixture]
public sealed class BuiltInCategoriesTests
{
    [Test]
    public void Create_PutsMajorTypesFirstThenTheRestInOrderWithoutRepeats()
    {
        var categories = BuiltInCategories.Create(new[] { "FOOD", "TOOL", "DRUG", "", "TOOL", "WEAPON" },
            new[] { "WEAPON", "DRUG", "WEAPON" });

        Assert.That(categories.Select(category => category.Type), Is.EqualTo(new[] { "WEAPON", "DRUG", "FOOD", "TOOL" }));
        Assert.That(categories.Select(category => category.Id),
            Is.EqualTo(new[] { "type:WEAPON", "type:DRUG", "type:FOOD", "type:TOOL" }));
    }

    [Test]
    public void EachBuiltIn_IsOneTypeContainsRule()
    {
        var category = BuiltInCategories.Create(new[] { "FOOD" }, System.Array.Empty<string>()).Single();

        Assert.That(category.Kind, Is.EqualTo(TerminalCategoryKind.BuiltIn));
        Assert.That(category.Name, Is.Null);
        Assert.That(category.IsAvailable, Is.True);
        var condition = category.Rules.Single().Conditions.Single();
        Assert.That(condition.FieldId, Is.EqualTo(PartitionFieldRegistry.Type));
        Assert.That(condition.Operator, Is.EqualTo(PartitionOperator.Contains));
        Assert.That(condition.Target!.Text, Is.EqualTo("FOOD"));
    }

    [Test]
    public void CustomIds_CannotTakeTheBuiltInPrefix()
    {
        Assert.Throws<System.ArgumentException>(new System.Action(() =>
            TerminalCategory.Custom("type:FOOD", "Food", 0x4CD964, System.Array.Empty<PartitionRule>())));
    }
}
