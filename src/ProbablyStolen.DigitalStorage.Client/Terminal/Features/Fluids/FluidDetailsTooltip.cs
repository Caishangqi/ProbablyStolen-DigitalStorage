using System;
using System.Collections.Generic;
using ProbablyStolen.DigitalStorage.Client.Terminal.Extensions;
using ProbablyStolen.DigitalStorage.Client.Terminal.Host;
using ProbablyStolen.DigitalStorage.Client.Terminal.Presentation;

namespace ProbablyStolen.DigitalStorage.Client.Terminal.Features.Fluids;

/// <summary>
/// Marks bucket cards with the fluid badge and explains them in a light blue panel below the native tooltip: the rule
/// the slot follows, why no liquid can meet it, where the slot sits and how full it is. Buckets of one liquid stay
/// separate cards, so the place is how the player tells them apart. Each part follows its own setting.
/// </summary>
public sealed class FluidDetailsTooltip : ITooltipStage
{
    /// <summary>The contributor id.</summary>
    public const string ContributorId = "fluid_details";

    /// <summary>The panel title.</summary>
    public const string TitleKey = "fluid_details_title";

    /// <summary>The caption above the rule's conditions.</summary>
    public const string RulesKey = "fluid_details_rules";

    /// <summary>The line shown for a rule without conditions.</summary>
    public const string AnyLiquidKey = "fluid_details_any";

    /// <summary>The caption above the reasons no liquid can meet the rule.</summary>
    public const string WarningsKey = "fluid_details_warnings";

    /// <summary>A line of text formatted elsewhere; formatted with the text.</summary>
    public const string LineKey = "fluid_details_line";

    /// <summary>The caption above the place lines.</summary>
    public const string PlaceKey = "fluid_entry_place";

    /// <summary>The drive line; formatted with the drive name.</summary>
    public const string DriveKey = "fluid_entry_drive";

    /// <summary>The bay line; formatted with the bay number.</summary>
    public const string BayKey = "fluid_entry_bay";

    /// <summary>The rule slot line; formatted with the slot number counted from one.</summary>
    public const string SlotKey = "fluid_entry_slot";

    /// <summary>The internal bucket count line; formatted with the count.</summary>
    public const string BucketsKey = "fluid_entry_buckets";

    /// <summary>The volume line; formatted with the volume and the capacity.</summary>
    public const string CapacityKey = "fluid_details_capacity";

    private readonly IFluidEntryPlatform _platform;

    /// <summary>Creates the contributor.</summary>
    public FluidDetailsTooltip(IFluidEntryPlatform platform) =>
        _platform = platform ?? throw new ArgumentNullException(nameof(platform));

    /// <summary>Gets the panel: the game's tooltip text colors, set apart by a light blue border.</summary>
    public static TooltipPanelDefinition Panel { get; } = new("digital_storage:fluid_details", 20, 0x9FDBFF, expandToContent: true);

    /// <summary>Gets the badge every bucket card carries.</summary>
    public static TooltipBadgeDefinition Badge { get; } = new("digital_storage:fluid", 0, "fluid_badge", 0x2B6F8F, 0x9FDBFF);

    /// <inheritdoc />
    public int Order => 10;

    /// <inheritdoc />
    public bool IsActive(TerminalContext context) => true;

    /// <inheritdoc />
    public void Contribute(DisplayEntry entry, TerminalContext context, EntryAttributes attributes, EntryTooltipSink sink)
    {
        if (entry.Representative.Key is not FluidBucketKey key) return;
        var options = _platform.TooltipOptions(context.Window);
        if (options.Badge) sink.Badge(Badge.Id);
        if (!options.Panel || !(options.Rules || options.Warnings || options.Place || options.Capacity) ||
            _platform.Describe(context.Window, key) is not { } summary) return;

        var lines = new List<TooltipLine>();
        if (options.Rules)
        {
            lines.Add(Line(TooltipRole.Label, RulesKey));
            if (summary.Conditions.Count == 0) lines.Add(Line(TooltipRole.Body, AnyLiquidKey));
            foreach (var condition in summary.Conditions) lines.Add(Line(TooltipRole.Body, LineKey, condition));
        }

        if (options.Warnings && summary.Issues.Count > 0)
        {
            lines.Add(Line(TooltipRole.Label, WarningsKey));
            foreach (var issue in summary.Issues) lines.Add(Line(TooltipRole.Caution, LineKey, issue));
        }

        if (options.Place)
        {
            lines.Add(Line(TooltipRole.Label, PlaceKey));
            lines.Add(Line(TooltipRole.Body, DriveKey, summary.DriveName));
            lines.Add(Line(TooltipRole.Body, BayKey, summary.Bay));
            lines.Add(Line(TooltipRole.Body, SlotKey, key.SlotId + 1));
            if (summary.Buckets > 1) lines.Add(Line(TooltipRole.Body, BucketsKey, summary.Buckets));
        }

        if (options.Capacity) lines.Add(Line(TooltipRole.Body, CapacityKey, summary.Volume, summary.Capacity));
        sink.Title(Panel.Id, TitleKey);
        foreach (var line in lines) sink.Append(line);
    }

    // Every window shares this stage; a window letting it go leaves nothing to release.
    void IDisposable.Dispose()
    {
    }

    private static TooltipLine Line(TooltipRole role, string textKey, params object[] args) => new(Panel.Id, role, textKey, args);
}
