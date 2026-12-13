using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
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
    private static readonly MethodInfo PurchaseTransfer = AccessTools.Method(typeof(DsStockingBridge), nameof(DsStockingBridge.TryAcceptPurchase));
    private static readonly MethodInfo BarterTransfer = AccessTools.Method(typeof(DsStockingBridge), nameof(DsStockingBridge.TryAcceptBarter));
    private static readonly MethodInfo MinUnits = ((Func<int, int, int>)Math.Min).Method;
    private static readonly Dictionary<MethodBase, (int Scans, int Calls)> Rewritten = new();
    private static Candidate? _candidate;
    private static MethodInfo? _collect;
    private static MethodInfo? _containerKept;
    private static DsStockingSourceRules? _sourceRules;
    private static MethodInfo? _barter;
    private static MethodInfo? _purchase;
    private static MethodInfo? _waterPreparation;
    private static MethodInfo? _merchantWaterCandidates;
    private static IReadOnlyList<MethodInfo> _merchantWaterCalls = Array.Empty<MethodInfo>();
    private static FieldInfo? _maxSellUnits;
    private static FieldInfo? _candidateFound;
    private static FieldInfo? _candidateUnits;

    internal static Func<bool> OfferStacks { get; set; } = () => true;

    /// <summary>Resolves the candidate type and scan together so the transpiler matches the checked call.</summary>
    internal static string? Resolve(IReadOnlyList<MethodInfo> sources, MethodInfo? barter = null,
        MethodInfo? purchase = null, FieldInfo? maxSellUnits = null, MethodInfo? merchantWaterCandidates = null)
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

        var candidateFound = maxSellUnits == null ? null : DsStockingTargets.CandidateFound();
        var candidateUnits = maxSellUnits == null ? null : DsStockingTargets.CandidateUnits();
        if (maxSellUnits != null && (maxSellUnits.DeclaringType is not { } candidateType ||
            candidateFound is not { IsStatic: false } || candidateFound.DeclaringType != candidateType ||
            candidateFound.FieldType != foundType || candidateUnits is not { IsStatic: false } ||
            candidateUnits.DeclaringType != candidateType || candidateUnits.FieldType != typeof(int)))
            return "the stock reserve candidate fields are incompatible or missing";

        var collect = DsStockingTargets.Collect(sources, foundType);
        if (collect == null) return "the candidate scan is missing, incompatible or ambiguous";
        var keepRules = DsStockingTargets.KeepRulesMethods();
        var containerKept = DsStockingTargets.ContainerKept(keepRules);
        if (containerKept == null) return "the container keep rule is missing, incompatible or ambiguous";
        if (DsStockingSourceRules.Resolve(sources, keepRules, out var sourceRules) is { } problem) return problem;
        _candidate = new Candidate(create, item!, holder!, where!);
        _collect = collect;
        _containerKept = containerKept;
        _sourceRules = sourceRules;
        _barter = barter;
        _purchase = purchase;
        _waterPreparation = null;
        _merchantWaterCandidates = merchantWaterCandidates;
        _merchantWaterCalls = Array.Empty<MethodInfo>();
        _maxSellUnits = maxSellUnits;
        _candidateFound = candidateFound;
        _candidateUnits = candidateUnits;
        Rewritten.Clear();
        return null;
    }

    internal static MethodInfo? FoundScan => _collect;

    internal static bool ResolvePurchaseScan(IEnumerable<KeyValuePair<OpCode, object>> instructions)
    {
        var calls = instructions.Select(pair => DsStockingTargets.CalledMethod(pair.Key, pair.Value)).ToArray();
        var merchantWaterCalls = _merchantWaterCandidates != null && calls.Contains(_merchantWaterCandidates)
            ? PatchProcessor.ReadMethodBody(_merchantWaterCandidates)
                .Select(pair => DsStockingTargets.CalledMethod(pair.Key, pair.Value)).Where(method => method != null).Cast<MethodInfo>().ToArray()
            : Array.Empty<MethodInfo>();
        var valid = _collect is { } collect && _purchase is { } purchase &&
            DsStockingTargets.TryPurchaseScan(calls, collect, purchase, _merchantWaterCandidates,
                merchantWaterCalls, out _, out _waterPreparation);
        _merchantWaterCalls = merchantWaterCalls;
        return valid;
    }

    internal static MethodInfo? WaterPreparation => _waterPreparation;

    internal static bool HasTransfers(IEnumerable<KeyValuePair<OpCode, object>> instructions) =>
        DsStockingTargets.CallsExpectedOverload(instructions, Original);

    /// <summary>Starts a run before DS Stocking Helper collects and puts up goods.</summary>
    public static void RunPrefix() => DsStockingBridge.BeginRun(_waterPreparation != null);

    /// <summary>Keeps native bottle preparation out of digital inventory even during a later stocking pass.</summary>
    public static void WaterPreparationPrefix(out bool __state) => __state = DsStockingBridge.CloseStockingAccess();

    /// <summary>Restores the run's removal checks, preserving the original result or exception.</summary>
    public static Exception? WaterPreparationFinalizer(bool __state, Exception? __exception)
    {
        if (__state) DsStockingBridge.OpenStockingAccess();
        return __exception;
    }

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
        var code = instructions.ToList();
        Rewritten[original] = default;
        if (_collect is not { } collect) return code;

        var barter = Equals(original, _barter);
        int scan;
        var transfers = 0;
        if (barter)
        {
            scan = code.FindIndex(instruction => instruction.Calls(collect));
            if (scan < 0 || code.FindIndex(scan + 1, instruction => instruction.Calls(collect)) >= 0) return code;
            foreach (var instruction in code)
            {
                if (!instruction.Calls(Original)) continue;
                instruction.operand = BarterTransfer;
                transfers++;
            }
        }
        else
        {
            var calls = code.Select(instruction => DsStockingTargets.CalledMethod(instruction.opcode, instruction.operand)).ToArray();
            if (_purchase is not { } purchase ||
                !DsStockingTargets.TryPurchaseScan(calls, collect, purchase, _merchantWaterCandidates,
                    _merchantWaterCalls, out scan, out var waterPreparation) ||
                !Equals(waterPreparation, _waterPreparation)) return code;
        }

        code.Insert(scan + 1, new CodeInstruction(OpCodes.Dup));
        code.Insert(scan + 2, new CodeInstruction(OpCodes.Call, barter ? AddBarterNetworkGoodsMethod : AddNetworkGoodsMethod));
        Rewritten[original] = (1, transfers);
        return code;
    }

    /// <summary>
    /// Reconciles the run's scan with the stored roots of online networks in the store. A root found by both scans
    /// uses the network candidate because the native one can carry an inherited machine slot refusal.
    /// Outside the store DS Stocking Helper scans only the player's pockets, so nothing is added.
    /// </summary>
    public static void AddNetworkGoods(object? candidates) => Reconcile(candidates, barter: false);

    /// <summary>The barter loop moves and counts one unit per exchange condition.</summary>
    public static void AddBarterNetworkGoods(object? candidates) => Reconcile(candidates, barter: true);

    private static void Reconcile(object? candidates, bool barter)
    {
        var shape = _candidate;
        if (shape == null || _sourceRules == null || candidates is not IList list || !DsStockingBridge.IsRunning) return;
        try
        {
            var entry = EmporiumEntry.Instance;
            if (entry == null || IsOutsideStore()) return;
            var goods = DsStockingBridge.StoredGoods(entry.invElement);
            if (goods.Count == 0) return;
            var stacks = !barter && OfferStacks();
            var rules = _sourceRules.BeginScan();
            var pending = new Dictionary<GameItem, object?>(goods.Count, DsStockingBridge.RootIdentity);
            var hasEligibleRoot = false;
            foreach (var (root, holder) in goods)
            {
                var candidate = IsOffered(root, stacks) && AllowsSource(root, entry, rules) ? shape.Create(root, holder) : null;
                pending.Add(root, candidate);
                hasEligibleRoot |= candidate != null;
            }

            // Opening removal checks only at the stocking scan keeps the initial bottle preparation outside the scope.
            if (hasEligibleRoot && !DsStockingBridge.OpenStockingAccess()) return;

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

    /// <summary>Allocates no units to a network stack that cannot move whole, leaving the quota for other candidates.</summary>
    public static int ReserveAllowance(int units, int available, object candidate)
    {
        var allowance = Math.Min(units, available);
        if (allowance > 0 && allowance < units && _candidateFound?.GetValue(candidate) is { } offer &&
            _candidate?.Item.GetValue(offer) is GameItem root && DsStockingBridge.WasOfferedThisRun(root)) return 0;
        return allowance;
    }

    /// <summary>Passes the current candidate into the reserve allocator at its unit cap calculation.</summary>
    public static IEnumerable<CodeInstruction> RespectWholeStacksInReserves(IEnumerable<CodeInstruction> instructions, MethodBase original)
    {
        var code = instructions.ToList();
        var count = 0;
        for (var index = 0; index < code.Count; index++)
        {
            var instruction = code[index];
            if (index >= 3 && index + 13 < code.Count && _candidateUnits != null && _maxSellUnits != null &&
                instruction.Calls(MinUnits) && instruction.blocks.Count == 0 &&
                code[index - 2].opcode == OpCodes.Ldfld && Equals(code[index - 2].operand, _candidateUnits) &&
                IsLocalLoad(code[index - 3].opcode) && IsLocalLoad(code[index - 1].opcode) && AssignsReserveQuota(code, index))
            {
                // The original call keeps its labels while the two integers remain on the stack.
                var candidateLoad = code[index - 3];
                instruction.opcode = candidateLoad.opcode;
                instruction.operand = candidateLoad.operand;
                yield return instruction;
                yield return new CodeInstruction(OpCodes.Call, ReserveAllowanceMethod);
                count++;
                continue;
            }

            yield return instruction;
        }

        Rewritten[original] = (0, count);
    }

    private static bool AssignsReserveQuota(IReadOnlyList<CodeInstruction> code, int call)
    {
        var stack = code[call - 3];
        var available = code[call - 1];
        var quota = code[call + 1];
        // The allocation reduces the remaining quota and sets the same value on this candidate.
        return IsLocalStore(quota.opcode) && LoadsLocal(code[call + 2], available) && LoadsLocal(code[call + 3], quota) &&
            code[call + 4].opcode == OpCodes.Sub && IsLocalStore(code[call + 5].opcode) &&
            code[call + 5].LocalIndex() == available.LocalIndex() && LoadsLocal(code[call + 6], stack) &&
            code[call + 7].opcode == OpCodes.Ldfld && Equals(code[call + 7].operand, _candidateUnits) &&
            LoadsLocal(code[call + 8], quota) && code[call + 9].opcode == OpCodes.Sub && IsLocalStore(code[call + 10].opcode) &&
            LoadsLocal(code[call + 11], stack) && LoadsLocal(code[call + 12], quota) &&
            code[call + 13].opcode == OpCodes.Stfld && Equals(code[call + 13].operand, _maxSellUnits);
    }

    private static bool LoadsLocal(CodeInstruction instruction, CodeInstruction local) =>
        IsLocalLoad(instruction.opcode) && instruction.LocalIndex() == local.LocalIndex();

    private static bool IsLocalLoad(OpCode opcode) => opcode == OpCodes.Ldloc || opcode == OpCodes.Ldloc_S ||
        opcode == OpCodes.Ldloc_0 || opcode == OpCodes.Ldloc_1 || opcode == OpCodes.Ldloc_2 || opcode == OpCodes.Ldloc_3;

    private static bool IsLocalStore(OpCode opcode) => opcode == OpCodes.Stloc || opcode == OpCodes.Stloc_S ||
        opcode == OpCodes.Stloc_0 || opcode == OpCodes.Stloc_1 || opcode == OpCodes.Stloc_2 || opcode == OpCodes.Stloc_3;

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
        var maxSellUnits = Equals(original, _purchase) ? _maxSellUnits : null;
        var count = 0;
        var incomplete = false;
        foreach (var instruction in instructions)
        {
            if (instruction.Calls(Original))
            {
                if (maxSellUnits == null)
                {
                    instruction.operand = Replacement;
                    count++;
                }
                else if (instruction.blocks.Count == 0)
                {
                    instruction.opcode = OpCodes.Ldarg_0;
                    instruction.operand = null;
                    yield return instruction;
                    yield return new CodeInstruction(OpCodes.Ldfld, maxSellUnits);
                    yield return new CodeInstruction(OpCodes.Call, PurchaseTransfer);
                    count++;
                    continue;
                }
                else incomplete = true;
            }

            yield return instruction;
        }

        Rewritten[original] = (0, incomplete ? 0 : count);
    }

    /// <summary>Gets the scan and call rewrites made for a method.</summary>
    internal static (int Scans, int Calls) RewrittenIn(MethodBase method) => Rewritten.TryGetValue(method, out var count) ? count : default;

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

    private static bool AllowsSource(GameItem root, EmporiumEntry entry, DsStockingSourceRules.Scan rules)
    {
        var allowed = !rules.RequiresWhitelist;
        var inventory = root.parentInventory;
        for (var depth = 0; inventory != null && depth < 32; depth++)
        {
            if (ReferenceEquals(inventory, entry.showcaseElement)) return false;
            var container = inventory.GetParentItem();
            if (container == null) return allowed;
            if (ReferenceEquals(container, entry.selectedBackpack) || container.contentWindow?.isLocked == true ||
                LockHelper.IsCurrentlyLocked(container) || IsKept(container) || rules.IsForbidden(container, inventory)) return false;
            allowed = allowed || rules.IsWhitelisted(container);
            inventory = container.parentInventory;
        }

        return inventory == null && allowed;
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

    internal static MethodInfo WaterPreparationPrefixMethod =>
        AccessTools.Method(typeof(DsStockingPatches), nameof(WaterPreparationPrefix));

    internal static MethodInfo WaterPreparationFinalizerMethod =>
        AccessTools.Method(typeof(DsStockingPatches), nameof(WaterPreparationFinalizer));

    internal static MethodInfo AddNetworkGoodsToScanMethod =>
        AccessTools.Method(typeof(DsStockingPatches), nameof(AddNetworkGoodsToScan));

    private static MethodInfo AddNetworkGoodsMethod => AccessTools.Method(typeof(DsStockingPatches), nameof(AddNetworkGoods));

    private static MethodInfo AddBarterNetworkGoodsMethod => AccessTools.Method(typeof(DsStockingPatches), nameof(AddBarterNetworkGoods));

    internal static MethodInfo MachineWorkingReasonPrefixMethod =>
        AccessTools.Method(typeof(DsStockingPatches), nameof(MachineWorkingReasonPrefix));

    private static MethodInfo ReserveAllowanceMethod => AccessTools.Method(typeof(DsStockingPatches), nameof(ReserveAllowance));

    internal static MethodInfo RespectWholeStacksInReservesMethod =>
        AccessTools.Method(typeof(DsStockingPatches), nameof(RespectWholeStacksInReserves));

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
