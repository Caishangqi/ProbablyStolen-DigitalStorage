using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using UnityEngine;

namespace ProbablyStolen.DigitalStorage.Compat.DsStocking;

/// <summary>
/// Patch methods the integration host applies to DS Stocking Helper. They are plain static methods, never
/// <c>[HarmonyPatch]</c> attributes: the loader runs <c>PatchAll</c> only on the IMod assembly, and an attribute naming
/// an absent mod would break loading.
/// </summary>
public static class DsStockingPatches
{
    private static readonly MethodInfo Original = AccessTools.Method(typeof(GraphUtils), nameof(GraphUtils.TryAcceptAll));
    private static readonly MethodInfo Replacement = AccessTools.Method(typeof(DsStockingBridge), nameof(DsStockingBridge.TryAcceptAll));
    private static readonly Dictionary<MethodBase, int> Rewritten = new();
    private static Candidate? _candidate;
    private static MethodInfo? _collect;
    private static MethodInfo? _containerKept;

    internal static Func<bool> OfferStacks { get; set; } = () => true;

    /// <summary>Resolves the candidate type and scan together so the transpiler matches the checked call.</summary>
    internal static string? Resolve(IReadOnlyList<MethodInfo> sources)
    {
        var create = DsStockingTargets.FoundConstructor();
        var item = DsStockingTargets.FoundItem();
        var holder = DsStockingTargets.FoundHolder();
        var where = DsStockingTargets.FoundWhere();
        if (create?.DeclaringType is not { IsClass: true, IsAbstract: false } foundType ||
            !IsCandidateField(item, foundType, typeof(GameItem)) || !IsCandidateField(holder, foundType, typeof(GameItem)) ||
            !IsCandidateField(where, foundType, typeof(string)))
        {
            return "the stocking candidate type changed";
        }

        var collect = DsStockingTargets.Collect(sources, foundType);
        if (collect == null) return "the candidate scan is missing, incompatible or ambiguous";
        var containerKept = DsStockingTargets.ContainerKept();
        if (containerKept == null) return "the container keep rule is missing, incompatible or ambiguous";
        _candidate = new Candidate(create, item!, holder!, where!);
        _collect = collect;
        _containerKept = containerKept;
        Rewritten.Clear();
        return null;
    }

    /// <summary>Starts a run before DS Stocking Helper collects and puts up goods.</summary>
    public static void RunPrefix() => DsStockingBridge.BeginRun();

    /// <summary>Ends the run whether it returned or threw, and keeps DS Stocking Helper's own exception.</summary>
    public static Exception? RunFinalizer(Exception? __exception)
    {
        DsStockingBridge.EndRun();
        return __exception;
    }

    /// <summary>
    /// Hands the candidate list of the run's own scan to <see cref="AddNetworkGoods"/>. Water bottling, vending refill
    /// and highlights continue to use DS Stocking Helper's own candidates.
    /// </summary>
    public static IEnumerable<CodeInstruction> AddNetworkGoodsToScan(IEnumerable<CodeInstruction> instructions, MethodBase original)
    {
        var collect = _collect;
        var count = 0;
        foreach (var instruction in instructions)
        {
            yield return instruction;
            if (collect == null || !instruction.Calls(collect)) continue;
            yield return new CodeInstruction(OpCodes.Dup);
            yield return new CodeInstruction(OpCodes.Call, AddNetworkGoodsMethod);
            count++;
        }

        Rewritten[original] = count;
    }

    /// <summary>
    /// Reconciles the run's scan with the stored roots of online networks in the store. A root found by both scans
    /// uses the network candidate because the native one can carry an inherited machine slot refusal.
    /// Outside the store DS Stocking Helper scans only the player's pockets, so nothing is added.
    /// </summary>
    public static void AddNetworkGoods(object? candidates)
    {
        var shape = _candidate;
        if (shape == null || candidates is not IList list || !DsStockingBridge.IsRunning) return;
        try
        {
            var entry = EmporiumEntry.Instance;
            if (entry == null || IsOutsideStore()) return;
            var goods = DsStockingBridge.StoredGoods(entry.invElement);
            if (goods.Count == 0) return;
            var stacks = OfferStacks();
            var pending = new Dictionary<GameItem, object?>(goods.Count, DsStockingBridge.RootIdentity);
            foreach (var (root, holder) in goods)
            {
                pending.Add(root, IsOffered(root, stacks) && !IsInProtectedContainer(root, entry)
                    ? shape.Create(root, holder) : null);
            }

            // Compact in place so discarding a run of ineligible roots does not shift the list for each root.
            var kept = 0;
            for (var index = 0; index < list.Count; index++)
            {
                var existing = list[index];
                if (existing != null && shape.Item.GetValue(existing) is GameItem root && pending.TryGetValue(root, out var candidate))
                {
                    if (candidate == null) continue;
                    list[kept++] = candidate;
                    pending[root] = null;
                    DsStockingBridge.RecordOfferedRoot(root);
                    continue;
                }

                if (kept != index) list[kept] = existing;
                kept++;
            }

            for (var index = list.Count - 1; index >= kept; index--) list.RemoveAt(index);

            foreach (var (root, _) in goods)
            {
                if (pending[root] is not { } candidate) continue;
                list.Add(candidate);
                DsStockingBridge.RecordOfferedRoot(root);
            }
        }
        catch (Exception error)
        {
            DsStockingBridge.Log?.Warning("ds_stocking_offer_failed", $"DS Stocking Helper network goods were not offered ({error.GetType().Name}).");
        }
    }

    /// <summary>Ignores the drive bay's machine slot classification for network candidates in this run.</summary>
    public static bool MachineWorkingReasonPrefix(GameItem __0, ref string? __result)
    {
        if (!DsStockingBridge.WasOfferedThisRun(__0)) return true;
        __result = null;
        return false;
    }

    /// <summary>Returns a root taken this run to its network instead of to its old slot on a cell page.</summary>
    public static bool PutBackPrefix(GameItem __0, ref bool __result)
    {
        if (!DsStockingBridge.TryPutBack(__0, out var returned)) return true;
        __result = returned;
        return false;
    }

    /// <summary>Points every <see cref="GraphUtils.TryAcceptAll"/> call of the patched method at the bridge.</summary>
    public static IEnumerable<CodeInstruction> RedirectTransfers(IEnumerable<CodeInstruction> instructions, MethodBase original)
    {
        var count = 0;
        foreach (var instruction in instructions)
        {
            if (instruction.Calls(Original))
            {
                instruction.operand = Replacement;
                count++;
            }

            yield return instruction;
        }

        Rewritten[original] = count;
    }

    /// <summary>Gets how many calls a transpiler rewrote or followed in a method; 0 when it never ran.</summary>
    internal static int RewrittenIn(MethodBase method) => Rewritten.TryGetValue(method, out var count) ? count : 0;

    private static bool IsCandidateField(FieldInfo? field, Type owner, Type fieldType) =>
        field is { IsStatic: false, IsInitOnly: false } && field.DeclaringType == owner && field.FieldType == fieldType;

    private static bool IsOutsideStore()
    {
        try
        {
            return ModHelper.IsOutsideStore();
        }
        catch
        {
            // DS Stocking Helper scans the store when this check throws.
            return false;
        }
    }

    private static bool IsOffered(GameItem root, bool stacks) =>
        root.unitCount > 0 && (stacks || root.unitCount == 1) && GeneralHelper.IsItemEffectivelyOwned(root) &&
        !root.IsTag("ITEM_HIDDEN_TAG") && !ItemPinHelper.IsPinned(root) && !GeneralHelper.IsItemLocked(root) &&
        !DebrisHelper.IsDebris(root) && !GeneralHelper.IsDisplayOnly(root);

    private static bool IsInProtectedContainer(GameItem root, EmporiumEntry entry)
    {
        var inventory = root.parentInventory;
        for (var depth = 0; inventory != null && depth < 32; depth++)
        {
            if (ReferenceEquals(inventory, entry.showcaseElement)) return true;
            var container = inventory.GetParentItem();
            if (container == null) return false;
            if (ReferenceEquals(container, entry.selectedBackpack) || container.contentWindow?.isLocked == true ||
                LockHelper.IsCurrentlyLocked(container) || IsKept(container)) return true;
            inventory = container.parentInventory;
        }

        return inventory != null;
    }

    private static bool IsKept(GameItem container)
    {
        var keep = _containerKept;
        if (keep == null) return true;
        try
        {
            return keep.Invoke(null, new object[] { container }) is true;
        }
        catch (Exception error)
        {
            DsStockingBridge.Log?.Warning("ds_stocking_keep_check_failed",
                $"DS Stocking Helper could not check a container's keep rule ({error.GetType().Name}).");
            return true;
        }
    }

    // Literal type and member names at every lookup, so the mod scanner reads them as reflection on own types.
    internal static MethodInfo RunPrefixMethod => AccessTools.Method(typeof(DsStockingPatches), nameof(RunPrefix));

    internal static MethodInfo RunFinalizerMethod => AccessTools.Method(typeof(DsStockingPatches), nameof(RunFinalizer));

    internal static MethodInfo AddNetworkGoodsToScanMethod =>
        AccessTools.Method(typeof(DsStockingPatches), nameof(AddNetworkGoodsToScan));

    internal static MethodInfo AddNetworkGoodsMethod => AccessTools.Method(typeof(DsStockingPatches), nameof(AddNetworkGoods));

    internal static MethodInfo MachineWorkingReasonPrefixMethod =>
        AccessTools.Method(typeof(DsStockingPatches), nameof(MachineWorkingReasonPrefix));

    internal static MethodInfo PutBackPrefixMethod => AccessTools.Method(typeof(DsStockingPatches), nameof(PutBackPrefix));

    internal static MethodInfo RedirectTransfersMethod => AccessTools.Method(typeof(DsStockingPatches), nameof(RedirectTransfers));

    /// <summary>DS Stocking Helper's candidate: the item, the container shown with it, and that container's name.</summary>
    private sealed class Candidate
    {
        private readonly ConstructorInfo _create;
        private readonly FieldInfo _holder;
        private readonly FieldInfo _where;

        internal Candidate(ConstructorInfo create, FieldInfo item, FieldInfo holder, FieldInfo where)
        {
            _create = create;
            Item = item;
            _holder = holder;
            _where = where;
        }

        internal FieldInfo Item { get; }

        internal object Create(GameItem root, GameItem? holder)
        {
            var candidate = _create.Invoke(Array.Empty<object>());
            Item.SetValue(candidate, root);
            _holder.SetValue(candidate, holder);
            _where.SetValue(candidate, Name(holder ?? root));
            return candidate;
        }

        private static string Name(GameItem item)
        {
            try
            {
                var name = item.GetDisplayName();
                return string.IsNullOrEmpty(name) ? item.identifier : name;
            }
            catch
            {
                return item.identifier;
            }
        }
    }
}
