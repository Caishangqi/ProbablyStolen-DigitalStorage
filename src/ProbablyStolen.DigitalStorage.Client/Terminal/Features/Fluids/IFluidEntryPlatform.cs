using System;
using System.Collections.Generic;
using ProbablyStolen.DigitalStorage.Client.Terminal.Presentation;

namespace ProbablyStolen.DigitalStorage.Client.Terminal.Features.Fluids;

/// <summary>What the fluid panel says about one bucket card, formatted for the player.</summary>
public sealed class FluidBucketSummary
{
    /// <summary>Creates a summary.</summary>
    /// <param name="driveName">The drive's display name.</param>
    /// <param name="bay">The bay, counted from one.</param>
    /// <param name="buckets">How many internal buckets the slot uses.</param>
    /// <param name="volume">The liquid held, with its unit.</param>
    /// <param name="capacity">What the slot's buckets hold together, with its unit.</param>
    /// <param name="conditions">One line per rule condition; empty when the slot takes every liquid.</param>
    /// <param name="issues">One line per reason no liquid can meet the rule.</param>
    public FluidBucketSummary(string driveName, int bay, int buckets, string volume, string capacity,
        IReadOnlyList<string> conditions, IReadOnlyList<string> issues)
    {
        DriveName = driveName ?? throw new ArgumentNullException(nameof(driveName));
        Bay = bay;
        Buckets = buckets;
        Volume = volume ?? throw new ArgumentNullException(nameof(volume));
        Capacity = capacity ?? throw new ArgumentNullException(nameof(capacity));
        Conditions = conditions ?? throw new ArgumentNullException(nameof(conditions));
        Issues = issues ?? throw new ArgumentNullException(nameof(issues));
    }

    /// <summary>Gets the drive's display name.</summary>
    public string DriveName { get; }

    /// <summary>Gets the bay, counted from one.</summary>
    public int Bay { get; }

    /// <summary>Gets how many internal buckets the slot uses.</summary>
    public int Buckets { get; }

    /// <summary>Gets the liquid held.</summary>
    public string Volume { get; }

    /// <summary>Gets what the slot's buckets hold together.</summary>
    public string Capacity { get; }

    /// <summary>Gets one line per rule condition.</summary>
    public IReadOnlyList<string> Conditions { get; }

    /// <summary>Gets one line per reason no liquid can meet the rule.</summary>
    public IReadOnlyList<string> Issues { get; }
}

/// <summary>Which parts of the fluid tooltip the player turned on.</summary>
public sealed class FluidTooltipOptions
{
    /// <summary>Gets options with every part on.</summary>
    public static FluidTooltipOptions All { get; } = new(true, true, true, true, true, true);

    /// <summary>Creates options.</summary>
    public FluidTooltipOptions(bool badge, bool panel, bool rules, bool warnings, bool place, bool capacity)
    {
        Badge = badge;
        Panel = panel;
        Rules = rules;
        Warnings = warnings;
        Place = place;
        Capacity = capacity;
    }

    /// <summary>Gets whether the fluid badge shows above the tooltip.</summary>
    public bool Badge { get; }

    /// <summary>Gets whether the fluid panel shows at all.</summary>
    public bool Panel { get; }

    /// <summary>Gets whether the panel lists the rule's conditions.</summary>
    public bool Rules { get; }

    /// <summary>Gets whether the panel lists why no liquid can meet the rule.</summary>
    public bool Warnings { get; }

    /// <summary>Gets whether the panel names the drive, bay, rule slot and internal buckets.</summary>
    public bool Place { get; }

    /// <summary>Gets whether the panel shows the slot's volume against its capacity.</summary>
    public bool Capacity { get; }
}

/// <summary>How many buckets a drain emptied, and how many it could not confirm empty.</summary>
public readonly struct FluidDrainCount
{
    /// <summary>Creates a count.</summary>
    public FluidDrainCount(bool ran, int drained, int failed, int uncertain)
    {
        Ran = ran;
        Drained = drained;
        Failed = failed;
        Uncertain = uncertain;
    }

    /// <summary>Gets whether the drain ran; a busy terminal or a repeated request drains nothing.</summary>
    public bool Ran { get; }

    /// <summary>Gets the buckets that read back empty.</summary>
    public int Drained { get; }

    /// <summary>Gets the buckets left as they were; buckets that were already empty are not counted.</summary>
    public int Failed { get; }

    /// <summary>Gets the buckets whose result could not be confirmed; their cells are protected.</summary>
    public int Uncertain { get; }
}

/// <summary>What the fluid feature asks of the platform window.</summary>
public interface IFluidEntryPlatform
{
    /// <summary>Gets which parts of the fluid tooltip to show in <paramref name="window"/>.</summary>
    FluidTooltipOptions TooltipOptions(object window);

    /// <summary>Describes a bucket through the storage of <paramref name="window"/>; null when it is gone.</summary>
    FluidBucketSummary? Describe(object window, FluidBucketKey key);

    /// <summary>Destroys the liquid in <paramref name="buckets"/> through the storage of <paramref name="window"/>.</summary>
    FluidDrainCount Drain(object window, IReadOnlyList<FluidBucketKey> buckets);
}
