using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using HarmonyLib;
using NUnit.Framework;
using ProbablyStolen.DigitalStorage.Compat.ShopAssist;
using ShopAssist;

namespace ProbablyStolen.DigitalStorage.IntegrationTests;

[NonParallelizable]
internal sealed class ShopAssistPatchTests
{
    [Test]
    public void Register_VerifiedPlacementQueuesPatchesAndRequiresSuccessfulRewrite()
    {
        PatchProcessor.MethodBody = ShopAssistIlFixture.Calls;
        try
        {
            var targets = new ShopAssistTargets();
            PatchProcessor.OriginalInstructions = _ => new PlacementCode(targets).Code;
            var registration = new ShopAssistStockingTests.Registration();

            new ShopAssistPlugin().Register(registration);

            Assert.That(registration.Failure, Is.Null);
            Assert.That(registration.Patches, Is.EqualTo(4));
            Assert.That(registration.Verification!(), Is.Not.Null);
            ShopAssistPatches.Rewrite(new PlacementCode(targets).Code).ToArray();
            Assert.That(registration.Verification(), Is.Null);
        }
        finally
        {
            PatchProcessor.OriginalInstructions = null;
            PatchProcessor.MethodBody = null;
        }
    }

    [TestCase("prepared")]
    [TestCase("useManualFill")]
    [TestCase("readFill")]
    [TestCase("enterLoop")]
    [TestCase("attemptLimit")]
    [TestCase("firstAttempt")]
    [TestCase("hasTime")]
    [TestCase("unknownItem")]
    [TestCase("missingItem")]
    [TestCase("succeeded")]
    [TestCase("nextAttempt")]
    [TestCase("hasFeedback")]
    [TestCase("saveFeedback")]
    public void MatchesAndRewrite_RetargetedBranchKeepsOpcodeAndRejectsPlacement(string role)
    {
        PatchProcessor.MethodBody = ShopAssistIlFixture.Calls;
        try
        {
            var targets = new ShopAssistTargets();
            var plan = new PlacementCode(targets);
            PatchProcessor.OriginalInstructions = _ => plan.Code;
            Assert.That(ShopAssistPatches.Matches(targets), Is.True);
            ShopAssistPatches.Configure(targets, new RecordingIntegrationLog(), () => default);

            var rewritten = ShopAssistPatches.Rewrite(plan.Code.Select(instruction => new CodeInstruction(instruction))).ToArray();
            Assert.That(ShopAssistPatches.RewriteCount, Is.EqualTo(ShopAssistPatches.ExpectedRewrites));
            int Call(string name) => Array.FindIndex(rewritten, instruction => instruction.operand is MethodInfo method && method.Name == name);
            int Target(int index) => Array.FindIndex(rewritten, instruction => instruction.labels.Contains((Label)rewritten[index].operand!));
            var pick = Call(nameof(ShopAssistPatches.TryDigital));
            Assert.That(rewritten[Target(pick + 1)].opcode, Is.EqualTo(OpCodes.Ldloc_S));
            Assert.That(rewritten[Target(pick + 3) + 1].operand, Is.EqualTo(targets.Cursor));
            var yield = Call(nameof(ShopAssistPatches.HasPlacementTime));
            Assert.That(rewritten[Target(yield + 1) + 2].operand, Is.EqualTo(targets.SetPending));
            Assert.That(rewritten[Target(pick + 10) + 20].operand, Is.EqualTo(targets.Notify));
            var physical = Call(nameof(ShopAssistPatches.AllowsPhysical));
            Assert.That(Target(physical + 1), Is.EqualTo(Target(pick + 3)));

            plan.Branches[role].operand = plan.WrongTarget;
            Assert.That(ShopAssistPatches.Matches(targets), Is.False);
            Assert.That(ShopAssistPatches.Rewrite(plan.Code), Is.EqualTo(plan.Code));
            Assert.That(ShopAssistPatches.RewriteCount, Is.Zero);
        }
        finally
        {
            PatchProcessor.OriginalInstructions = null;
            PatchProcessor.MethodBody = null;
        }
    }

    private sealed class PlacementCode
    {
        private readonly ILGenerator _generator = new DynamicMethod("labels", typeof(void), Type.EmptyTypes).GetILGenerator();
        private readonly Dictionary<string, Label> _labels = new();
        internal List<CodeInstruction> Code { get; } = new();
        internal Dictionary<string, CodeInstruction> Branches { get; } = new();
        internal Label WrongTarget { get; }

        internal PlacementCode(ShopAssistTargets targets)
        {
            var locals = targets.PlaceOne.GetMethodBody()!.LocalVariables;
            var closure = locals.Single(local => local.LocalType == typeof(FullGame.PlacementClosure));
            var root = locals.Single(local => local.LocalType == typeof(GameItem));
            var tries = locals.First(local => local.LocalType == typeof(int));
            var deadline = locals.Single(local => local.LocalType == typeof(long));
            var row = typeof(FullGame.PlacementClosure).GetField("stock");
            var count = AccessTools.Method(targets.Rows, "get_Count");
            var label = typeof(Stock).GetField("Name");
            var localized = AccessTools.Method(typeof(L), "F");
            var format = ((Func<string, object[], FormattableString>)FormattableStringFactory.Create).Method;

            Add(OpCodes.Ldarg_0);
            Add(OpCodes.Ldc_I4_1);
            Add(OpCodes.Call, targets.Prepare);
            Branch("prepared", OpCodes.Brtrue_S, "fill");
            Add(OpCodes.Ldc_I4_0);
            Add(OpCodes.Ret);
            Mark("fill", OpCodes.Ldarg_1);
            Add(OpCodes.Ldarg_2);
            Add(OpCodes.Or);
            Branch("useManualFill", OpCodes.Brfalse_S, "noFill");
            Add(OpCodes.Ldarg_0);
            Add(OpCodes.Call, targets.Fill);
            Branch("readFill", OpCodes.Br_S, "storeFill");
            Mark("noFill", OpCodes.Ldc_I4_0);
            Mark("storeFill", OpCodes.Stloc_S, tries);
            WrongTarget = Label("differentBlock");
            Mark("differentBlock", OpCodes.Nop);
            Branch("enterLoop", OpCodes.Br, "loopTest");
            Mark("loopBody", OpCodes.Newobj, typeof(FullGame.PlacementClosure).GetConstructor(Type.EmptyTypes));
            Add(OpCodes.Stloc_S, closure);
            Add(OpCodes.Ldloc_S, tries);
            Add(OpCodes.Ldc_I4_8);
            Branch("attemptLimit", OpCodes.Bge_S, "yield");
            Add(OpCodes.Ldloc_S, tries);
            Add(OpCodes.Ldc_I4_0);
            Branch("firstAttempt", OpCodes.Ble_S, "increment");
            Add(OpCodes.Call, ((Func<long>)Stopwatch.GetTimestamp).Method);
            Add(OpCodes.Ldloc_S, deadline);
            Branch("hasTime", OpCodes.Blt_S, "increment");
            Mark("yield", OpCodes.Ldarg_0);
            Add(OpCodes.Ldc_I4_1);
            Add(OpCodes.Call, targets.SetPending);
            Add(OpCodes.Ldc_I4_0);
            Add(OpCodes.Ret);
            Mark("increment", OpCodes.Ldloc_S, tries);
            Add(OpCodes.Ldc_I4_1);
            Add(OpCodes.Add);
            Add(OpCodes.Stloc_S, tries);
            Add(OpCodes.Ldloc_S, closure);
            Add(OpCodes.Ldarg_0);
            Add(OpCodes.Ldfld, targets.Candidates);
            Add(OpCodes.Ldarg_0);
            Add(OpCodes.Ldarg_0);
            Add(OpCodes.Ldfld, targets.Cursor);
            Add(OpCodes.Stloc_S, tries);
            Add(OpCodes.Ldloc_S, tries);
            Add(OpCodes.Ldc_I4_1);
            Add(OpCodes.Add);
            Add(OpCodes.Stfld, targets.Cursor);
            Add(OpCodes.Ldloc_S, tries);
            Add(OpCodes.Callvirt, AccessTools.Method(targets.Rows, "get_Item"));
            Add(OpCodes.Stfld, row);
            Add(OpCodes.Ldarg_0);
            Add(OpCodes.Ldfld, targets.Native);
            Add(OpCodes.Ldloc_S, closure);
            Add(OpCodes.Ldfld, row);
            Add(OpCodes.Ldfld, targets.Key);
            Add(OpCodes.Ldloca_S, root);
            Add(OpCodes.Callvirt, AccessTools.Method(targets.Native.FieldType, "TryGetValue"));
            Branch("unknownItem", OpCodes.Brfalse, "loopTest");
            Add(OpCodes.Ldloc_S, root);
            Branch("missingItem", OpCodes.Brfalse, "loopTest");
            Add(OpCodes.Nop);
            Add(OpCodes.Nop);
            Add(OpCodes.Callvirt, AccessTools.Method(typeof(SlotMarker), nameof(SlotMarker.TryAcceptOnce)));
            Add(OpCodes.Stloc_S, tries);
            Add(OpCodes.Ldloc_S, tries);
            Add(OpCodes.Ldc_I4_0);
            Branch("succeeded", OpCodes.Bgt_S, "success");
            for (var index = 0; index < 11; index++) Add(OpCodes.Nop);
            Add(OpCodes.Stsfld, targets.Status);
            Add(OpCodes.Ldc_I4_0);
            Add(OpCodes.Ret);
            Mark("success", OpCodes.Ldstr, "success");
            Add(OpCodes.Ldc_I4_2);
            Add(OpCodes.Newarr, typeof(object));
            Add(OpCodes.Dup);
            Add(OpCodes.Ldc_I4_0);
            Add(OpCodes.Ldloc_S, closure);
            Add(OpCodes.Ldfld, row);
            Add(OpCodes.Ldfld, label);
            Add(OpCodes.Stelem_Ref);
            Add(OpCodes.Dup);
            Add(OpCodes.Ldc_I4_1);
            Add(OpCodes.Ldloc_S, tries);
            Add(OpCodes.Box, typeof(int));
            Add(OpCodes.Stelem_Ref);
            Add(OpCodes.Call, format);
            Add(OpCodes.Call, localized);
            Add(OpCodes.Stsfld, targets.Status);
            Add(OpCodes.Ldarg_0);
            Add(OpCodes.Ldloc_S, root);
            Add(OpCodes.Ldc_I4_1);
            Add(OpCodes.Call, targets.Notify);
            Add(OpCodes.Ldc_I4_1);
            Add(OpCodes.Ret);
            Mark("loopTest", OpCodes.Ldarg_0);
            Add(OpCodes.Ldfld, targets.Cursor);
            Add(OpCodes.Ldarg_0);
            Add(OpCodes.Ldfld, targets.Candidates);
            Add(OpCodes.Callvirt, count);
            Branch("nextAttempt", OpCodes.Blt, "loopBody");
            Add(OpCodes.Ldarg_0);
            Add(OpCodes.Ldc_I4_0);
            Add(OpCodes.Stfld, targets.Cursor);
            Add(OpCodes.Ldarg_0);
            Add(OpCodes.Ldfld, targets.Candidates);
            Add(OpCodes.Callvirt, count);
            Add(OpCodes.Ldc_I4_0);
            Branch("hasFeedback", OpCodes.Ble_S, "noStock");
            Add(OpCodes.Ldarg_0);
            Add(OpCodes.Ldfld, targets.Failures);
            Add(OpCodes.Ldloc_S, tries);
            Add(OpCodes.Ldnull);
            Add(OpCodes.Callvirt, AccessTools.Method(typeof(StockingFeedback), "Format"));
            Add(OpCodes.Stsfld, targets.Status);
            for (var index = 0; index < 10; index++) Add(OpCodes.Nop);
            Branch("saveFeedback", OpCodes.Br_S, "exit");
            Mark("noStock", OpCodes.Ldarg_0);
            Add(OpCodes.Ldloc_S, tries);
            Add(OpCodes.Call, AccessTools.Method(typeof(FullGame), "NoStockReason"));
            Add(OpCodes.Stsfld, targets.Status);
            for (var index = 0; index < 8; index++) Add(OpCodes.Nop);
            Mark("exit", OpCodes.Ldc_I4_0);
            Add(OpCodes.Ret);
        }

        private Label Label(string name)
        {
            if (!_labels.TryGetValue(name, out var label)) _labels.Add(name, label = _generator.DefineLabel());
            return label;
        }

        private void Mark(string name, OpCode opcode, object? operand = null)
        {
            Add(opcode, operand);
            Code[^1].labels.Add(Label(name));
        }

        private void Branch(string role, OpCode opcode, string target)
        {
            Add(opcode, Label(target));
            Branches.Add(role, Code[^1]);
        }

        private void Add(OpCode opcode, object? operand = null) => Code.Add(new CodeInstruction(opcode, operand));
    }
}
