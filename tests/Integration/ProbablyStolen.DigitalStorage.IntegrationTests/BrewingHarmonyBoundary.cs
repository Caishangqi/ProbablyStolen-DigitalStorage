using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;

namespace HarmonyLib;

internal static class AccessTools
{
    private const BindingFlags DeclaredMembers = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance |
        BindingFlags.Static | BindingFlags.DeclaredOnly;

    internal static Type? TypeByName(string name) => typeof(AccessTools).Assembly.GetType(name);

    internal static List<MethodInfo> GetDeclaredMethods(Type? type) => new(type?.GetMethods(DeclaredMembers) ?? Array.Empty<MethodInfo>());

    internal static MethodInfo? EnumeratorMoveNext(MethodBase method) =>
        method.GetCustomAttribute<IteratorStateMachineAttribute>()?.StateMachineType.GetMethod("MoveNext", DeclaredMembers);

    internal static ConstructorInfo? Constructor(Type? type, Type[]? arguments = null) =>
        type?.GetConstructor(DeclaredMembers, null, arguments ?? Type.EmptyTypes, null);

    internal static FieldInfo? Field(string target)
    {
        var parts = target.Split(':');
        return TypeByName(parts[0])?.GetField(parts[1], DeclaredMembers);
    }

    internal static MethodInfo? Method(string target, Type[]? parameters = null)
    {
        var parts = target.Split(':');
        var owner = TypeByName(parts[0]);
        return owner == null ? null : parameters == null ? owner.GetMethod(parts[1], DeclaredMembers) :
            owner.GetMethod(parts[1], DeclaredMembers, null, parameters, null);
    }

    internal static MethodInfo? DeclaredMethod(string name, Type[] arguments) => throw new NotSupportedException();
    internal static MethodInfo? DeclaredMethod(Type type, string name) => type.GetMethod(name, DeclaredMembers);
    internal static MethodInfo? PropertySetter(Type type, string name) => throw new NotSupportedException();
    internal static MethodInfo Method(Type type, string name) => type.GetMethod(name,
        BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static)
        ?? throw new MissingMethodException(type.FullName, name);

    internal static MethodInfo? Method(Type type, string name, Type[] parameters) => type.GetMethod(name,
        BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static, null, parameters, null);

    internal static FieldInfo? Field(Type type, string name) => type.GetField(name,
        BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static);
}

public sealed class CodeInstruction
{
    internal OpCode opcode;
    internal object? operand;
    internal readonly List<Label> labels = new();
    internal readonly List<object> blocks = new();

    internal CodeInstruction(OpCode opcode, object? operand = null)
    {
        this.opcode = opcode;
        this.operand = operand;
    }

    internal bool Calls(MethodInfo method) => (opcode == OpCodes.Call || opcode == OpCodes.Callvirt) && Equals(operand, method);

    internal CodeInstruction(CodeInstruction instruction) : this(instruction.opcode, instruction.operand)
    {
        labels.AddRange(instruction.labels);
        blocks.AddRange(instruction.blocks);
    }
}

internal static class CodeInstructionExtensions
{
    internal static CodeInstruction MoveLabelsTo(this CodeInstruction instruction, CodeInstruction other)
    {
        other.labels.AddRange(instruction.labels);
        instruction.labels.Clear();
        return instruction;
    }

    internal static bool IsStloc(this CodeInstruction code) => code.opcode == OpCodes.Stloc || code.opcode == OpCodes.Stloc_S ||
        code.opcode == OpCodes.Stloc_0 || code.opcode == OpCodes.Stloc_1 || code.opcode == OpCodes.Stloc_2 || code.opcode == OpCodes.Stloc_3;

    internal static bool IsLdloc(this CodeInstruction code) => code.opcode == OpCodes.Ldloc || code.opcode == OpCodes.Ldloc_S ||
        code.opcode == OpCodes.Ldloc_0 || code.opcode == OpCodes.Ldloc_1 || code.opcode == OpCodes.Ldloc_2 || code.opcode == OpCodes.Ldloc_3;

    internal static bool LoadsConstant(this CodeInstruction code, long value) => code.opcode.Value switch
    {
        >= 0x15 and <= 0x1e => code.opcode.Value - 0x16 == value,
        0x1f or 0x20 => Convert.ToInt64(code.operand) == value,
        _ => false
    };

    internal static int LocalIndex(this CodeInstruction instruction)
    {
        if (instruction.opcode == OpCodes.Ldloc_0 || instruction.opcode == OpCodes.Stloc_0) return 0;
        if (instruction.opcode == OpCodes.Ldloc_1 || instruction.opcode == OpCodes.Stloc_1) return 1;
        if (instruction.opcode == OpCodes.Ldloc_2 || instruction.opcode == OpCodes.Stloc_2) return 2;
        if (instruction.opcode == OpCodes.Ldloc_3 || instruction.opcode == OpCodes.Stloc_3) return 3;
        return Convert.ToInt32(instruction.operand);
    }
}

internal static class PatchProcessor
{
    internal static Func<MethodBase, IEnumerable<KeyValuePair<OpCode, object>>>? MethodBody { get; set; }
    internal static Func<MethodBase, List<CodeInstruction>>? OriginalInstructions { get; set; }

    public static List<CodeInstruction> GetOriginalInstructions(MethodBase method) =>
        OriginalInstructions?.Invoke(method) ?? new();

    internal static IEnumerable<KeyValuePair<OpCode, object>> ReadMethodBody(MethodBase method) =>
        (MethodBody ?? throw new NotSupportedException())(method);
}
