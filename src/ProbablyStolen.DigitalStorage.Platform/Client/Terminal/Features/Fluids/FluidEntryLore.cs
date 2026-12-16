using System.Globalization;
using System.Linq;
using ProbablyStolen.DigitalStorage.Client.Terminal.Presentation;
using ProbablyStolen.DigitalStorage.Platform.Localization;
using ProbablyStolen.DigitalStorage.Platform.Native;

namespace ProbablyStolen.DigitalStorage.Platform.Client.Terminal.Features.Fluids;

/// <summary>
/// The tooltip of a bucket card: its terminal name, exact volume and temperature, and each liquid with its share. The
/// fluid panel below it tells the rule, the place and the capacity.
/// </summary>
internal static class FluidEntryLore
{
    internal static RichText Build(ModText text, TerminalEntry entry, FluidBucketDetail detail)
    {
        var contents = detail.Bucket.Contents;
        var builder = new RichTextBuilder(120).Title(entry.DisplayName)
            .IndentedDetail(text.Get("fluid_tooltip_volume", FluidDropHint.Format(contents.Total)))
            .IndentedDetail(text.Get("fluid_tooltip_temperature", contents.TemperatureC.ToString("0.#", CultureInfo.InvariantCulture)));
        if (contents.Total > 0)
        {
            builder.Section(text.Get("fluid_tooltip_contents"));
            foreach (var key in contents.Keys.OrderByDescending(contents.Get))
            {
                var share = contents.Get(key) * 100d / contents.Total;
                builder.IndentedDetail(text.Get("fluid_tooltip_part", NativeLiquid.DisplayName(key),
                    share.ToString("0.##", CultureInfo.InvariantCulture), FluidDropHint.Format(contents.Get(key))));
            }
        }
        if (contents.Labels.ClaimedPurity is { } claimed)
            builder.IndentedStatus(text.Get("fluid_tooltip_claimed", (claimed / 100d).ToString("0.##", CultureInfo.InvariantCulture)));
        return builder.Build();
    }
}
