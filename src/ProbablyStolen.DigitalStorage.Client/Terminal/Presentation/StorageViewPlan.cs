using System;
using System.Collections.Generic;

namespace ProbablyStolen.DigitalStorage.Client.Terminal.Presentation;

/// <summary>
/// How the repository turns stored entries into display groups: which entries are listed, then how listed entries
/// are grouped. Sorting and search follow and are not part of the plan.
/// </summary>
public sealed class StorageViewPlan
{
    /// <summary>Creates a plan.</summary>
    /// <param name="filter">Lists the entries that show, or null to list every entry.</param>
    /// <param name="project">Groups listed entries, or null to give each entry its own group.</param>
    public StorageViewPlan(Func<TerminalEntry, bool>? filter,
        Func<IReadOnlyList<TerminalEntry>, IReadOnlyList<ProjectedGroup>>? project) : this(filter, project, null)
    {
    }

    private StorageViewPlan(Func<TerminalEntry, bool>? filter,
        Func<IReadOnlyList<TerminalEntry>, IReadOnlyList<ProjectedGroup>>? project,
        Func<IReadOnlyList<TerminalEntry>, int, IReadOnlyList<ProjectedGroup>?>? projectChangedItems)
    {
        Filter = filter;
        Project = project;
        ProjectChangedItems = projectChangedItems;
    }

    internal static StorageViewPlan WithItemProjection(
        Func<IReadOnlyList<TerminalEntry>, (IReadOnlyList<ProjectedGroup> Groups, bool Complete)> project,
        Func<IReadOnlyList<TerminalEntry>, int, IReadOnlyList<ProjectedGroup>?> projectChangedItems, bool baselineComplete = false) =>
        new(null, entries =>
        {
            var (groups, complete) = project(entries);
            baselineComplete = complete;
            return groups;
        }, (entries, total) => baselineComplete ? projectChangedItems(entries, total) : null);

    internal Func<IReadOnlyList<TerminalEntry>, int, IReadOnlyList<ProjectedGroup>?>? ProjectChangedItems { get; }

    /// <summary>Gets the plan that lists every entry in its own group.</summary>
    public static StorageViewPlan Identity { get; } = new(null, null);

    /// <summary>Gets the filter, or null when every entry is listed.</summary>
    public Func<TerminalEntry, bool>? Filter { get; }

    /// <summary>Gets the projection, or null when each entry is its own group.</summary>
    public Func<IReadOnlyList<TerminalEntry>, IReadOnlyList<ProjectedGroup>>? Project { get; }

    /// <summary>Gets whether an entry is listed.</summary>
    public bool Lists(TerminalEntry entry) => Filter == null || Filter(entry);
}
