using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using NUnit.Framework;
using ProbablyStolen.DigitalStorage.Api.Content;
using ProbablyStolen.DigitalStorage.Compat.ShopAssist;
using ProbablyStolen.DigitalStorage.Mod.Patches;
using ProbablyStolen.DigitalStorage.Platform.Client;
using ProbablyStolen.DigitalStorage.Platform.Compatibility;
using ProbablyStolen.DigitalStorage.Platform.Composition;
using ProbablyStolen.DigitalStorage.Platform.Storage;
using UnityEngine;

namespace ProbablyStolen.DigitalStorage.GameBindingTests;

/// <summary>
/// Looks up every patch target and required member in the game build the tests were compiled against, and checks that
/// Harmony can bind each patch parameter to it, without patching or running game code. The game's own mod scanner is
/// the one exception: it reads the built assemblies as the loader does. Run once per supported build
/// (<c>mise run check-game-bindings</c>).
/// </summary>
[TestFixture]
internal sealed class GameBindingTests
{
    // Harmony supplies these itself; every other parameter binds to a target parameter of the same name.
    private static readonly HashSet<string> Injected = new(StringComparer.Ordinal)
    {
        "__instance", "__result", "__state", "__exception", "__originalMethod", "__args", "__runOriginal"
    };

    [TearDown]
    public void ClearStatus() => GamePatchStatus.Publish(Array.Empty<GameFeature>());

    [Test]
    public void EveryPatchGroupResolvesOnThisBuild()
    {
        var applier = new LookupOnly();
        var results = GamePatchInstaller.Install(GamePatchGroups.Create(), applier);
        TestContext.Out.WriteLine($"Assembly-CSharp {typeof(GameItem).Module.ModuleVersionId}");
        foreach (var result in results) TestContext.Out.WriteLine(result.Describe());

        Assert.That(results.Where(result => result.State != GamePatchState.Applied).Select(result => result.Describe()),
            Is.Empty);
        Assert.That(applier.Unbound, Is.Empty);
    }

    [Test]
    public void EveryAttributePatchBindsOnThisBuild()
    {
        // The game loader applies these with PatchAll before Init, and one failure there stops the whole mod.
        var patches = typeof(GamePatchGroups).Assembly.GetTypes()
            .Where(type => type.GetCustomAttributes<HarmonyPatch>().Any()).ToArray();
        Assert.That(patches, Is.EqualTo(new[] { typeof(ModMenuDetailsPatch) }));

        var info = patches.Single().GetCustomAttributes<HarmonyPatch>().Single().info;
        var target = AccessTools.DeclaredMethod(info.declaringType, info.methodName);
        Assert.That(target, Is.Not.Null);
        var applier = new LookupOnly();
        applier.Apply(target, new GamePatch("ModUIManager.ShowMod", () => target,
            postfix: AccessTools.Method(typeof(ModMenuDetailsPatch), "Postfix")));
        Assert.That(applier.Unbound, Is.Empty);
        Assert.That(AccessTools.Field(typeof(ModUIManager), "handle")?.FieldType, Is.EqualTo(typeof(CustomUIWindow)));
    }

    [Test]
    public void TheGameModScannerAcceptsEveryShippedAssembly()
    {
        // The loader collects these names from the Managed folder when the game starts; the scanner needs them.
        var managed = typeof(GameBindingTests).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .Single(attribute => attribute.Key == "GameManagedDirectory").Value!;
        var gameNames = (HashSet<string>)AccessTools.Field(typeof(ModLoader), "gameAssemblyNames").GetValue(null)!;
        gameNames.UnionWith(System.IO.Directory.EnumerateFiles(managed, "*.dll")
            .Select(path => System.IO.Path.GetFileNameWithoutExtension(path)));

        var names = new[] { "Api.Core", "Api", "Common", "Client", "Platform", "Compat", "Mod" }
            .Select(name => "ProbablyStolen.DigitalStorage." + name).ToArray();
        var result = ModScanner.Scan(names.Select(name => System.IO.Path.Combine(AppContext.BaseDirectory, name + ".dll")), names);

        Assert.That(result.Error, Is.Null.Or.Empty);
        Assert.That(result.Refused, Is.False, result.FormatFindings(20));
        // The manifest declares no capability, and the loader refuses an undeclared one.
        Assert.That(result.Capabilities, Is.Empty, result.FormatFindings(20));
    }

    [Test]
    public void EveryNativeScanScopeResolvesOnThisBuild()
    {
        var applier = new LookupOnly();
        var results = StoredScanScopeInstaller.Install(BuiltinStoredItemCycle.NativeScopes
            .Select(scope => new KeyValuePair<string, StoredScanScope>(scope.Id, scope.Scope)), applier);
        foreach (var result in results) TestContext.Out.WriteLine($"{result.Id}: {(result.Applied ? "applied" : "missing")}");

        Assert.That(results.Where(result => !result.Applied).Select(result => result.Id), Is.Empty);
        Assert.That(applier.Unbound, Is.Empty);
    }

    [Test]
    public void HiddenStashScanFilter_FiltersEveryNightReadOfTheParkedItems()
    {
        if (HiddenStashScanFilterPatch.Group() is not { } group)
        {
            Assert.That(AccessTools.TypeByName("HiddenStashHelper"), Is.Null, "This build has a hidden stash that is not filtered.");
            return;
        }

        foreach (var patch in group.Patches)
        {
            var original = PatchProcessor.GetOriginalInstructions(patch.Resolve());
            var patched = HiddenStashScanFilterPatch.FilterParkedItems(original).ToList();
            var reads = patched.Where(instruction => instruction.operand is MethodInfo { Name: "GetParkedItems" }).ToArray();
            Assert.That(reads, Has.Length.EqualTo(1), patch.Target);
            Assert.That(((MethodInfo)reads[0].operand).ReturnType, Is.EqualTo(typeof(List<GameItem>)), patch.Target);
            Assert.That(patched[patched.IndexOf(reads[0]) + 1].operand, Is.InstanceOf<MethodInfo>()
                .With.Property(nameof(MethodInfo.Name)).EqualTo("Filter"), patch.Target);
        }
    }

    [Test]
    public void CellTooltipValuationRoutesExactlyTheNativeChildWalk()
    {
        var target = AccessTools.Method(typeof(GameItem), nameof(GameItem.GetCurrentChildValue));
        var originalWalk = AccessTools.Method(typeof(GameItem), nameof(GameItem.FindAllChildItems));
        var filteredWalk = AccessTools.Method(typeof(CellTooltipValuation), nameof(CellTooltipValuation.FindChildren));
        var original = PatchProcessor.GetOriginalInstructions(target);
        Assert.That(original.Count(instruction => instruction.Calls(originalWalk)), Is.EqualTo(1));

        var patched = CellTooltipValuationPatches.RouteChildWalk(original).ToList();
        Assert.That(patched.Count(instruction => instruction.Calls(filteredWalk)), Is.EqualTo(1));
        Assert.That(patched.Any(instruction => instruction.Calls(originalWalk)), Is.False);
    }

    [Test]
    public void CellTooltipValuationScopesOnlyTheNativePriceCallSites()
    {
        var target = AccessTools.Method(typeof(GameItemElement), "GetTooltipBasic");
        var originalCurrent = AccessTools.Method(typeof(GameItem), nameof(GameItem.GetCurrentValue));
        var originalBase = AccessTools.Method(typeof(GameItem), nameof(GameItem.GetBaseValue));
        var scopedCurrent = AccessTools.Method(typeof(CellTooltipValuation), nameof(CellTooltipValuation.CurrentValue));
        var scopedBase = AccessTools.Method(typeof(CellTooltipValuation), nameof(CellTooltipValuation.BaseValue));
        var original = PatchProcessor.GetOriginalInstructions(target);
        var currentCount = original.Count(instruction => instruction.Calls(originalCurrent));
        Assert.That(currentCount, Is.Positive);
        Assert.That(original.Count(instruction => instruction.Calls(originalBase)), Is.EqualTo(1));

        var patched = CellTooltipValuationPatches.RouteTooltipPrices(original).ToList();
        Assert.That(patched.Count(instruction => instruction.Calls(scopedCurrent)), Is.EqualTo(currentCount));
        Assert.That(patched.Count(instruction => instruction.Calls(scopedBase)), Is.EqualTo(1));
        Assert.That(patched.Any(instruction => instruction.Calls(originalCurrent) || instruction.Calls(originalBase)), Is.False);
    }

    [Test]
    public void CellTooltipValuationPrunesPanelsAtTheNativeStorageCollectionBoundary()
    {
        var collectRow = AccessTools.Method(typeof(MachineryPanelRow), "CollectStorage", Type.EmptyTypes);
        var collectPanel = AccessTools.Method(typeof(MachineryPanel), nameof(MachineryPanel.CollectStorage),
            new[] { typeof(List<GraphNodeStorage>) });
        var applier = new LookupOnly();
        GamePatchInstaller.Install(new[] { CellTooltipValuationPatches.Group() }, applier);

        Assert.That(applier.Prefixes, Does.Contain((collectPanel, nameof(CellTooltipValuationPatches.CollectStorage))));
        Assert.That(PatchProcessor.GetOriginalInstructions(collectRow).Any(instruction => instruction.Calls(collectPanel)), Is.True);
    }

    [Test]
    public void ImportBusOverflow_UsesExactNativeMethodAndReentryGuard()
    {
        var group = GamePatchGroups.Create().Single(candidate => candidate.Feature == GameFeature.ImportBusOverflow);
        var method = typeof(HopperHelper).GetMethod("TryRouteOverflow", BindingFlags.Static | BindingFlags.Public,
            binder: null, new[] { typeof(GameInventory), typeof(GameItem) }, modifiers: null);
        var guard = typeof(HopperHelper).GetField("transferring", BindingFlags.Static | BindingFlags.NonPublic);

        Assert.That(group.Tier, Is.EqualTo(GamePatchTier.Enhancement));
        Assert.That(method?.ReturnType, Is.EqualTo(typeof(bool)));
        Assert.That(guard?.FieldType, Is.EqualTo(typeof(bool)));
        Assert.That(guard?.IsPrivate, Is.True);
    }

    [Test]
    public void BusUnitCountChanges_UsesTheSilentSetUnitCountMethodAndKeepsTheStoredSetterSeparate()
    {
        var groups = GamePatchGroups.Create();
        var group = groups.Single(candidate => candidate.Feature == GameFeature.BusUnitCountChanges);
        var storedAmounts = groups.Single(candidate => candidate.Feature == GameFeature.StoredAmountChanges);
        var method = typeof(GameItem).GetMethod(nameof(GameItem.SetUnitCount), BindingFlags.DeclaredOnly | BindingFlags.Instance | BindingFlags.Public,
            binder: null, new[] { typeof(int) }, modifiers: null)!;
        var setter = AccessTools.PropertySetter(typeof(GameItem), nameof(GameItem.unitCount));
        var validate = AccessTools.DeclaredMethod(typeof(GameItem), nameof(GameItem.Validate), Type.EmptyTypes);
        var applier = new LookupOnly();
        var results = GamePatchInstaller.Install(new[] { group, storedAmounts }, applier);

        Assert.That(group.Tier, Is.EqualTo(GamePatchTier.Enhancement));
        Assert.That(method.ReturnType, Is.EqualTo(typeof(GameItem)));
        Assert.That(results.Select(result => result.State), Is.All.EqualTo(GamePatchState.Applied));
        Assert.That(applier.Prefixes, Does.Contain((method, nameof(BusUnitCountPatch.Prefix))).And.Contain((setter, "UnitCountBefore")));
        Assert.That(applier.Postfixes, Does.Contain((method, nameof(BusUnitCountPatch.Postfix))).And.Contain((setter, "UnitCountAfter")));
        Assert.That(applier.Unbound, Is.Empty);
        var original = PatchProcessor.GetOriginalInstructions(method);
        Assert.That(original.Where(instruction => instruction.operand is MethodInfo).Select(instruction => instruction.operand),
            Is.EqualTo(new[] { setter, validate }));
    }

    [Test]
    public void ConverterSupply_BetaExposesReactorBalanceAndInvalidatesItOnDebit()
    {
        var supply = typeof(CurrentConverterHelper).GetMethod(nameof(CurrentConverterHelper.Supply),
            new[] { typeof(GameItem), typeof(int) })!;
        var draw = typeof(ReactorHelper).GetMethod("DrawStoreEnergy", new[] { typeof(int) });
        var read = typeof(ReactorHelper).GetMethod("GetStoreEnergy", Type.EmptyTypes);
        var frame = typeof(ReactorHelper).GetField("storeEnergyFrame", BindingFlags.Static | BindingFlags.NonPublic);
        Assert.That(supply.ReturnType, Is.EqualTo(typeof(bool)));
        if (draw == null)
        {
            Assert.That(read, Is.Null);
            Assert.That(frame, Is.Null);
            return;
        }

        Assert.That(draw.IsStatic, Is.True);
        Assert.That(draw.ReturnType, Is.EqualTo(typeof(int)));
        Assert.That(read?.IsStatic, Is.True);
        Assert.That(read?.ReturnType, Is.EqualTo(typeof(int)));
        Assert.That(frame?.FieldType, Is.EqualTo(typeof(int)));
        Assert.That(frame?.IsInitOnly, Is.False);
        Assert.That(PatchProcessor.GetOriginalInstructions(supply).Any(instruction => instruction.Calls(draw)), Is.True);
        var setEnergy = typeof(ReactorHelper).GetMethod("SetEnergy", BindingFlags.Static | BindingFlags.NonPublic)!;
        Assert.That(PatchProcessor.GetOriginalInstructions(draw).Any(instruction => instruction.Calls(setEnergy)), Is.True);
        Assert.That(PatchProcessor.GetOriginalInstructions(setEnergy).Any(instruction =>
            instruction.opcode == System.Reflection.Emit.OpCodes.Stsfld && Equals(instruction.operand, frame)), Is.True);
    }


    [Test]
    public void GameSlotInventoryTooltipNameField_Exists() =>
        Assert.That(typeof(GameSlotInventory).GetField("tooltipName", BindingFlags.Instance | BindingFlags.NonPublic)?.FieldType,
            Is.EqualTo(typeof(string)));

    [Test]
    public void RenderHandlerAtlasCache_IsAnExactStaticSpriteCatalog() =>
        Assert.That(typeof(RenderHandler).GetField("atlasCache", BindingFlags.Static | BindingFlags.NonPublic)?.FieldType,
            Is.EqualTo(typeof(Dictionary<string, Dictionary<string, Sprite>>)));

    [Test]
    public void NativeUnitCountSetterOnlyWritesTheBackingField()
    {
        var setter = typeof(GameItem).GetProperty(nameof(GameItem.unitCount))!.SetMethod!;
        var body = setter.GetMethodBody()!.GetILAsByteArray()!;

        Assert.That(body.Length, Is.EqualTo(8));
        Assert.That(body.Take(3), Is.EqualTo(new byte[] { 0x02, 0x03, 0x7d })); // ldarg.0, ldarg.1, stfld
        Assert.That(body[7], Is.EqualTo(0x2a)); // ret
        var field = setter.Module.ResolveField(BitConverter.ToInt32(body, 3));
        Assert.That(field?.DeclaringType, Is.EqualTo(typeof(GameItem)));
        Assert.That(field?.FieldType, Is.EqualTo(typeof(int)));
    }

    [Test]
    public void BusInventoryPlacement_BindsNativeSearchAndScrollableStackFlag()
    {
        Assert.That(AccessTools.Method(typeof(GameInventory), nameof(GameInventory.TryFindOneValidInventorySlot),
            new[] { typeof(GameItem) })?.ReturnType, Is.EqualTo(typeof(SlotMarker)));
        Assert.That(AccessTools.Field(typeof(GameGridScrollableInventory), nameof(GameGridScrollableInventory.alwaysStack))?.FieldType,
            Is.EqualTo(typeof(bool)));
    }

    [Test]
    public void ScrollableInventoryVirtualSearch_CallsTheOrientationOverload()
    {
        const string search = nameof(GameInventory.TryFindOneValidInventorySlot);
        var scrollable = typeof(GameGridScrollableInventory);
        var wrapper = AccessTools.DeclaredMethod(scrollable, search, new[] { typeof(GameItem) });
        var overload = AccessTools.DeclaredMethod(scrollable, search, new[] { typeof(GameItem), typeof(bool) });
        Assert.That(wrapper, Is.Not.Null);
        Assert.That(overload, Is.Not.Null);
        var instructions = PatchProcessor.GetOriginalInstructions(wrapper);
        Assert.That(instructions.Any(instruction => instruction.Calls(overload)), Is.True);
        Assert.That(instructions.Any(instruction => instruction.Calls(wrapper)), Is.False);
    }

    [TestCase(typeof(ItemMouseDragHandler), "Drag", 3)]
    [TestCase(typeof(ItemMouseDragHandler), "EndDrag", 1)]
    [TestCase(typeof(ItemMultiSelectHandler), "UpdateDropTarget", 1)]
    [TestCase(typeof(ItemMultiSelectHandler), "EndGroupDrag", 1)]
    public void TerminalDragRoutesOnlyItemIconPlacement(Type handler, string method, int expectedCalls)
    {
        var target = AccessTools.Method(handler, method);
        var itemInsert = AccessTools.Method(typeof(GeneralHelper), nameof(GeneralHelper.MayPlayerInsertInto), new[] { typeof(GameItem) });
        var inventoryInsert = AccessTools.Method(typeof(GeneralHelper), nameof(GeneralHelper.MayPlayerInsertInto), new[] { typeof(GameInventory) });
        var routedInsert = AccessTools.Method(typeof(TerminalItemDropRouter), nameof(TerminalItemDropRouter.MayInsertIntoItem));
        var original = PatchProcessor.GetOriginalInstructions(target);
        var nativeInventoryCalls = original.Count(instruction => instruction.Calls(inventoryInsert));
        Assert.That(original.Count(instruction => instruction.Calls(itemInsert)), Is.EqualTo(expectedCalls));
        Assert.That(nativeInventoryCalls, Is.Positive);

        var routed = TerminalSingleDropPatches.RouteItemInsertions(original).ToList();
        Assert.That(routed.Count(instruction => instruction.Calls(routedInsert)), Is.EqualTo(expectedCalls));
        Assert.That(routed.Any(instruction => instruction.Calls(itemInsert)), Is.False);
        Assert.That(routed.Count(instruction => instruction.Calls(inventoryInsert)), Is.EqualTo(nativeInventoryCalls));
    }

    [Test]
    public void ShopAssistReadsInstructionsAndLabelsThroughPublicHarmonyApi()
    {
        var patches = typeof(ShopAssistPlugin).Assembly.GetType(typeof(ShopAssistPlugin).Namespace + ".ShopAssistPatches", throwOnError: true)!;
        const BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Static;
        var matches = PatchProcessor.GetOriginalInstructions(patches.GetMethod("Matches", flags));
        var labels = PatchProcessor.GetOriginalInstructions(patches.GetMethod("Labels", flags));
        var initializer = PatchProcessor.GetOriginalInstructions(patches.TypeInitializer);

        Assert.That(matches.Any(instruction => instruction.operand is MethodInfo method &&
            method.DeclaringType == typeof(PatchProcessor) && method.Name == nameof(PatchProcessor.GetOriginalInstructions) && method.IsPublic), Is.True);
        Assert.That(labels.Any(instruction => instruction.operand is FieldInfo field &&
            field.DeclaringType == typeof(CodeInstruction) && field.Name == nameof(CodeInstruction.labels) && field.IsPublic), Is.True);
        Assert.That(matches.Concat(labels).Concat(initializer).Any(instruction => instruction.operand is MethodInfo method &&
            method.DeclaringType == typeof(Type) && method.Name.StartsWith("Get", StringComparison.Ordinal)), Is.False);
    }

    private sealed class LookupOnly : IGamePatchApplier
    {
        internal List<string> Unbound { get; } = new();
        internal List<(MethodBase Target, string Prefix)> Prefixes { get; } = new();

        internal List<(MethodBase Target, string Postfix)> Postfixes { get; } = new();

        public void Apply(MethodBase target, GamePatch patch)
        {
            if (patch.Prefix is { } prefix) Prefixes.Add((target, prefix.Name));
            if (patch.Postfix is { } postfix) Postfixes.Add((target, postfix.Name));
            foreach (var method in new[] { patch.Prefix, patch.Postfix, patch.Finalizer })
            {
                if (method == null) continue;
                foreach (var parameter in method.GetParameters())
                {
                    if (!Binds(target, parameter))
                        Unbound.Add($"{patch.Target}: {method.DeclaringType?.Name}.{method.Name}({parameter.Name})");
                }
            }
        }

        public void Remove(MethodBase target, GamePatch patch)
        {
        }

        private static bool Binds(MethodBase target, ParameterInfo parameter)
        {
            var name = parameter.Name ?? string.Empty;
            if (Injected.Contains(name)) return true;
            if (name.StartsWith("___", StringComparison.Ordinal))
                return target.DeclaringType?.GetField(name.Substring(3),
                    BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic) != null;
            var original = target.GetParameters().FirstOrDefault(candidate => candidate.Name == name);
            return original != null && Unwrap(parameter.ParameterType).IsAssignableFrom(Unwrap(original.ParameterType));
        }

        private static Type Unwrap(Type type) => type.IsByRef ? type.GetElementType()! : type;
    }
}
