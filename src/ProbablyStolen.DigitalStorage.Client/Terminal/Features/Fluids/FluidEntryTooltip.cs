using System;
using ProbablyStolen.DigitalStorage.Client.Terminal.Extensions;
using ProbablyStolen.DigitalStorage.Client.Terminal.Host;
using ProbablyStolen.DigitalStorage.Client.Terminal.Presentation;

namespace ProbablyStolen.DigitalStorage.Client.Terminal.Features.Fluids;

/// <summary>
/// Adds where a bucket sits to the stored entry panel: its drive, bay and rule slot. Buckets of one liquid stay
/// separate cards, so this is how the player tells them apart.
/// </summary>
public sealed class FluidEntryTooltip : ITooltipStage
{
    /// <summary>The contributor id.</summary>
    public const string ContributorId = "fluid_entry_place";

    /// <summary>The caption key.</summary>
    public const string PlaceKey = "fluid_entry_place";

    /// <summary>The drive line; formatted with the drive name.</summary>
    public const string DriveKey = "fluid_entry_drive";

    /// <summary>The bay line; formatted with the bay number.</summary>
    public const string BayKey = "fluid_entry_bay";

    /// <summary>The rule slot line; formatted with the slot number counted from one.</summary>
    public const string SlotKey = "fluid_entry_slot";

    private readonly IFluidEntryPlatform _platform;

    /// <summary>Creates the contributor.</summary>
    public FluidEntryTooltip(IFluidEntryPlatform platform) =>
        _platform = platform ?? throw new ArgumentNullException(nameof(platform));

    /// <summary>Gets the panel the lines go to.</summary>
    public static string PanelId => StorageTerminal.StorageTerminalFeature.ItemDetailsPanel.Id;

    /// <inheritdoc />
    public int Order => 10;

    /// <inheritdoc />
    public bool IsActive(TerminalContext context) => true;

    /// <inheritdoc />
    public void Contribute(DisplayEntry entry, TerminalContext context, EntryAttributes attributes, EntryTooltipSink sink)
    {
        if (entry.Representative.Key is not FluidBucketKey key || _platform.Describe(key) is not { } place) return;
        sink.Label(PanelId, PlaceKey);
        sink.Body(PanelId, DriveKey, place.DriveName);
        sink.Body(PanelId, BayKey, place.Bay);
        sink.Body(PanelId, SlotKey, key.SlotId + 1);
    }

    // Every window shares this stage; a window letting it go leaves nothing to release.
    void IDisposable.Dispose()
    {
    }
}
