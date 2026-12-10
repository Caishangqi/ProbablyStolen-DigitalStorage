using System;
using System.Reflection;
using ProbablyStolen.DigitalStorage.Api.Storage;

namespace ProbablyStolen.DigitalStorage.Api.Content;

/// <summary>
/// Declares that a method scans the store's items for one <see cref="StoredScanKind"/>, in the builtin
/// <see cref="DigitalStorageRegistries.StoredScanScope"/> registry. While the method runs, the store's item scans it makes,
/// and those made by patches other mods put on it, use that kind.
/// <para>
/// Declare <see cref="StoredScanKind.Simulation"/> for code outside the night pass that runs machines, applies store
/// effects or moves and reshapes items it finds, so items in frozen cells stay out of it. Declare
/// <see cref="StoredScanKind.Presence"/> for code inside the night pass that only asks what the player has.
/// </para>
/// <para>
/// The entry id's namespace must be the id of the contributing batch's owner mod. The registry freezes before any game
/// loads; a scope whose method cannot be found is skipped and logged, and the others still apply.
/// </para>
/// </summary>
public sealed class StoredScanScope
{
    /// <summary>Creates a declaration.</summary>
    /// <param name="target">The method as <c>Type.Method</c>, for logs.</param>
    /// <param name="resolve">
    /// Looks up the method. Name its type and member with literals at the lookup, such as
    /// <c>AccessTools.Method(typeof(HopperHelper), "FindOutlet")</c> or <c>AccessTools.Method("OtherMod.Machines:Run")</c>,
    /// so the game's mod scanner can read the target. Returning null or throwing means the method is not there.
    /// </param>
    /// <param name="kind">The scan kind while the method runs.</param>
    public StoredScanScope(string target, Func<MethodBase?> resolve, StoredScanKind kind)
    {
        Target = string.IsNullOrWhiteSpace(target) ? throw new ArgumentException("A target name is required.", nameof(target)) : target;
        Resolve = resolve ?? throw new ArgumentNullException(nameof(resolve));
        if (kind is not (StoredScanKind.Simulation or StoredScanKind.Presence))
            throw new ArgumentOutOfRangeException(nameof(kind), kind, "Unknown scan kind.");
        Kind = kind;
    }

    /// <summary>Gets the method as <c>Type.Method</c>.</summary>
    public string Target { get; }

    /// <summary>Gets the lookup of the method.</summary>
    public Func<MethodBase?> Resolve { get; }

    /// <summary>Gets the scan kind while the method runs.</summary>
    public StoredScanKind Kind { get; }
}

/// <summary>When in the night a <see cref="StoredCycleAction"/> runs, named after the game's three nightly item passes.</summary>
public enum StoredCyclePhase
{
    /// <summary>Just before the first hopper window. The game's early item pass runs earlier, before the nightly services.</summary>
    Early,

    /// <summary>Just before the second hopper window, where the game's main item pass and stolen heat run.</summary>
    Main,

    /// <summary>Just before the last hopper window, where the game's late item pass runs.</summary>
    Late
}

/// <summary>
/// A nightly change that items in frozen storage cells still go through, in the builtin
/// <see cref="DigitalStorageRegistries.StoredCycleAction"/> registry. Each night, in its phase, the action runs once on
/// every owned item the game's night pass left out because it lies in a frozen cell; items in flowing cells go through
/// the game's own passes instead. A changed item is checked against the cell contents afterwards.
/// <para>
/// The entry id's namespace must be the id of the contributing batch's owner mod. Actions of one phase run in entry id
/// order. An action that throws skips that item only.
/// </para>
/// </summary>
public sealed class StoredCycleAction
{
    /// <summary>Creates an action.</summary>
    /// <param name="phase">When in the night the action runs.</param>
    /// <param name="run">Changes one stored item.</param>
    /// <param name="applies">Selects the items to change; null for every item.</param>
    public StoredCycleAction(StoredCyclePhase phase, Action<GameItem> run, Func<GameItem, bool>? applies = null)
    {
        if (phase is not (StoredCyclePhase.Early or StoredCyclePhase.Main or StoredCyclePhase.Late))
            throw new ArgumentOutOfRangeException(nameof(phase), phase, "Unknown cycle phase.");
        Phase = phase;
        Run = run ?? throw new ArgumentNullException(nameof(run));
        Applies = applies;
    }

    /// <summary>Gets when in the night the action runs.</summary>
    public StoredCyclePhase Phase { get; }

    /// <summary>Gets the change applied to one stored item.</summary>
    public Action<GameItem> Run { get; }

    /// <summary>Gets the item selector, or null for every item.</summary>
    public Func<GameItem, bool>? Applies { get; }
}

/// <summary>
/// Lets the items of some storage cells follow the game's own cycles, in the builtin
/// <see cref="DigitalStorageRegistries.StoredCycleFlowRule"/> registry. Cells are frozen unless a rule says otherwise:
/// items in a flowing cell are part of every scan, so they age, settle and run their nightly callbacks like items outside
/// storage. A rule that throws counts as frozen.
/// <para>The entry id's namespace must be the id of the contributing batch's owner mod.</para>
/// </summary>
public sealed class StoredCycleFlowRule
{
    /// <summary>Creates a rule.</summary>
    /// <param name="flows">Gets whether the items of a storage cell follow the game's cycles.</param>
    public StoredCycleFlowRule(Func<GameItem, bool> flows) => Flows = flows ?? throw new ArgumentNullException(nameof(flows));

    /// <summary>Gets whether the items of a storage cell follow the game's cycles.</summary>
    public Func<GameItem, bool> Flows { get; }
}
