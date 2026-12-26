using System;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using NUnit.Framework;
using ProbablyStolen.DigitalStorage.Client.Terminal.Host;
using ProbablyStolen.DigitalStorage.Client.Ui;
using ProbablyStolen.DigitalStorage.Mod.Patches;
using ProbablyStolen.DigitalStorage.Platform.Client;
using ProbablyStolen.DigitalStorage.Platform.Compatibility;
using UnityEngine;

namespace ProbablyStolen.DigitalStorage.GameBindingTests;

internal sealed class NativeModuleWindowBindingTests
{
    [Test]
    public void TerminalModules_AreFoundThroughTheNativeModuleInventory()
    {
        var platform = typeof(WorkbenchModuleBand).Assembly;
        var host = platform.GetType("ProbablyStolen.DigitalStorage.Platform.Client.Terminal.TerminalWindowHost", throwOnError: true)!;
        var native = AccessTools.Method(typeof(MachineHelper), nameof(MachineHelper.GetModuleInv));
        var operations = PatchProcessor.GetOriginalInstructions(AccessTools.Method(host, "SubscribeSources"));
        Assert.That(operations.Count(instruction => instruction.Calls(native)), Is.EqualTo(1));
    }

    [Test]
    public void BandSupplement_ExactlyOneNativeBandRuleMatchesThisBuild() =>
        Assert.That(new[] { WorkbenchModuleBand.HasWindowBand, WorkbenchModuleBand.HasGridBand, WorkbenchModuleBand.HasInventoryListBand }
            .Count(rule => rule), Is.EqualTo(1));

    [Test]
    public void BandSupplement_FitsTheNativeBandRuleOfThisBuild()
    {
        if (WorkbenchModuleBand.HasInventoryListBand) AssertBaysAddedAfterTheNativeCollectionAndBeforeItsUse();
        else AssertCandidatesAddedBeforeUnmodifiedNativeSelection();
    }

    private static void AssertBaysAddedAfterTheNativeCollectionAndBeforeItsUse()
    {
        var collect = AccessTools.Method(typeof(ItemMultiSelectHandler), "CollectBandInventories", Type.EmptyTypes);
        var inventories = AccessTools.Field(typeof(ItemMultiSelectHandler), "bandInventories");
        var compute = PatchProcessor.GetOriginalInstructions(
            AccessTools.Method(typeof(ItemMultiSelectHandler), "ComputeBandItems", new[] { typeof(Rect) })).ToList();
        var collected = compute.FindIndex(instruction => instruction.Calls(collect));
        Assert.That(collected, Is.GreaterThanOrEqualTo(0));
        Assert.That(compute.Count(instruction => instruction.Calls(collect)), Is.EqualTo(1));
        Assert.That(compute.FindIndex(instruction => instruction.LoadsField(inventories)), Is.GreaterThan(collected));
        // The bays are offered to every caller of the collection, so only the band computation may call it.
        var callers = AccessTools.GetDeclaredMethods(typeof(ItemMultiSelectHandler))
            .Where(method => method.GetMethodBody() != null &&
                PatchProcessor.GetOriginalInstructions(method).Any(instruction => instruction.Calls(collect)))
            .Select(method => method.Name);
        Assert.That(callers, Is.EqualTo(new[] { "ComputeBandItems" }));

        var group = WorkbenchModuleBandPatches.Group();
        var patches = (System.Collections.Generic.IReadOnlyList<GamePatch>)typeof(GamePatchGroup)
            .GetProperty("Patches", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(group)!;
        var candidate = patches.Single(patch => patch.Target == "ItemMultiSelectHandler.CollectBandInventories");
        Assert.That(candidate.Transpiler, Is.Null);
        Assert.That(candidate.Postfix?.GetParameters().Single().Name, Is.EqualTo("___bandInventories"));
        Assert.That(candidate.Postfix?.GetParameters().Single().ParameterType, Is.EqualTo(inventories.FieldType));
    }

    private static void AssertCandidatesAddedBeforeUnmodifiedNativeSelection()
    {
        var byWindow = WorkbenchModuleBand.HasWindowBand;
        var target = byWindow
            ? AccessTools.Method(typeof(ItemMultiSelectHandler), "ComputeBandItems", new[] { typeof(Rect) })
            : AccessTools.Method(typeof(ItemMultiSelectHandler), "FindFirstGridTouched", new[] { typeof(Rect), typeof(Vector2) });
        var append = AccessTools.Method(typeof(WorkbenchModuleBand), byWindow
            ? nameof(WorkbenchModuleBand.WindowItems) : nameof(WorkbenchModuleBand.WindowGrids));
        var native = PatchProcessor.GetOriginalInstructions(target);
        var patched = WorkbenchModuleBandPatches.AddCandidates(native).ToList();
        var index = patched.FindIndex(instruction => instruction.Calls(append));
        Assert.That(index, Is.GreaterThan(2));
        var scan = patched[index - 3].operand as MethodInfo;
        Assert.That(scan?.DeclaringType, Is.EqualTo(typeof(GraphUtils)));
        Assert.That(scan?.Name, Is.EqualTo(nameof(GraphUtils.FindChildrenType)));
        Assert.That(scan?.GetGenericArguments(), Is.EqualTo(new[] { byWindow ? typeof(GameItem) : typeof(GameInventory) }));
        Assert.That(patched[index - 2].opcode, Is.EqualTo(patched[index - 6].opcode));
        Assert.That(patched[index - 2].operand, Is.EqualTo(patched[index - 6].operand));
        Assert.That(patched[index - 1].opcode, Is.EqualTo(OpCodes.Isinst));
        Assert.That(patched[index - 1].operand, Is.EqualTo(typeof(PixelWindow)));
        if (byWindow)
        {
            var bandWindow = AccessTools.Field(typeof(ItemMultiSelectHandler), "bandWindow");
            var loadWindow = patched.FindIndex(instruction => instruction.LoadsField(bandWindow));
            Assert.That(loadWindow, Is.InRange(0, index - 7));
            Assert.That(patched[loadWindow + 1].IsStloc(), Is.True);
            Assert.That(patched[index - 2].LocalIndex(), Is.EqualTo(patched[loadWindow + 1].LocalIndex()));
        }
        Assert.That(patched.Count(instruction => instruction.Calls(append)), Is.EqualTo(1));
        Assert.That(patched.Take(index - 2).Concat(patched.Skip(index + 1)), Is.EqualTo(native));
    }

    [Test]
    public void MarqueeStart_GuardsTheResultUsedByTheNativePressHandler()
    {
        var surface = AccessTools.Method(typeof(ItemMultiSelectHandler), "IsPointerOverDragSurface", new[] { typeof(Vector2) });
        var press = AccessTools.Method(typeof(ItemMultiSelectHandler), "OnEventPress");
        var native = PatchProcessor.GetOriginalInstructions(press).ToList();
        var index = native.FindIndex(instruction => instruction.Calls(surface));
        Assert.That(index, Is.GreaterThanOrEqualTo(0));

        var guard = AccessTools.Method(typeof(NativeMarqueeStartPatch), "BlocksBandStart");
        var patched = NativeMarqueeStartPatch.GuardBandStart(native.Select(instruction => new CodeInstruction(instruction))).ToList();
        Assert.That(patched[index].opcode, Is.EqualTo(OpCodes.Dup));
        Assert.That(patched[index].labels, Is.EqualTo(native[index].labels));
        Assert.That(patched[index + 1].Calls(surface), Is.True);
        Assert.That(patched[index + 2].Calls(guard), Is.True);
        Assert.That(patched[index + 3].opcode, Is.EqualTo(native[index + 1].opcode));
        Assert.That(patched.Count, Is.EqualTo(native.Count + 2));
        Assert.That(guard.GetParameters().Select(parameter => parameter.ParameterType), Is.EqualTo(new[] { typeof(Vector2), typeof(bool) }));
        Assert.That(guard.ReturnType, Is.EqualTo(typeof(bool)));
    }

    [Test]
    public void HidePatch_PreflightsOnlyNonEvictionNativeBack()
    {
        var group = NativeMachinePagePatches.Group();
        var patches = (System.Collections.Generic.IReadOnlyList<GamePatch>)typeof(GamePatchGroup)
            .GetProperty("Patches", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(group)!;
        var hide = patches.Single(patch => patch.Target == "PixelWindow.Hide");
        Assert.That(hide.Prefix, Is.EqualTo(AccessTools.Method(typeof(NativeMachinePagePatches), "BeforeHide")));
        Assert.That(hide.Postfix, Is.EqualTo(AccessTools.Method(typeof(NativeMachinePagePatches), "Hidden")));
        var beforeHide = AccessTools.Method(typeof(NativeMachinePagePatches), "BeforeHide");
        Assert.That(beforeHide.ReturnType, Is.EqualTo(typeof(bool)));
        Assert.That(beforeHide.GetParameters().Select(parameter => (parameter.Name, parameter.ParameterType)), Is.EqualTo(new[]
        {
            ("__instance", typeof(PixelWindow)), ("__result", typeof(PixelWindow).MakeByRefType())
        }));
        var remember = AccessTools.Method(typeof(GameItem), nameof(GameItem.RememberContentWindowPositionIfMine));
        var rememberCalls = PatchProcessor.GetOriginalInstructions(remember).ToList();
        var visible = AccessTools.Method(typeof(PixelWindow), nameof(PixelWindow.IsVisible));
        var rememberTabs = AccessTools.Method(typeof(GameItem), "RememberContentTabs");
        Assert.That(rememberCalls.FindIndex(instruction => instruction.Calls(visible)), Is.InRange(0,
            rememberCalls.FindIndex(instruction => instruction.Calls(rememberTabs)) - 1));
    }

    [Test]
    public void ControllerHome_StagesBodyBeforeSchedulingTheOpenFunnel()
    {
        var platform = typeof(WorkbenchModuleBand).Assembly;
        var controller = platform.GetType("ProbablyStolen.DigitalStorage.Platform.Client.ControllerWindow", throwOnError: true)!;
        var prepare = AccessTools.Method(controller, "PrepareHome");
        var stage = AccessTools.Method(controller, "StageContent");
        var funnel = AccessTools.Method(controller, "FunnelOnOpen");
        var power = platform.GetType("ProbablyStolen.DigitalStorage.Platform.Network.GridNetworkPowerCoordinator", throwOnError: true)!;
        var transfer = AccessTools.Method(power, "Funnel");
        var onPublished = AccessTools.Method(typeof(UiBuildTransaction), nameof(UiBuildTransaction.OnPublished));
        var preparation = PatchProcessor.GetOriginalInstructions(prepare).ToList();
        var staged = preparation.FindIndex(instruction => instruction.Calls(stage));
        var scheduled = preparation.FindIndex(instruction => instruction.opcode == OpCodes.Ldftn && Equals(instruction.operand, funnel));

        Assert.That(staged, Is.InRange(0, scheduled - 1));
        Assert.That(preparation.Skip(scheduled).Count(instruction => instruction.Calls(onPublished)), Is.EqualTo(1));
        Assert.That(preparation.Any(instruction => instruction.Calls(transfer)), Is.False);
        Assert.That(PatchProcessor.GetOriginalInstructions(funnel).Count(instruction => instruction.Calls(transfer)), Is.EqualTo(1));
    }

    [TestCase("Bus.IOBusOverviewView", "BuildSlots")]
    [TestCase("PartitionWindow", "RenderBody")]
    [TestCase("Terminal.SubScreen", "TryReplaceRegion")]
    public void LocalRedraw_UsesTheRollbackCapableSubtreeSwap(string path, string method)
    {
        var platform = typeof(WorkbenchModuleBand).Assembly;
        var type = platform.GetType("ProbablyStolen.DigitalStorage.Platform.Client." + path, throwOnError: true)!;
        var stage = platform.GetType("ProbablyStolen.DigitalStorage.Platform.Client.UiStaging", throwOnError: true)!;
        var operations = PatchProcessor.GetOriginalInstructions(AccessTools.Method(type, method)).ToList();
        Assert.That(operations.Count(instruction => instruction.Calls(AccessTools.Method(stage, "TryReplace"))), Is.EqualTo(1));
    }

    [TestCase("Terminal.Features.CategoryTerminal.CategoryEditScreen", "Redraw")]
    [TestCase("Bus.IOBusSlotScreen", "Redraw")]
    [TestCase("Bus.IOBusRuleScreen", "ProbablyStolen.DigitalStorage.Platform.Client.Rules.IRuleDetailHost.RebuildPage")]
    public void ScreenRedraw_RequestsAHostCandidate(string path, string method)
    {
        var platform = typeof(WorkbenchModuleBand).Assembly;
        var type = platform.GetType("ProbablyStolen.DigitalStorage.Platform.Client." + path, throwOnError: true)!;
        var screen = platform.GetType("ProbablyStolen.DigitalStorage.Platform.Client.Terminal.SubScreen", throwOnError: true)!;
        var operations = PatchProcessor.GetOriginalInstructions(AccessTools.Method(type, method)).ToList();
        Assert.That(operations.Count(instruction => instruction.Calls(AccessTools.Method(screen, "RefreshContent"))), Is.EqualTo(1));
    }

    [TestCase("Terminal.Features.CategoryTerminal.CategoryConfigScreen")]
    [TestCase("Terminal.Features.Stacking.StackingRulesScreen")]
    [TestCase("Terminal.Features.Stacking.StackingItemEditorScreen")]
    public void ListPageEdit_UpdatesTheShownControls(string path)
    {
        var platform = typeof(WorkbenchModuleBand).Assembly;
        var type = platform.GetType("ProbablyStolen.DigitalStorage.Platform.Client." + path, throwOnError: true)!;
        var screen = platform.GetType("ProbablyStolen.DigitalStorage.Platform.Client.Terminal.SubScreen", throwOnError: true)!;
        var operations = PatchProcessor.GetOriginalInstructions(AccessTools.Method(type, "Edit")).ToList();
        Assert.That(operations.Count(instruction => instruction.Calls(AccessTools.Method(screen, "Update"))), Is.EqualTo(1));
    }

    [Test]
    public void ScreenRefresh_ValidatesAndFitsBeforeThePlatformChangesThePublishedScreen()
    {
        const string prefix = "ProbablyStolen.DigitalStorage.Platform.Client.";
        var platform = typeof(WorkbenchModuleBand).Assembly;
        var host = platform.GetType(prefix + "Terminal.TerminalWindowHost", throwOnError: true)!;
        var screen = platform.GetType(prefix + "Terminal.SubScreen", throwOnError: true)!;
        var request = AccessTools.Method(host, "RefreshScreenContent");
        var partition = platform.GetType(prefix + "PartitionWindow", throwOnError: true)!;
        Assert.That(PatchProcessor.GetOriginalInstructions(AccessTools.Method(partition, "RefreshDetailScreen"))
            .Count(instruction => instruction.Calls(request)), Is.EqualTo(1));

        var operations = PatchProcessor.GetOriginalInstructions(AccessTools.Method(host, "TryRefreshScreenContent")).ToList();
        int Call(MethodInfo target) => operations.FindIndex(instruction => instruction.Calls(target));
        var stage = Call(AccessTools.Method(screen, "Show"));
        var measure = Call(AccessTools.Method(screen, "FitPrepared"));
        var publish = Call(AccessTools.Method(screen, "Publish"));
        var complete = Call(AccessTools.Method(typeof(UiBuildTransaction), nameof(UiBuildTransaction.Complete)));
        var retire = Call(AccessTools.Method(host, "RemovePage"));
        var rollback = AccessTools.Method(typeof(UiBuildTransaction), nameof(UiBuildTransaction.Rollback));
        var isCurrent = AccessTools.Method(typeof(TerminalHost), "IsCurrentPage");
        using var assertions = Assert.EnterMultipleScope();
        Assert.That(stage, Is.InRange(0, measure - 1));
        Assert.That(operations.GetRange(measure, publish - measure).Any(instruction => instruction.Calls(isCurrent)), Is.True);
        Assert.That(publish, Is.InRange(measure + 1, complete - 1));
        Assert.That(retire, Is.GreaterThan(complete));
        Assert.That(operations.Count(instruction => instruction.Calls(rollback)), Is.EqualTo(2));
    }

    [Test]
    public void Lifecycle_NativeGlobalHideBypassesCloseCallback_AndEscapeYieldsToNativeCancellation()
    {
        var hide = AccessTools.Method(typeof(PixelWindow), nameof(PixelWindow.Hide), Type.EmptyTypes);
        var close = AccessTools.Method(typeof(WindowsHandler), nameof(WindowsHandler.CloseWindow), new[] { typeof(PixelWindow) });
        var remember = AccessTools.Method(typeof(GameItem), nameof(GameItem.RememberContentWindowPositionIfMine), new[] { typeof(PixelWindow) });
        Assert.That(PatchProcessor.GetOriginalInstructions(hide).Count(instruction => instruction.Calls(remember)), Is.EqualTo(1));
        var closeCallback = AccessTools.PropertyGetter(typeof(PixelWindow), nameof(PixelWindow.closeCallback));
        Assert.That(PatchProcessor.GetOriginalInstructions(hide).Any(instruction => instruction.Calls(closeCallback)), Is.False);
        var closing = PatchProcessor.GetOriginalInstructions(close).ToList();
        Assert.That(closing.FindIndex(instruction => instruction.Calls(closeCallback)), Is.InRange(0,
            closing.FindIndex(instruction => instruction.Calls(hide)) - 1));

        var escape = AccessTools.Method(typeof(StoreUIManager), "CloseTopmostEscapeTarget");
        var cancel = typeof(StoreUIManager).GetMethods().Single(method => method.Name == "ResolveEscape");
        var operations = PatchProcessor.GetOriginalInstructions(cancel).ToList();
        var closeWindow = operations.FindIndex(instruction => instruction.Calls(escape));
        foreach (var handler in new[] { typeof(ItemMultiSelectHandler), typeof(ItemMouseDragHandler) })
            Assert.That(operations.FindIndex(instruction => instruction.Calls(AccessTools.Method(handler, "Cancel"))),
                Is.InRange(0, closeWindow - 1));
    }
}
