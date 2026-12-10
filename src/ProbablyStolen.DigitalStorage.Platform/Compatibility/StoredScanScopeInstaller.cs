using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using ProbablyStolen.DigitalStorage.Api.Content;
using ProbablyStolen.DigitalStorage.Api.Storage;

namespace ProbablyStolen.DigitalStorage.Platform.Compatibility;

/// <summary>How one scan scope declaration ended up.</summary>
internal sealed class StoredScanScopeResult
{
    internal StoredScanScopeResult(string id, StoredScanScope scope, MethodBase? target, GamePatch? patch, Exception? error,
        StoredScanScopeResult? duplicateOf = null)
    {
        Id = id;
        Scope = scope;
        Target = target;
        Patch = patch;
        Error = error;
        DuplicateOf = duplicateOf;
    }

    internal string Id { get; }
    internal StoredScanScope Scope { get; }
    /// <summary>Gets the method the declaration found, or null when it found none.</summary>
    internal MethodBase? Target { get; }
    internal GamePatch? Patch { get; }
    internal bool Found => Target != null;
    internal Exception? Error { get; }
    /// <summary>Gets the earlier declaration on the same method, which alone puts a scope on it.</summary>
    internal StoredScanScopeResult? DuplicateOf { get; }
    /// <summary>Gets whether an earlier declaration on the same method asks for the other kind, which wins.</summary>
    internal bool Conflicts => DuplicateOf != null && DuplicateOf.Scope.Kind != Scope.Kind;
    internal bool Applied => Found && Error == null && DuplicateOf == null;
}

/// <summary>
/// Puts each registered scan scope on its method: a prefix that starts the scope and a finalizer that ends it, so the
/// scope also ends when the method throws. Neither touches the method body, so other mods' patches and transpilers on
/// the same method keep working. Each declaration stands alone: one that cannot be found or patched is skipped.
/// The installer never looks a method up by name; the declaration's own lookup does. A method gets one scope: the
/// first declaration in order decides its kind and later ones on it are recorded as duplicates.
/// </summary>
internal static class StoredScanScopeInstaller
{
    internal static IReadOnlyList<StoredScanScopeResult> Install(IEnumerable<KeyValuePair<string, StoredScanScope>> scopes,
        IGamePatchApplier applier)
    {
        if (scopes == null) throw new ArgumentNullException(nameof(scopes));
        if (applier == null) throw new ArgumentNullException(nameof(applier));
        var results = new List<StoredScanScopeResult>();
        var first = new Dictionary<MethodBase, StoredScanScopeResult>();
        foreach (var (id, scope) in scopes)
        {
            MethodBase? target;
            try { target = scope.Resolve(); }
            catch (Exception) { target = null; }
            if (target == null || target.IsAbstract || target.ContainsGenericParameters)
            {
                results.Add(new StoredScanScopeResult(id, scope, null, null, null));
                continue;
            }

            // Harmony shares __state between patch methods of one class on one method, so a second scope of the same
            // kind would end the first one's scope twice and leave the first open for the rest of the session.
            if (first.TryGetValue(target, out var earlier))
            {
                results.Add(new StoredScanScopeResult(id, scope, target, null, null, earlier));
                continue;
            }

            var patch = Patch(scope);
            try
            {
                applier.Apply(target, patch);
                var applied = new StoredScanScopeResult(id, scope, target, patch, null);
                first.Add(target, applied);
                results.Add(applied);
            }
            catch (Exception error)
            {
                results.Add(new StoredScanScopeResult(id, scope, target, patch, error));
            }
        }

        return results;
    }

    /// <summary>Takes the applied scopes off their methods, leaving other patches in place.</summary>
    internal static void Remove(IEnumerable<StoredScanScopeResult> results, IGamePatchApplier applier)
    {
        foreach (var result in results)
        {
            if (!result.Applied || result.Target == null || result.Patch == null) continue;
            try { applier.Remove(result.Target, result.Patch); }
            catch (Exception)
            {
                // A scope left on its method only marks scans of a disabled mod, whose scan filter is gone with it.
            }
        }
    }

    // Each lookup names its patch class literally: the game's mod scanner refuses reflection on a type chosen at run time,
    // even one of this mod's own.
    internal static GamePatch Patch(StoredScanScope scope) => scope.Kind == StoredScanKind.Simulation
        ? new GamePatch(scope.Target, scope.Resolve,
            prefix: AccessTools.Method(typeof(SimulationScopePatch), nameof(SimulationScopePatch.Prefix)),
            finalizer: AccessTools.Method(typeof(SimulationScopePatch), nameof(SimulationScopePatch.Finalizer)))
        : new GamePatch(scope.Target, scope.Resolve,
            prefix: AccessTools.Method(typeof(PresenceScopePatch), nameof(PresenceScopePatch.Prefix)),
            finalizer: AccessTools.Method(typeof(PresenceScopePatch), nameof(PresenceScopePatch.Finalizer)));

    // Harmony shares __state only between the patch methods of one class, so each kind has its own pair.
    internal static class SimulationScopePatch
    {
        [HarmonyPriority(Priority.First)]
        internal static void Prefix(out IDisposable __state) => __state = StoredScan.Simulation();

        internal static Exception? Finalizer(IDisposable? __state, Exception? __exception)
        {
            __state?.Dispose();
            return __exception;
        }
    }

    internal static class PresenceScopePatch
    {
        [HarmonyPriority(Priority.First)]
        internal static void Prefix(out IDisposable __state) => __state = StoredScan.Presence();

        internal static Exception? Finalizer(IDisposable? __state, Exception? __exception)
        {
            __state?.Dispose();
            return __exception;
        }
    }
}
