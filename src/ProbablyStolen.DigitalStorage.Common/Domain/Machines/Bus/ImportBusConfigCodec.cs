namespace ProbablyStolen.DigitalStorage.Common.Domain.Machines.Bus;

/// <summary>
/// Reads import settings saved before <see cref="BusConfigCodec"/>: v5, and v4 in sequential mode. Nothing writes these
/// formats any more, so an older version of the mod still finds its own settings.
/// </summary>
public static class ImportBusConfigCodec
{
    private const string Version = "v5";
    private const string SequentialVersion = "v4";

    /// <summary>Decodes the text; a damaged slot line refuses all of it, while unusable rules stay with their slot unread.</summary>
    public static bool TryDecode(string? text, out BusConfig config, out BusConfigFailure failure)
    {
        config = BusConfig.Empty;
        if (text == null)
        {
            failure = BusConfigFailure.MissingTag;
            return false;
        }

        var lines = text.Split('\n');
        if (lines[0] != Version && lines[0] != SequentialVersion)
        {
            failure = BusConfigFailure.UnknownVersion;
            return false;
        }

        var firstSlot = 1;
        var scheduling = BusSchedulingMode.Default;
        if (lines[0] == Version)
        {
            if (lines.Length < 2 || lines[1] is not ("S\tD" or "S\tR"))
            {
                failure = BusConfigFailure.MalformedLine;
                return false;
            }

            scheduling = lines[1] == "S\tR" ? BusSchedulingMode.RoundRobin : BusSchedulingMode.Default;
            firstSlot++;
        }

        failure = BusSlotLineCodec.DecodeSlots(lines, firstSlot, legacyKeep: false, out var slots);
        if (failure != BusConfigFailure.None) return false;
        config = BusConfig.Of(slots, scheduling);
        return true;
    }
}
