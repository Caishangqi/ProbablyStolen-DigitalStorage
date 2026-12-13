using System.Globalization;
using System.Linq;
using ProbablyStolen.DigitalStorage.Client.Terminal.Presentation;
using ProbablyStolen.DigitalStorage.Platform.Localization;
using ProbablyStolen.DigitalStorage.Platform.Native;

namespace ProbablyStolen.DigitalStorage.Platform.Client.Terminal.Features.Fluids;

/// <summary>
/// The tooltip of a bucket card: its terminal name, exact volume and temperature, each liquid with its share, and where
/// the bucket sits.
/// </summary>
internal static class FluidEntryLore
{
    internal static RichText Build(ModText text, TerminalEntry entry, FluidBucketDetail detail)
    {
        var contents = detail.Bucket.Contents;
        var builder = new RichTextBuilder(120).Title(entry.DisplayName)
            .Detail(text.Get("fluid_tooltip_volume", FluidDropHint.Format(contents.Total)))
            .Detail(text.Get("fluid_tooltip_temperature", contents.TemperatureC.ToString("0.#", CultureInfo.InvariantCulture)));
        if (contents.Total > 0)
        {
            builder.Section(text.Get("fluid_tooltip_contents"));
            foreach (var key in contents.Keys.OrderByDescending(contents.Get))
            {
                var share = contents.Get(key) * 100d / contents.Total;
                builder.Detail(text.Get("fluid_tooltip_part", NativeLiquid.DisplayName(key),
                    share.ToString("0.##", CultureInfo.InvariantCulture), FluidDropHint.Format(contents.Get(key))));
            }
        }
        if (contents.Labels.ClaimedPurity is { } claimed)
            builder.Status(text.Get("fluid_tooltip_claimed", (claimed / 100d).ToString("0.##", CultureInfo.InvariantCulture)));
        builder.Status(text.Get("fluid_entry_drive", detail.DriveName))
            .Status(text.Get("fluid_entry_bay", detail.Bay))
            .Status(text.Get("fluid_entry_slot", detail.Bucket.Rule.SlotId + 1));
        return builder.Build();
    }
}
