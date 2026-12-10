using System;
using System.Collections.Generic;

namespace ProbablyStolen.DigitalStorage.Api.Storage;

/// <summary>What a scan of the store's items is for, which decides whether items in frozen storage cells are part of it.</summary>
public enum StoredScanKind
{
    /// <summary>
    /// The scan drives what items do or what they affect: night cycles, machines, hoppers, store effects. Items in frozen
    /// storage cells are left out, so they keep the state they were stored with and do not work from inside a cell.
    /// </summary>
    Simulation,

    /// <summary>The scan asks what the player has. Stored items are still the player's, so they are part of it.</summary>
    Presence
}

/// <summary>
/// The scan kind of the code running on the current thread. Code that is not inside any scope scans as
/// <see cref="StoredScanKind.Presence"/>; the innermost scope wins.
/// </summary>
/// <example>
/// <code>
/// using (StoredScan.Simulation())
///     foreach (var machine in PlayerStore.Instance.FindAllItem()) Tick(machine);
/// </code>
/// </example>
public static class StoredScan
{
    [ThreadStatic] private static List<Scope>? _scopes;

    /// <summary>Gets the kind of the innermost scope, or <see cref="StoredScanKind.Presence"/> outside every scope.</summary>
    public static StoredScanKind Current
    {
        get
        {
            var scopes = _scopes;
            return scopes == null || scopes.Count == 0 ? StoredScanKind.Presence : scopes[scopes.Count - 1].Kind;
        }
    }

    /// <summary>Starts a simulation scope; dispose the result to end it.</summary>
    public static IDisposable Simulation() => Enter(StoredScanKind.Simulation);

    /// <summary>Starts a presence scope; dispose the result to end it.</summary>
    public static IDisposable Presence() => Enter(StoredScanKind.Presence);

    /// <summary>Starts a scope of the given kind; dispose the result to end it.</summary>
    public static IDisposable Enter(StoredScanKind kind)
    {
        if (kind is not (StoredScanKind.Simulation or StoredScanKind.Presence))
            throw new ArgumentOutOfRangeException(nameof(kind), kind, "Unknown scan kind.");
        var scopes = _scopes ??= new List<Scope>();
        var scope = new Scope(scopes, scopes.Count, kind);
        scopes.Add(scope);
        return scope;
    }

    private sealed class Scope : IDisposable
    {
        private List<Scope>? _scopes;
        private readonly int _depth;

        internal Scope(List<Scope> scopes, int depth, StoredScanKind kind)
        {
            _scopes = scopes;
            _depth = depth;
            Kind = kind;
        }

        internal StoredScanKind Kind { get; }

        // Ending a scope also ends any scope started inside it and left open, so an early return or a caller that ends
        // scopes out of order cannot leave a stale kind behind. A scope already ended that way does nothing, even when
        // newer scopes now sit at its depth.
        public void Dispose()
        {
            var scopes = _scopes;
            _scopes = null;
            if (scopes != null && scopes.Count > _depth && ReferenceEquals(scopes[_depth], this))
                scopes.RemoveRange(_depth, scopes.Count - _depth);
        }
    }
}
