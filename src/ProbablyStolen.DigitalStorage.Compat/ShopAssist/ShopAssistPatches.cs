using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using HarmonyLib;
using ProbablyStolen.DigitalStorage.Api;
using ProbablyStolen.DigitalStorage.Api.Integration;

namespace ProbablyStolen.DigitalStorage.Compat.ShopAssist;

internal static class ShopAssistPatches
{
    private static ShopAssistTargets? _targets;
    private static ShopAssistStocking? _stocking;
    private static IIntegrationLog? _log;
    private static Func<ShopAssistPlacementPolicy>? _options;
    private static object? _pickedRow;

    // Harmony's game build exposes Label and ILGenerator from Mono's mscorlib. Their values work as opaque objects.
    private static readonly FieldInfo InstructionLabels = typeof(CodeInstruction).GetField("labels", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!;
    private static readonly MethodInfo OriginalInstructions = typeof(PatchProcessor).GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static)
        .Single(method => method.Name == "GetOriginalInstructions" && method.GetParameters().Length == 2 &&
            method.GetParameters()[0].ParameterType == typeof(MethodBase) && method.GetParameters()[1].IsOut);

    private static readonly MethodInfo FormatString = ((Func<string, object[], FormattableString>)FormattableStringFactory.Create).Method;

    internal const int ExpectedRewrites = 5;

    internal static int RewriteCount { get; private set; }

    internal static void Configure(ShopAssistTargets targets, IIntegrationLog log, Func<ShopAssistPlacementPolicy> options)
    {
        Attach(null);
        (_targets, _log, _options) = (targets, log, options);
        RewriteCount = 0;
    }

    internal static void Attach(IDigitalStorageRuntime? runtime)
    {
        _stocking?.Detach();
        _stocking = runtime != null && _targets != null && _log != null && _options != null && RewriteCount == ExpectedRewrites
            ? new ShopAssistStocking(_targets, runtime, _log, _options) : null;
    }

    public static void Invalidate() => _stocking?.Invalidate();

    public static Exception? Finish(object __instance, bool __result, Exception? __exception)
    {
        try
        {
            if (__result || __exception != null || _targets?.Pending.Invoke(__instance, null) is not true) Invalidate();
        }
        catch (Exception error)
        {
            Invalidate();
            _log?.Warning("shop_assist_state_failed", $"Shop Assist placement state could not be read ({error.GetType().Name}).");
        }

        return __exception;
    }

    public static bool PrepareOverlay(bool ready, object game, bool auto, bool budgetRun) =>
        ready && (_stocking?.Prepare(game, auto, budgetRun) ?? true);

    public static int LoopCount(IList physical, object game)
    {
        var additional = _stocking?.RemainingCount(game) ?? 0;
        return additional > int.MaxValue - physical.Count ? int.MaxValue : physical.Count + additional;
    }

    public static int FeedbackCount(IList physical, object game) =>
        _stocking?.HasFeedback(game) == true ? Math.Max(physical.Count, 1) : physical.Count;

    public static bool TryDigital(object game, out GameItem? root, out int moved)
    {
        root = null;
        moved = 0;
        _pickedRow = null;
        return _stocking?.TryDigital(game, out root, out moved, out _pickedRow) == true;
    }

    public static object? TakePickedRow()
    {
        var row = _pickedRow;
        _pickedRow = null;
        return row;
    }

    public static bool HasPlacementTime(object game, int tried, long deadline) =>
        _stocking?.ShouldYield(game) != true && (tried == 0 || Stopwatch.GetTimestamp() < deadline);

    public static bool AllowsPhysical(object game, GameItem root) => _stocking?.AllowsPhysical(game, root) != false;

    public static bool StopUncertain()
    {
        _targets?.Status.SetValue(null, "Shop Assist: digital stocking stopped. Check the digital stock and counter before retrying.");
        return false;
    }

    internal static bool Matches(ShopAssistTargets targets) =>
        OriginalInstructions.Invoke(null, new object?[] { targets.PlaceOne, null }) is IReadOnlyList<CodeInstruction> original &&
        Find(original, targets) != null;

    public static IEnumerable<CodeInstruction> Rewrite(IEnumerable<CodeInstruction> instructions)
    {
        var code = instructions.ToList();
        RewriteCount = 0;
        if (_targets is not { } targets || Find(code, targets) is not { } points)
        {
            // Another transpiler can invalidate the anchors after the integration was activated.
            _stocking?.Detach();
            _stocking = null;
            return code;
        }

        var prepare = AccessTools.Method(typeof(ShopAssistPatches), nameof(PrepareOverlay));
        var pick = AccessTools.Method(typeof(ShopAssistPatches), nameof(TryDigital));
        var row = AccessTools.Method(typeof(ShopAssistPatches), nameof(TakePickedRow));
        var loop = AccessTools.Method(typeof(ShopAssistPatches), nameof(LoopCount));
        var feedback = AccessTools.Method(typeof(ShopAssistPatches), nameof(FeedbackCount));
        var timer = AccessTools.Method(typeof(ShopAssistPatches), nameof(HasPlacementTime));
        var physical = AccessTools.Method(typeof(ShopAssistPatches), nameof(AllowsPhysical));
        var stop = AccessTools.Method(typeof(ShopAssistPatches), nameof(StopUncertain));
        var timerExpired = code[points.Timer - 1].operand;
        var loopStart = code[points.Timer - 6].operand;
        var succeeded = code[points.Transfer + 4].operand;
        var closure = code[points.Pick];
        var physicalStart = code[points.Timer + 2].operand;
        code[points.Pick - 4].MoveLabelsTo(closure);
        code[points.Timer - 1].opcode = OpCodes.Bge;

        var result = new List<CodeInstruction>(code.Count + 24);
        for (var i = 0; i < code.Count; i++)
        {
            if (i == points.Timer)
            {
                // Keep the eight-attempt guard. Replace the time guard while reusing its two branch destinations.
                var loadGame = new CodeInstruction(OpCodes.Ldarg_0);
                code[i].MoveLabelsTo(loadGame);
                result.Add(loadGame);
                result.Add(new CodeInstruction(OpCodes.Ldloc, (short)points.TriesLocal));
                result.Add(new CodeInstruction(OpCodes.Ldloc, (short)points.DeadlineLocal));
                result.Add(new CodeInstruction(OpCodes.Call, timer));
                result.Add(new CodeInstruction(OpCodes.Brfalse, timerExpired));
                i = points.Pick - 5;
                RewriteCount++;
                continue;
            }

            if (i == points.Pick)
            {
                result.Add(new CodeInstruction(OpCodes.Ldarg_0));
                result.Add(new CodeInstruction(OpCodes.Ldloca, (short)points.NativeLocal));
                result.Add(new CodeInstruction(OpCodes.Ldloca, (short)points.MovedLocal));
                result.Add(new CodeInstruction(OpCodes.Call, pick));
                result.Add(new CodeInstruction(OpCodes.Brfalse, physicalStart));
                result.Add(new CodeInstruction(OpCodes.Ldloc, (short)points.MovedLocal));
                result.Add(new CodeInstruction(OpCodes.Brfalse, loopStart));
                var transferResult = new CodeInstruction(OpCodes.Ldloc, (short)points.MovedLocal);
                result.Add(new CodeInstruction(closure.opcode, closure.operand));
                result.Add(new CodeInstruction(OpCodes.Call, row));
                result.Add(new CodeInstruction(OpCodes.Castclass, targets.Key.DeclaringType));
                result.Add(new CodeInstruction(OpCodes.Stfld, points.ClosureRow));
                result.Add(transferResult);
                result.Add(new CodeInstruction(OpCodes.Ldc_I4_0));
                result.Add(new CodeInstruction(OpCodes.Bgt, succeeded));
                result.Add(new CodeInstruction(OpCodes.Call, stop));
                result.Add(new CodeInstruction(OpCodes.Ret));
                RewriteCount++;
            }

            if (i == points.NativeStore + 1)
            {
                result.Add(new CodeInstruction(OpCodes.Ldarg_0));
                result.Add(new CodeInstruction(OpCodes.Ldloc, (short)points.NativeLocal));
                result.Add(new CodeInstruction(OpCodes.Call, physical));
                result.Add(new CodeInstruction(OpCodes.Brfalse, loopStart));
            }

            if (i == points.Loop || i == points.Feedback)
            {
                var loadGame = new CodeInstruction(OpCodes.Ldarg_0);
                code[i].MoveLabelsTo(loadGame);
                result.Add(loadGame);
                result.Add(new CodeInstruction(OpCodes.Call, i == points.Loop ? loop : feedback));
                RewriteCount++;
                continue;
            }

            result.Add(code[i]);
            if (i == points.Prepare)
            {
                result.Add(new CodeInstruction(OpCodes.Ldarg_0));
                result.Add(new CodeInstruction(OpCodes.Ldarg_1));
                result.Add(new CodeInstruction(OpCodes.Ldarg_2));
                result.Add(new CodeInstruction(OpCodes.Call, prepare));
                RewriteCount++;
            }
        }

        // Existing branches still reach the original yield body, which now follows the ordinary return.
        for (var index = points.Timer + 6; index < points.Pick - 4; index++) result.Add(code[index]);
        return result;
    }

    private static Anchors? Find(IReadOnlyList<CodeInstruction> code, ShopAssistTargets targets)
    {
        var prepare = Unique(code, instruction => instruction.Calls(targets.Prepare));
        var transferMethod = AccessTools.Method(typeof(SlotMarker), nameof(SlotMarker.TryAcceptOnce), new[] { typeof(int) });
        var transfer = Unique(code, instruction => transferMethod != null && instruction.Calls(transferMethod));
        var nativeGet = Unique(code, instruction => IsCall(instruction, targets.Native.FieldType, "get_Item", typeof(GameItem), typeof(long)));
        var rowGet = Unique(code, instruction => IsCall(instruction, targets.Rows, "get_Item", targets.Key.DeclaringType!, typeof(int)));
        if (prepare < 2 || prepare + 3 >= code.Count || transfer < 2 || rowGet < 35 || nativeGet != rowGet + 7 || transfer + 5 >= code.Count ||
            !At(code, prepare - 2, OpCodes.Ldarg_0) || !At(code, prepare - 1, OpCodes.Ldc_I4_1) ||
            !Branch(code[prepare + 1], OpCodes.Brtrue, OpCodes.Brtrue_S) ||
            !At(code, prepare + 2, OpCodes.Ldc_I4_0) || !At(code, prepare + 3, OpCodes.Ret)) return null;

        var pick = rowGet - 12;
        var timer = pick - 15;
        var row = code[rowGet + 1].operand as FieldInfo;
        var localTypes = targets.PlaceOne.GetMethodBody()?.LocalVariables;
        var closureLocal = Local(code[pick]);
        var rootLocal = Local(code[nativeGet + 1]);
        var unitsLocal = Local(code[transfer + 1]);
        var triesLocal = Local(code[timer - 3]);
        var deadlineLocal = Local(code[timer + 4]);
        if (row == null || row.Name != "stock" || row.IsStatic || row.IsInitOnly || row.FieldType != targets.Key.DeclaringType ||
            row.DeclaringType?.DeclaringType != targets.PlaceOne.DeclaringType ||
            !LocalType(localTypes, closureLocal, row.DeclaringType!) || !LocalType(localTypes, rootLocal, typeof(GameItem)) ||
            !LocalType(localTypes, unitsLocal, typeof(int)) || !LocalType(localTypes, triesLocal, typeof(int)) ||
            !LocalType(localTypes, deadlineLocal, typeof(long)) ||
            !At(code, pick + 1, OpCodes.Ldarg_0) || !Field(code[pick + 2], OpCodes.Ldfld, targets.Candidates) ||
            !At(code, pick + 3, OpCodes.Ldarg_0) || !At(code, pick + 4, OpCodes.Ldarg_0) ||
            !Field(code[pick + 5], OpCodes.Ldfld, targets.Cursor) || !At(code, pick + 8, OpCodes.Ldc_I4_1) ||
            !At(code, pick + 9, OpCodes.Add) || !Field(code[pick + 10], OpCodes.Stfld, targets.Cursor) ||
            !Field(code[rowGet + 1], OpCodes.Stfld, row) || !Field(code[rowGet + 3], OpCodes.Ldfld, targets.Native) ||
            !Loads(code[rowGet + 4], closureLocal) || !Field(code[rowGet + 5], OpCodes.Ldfld, row) ||
            !Field(code[rowGet + 6], OpCodes.Ldfld, targets.Key) || !Stores(code[nativeGet + 1], rootLocal) ||
            !Stores(code[transfer + 1], unitsLocal) || !Loads(code[transfer + 2], unitsLocal) || !Loads(code[pick], closureLocal) ||
            !At(code, transfer + 3, OpCodes.Ldc_I4_0) || !Branch(code[transfer + 4], OpCodes.Bgt, OpCodes.Bgt_S)) return null;

        var counts = Enumerable.Range(0, code.Count).Where(index => IsCall(code[index], targets.Rows, "get_Count", typeof(int))).ToArray();
        if (counts.Length != 2) return null;
        var loop = counts[0];
        var feedback = counts[1];
        if (loop < transfer + 5 || feedback != loop + 7) return null;
        if (!At(code, loop - 4, OpCodes.Ldarg_0) || !Field(code[loop - 3], OpCodes.Ldfld, targets.Cursor) ||
            !At(code, loop - 2, OpCodes.Ldarg_0) || !Field(code[loop - 1], OpCodes.Ldfld, targets.Candidates) ||
            !Branch(code[loop + 1], OpCodes.Blt, OpCodes.Blt_S) ||
            !At(code, loop + 2, OpCodes.Ldarg_0) || !At(code, loop + 3, OpCodes.Ldc_I4_0) ||
            !Field(code[loop + 4], OpCodes.Stfld, targets.Cursor) ||
            !Field(code[feedback - 1], OpCodes.Ldfld, targets.Candidates) ||
            new[] { prepare, pick, loop - 4, transfer + 2, loop, feedback }.Any(index => code[index].blocks.Count != 0)) return null;

        if (!MatchesTimer(code, targets, timer, pick) || !MatchesSuccess(code, targets, transfer, closureLocal, row, rootLocal, unitsLocal) ||
            !MatchesDestinations(code, targets, prepare, timer, pick, nativeGet, transfer, loop, feedback)) return null;
        return new Anchors(prepare, timer, pick, nativeGet + 1, transfer, loop, feedback, row, rootLocal, unitsLocal, triesLocal, deadlineLocal);
    }

    private static int Unique(IReadOnlyList<CodeInstruction> code, Func<CodeInstruction, bool> matches)
    {
        var found = -1;
        for (var index = 0; index < code.Count; index++)
        {
            if (!matches(code[index])) continue;
            if (found >= 0) return -1;
            found = index;
        }

        return found;
    }

    private static bool IsCall(CodeInstruction instruction, Type owner, string name, Type returns, params Type[] parameters) =>
        instruction.opcode == OpCodes.Callvirt && instruction.operand is MethodInfo method && method.Name == name &&
        ShopAssistMemberShape.Method(method, owner, false, returns, parameters);

    private static bool LocalType(IList<LocalVariableInfo>? locals, int index, Type type) =>
        locals != null && index >= 0 && index < locals.Count && locals[index].LocalType == type;

    private static int Local(CodeInstruction code) => code.opcode.OperandType is OperandType.InlineVar or OperandType.ShortInlineVar
        ? code.operand is LocalVariableInfo local ? local.LocalIndex : -1
        : code.opcode == OpCodes.Ldloc_0 || code.opcode == OpCodes.Stloc_0 ? 0
        : code.opcode == OpCodes.Ldloc_1 || code.opcode == OpCodes.Stloc_1 ? 1
        : code.opcode == OpCodes.Ldloc_2 || code.opcode == OpCodes.Stloc_2 ? 2
        : code.opcode == OpCodes.Ldloc_3 || code.opcode == OpCodes.Stloc_3 ? 3 : -1;

    private static bool At(IReadOnlyList<CodeInstruction> code, int index, OpCode op) => code[index].opcode == op;

    private static bool Field(CodeInstruction instruction, OpCode opcode, FieldInfo field) =>
        instruction.opcode == opcode && Equals(instruction.operand, field);

    private static bool Branch(CodeInstruction instruction, OpCode longForm, OpCode shortForm) =>
        instruction.opcode == longForm || instruction.opcode == shortForm;

    private static bool MatchesTimer(IReadOnlyList<CodeInstruction> code, ShopAssistTargets targets, int timer, int pick)
    {
        var clock = ((Func<long>)Stopwatch.GetTimestamp).Method;
        var tried = Local(code[timer]);
        return tried >= 0 && Loads(code[timer], tried) && Loads(code[timer - 3], tried) && At(code, timer - 2, OpCodes.Ldc_I4_8) &&
            HasTarget(code[timer - 1], OpCodes.Bge, OpCodes.Bge_S) && At(code, timer + 1, OpCodes.Ldc_I4_0) &&
            HasTarget(code[timer + 2], OpCodes.Ble, OpCodes.Ble_S) && code[timer + 3].Calls(clock) &&
            Loads(code[timer + 4], Local(code[timer + 4])) && HasTarget(code[timer + 5], OpCodes.Blt, OpCodes.Blt_S) &&
            At(code, timer + 6, OpCodes.Ldarg_0) && At(code, timer + 7, OpCodes.Ldc_I4_1) &&
            code[timer + 8].Calls(targets.SetPending) && At(code, timer + 9, OpCodes.Ldc_I4_0) && At(code, timer + 10, OpCodes.Ret) &&
            Loads(code[pick - 4], tried) && At(code, pick - 3, OpCodes.Ldc_I4_1) &&
            At(code, pick - 2, OpCodes.Add) && Stores(code[pick - 1], tried) &&
            HasTarget(code[timer - 6], OpCodes.Br, OpCodes.Br_S) &&
            Enumerable.Range(timer - 6, pick - timer + 6).All(index => code[index].blocks.Count == 0);
    }

    private static bool MatchesSuccess(IReadOnlyList<CodeInstruction> code, ShopAssistTargets targets, int transfer,
        int closure, FieldInfo row, int root, int units)
    {
        var start = transfer + 19;
        return start + 19 < code.Count && Field(code[start - 3], OpCodes.Stsfld, targets.Status) &&
            At(code, start - 2, OpCodes.Ldc_I4_0) && At(code, start - 1, OpCodes.Ret) &&
            At(code, start, OpCodes.Ldstr) && At(code, start + 1, OpCodes.Ldc_I4_2) && At(code, start + 2, OpCodes.Newarr) &&
            Equals(code[start + 2].operand, typeof(object)) &&
            At(code, start + 3, OpCodes.Dup) && At(code, start + 4, OpCodes.Ldc_I4_0) && Loads(code[start + 5], closure) &&
            Field(code[start + 6], OpCodes.Ldfld, row) && code[start + 7].operand is FieldInfo name &&
            name.Name == "Name" && name.DeclaringType == row.FieldType && name.FieldType == typeof(string) &&
            At(code, start + 7, OpCodes.Ldfld) && At(code, start + 8, OpCodes.Stelem_Ref) &&
            At(code, start + 9, OpCodes.Dup) && At(code, start + 10, OpCodes.Ldc_I4_1) && Loads(code[start + 11], units) &&
            At(code, start + 12, OpCodes.Box) && Equals(code[start + 12].operand, typeof(int)) &&
            At(code, start + 13, OpCodes.Stelem_Ref) && code[start + 14].Calls(FormatString) && At(code, start + 15, OpCodes.Call) &&
            code[start + 15].operand is MethodInfo localize && localize.Name == "F" && localize.DeclaringType?.FullName == "ShopAssist.L" &&
            ShopAssistMemberShape.Method(localize, localize.DeclaringType, true, typeof(string), typeof(FormattableString)) &&
            Field(code[start + 16], OpCodes.Stsfld, targets.Status) && At(code, start + 17, OpCodes.Ldarg_0) &&
            Loads(code[start + 18], root) && At(code, start + 19, OpCodes.Ldc_I4_1) && start + 22 < code.Count &&
            code[start + 20].Calls(targets.Notify) && At(code, start + 21, OpCodes.Ldc_I4_1) && At(code, start + 22, OpCodes.Ret);
    }

    private static bool MatchesDestinations(IReadOnlyList<CodeInstruction> code, ShopAssistTargets targets,
        int prepare, int timer, int pick, int nativeGet, int transfer, int loop, int feedback)
    {
        var labels = new Dictionary<object, int>();
        for (var index = 0; index < code.Count; index++)
            foreach (var label in Labels(code[index]))
            {
                if (labels.ContainsKey(label)) return false;
                labels.Add(label, index);
            }

        bool Reaches(int branch, int destination) => code[branch].operand is { } label &&
            labels.TryGetValue(label, out var index) && index == destination;
        bool EntersOnlyFrom(int target, params int[] expected)
        {
            if (code[target].blocks.Count != 0) return false;
            for (var index = 0; index < code.Count; index++)
            {
                var instruction = code[index];
                if (instruction.opcode.FlowControl is not (FlowControl.Branch or FlowControl.Cond_Branch)) continue;
                var enters = instruction.operand is Array branches ? branches.Cast<object>().Any(label => Labels(code[target]).Contains(label)) :
                    Labels(code[target]).Contains(instruction.operand);
                if (enters && !expected.Contains(index)) return false;
            }
            return true;
        }

        bool HasNoEntry(int first, int last) => Enumerable.Range(first, last - first + 1)
            .All(index => Labels(code[index]).Count == 0 && code[index].blocks.Count == 0);

        var loopBody = timer - 5;
        return prepare + 12 < timer && feedback + 14 == code.Count - 1 &&
            Reaches(prepare + 1, prepare + 4) && EntersOnlyFrom(prepare + 4, prepare + 1) && At(code, prepare + 4, OpCodes.Ldarg_1) &&
            At(code, prepare + 5, OpCodes.Ldarg_2) && At(code, prepare + 6, OpCodes.Or) &&
            HasTarget(code[prepare + 7], OpCodes.Brfalse, OpCodes.Brfalse_S) && Reaches(prepare + 7, prepare + 11) &&
            At(code, prepare + 8, OpCodes.Ldarg_0) && code[prepare + 9].Calls(targets.Fill) &&
            HasTarget(code[prepare + 10], OpCodes.Br, OpCodes.Br_S) && Reaches(prepare + 10, prepare + 12) &&
            At(code, prepare + 11, OpCodes.Ldc_I4_0) && Stores(code[prepare + 12], Local(code[prepare + 12])) &&
            Reaches(timer - 6, loop - 4) && At(code, loopBody, OpCodes.Newobj) &&
            code[loopBody].operand is ConstructorInfo ctor && code[pick + 13].operand is FieldInfo row &&
            ctor.DeclaringType == row.DeclaringType &&
            Stores(code[loopBody + 1], Local(code[pick])) && Reaches(loop + 1, loopBody) &&
            EntersOnlyFrom(loopBody, loop + 1) && Reaches(timer - 1, timer + 6) && EntersOnlyFrom(timer + 6, timer - 1) &&
            Reaches(timer + 2, pick - 4) && Reaches(timer + 5, pick - 4) && EntersOnlyFrom(pick - 4, timer + 2, timer + 5) &&
            HasNoEntry(timer, timer + 5) && HasNoEntry(timer + 7, pick - 5) && HasNoEntry(pick - 3, nativeGet + 2) &&
            Reaches(transfer + 4, transfer + 19) && EntersOnlyFrom(transfer + 19, transfer + 4) && HasNoEntry(transfer + 1, transfer + 4) &&
            HasNoEntry(transfer + 20, transfer + 41) &&
            At(code, feedback + 1, OpCodes.Ldc_I4_0) && HasTarget(code[feedback + 2], OpCodes.Bgt, OpCodes.Bgt_S) &&
            Reaches(feedback + 2, feedback + 7) && EntersOnlyFrom(feedback + 7, feedback + 2) && At(code, feedback + 3, OpCodes.Ldarg_0) &&
            code[feedback + 5].operand is MethodInfo reason && reason.Name == "NoStockReason" && reason.DeclaringType == targets.PlaceOne.DeclaringType &&
            HasTarget(code[feedback + 6], OpCodes.Br, OpCodes.Br_S) && Reaches(feedback + 6, feedback + 12) && EntersOnlyFrom(feedback + 12, feedback + 6) &&
            At(code, feedback + 7, OpCodes.Ldarg_0) && Field(code[feedback + 8], OpCodes.Ldfld, targets.Failures) &&
            code[feedback + 11].operand is MethodInfo format && format.Name == "Format" && format.DeclaringType == targets.Failures.FieldType &&
            Field(code[feedback + 12], OpCodes.Stsfld, targets.Status) && At(code, feedback + 13, OpCodes.Ldc_I4_0) &&
            At(code, feedback + 14, OpCodes.Ret) && HasNoEntry(feedback - 1, feedback + 2);
    }

    private static IList Labels(CodeInstruction instruction) => (IList)InstructionLabels.GetValue(instruction)!;

    private static bool Loads(CodeInstruction instruction, int local) => local >= 0 && Local(instruction) == local &&
        (instruction.opcode == OpCodes.Ldloc || instruction.opcode == OpCodes.Ldloc_S || instruction.opcode == OpCodes.Ldloc_0 ||
         instruction.opcode == OpCodes.Ldloc_1 || instruction.opcode == OpCodes.Ldloc_2 || instruction.opcode == OpCodes.Ldloc_3);

    private static bool Stores(CodeInstruction instruction, int local) => local >= 0 && Local(instruction) == local &&
        (instruction.opcode == OpCodes.Stloc || instruction.opcode == OpCodes.Stloc_S || instruction.opcode == OpCodes.Stloc_0 ||
         instruction.opcode == OpCodes.Stloc_1 || instruction.opcode == OpCodes.Stloc_2 || instruction.opcode == OpCodes.Stloc_3);

    private static bool HasTarget(CodeInstruction instruction, OpCode longForm, OpCode shortForm) =>
        Branch(instruction, longForm, shortForm) && instruction.operand != null;

    private sealed class Anchors
    {
        internal Anchors(int prepare, int timer, int pick, int nativeStore, int transfer, int loop, int feedback, FieldInfo closureRow,
            int nativeLocal, int movedLocal, int triesLocal, int deadlineLocal) =>
            (Prepare, Timer, Pick, NativeStore, Transfer, Loop, Feedback, ClosureRow, NativeLocal, MovedLocal, TriesLocal, DeadlineLocal) =
            (prepare, timer, pick, nativeStore, transfer, loop, feedback, closureRow, nativeLocal, movedLocal, triesLocal, deadlineLocal);

        internal int Prepare { get; }
        internal int Timer { get; }
        internal int Pick { get; }
        internal int NativeStore { get; }
        internal int Transfer { get; }
        internal int Loop { get; }
        internal int Feedback { get; }
        internal FieldInfo ClosureRow { get; }
        internal int NativeLocal { get; }
        internal int MovedLocal { get; }
        internal int TriesLocal { get; }
        internal int DeadlineLocal { get; }
    }
}
