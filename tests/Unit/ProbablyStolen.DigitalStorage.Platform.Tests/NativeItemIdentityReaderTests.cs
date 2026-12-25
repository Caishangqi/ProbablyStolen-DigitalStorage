using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using NUnit.Framework;
using ProbablyStolen.DigitalStorage.Api.Stacks;
using ProbablyStolen.DigitalStorage.Platform.Identity;

namespace ProbablyStolen.DigitalStorage.Platform.Tests;

[TestFixture]
public sealed class NativeItemIdentityReaderTests
{
    [Test]
    public void Read_LeafDouble_ProducesTheSameCanonicalIdentityAsDetachedProjection()
    {
        var root = CreateItem("root", 1);
        root.Tags.Add(new Tag("state", enabled: true, valueInt: 4));

        var result = NativeItemIdentityReader.Read(root);
        var expected = CanonicalIdentityEncoder.Encode(new CanonicalIdentityInput(
            "root", Array.Empty<string>(), new[] { new CanonicalIdentityTag("state", "state", "state", true, valueInt: 4) },
            Array.Empty<CanonicalIdentityFeature>()));

        Assert.That(result.Status, Is.EqualTo(NativeItemIdentityReadStatus.Success));
        Assert.That(result.Failure, Is.EqualTo(NativeItemIdentityFailure.None));
        Assert.That(result.Identity, Is.EqualTo(expected));
    }

    [Test]
    public void Read_NestedGridAndFeature_PreservesOwnerAndGeometryProjection()
    {
        var root = CreateItem("root", 1);
        var child = CreateItem("child", 2);
        child.Features.Add(new Feature("feature", "", 2)
        {
            OwnerUniqueId = 2,
            PrivateFields = PrivateFields("display")
        });
        var grid = new DoubleInventory(NativeIdentityInventoryKind.Grid)
        {
            Shape = CreateShape(1, 1, new byte[] { 0 })
        };
        var window = new DoubleWindow(root);
        grid.ParentWindow = window;
        grid.Items.Add(child);
        child.ParentInventory = grid;
        grid.Children.Add(new DoubleItemGraph(child));
        window.Children.Add(new DoubleGraph(grid));
        root.ContentWindow = window;

        var result = NativeItemIdentityReader.Read(root);

        Assert.That(result.Status, Is.EqualTo(NativeItemIdentityReadStatus.Success));
        Assert.That(result.Identity!.IsCanonical, Is.True);
        Assert.That(result.Identity.CopyCanonicalState(), Is.Not.Empty);
        Assert.That(child.Features[0].OwnerUniqueId, Is.EqualTo(2));
        Assert.That(grid.Items.Single(), Is.SameAs(child));
    }

    [Test]
    public void Read_NonfiniteTagValues_ProduceAStableIdentity()
    {
        var first = CreateItem("coffee_bean", 1);
        first.Tags.Add(new Tag("ratio", enabled: true) { ValueFloatBits = 0x7fc00000U, ValueDoubleBits = 0x7ff0000000000000UL });
        var second = CreateItem("coffee_bean", 2);
        second.Tags.Add(new Tag("ratio", enabled: true) { ValueFloatBits = 0x7fc00000U, ValueDoubleBits = 0x7ff0000000000000UL });

        var a = NativeItemIdentityReader.Read(first);
        var b = NativeItemIdentityReader.Read(second);

        Assert.That(a.Status, Is.EqualTo(NativeItemIdentityReadStatus.Success));
        Assert.That(a.Identity, Is.EqualTo(b.Identity));
    }

    [Test]
    public void FindAnomalies_ListsNonfiniteValuesOfAStoredType()
    {
        var root = CreateItem("coffee_bean", 1);
        root.Tags.Add(new Tag("ratio", enabled: true) { ValueFloatBits = 0x7fc00000U });
        var clean = CreateItem("coffee_bean", 2);

        Assert.That(NativeItemIdentityReader.FindAnomalies(NativeItemIdentityReader.Read(root).Identity!),
            Is.EqualTo(new[] { ("nonfinite_value", "coffee_bean/tag:ratio") }));
        Assert.That(NativeItemIdentityReader.FindAnomalies(NativeItemIdentityReader.Read(clean).Identity!), Is.Empty);
        Assert.That(NativeItemIdentityReader.FindAnomalies(new ItemKey("coffee_bean")), Is.Empty);
    }

    [Test]
    public void Read_LoneSurrogateText_ProducesAnIdentity()
    {
        var first = CreateItem("note", 1);
        first.Tags.Add(new Tag("label", enabled: true) { ValueString = "\ud800" });
        var second = CreateItem("note", 2);
        second.Tags.Add(new Tag("label", enabled: true) { ValueString = "\udc00" });

        var a = NativeItemIdentityReader.Read(first);
        var b = NativeItemIdentityReader.Read(second);

        Assert.That(a.Status, Is.EqualTo(NativeItemIdentityReadStatus.Success));
        Assert.That(b.Status, Is.EqualTo(NativeItemIdentityReadStatus.Success));
        Assert.That(a.Identity, Is.Not.EqualTo(b.Identity));
    }

    [Test]
    public void Read_GameTemporaryFeaturesOnAChild_AreLeftOutOfTheType()
    {
        Assert.That(ReadBox(withTemporary: true).Identity, Is.EqualTo(ReadBox(withTemporary: false).Identity));

        static NativeItemIdentityReadResult ReadBox(bool withTemporary)
        {
            var root = CreateItem("box", 1);
            var child = CreateItem("bottle", 2);
            if (withTemporary)
            {
                // The owner does not match: a left-out feature is not checked for ownership.
                child.Features.Add(new Feature("markup", "contrabandMarkUp") { OwnerUniqueId = 99, PrivateFields = PrivateFields("m") });
                child.Features.Add(new Feature("client_bonus", "", 6) { OwnerUniqueId = 2, PrivateFields = PrivateFields("b") });
            }

            var grid = new DoubleInventory(NativeIdentityInventoryKind.Grid) { Shape = CreateShape(1, 1, new byte[] { 0 }) };
            var window = new DoubleWindow(root);
            grid.ParentWindow = window;
            grid.Items.Add(child);
            child.ParentInventory = grid;
            grid.Children.Add(new DoubleItemGraph(child));
            window.Children.Add(new DoubleGraph(grid));
            root.ContentWindow = window;
            var result = NativeItemIdentityReader.Read(root);
            Assert.That(result.Status, Is.EqualTo(NativeItemIdentityReadStatus.Success));
            return result;
        }
    }

    [Test]
    public void Read_GameTemporaryFeatures_AreLeftOutOfTheType()
    {
        var clean = CreateItem("bottle", 1);
        var marked = CreateItem("bottle", 2);
        marked.Features.Add(new Feature("client_bonus", "", 6) { OwnerUniqueId = 2, PrivateFields = PrivateFields("bonus") });
        marked.Features.Add(new Feature("markup", "contrabandMarkUp") { OwnerUniqueId = 2, PrivateFields = PrivateFields("markup") });

        var a = NativeItemIdentityReader.Read(clean);
        var b = NativeItemIdentityReader.Read(marked);

        Assert.That(b.Status, Is.EqualTo(NativeItemIdentityReadStatus.Success));
        Assert.That(b.Identity, Is.EqualTo(a.Identity));
    }

    [Test]
    public void Read_UnknownItemKind_RejectsWithoutEmittingAnIdentity()
    {
        var root = CreateItem("root", 1);
        root.Kind = NativeIdentityItemKind.Unsupported;

        var result = NativeItemIdentityReader.Read(root);

        Assert.That(result.Status, Is.EqualTo(NativeItemIdentityReadStatus.Unsupported));
        Assert.That(result.Failure, Is.EqualTo(NativeItemIdentityFailure.UnsupportedType));
        Assert.That(result.Identity, Is.Null);
    }

    [Test]
    public void Read_MismatchedBidirectionalMembership_IsStale()
    {
        var root = CreateItem("root", 1);
        var child = CreateItem("child", 2);
        var grid = new DoubleInventory(NativeIdentityInventoryKind.Grid)
        {
            Shape = CreateShape(1, 1, new byte[] { 0 })
        };
        var window = new DoubleWindow(root);
        grid.ParentWindow = window;
        grid.Items.Add(child);
        child.ParentInventory = null;
        grid.Children.Add(new DoubleItemGraph(child));
        window.Children.Add(new DoubleGraph(grid));
        root.ContentWindow = window;

        var result = NativeItemIdentityReader.Read(root);

        Assert.That(result.Status, Is.EqualTo(NativeItemIdentityReadStatus.Stale));
        Assert.That(result.Failure, Is.EqualTo(NativeItemIdentityFailure.OwnershipMismatch));
    }

    [Test]
    public void Read_SharedShapeReference_IsRejectedAsSharedState()
    {
        var root = CreateItem("root", 1);
        var shared = CreateShape(1, 1, new byte[] { 0 });
        var child = CreateItem("child", 2);
        child.Shape = shared;
        child.ModifiedShape = shared;
        var grid = new DoubleInventory(NativeIdentityInventoryKind.Grid)
        {
            Shape = CreateShape(1, 1, new byte[] { 0 })
        };
        var window = new DoubleWindow(root);
        grid.ParentWindow = window;
        grid.Items.Add(child);
        child.ParentInventory = grid;
        grid.Children.Add(new DoubleItemGraph(child));
        window.Children.Add(new DoubleGraph(grid));
        root.ContentWindow = window;

        var result = NativeItemIdentityReader.Read(root);

        Assert.That(result.Status, Is.EqualTo(NativeItemIdentityReadStatus.Stale));
        Assert.That(result.Failure, Is.EqualTo(NativeItemIdentityFailure.SharedReference));
    }

    [Test]
    public void Read_CyclicWindowGraph_IsRejectedAsSharedState()
    {
        var root = CreateItem("root", 1);
        var child = CreateItem("child", 2);
        var grid = new DoubleInventory(NativeIdentityInventoryKind.Grid)
        {
            Shape = CreateShape(1, 1, new byte[] { 0 })
        };
        var window = new DoubleWindow(root);
        grid.ParentWindow = window;
        grid.Items.Add(child);
        child.ParentInventory = grid;
        grid.Children.Add(new DoubleItemGraph(child));
        window.Children.Add(new DoubleGraph(grid));
        root.ContentWindow = window;
        child.ContentWindow = window;

        var result = NativeItemIdentityReader.Read(root);

        Assert.That(result.Status, Is.EqualTo(NativeItemIdentityReadStatus.Stale));
        Assert.That(result.Failure, Is.EqualTo(NativeItemIdentityFailure.Cycle));
    }

    [Test]
    public void Read_ConditionActionId_IsPartOfIdentity()
    {
        // Injector conditions such as "counterfeitInjector" carry an action ID; reading it must not reject the item.
        var counterfeit = NativeItemIdentityReader.Read(ItemWithConditionAction("counterfeitInjector"));
        var counterfeitAgain = NativeItemIdentityReader.Read(ItemWithConditionAction("counterfeitInjector"));
        var unusable = NativeItemIdentityReader.Read(ItemWithConditionAction("unusableInjector"));

        Assert.That((counterfeit.Status, counterfeit.Failure), Is.EqualTo((NativeItemIdentityReadStatus.Success, NativeItemIdentityFailure.None)));
        Assert.That(counterfeitAgain.Identity, Is.EqualTo(counterfeit.Identity));
        Assert.That(unusable.Status, Is.EqualTo(NativeItemIdentityReadStatus.Success));
        Assert.That(unusable.Identity, Is.Not.EqualTo(counterfeit.Identity));
    }

    [Test]
    public void Read_OneConditionAsFakeAndReal_IsReadByValue()
    {
        // Ingot purity and water purity assign one shared ItemConditionList entry to both conditions.
        var shared = new Condition { OnActivateActionId = "purity" };
        var sharedItem = ItemWithConditions(shared, shared);
        var copiedItem = ItemWithConditions(new Condition { OnActivateActionId = "purity" },
            new Condition { OnActivateActionId = "purity" });

        var sharedResult = NativeItemIdentityReader.Read(sharedItem);
        var copiedResult = NativeItemIdentityReader.Read(copiedItem);

        Assert.That((sharedResult.Status, sharedResult.Failure),
            Is.EqualTo((NativeItemIdentityReadStatus.Success, NativeItemIdentityFailure.None)));
        Assert.That(sharedResult.Identity, Is.EqualTo(copiedResult.Identity));
    }

    [Test]
    public void Read_FeatureMatchingVolatilePrefix_IsLeftOutOfType()
    {
        var plain = CreateItem("bread", 1);
        var priced = CreateItem("bread", 1);
        priced.Features.Add(new Feature("prof.sell.0", "") { OwnerUniqueId = 1, PrivateFields = PrivateFields("+10%") });
        var rules = new VolatileFeatureRules(new[] { "prof.sell." });

        var plainResult = NativeItemIdentityReader.Read(plain, rules);
        var pricedResult = NativeItemIdentityReader.Read(priced, rules);
        var strictResult = NativeItemIdentityReader.Read(priced, VolatileFeatureRules.None);

        Assert.That(pricedResult.Status, Is.EqualTo(NativeItemIdentityReadStatus.Success));
        Assert.That(pricedResult.Identity, Is.EqualTo(plainResult.Identity));
        Assert.That(strictResult.Identity, Is.Not.EqualTo(plainResult.Identity));
    }

    [Test]
    public void Read_FeatureNotMatchingVolatilePrefix_StaysInType()
    {
        var plain = CreateItem("bread", 1);
        var flavored = CreateItem("bread", 1);
        flavored.Features.Add(new Feature("prof.selling", "") { OwnerUniqueId = 1, PrivateFields = PrivateFields("x") });
        var rules = new VolatileFeatureRules(new[] { "prof.sell." });

        Assert.That(NativeItemIdentityReader.Read(flavored, rules).Identity,
            Is.Not.EqualTo(NativeItemIdentityReader.Read(plain, rules).Identity));
    }

    private static DoubleItem ItemWithConditions(Condition fake, Condition real)
    {
        var root = CreateItem("ingot", 1);
        root.Features.Add(new Feature("purity", "")
        {
            OwnerUniqueId = 1,
            FakeCondition = fake,
            RealCondition = real,
            UseCondition = true,
            PrivateFields = PrivateFields("display")
        });
        return root;
    }

    private static DoubleItem ItemWithConditionAction(string action)
    {
        var root = CreateItem("injector", 1);
        root.Features.Add(new Feature("feature", "")
        {
            OwnerUniqueId = 1,
            FakeCondition = new Condition { OnActivateActionId = action },
            PrivateFields = PrivateFields("display")
        });
        return root;
    }

    [Test]
    public void Read_InvalidShapeMask_IsUnsupported()
    {
        var root = CreateItem("root", 1);
        var child = CreateItem("child", 2);
        child.Shape = CreateShape(1, 1, new byte[] { 2 });
        var grid = new DoubleInventory(NativeIdentityInventoryKind.Grid)
        {
            Shape = CreateShape(1, 1, new byte[] { 0 })
        };
        var window = new DoubleWindow(root);
        grid.ParentWindow = window;
        grid.Items.Add(child);
        child.ParentInventory = grid;
        grid.Children.Add(new DoubleItemGraph(child));
        window.Children.Add(new DoubleGraph(grid));
        root.ContentWindow = window;

        var result = NativeItemIdentityReader.Read(root);

        Assert.That(result.Status, Is.EqualTo(NativeItemIdentityReadStatus.Unsupported));
        Assert.That(result.Failure, Is.EqualTo(NativeItemIdentityFailure.InvalidNativeState));
    }

    [Test]
    public void Read_FeatureWithForeignOwner_IsStale()
    {
        var root = CreateItem("root", 1);
        root.Features.Add(new Feature("feature", "")
        {
            OwnerUniqueId = 99,
            PrivateFields = PrivateFields("display")
        });

        var result = NativeItemIdentityReader.Read(root);

        Assert.That(result.Status, Is.EqualTo(NativeItemIdentityReadStatus.Stale));
        Assert.That(result.Failure, Is.EqualTo(NativeItemIdentityFailure.OwnershipMismatch));
    }

    [Test]
    public void Read_MissingPrivateProjection_IsUnsupported()
    {
        var root = CreateItem("root", 1);
        root.Features.Add(new Feature("feature", "") { OwnerUniqueId = 1 });

        var result = NativeItemIdentityReader.Read(root);

        Assert.That(result.Status, Is.EqualTo(NativeItemIdentityReadStatus.Unsupported));
        Assert.That(result.Failure, Is.EqualTo(NativeItemIdentityFailure.UnsupportedMember));
    }

    [Test]
    public void Read_ItemTypeCountAboveRecordLimit_IsAcceptedWithinEnvelope()
    {
        var root = CreateItem("root", 1);
        root.ItemTypes = Enumerable.Repeat(string.Empty, 65537).ToArray();

        var result = NativeItemIdentityReader.Read(root);
        var expected = CanonicalIdentityEncoder.Encode(new CanonicalIdentityInput("root", root.ItemTypes,
            Array.Empty<CanonicalIdentityTag>(), Array.Empty<CanonicalIdentityFeature>()));

        Assert.That(result.Status, Is.EqualTo(NativeItemIdentityReadStatus.Success));
        Assert.That(result.Identity, Is.EqualTo(expected));
    }

    [Test]
    public void Read_NestedFeaturePath_AllowsExactEnvelopeLimit()
    {
        var root = CreateItem("root", 1);
        var child = CreateItem("child", 2);
        child.Features.Add(new Feature("feature", "", 2)
        {
            OwnerUniqueId = 2,
            PrivateFields = PrivateFields("display")
        });
        var grid = new DoubleInventory(NativeIdentityInventoryKind.Grid)
        {
            Shape = CreateShape(1, 1, new byte[] { 0 })
        };
        var window = new DoubleWindow(root);
        grid.ParentWindow = window;
        grid.Items.Add(child);
        child.ParentInventory = grid;
        grid.Children.Add(new DoubleItemGraph(child));
        window.Children.Add(new DoubleGraph(grid));
        root.ContentWindow = window;

        var baseline = NativeItemIdentityReader.Read(root);
        Assert.That(baseline.Status, Is.EqualTo(NativeItemIdentityReadStatus.Success));
        var remaining = 1048576 - baseline.Identity!.CopyCanonicalState().Length - 16 * 5 - 15 * 65536;
        Assert.That(remaining, Is.InRange(0, 65536));
        root.ItemTypes = Enumerable.Repeat(new string('x', 65536), 15)
            .Append(new string('x', remaining)).ToArray();

        var result = NativeItemIdentityReader.Read(root);
        Assert.That(result.Status, Is.EqualTo(NativeItemIdentityReadStatus.Success), result.Failure.ToString());
        Assert.That(result.Identity!.CopyCanonicalState().Length, Is.EqualTo(1048576));

        root.ItemTypes = root.ItemTypes.Append(string.Empty).ToArray();
        Assert.That(NativeItemIdentityReader.Read(root).Status, Is.EqualTo(NativeItemIdentityReadStatus.Unsupported));
    }

    [Test]
    public void Read_PresentCondition_AllowsExactEnvelopeLimit()
    {
        var root = CreateItem("root", 1);
        root.Features.Add(new Feature("feature", "", 2)
        {
            OwnerUniqueId = 1,
            FakeCondition = new Condition(),
            PrivateFields = PrivateFields("display")
        });

        var baseline = NativeItemIdentityReader.Read(root);
        Assert.That(baseline.Status, Is.EqualTo(NativeItemIdentityReadStatus.Success));
        var remaining = 1048576 - baseline.Identity!.CopyCanonicalState().Length - 16 * 5 - 15 * 65536;
        Assert.That(remaining, Is.InRange(0, 65536));
        root.ItemTypes = Enumerable.Repeat(new string('x', 65536), 15)
            .Append(new string('x', remaining)).ToArray();

        var result = NativeItemIdentityReader.Read(root);

        Assert.That(result.Status, Is.EqualTo(NativeItemIdentityReadStatus.Success), result.Failure.ToString());
        Assert.That(result.Identity!.CopyCanonicalState().Length, Is.EqualTo(1048576));
    }

    [Test]
    public void Read_CumulativeStringBudget_RejectsBeforeDetachedStringListAllocation()
    {
        var root = CreateItem("root", 1);
        var itemTypes = new List<string>();
        for (var index = 0; index < 17; index++)
        {
            itemTypes.Add(new string('x', 65536));
        }

        root.ItemTypes = itemTypes;

        var result = NativeItemIdentityReader.Read(root);

        Assert.That(result.Status, Is.EqualTo(NativeItemIdentityReadStatus.Unsupported));
        Assert.That(result.Failure, Is.EqualTo(NativeItemIdentityFailure.InvalidNativeState));
        Assert.That(result.Identity, Is.Null);
    }

    [Test]
    public void Read_CumulativeRecordBudget_RejectsBeforeLaterFeatureMaterialization()
    {
        var root = CreateItem("root", 1);
        for (var index = 0; index < 65536; index++)
        {
            root.Tags.Add(new Tag("tag-" + index));
        }

        root.Features.Add(new Feature("feature", "")
        {
            OwnerUniqueId = 1,
            PrivateFields = PrivateFields("display")
        });

        var result = NativeItemIdentityReader.Read(root);

        Assert.That(result.Status, Is.EqualTo(NativeItemIdentityReadStatus.Unsupported));
        Assert.That(result.Failure, Is.EqualTo(NativeItemIdentityFailure.InvalidNativeState));
        Assert.That(result.Identity, Is.Null);
    }

    [Test]
    public void Read_CumulativeShapeBudget_RejectsBeforeMaskMaterialization()
    {
        var root = CreateItem("root", 1);
        var child = CreateItem("child", 2);
        child.Shape = CreateShape(1024, 1024, new byte[1024 * 1024]);
        child.ModifiedShape = CreateShape(1, 1, new byte[] { 0 });
        var grid = new DoubleInventory(NativeIdentityInventoryKind.Grid)
        {
            Shape = CreateShape(1, 1, new byte[] { 0 })
        };
        var window = new DoubleWindow(root);
        grid.ParentWindow = window;
        grid.Items.Add(child);
        child.ParentInventory = grid;
        grid.Children.Add(new DoubleItemGraph(child));
        window.Children.Add(new DoubleGraph(grid));
        root.ContentWindow = window;

        var result = NativeItemIdentityReader.Read(root);

        Assert.That(result.Status, Is.EqualTo(NativeItemIdentityReadStatus.Unsupported));
        Assert.That(result.Failure, Is.EqualTo(NativeItemIdentityFailure.InvalidNativeState));
        Assert.That(result.Identity, Is.Null);
    }

    [Test]
    public void Read_WindowCountsTowardNodeBudgetBeforeMaterializingChildren()
    {
        var root = CreateItem("root", 1);
        var window = new DoubleWindow(root);
        for (var index = 0; index < 8192; index++)
        {
            var inventory = new DoubleInventory(NativeIdentityInventoryKind.Grid)
            {
                Shape = CreateShape(1, 1, new byte[] { 0 }),
                ParentWindow = window
            };
            window.Children.Add(new DoubleGraph(inventory));
        }

        root.ContentWindow = window;
        var result = NativeItemIdentityReader.Read(root);

        Assert.That(result.Status, Is.EqualTo(NativeItemIdentityReadStatus.Unsupported));
        Assert.That(result.Failure, Is.EqualTo(NativeItemIdentityFailure.InvalidNativeState));
        Assert.That(result.Identity, Is.Null);
    }

    [Test]
    public void Read_WindowDepthCountsBeforeReadingItsChildren()
    {
        var root = CreateItem("root", 1);
        var window = new DoubleWindow(root);
        var first = new DoubleInventory(NativeIdentityInventoryKind.Slot) { ParentWindow = window };
        window.Children.Add(new DoubleGraph(first));
        var current = first;
        for (var index = 1; index < 16; index++)
        {
            var next = new DoubleInventory(NativeIdentityInventoryKind.Slot) { ParentWindow = window };
            current.Children.Add(new DoubleGraph(next));
            current = next;
        }

        root.ContentWindow = window;
        var result = NativeItemIdentityReader.Read(root);

        Assert.That(result.Status, Is.EqualTo(NativeItemIdentityReadStatus.Unsupported));
        Assert.That(result.Failure, Is.EqualTo(NativeItemIdentityFailure.InvalidNativeState));
        Assert.That(result.Identity, Is.Null);
    }

    [Test]
    public void Read_DoesNotMutateDoubleGraph()
    {
        var root = CreateItem("root", 1);
        var originalTags = root.Tags.ToArray();
        var originalFeatures = root.Features.ToArray();
        var originalIdentifier = root.Identifier;

        var result = NativeItemIdentityReader.Read(root);

        Assert.That(result.Status, Is.EqualTo(NativeItemIdentityReadStatus.Success));
        Assert.That(root.Identifier, Is.EqualTo(originalIdentifier));
        Assert.That(root.Tags, Is.EqualTo(originalTags));
        Assert.That(root.Features, Is.EqualTo(originalFeatures));
    }

    [Test]
    public void Read_RootsDifferingOnlyInPositionOrientationFlipOrUniqueId_ShareOneIdentity()
    {
        var upright = CreateItem("rifle", 10);
        upright.Shape = CreateShape(2, 3, new byte[6]);
        upright.ModifiedShape = CreateShape(2, 3, new byte[6]);
        var rotated = CreateItem("rifle", 11);
        rotated.Shape = CreateShape(2, 3, new byte[6]);
        var rotatedShape = CreateShape(2, 3, new byte[6]);
        rotatedShape.Orientation = 1;
        rotatedShape.Flipped = true;
        rotatedShape.MinX = 7;
        rotatedShape.MinY = 4;
        rotated.ModifiedShape = rotatedShape;

        var first = NativeItemIdentityReader.Read(upright);
        var second = NativeItemIdentityReader.Read(rotated);

        Assert.That(first.Status, Is.EqualTo(NativeItemIdentityReadStatus.Success));
        Assert.That(second.Status, Is.EqualTo(NativeItemIdentityReadStatus.Success));
        Assert.That(second.Identity, Is.EqualTo(first.Identity));
    }

    [Test]
    public void Read_ContainersWithDifferentContents_HaveDifferentIdentities()
    {
        var withApple = Container(1, "apple");
        var withPear = Container(3, "pear");

        var first = NativeItemIdentityReader.Read(withApple);
        var second = NativeItemIdentityReader.Read(withPear);

        Assert.That(first.Status, Is.EqualTo(NativeItemIdentityReadStatus.Success));
        Assert.That(second.Status, Is.EqualTo(NativeItemIdentityReadStatus.Success));
        Assert.That(second.Identity, Is.Not.EqualTo(first.Identity));
    }

    [Test]
    public void Read_SiblingsRepeatingAFeatureId_Succeeds()
    {
        var box = CreateItem("evidence_box", 1);
        var grid = new DoubleInventory(NativeIdentityInventoryKind.Grid) { Shape = CreateShape(2, 1, new byte[] { 0, 0 }) };
        var window = new DoubleWindow(box);
        grid.ParentWindow = window;
        foreach (var uniqueId in new[] { 2, 3 })
        {
            var pill = CreateItem("zyanide_pill", uniqueId);
            pill.Features.Add(new Feature("chemical_purity", "CATEGORY_CHEMICAL_PURITY")
            {
                OwnerUniqueId = uniqueId,
                PrivateFields = PrivateFields("purity")
            });
            grid.Items.Add(pill);
            pill.ParentInventory = grid;
            grid.Children.Add(new DoubleItemGraph(pill));
        }

        window.Children.Add(new DoubleGraph(grid));
        box.ContentWindow = window;

        var result = NativeItemIdentityReader.Read(box);

        Assert.That(result.Status, Is.EqualTo(NativeItemIdentityReadStatus.Success));
    }

    [Test]
    public void Read_ItemPlacedDirectlyInWindow_NamesItemAndNode()
    {
        var bag = CreateItem("bag", 1);
        var child = CreateItem("apple", 2);
        var window = new DoubleWindow(bag);
        window.Children.Add(new DoubleItemGraph(child));
        bag.ContentWindow = window;

        var result = NativeItemIdentityReader.Read(bag);

        Assert.That(result.Status, Is.EqualTo(NativeItemIdentityReadStatus.Unsupported));
        Assert.That(result.Failure, Is.EqualTo(NativeItemIdentityFailure.UnsupportedGraph));
        Assert.That(result.At, Is.EqualTo("bag/node:window_child_not_inventory"));
        Assert.That(result.Rule, Is.Null);
    }

    [Test]
    public void Read_UnsupportedSlotInsideChild_NamesTheChild()
    {
        var bag = Container(1, "radio");
        var radio = (DoubleItem)((DoubleInventory)((DoubleWindow)bag.ContentWindow!).Children[0].Inventory!).Items[0];
        var slot = new DoubleInventory(NativeIdentityInventoryKind.Slot);
        var window = new DoubleWindow(radio);
        slot.ParentWindow = window;
        slot.SlotChildren.Add(new DoubleItemGraph(CreateItem("battery", 9)));
        window.Children.Add(new DoubleGraph(slot));
        radio.ContentWindow = window;

        var result = NativeItemIdentityReader.Read(bag);

        Assert.That(result.Failure, Is.EqualTo(NativeItemIdentityFailure.UnsupportedGraph));
        Assert.That(result.At, Is.EqualTo("radio/node:slot_children"));
    }

    [Test]
    public void Read_RootNotListedByItsParent_IsStale()
    {
        var root = CreateItem("root", 1);
        root.IsHeldByParent = false;

        var result = NativeItemIdentityReader.Read(root);

        Assert.That(result.Status, Is.EqualTo(NativeItemIdentityReadStatus.Stale));
        Assert.That(result.Failure, Is.EqualTo(NativeItemIdentityFailure.OwnershipMismatch));
    }

    [Test]
    public void Read_SlotsArrangedByGridElements_AreReadAsTheWindowsOwn()
    {
        var arranged = NativeItemIdentityReader.Read(NativeKnife("stone", arranged: true));
        var direct = NativeItemIdentityReader.Read(NativeKnife("stone", arranged: false));
        var other = NativeItemIdentityReader.Read(NativeKnife("tape", arranged: true));

        Assert.That(arranged.Status, Is.EqualTo(NativeItemIdentityReadStatus.Success), arranged.At);
        Assert.That(direct.Status, Is.EqualTo(NativeItemIdentityReadStatus.Success), direct.At);
        Assert.That(arranged.Identity, Is.EqualTo(direct.Identity), "Only the arrangement differs.");
        Assert.That(other.Identity, Is.Not.EqualTo(arranged.Identity), "The slot's item is part of the type.");
    }

    [TestCase(typeof(GameGridInventory))]
    [TestCase(typeof(ForeignGrid))]
    public void Read_RootInAnyInventoryClass_HasTheTypeOfALooseItem(Type inventory)
    {
        var loose = NativeItem("furnace", 1);
        var placed = NativeItem("furnace", 2);
        var grid = (GameGridInventory)RuntimeHelpers.GetUninitializedObject(inventory);
        Set(typeof(GameGridInventory), grid, "items", new List<GameItem> { NativeItem("fridge", 3), placed });
        placed.parentInventory = grid;

        var result = NativeItemIdentityReader.Read(placed);

        Assert.That(result.Status, Is.EqualTo(NativeItemIdentityReadStatus.Success), result.At);
        Assert.That(result.Identity, Is.EqualTo(NativeItemIdentityReader.Read(loose).Identity));
        Assert.That(NativeItemIdentityReader.ReadExact(placed).Identity, Is.EqualTo(result.Identity));

        Set(typeof(GameGridInventory), grid, "items", new List<GameItem>());
        Assert.That(NativeItemIdentityReader.Read(placed).Failure, Is.EqualTo(NativeItemIdentityFailure.OwnershipMismatch));
    }

    private sealed class ForeignGrid : GameGridInventory
    {
        internal ForeignGrid() : base(1, 1) { }
    }

    // Native objects without their constructors, which need the Unity runtime. Two slots hold the mod and nothing.
    private static GameItem NativeKnife(string mod, bool arranged)
    {
        var knife = NativeItem("knife", 1);
        var window = Native<PixelWindow>();
        SetProperty(typeof(PixelWindow), window, nameof(PixelWindow.parentItems), new List<GameItem> { knife });
        SetProperty(typeof(GameItem), knife, nameof(GameItem.contentWindow), window);
        var slots = new[] { Native<GameSlotInventory>(), Native<GameSlotInventory>() };
        var item = NativeItem(mod, 2);
        Set(typeof(GameSlotInventory), slots[0], "currentItem", item);
        item.parentInventory = slots[0];

        var panels = new List<MachineryPanel>();
        var row = Native<MachineryPanelRow>();
        row.parent = window;
        foreach (var slot in slots)
        {
            var intake = Native<MachineryIntake>();
            SetProperty(typeof(MachineryIntake), intake, nameof(MachineryIntake.content), slot);
            PixelElement content = intake;
            GraphNodeStorage parent = row;
            if (arranged)
            {
                var inner = Grid(intake);
                var outer = Grid(inner);
                inner.parent = outer;
                outer.parent = row;
                (content, parent) = (outer, inner);
            }

            SetProperty(typeof(GameInventory), slot, nameof(GameInventory.parent), parent);
            var panel = Native<MachineryPanel>();
            SetProperty(typeof(MachineryPanel), panel, nameof(MachineryPanel.content), content);
            panels.Add(panel);
        }

        Set(typeof(MachineryPanelRow), row, "panels", panels);
        SetProperty(typeof(PixelWindow), window, nameof(PixelWindow.childElement), row);
        return knife;
    }

    private static GridPixelElement Grid(PixelElement content)
    {
        var grid = Native<GridPixelElement>();
        Set(typeof(GridPixelElement), grid, "childElements", new[] { content });
        return grid;
    }

    private static GameItem NativeItem(string identifier, int uniqueId)
    {
        var item = Native<GameItemElement>();
        item.identifier = identifier;
        item.uniqueId = uniqueId;
        item.unitCount = 1;
        item.state = new TagSystem();
        item.itemFeatures = new List<ItemFeature>();
        item.itemTypes = new List<string>();
        item.shape = new GridShapeBuilder(1, 1);
        item.modifiedShape = new GridShapeBuilder(1, 1);
        return item;
    }

    private static T Native<T>() where T : class => (T)RuntimeHelpers.GetUninitializedObject(typeof(T));

    private static void Set(Type type, object target, string field, object value) =>
        type.GetField(field, BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(target, value);

    private static void SetProperty(Type type, object target, string property, object value) =>
        type.GetProperty(property)!.SetValue(target, value);

    private static DoubleItem Container(int uniqueId, string content)
    {
        var root = CreateItem("bag", uniqueId);
        var child = CreateItem(content, uniqueId + 1);
        var grid = new DoubleInventory(NativeIdentityInventoryKind.Grid) { Shape = CreateShape(1, 1, new byte[] { 0 }) };
        var window = new DoubleWindow(root);
        grid.ParentWindow = window;
        grid.Items.Add(child);
        child.ParentInventory = grid;
        grid.Children.Add(new DoubleItemGraph(child));
        window.Children.Add(new DoubleGraph(grid));
        root.ContentWindow = window;
        return root;
    }

    private static DoubleItem CreateItem(string identifier, int uniqueId) => new()
    {
        Identifier = identifier,
        UniqueId = uniqueId,
        Shape = CreateShape(1, 1, new byte[] { 0 }),
        ModifiedShape = CreateShape(1, 1, new byte[] { 0 })
    };

    private static DoubleShape CreateShape(int width, int height, byte[] mask) => new()
    {
        Width = width,
        Height = height,
        Mask = mask,
        Kind = NativeIdentityShapeKind.GridShapeBuilder
    };

    private static NativeIdentityFeaturePrivateFields PrivateFields(string display) =>
        new(display, display, null, 0, true, false, false, false, 0, true, null);

    private sealed class DoubleItem : INativeIdentityItemSource
    {
        public NativeIdentityItemKind Kind { get; set; } = NativeIdentityItemKind.GameItemElement;
        public string Identifier { get; set; } = "";
        public string? Name { get; set; }
        public string? ShortDescription { get; set; }
        public string? FlavorText { get; set; }
        public long UnitBaseValue { get; set; }
        public long UnitValue { get; set; }
        public long LateUnitValue { get; set; }
        public long BackupUnitValue { get; set; }
        public IReadOnlyList<string> ItemTypes { get; set; } = Array.Empty<string>();
        public string? SpriteAtlasPath { get; set; }
        public string? SpritePath { get; set; }
        public int UnitCount { get; set; } = 1;
        public int UniqueId { get; set; }
        public INativeIdentityInventorySource? ParentInventory { get; set; }
        public bool IsHeldByParent { get; set; } = true;
        public INativeIdentityShapeSource? Shape { get; set; }
        public INativeIdentityShapeSource? ModifiedShape { get; set; }
        public List<INativeIdentityTagSource> Tags { get; } = new();
        public List<INativeIdentityFeatureSource> Features { get; } = new();
        public INativeIdentityWindowSource? ContentWindow { get; set; }
        public INativeIdentityWindowSource? ExamineWindow { get; set; }
        IReadOnlyList<INativeIdentityTagSource> INativeIdentityItemSource.Tags => Tags;
        IReadOnlyList<INativeIdentityFeatureSource> INativeIdentityItemSource.Features => Features;
    }

    private sealed class DoubleInventory : INativeIdentityInventorySource
    {
        internal DoubleInventory(NativeIdentityInventoryKind kind) { Kind = kind; }
        public NativeIdentityInventoryKind Kind { get; }
        public INativeIdentityWindowSource? ParentWindow { get; set; }
        public List<INativeIdentityItemSource> Items { get; } = new();
        public List<INativeIdentityGraphSource> Children { get; } = new();
        public INativeIdentityItemSource? SlotItem { get; set; }
        public List<INativeIdentityGraphSource> SlotChildren { get; } = new();
        public INativeIdentityShapeSource? Shape { get; set; }
        public int Width { get; set; } = 1;
        public int Height { get; set; } = 1;
        public bool AlwaysStack { get; set; }
        public int Orientation { get; set; }
        IReadOnlyList<INativeIdentityItemSource> INativeIdentityInventorySource.Items => Items;
        IReadOnlyList<INativeIdentityGraphSource> INativeIdentityInventorySource.Children => Children;
        IReadOnlyList<INativeIdentityGraphSource> INativeIdentityInventorySource.SlotChildren => SlotChildren;
    }

    private sealed class DoubleWindow : INativeIdentityWindowSource
    {
        internal DoubleWindow(INativeIdentityItemSource owner) { Parents.Add(owner); }
        public List<INativeIdentityItemSource> Parents { get; } = new();
        public List<INativeIdentityGraphSource> Children { get; } = new();
        IReadOnlyList<INativeIdentityItemSource> INativeIdentityWindowSource.Parents => Parents;
        IReadOnlyList<INativeIdentityGraphSource> INativeIdentityWindowSource.Children => Children;
    }

    private sealed class DoubleItemGraph : INativeIdentityGraphSource
    {
        internal DoubleItemGraph(DoubleItem item) { Item = item; }
        public NativeIdentityGraphKind Kind => NativeIdentityGraphKind.Item;
        public INativeIdentityItemSource? Item { get; }
        public INativeIdentityInventorySource? Inventory => null;
    }

    private sealed class DoubleGraph : INativeIdentityGraphSource
    {
        internal DoubleGraph(DoubleInventory inventory) { Inventory = inventory; }
        public NativeIdentityGraphKind Kind => NativeIdentityGraphKind.Inventory;
        public INativeIdentityItemSource? Item => null;
        public INativeIdentityInventorySource? Inventory { get; }
    }

    private sealed class DoubleShape : INativeIdentityShapeSource
    {
        public NativeIdentityShapeKind Kind { get; set; }
        public int MinX { get; set; }
        public int MinY { get; set; }
        public int Width { get; set; }
        public int Height { get; set; }
        public bool Flipped { get; set; }
        public int Orientation { get; set; }
        public byte Outside { get; set; }
        public int BackingLength => Mask.Length;
        public byte[] Mask { get; set; } = Array.Empty<byte>();
        public byte GetLocal(int x, int y) => x < 0 || y < 0 || x >= Width || y >= Height
            ? Outside : Mask[y * Width + x];
    }

    private sealed class Tag : INativeIdentityTagSource
    {
        internal Tag(string key, bool enabled = false, int valueInt = 0)
        {
            Key = key; Enabled = enabled; ValueInt = valueInt;
        }
        public string? Key { get; }
        public string? Identifier => Key;
        public string? IdentifierName => Key;
        public bool Enabled { get; }
        public string? ValueString { get; init; }
        public int ValueInt { get; }
        public uint ValueFloatBits { get; init; }
        public long ValueLong => 0;
        public ulong ValueDoubleBits { get; init; }
        public bool ValueBool => false;
    }

    private sealed class Feature : INativeIdentityFeatureSource
    {
        internal Feature(string identifier, string category, int featureType = 0)
        {
            Identifier = identifier; Category = category; FeatureType = featureType;
        }
        public string? Identifier { get; }
        public string? Category { get; }
        public int FeatureType { get; }
        public int ValueStage { get; set; }
        public int OwnerUniqueId { get; set; }
        public bool IsExposing { get; set; }
        public INativeIdentityConditionSource? FakeCondition { get; set; }
        public INativeIdentityConditionSource? RealCondition { get; set; }
        public bool UseCondition { get; set; }
        public bool IsPublicHidden { get; set; }
        public int CustomIntValue1 { get; set; }
        public bool IsDisabled { get; set; }
        public bool IsFeatureMatch { get; set; }
        public string? PublicDisplay { get; set; }
        public bool PublicDisplayUnavailable { get; set; }
        public NativeIdentityFeaturePrivateFields? PrivateFields { get; set; }
    }

    private sealed class Condition : INativeIdentityConditionSource
    {
        public string? Display { get; set; }
        public string? Identifier { get; set; }
        public int ModValue { get; set; }
        public int ModValueDisplay { get; set; }
        public bool IsTransformative { get; set; }
        public string? Category { get; set; }
        public bool HiddenAsPublic { get; set; }
        public int CustomValue { get; set; }
        public string? OnActivateActionId { get; set; }
        public int CompareValue { get; set; }
    }
}
