using System;
using System.Linq;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage.Partition;

namespace ProbablyStolen.DigitalStorage.Common.Domain.Machines.Bus;

/// <summary>
/// Reads export settings saved before <see cref="BusConfigCodec"/>: e2, and e1 with its Keep value discarded. Nothing writes
/// these formats any more, so an older version of the mod still finds its own settings.
/// </summary>
public static class ExportBusConfigCodec
{
    private const string Version = "e2";
    private const string KeepVersion = "e1";
    private const string SettingsPrefix = "S\t";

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
        if (lines[0] != Version && lines[0] != KeepVersion)
        {
            failure = BusConfigFailure.UnknownVersion;
            return false;
        }

        if (lines.Length < 2 || !lines[1].StartsWith(SettingsPrefix, StringComparison.Ordinal) ||
            !TryScheduling(lines[1].Substring(SettingsPrefix.Length), out var scheduling))
        {
            failure = BusConfigFailure.MalformedLine;
            return false;
        }

        failure = BusSlotLineCodec.DecodeSlots(lines, 2, lines[0] == KeepVersion, out var slots);
        if (failure != BusConfigFailure.None) return false;
        if (slots.Any(slot => slot.Mode != PartitionMode.Whitelist))
        {
            failure = BusConfigFailure.MalformedLine;
            return false;
        }

        config = BusConfig.Of(slots, scheduling);
        return true;
    }

    private static bool TryScheduling(string code, out BusSchedulingMode mode)
    {
        switch (code)
        {
            case "D":
                mode = BusSchedulingMode.Default;
                return true;
            case "R":
                mode = BusSchedulingMode.RoundRobin;
                return true;
            case "X":
                mode = BusSchedulingMode.Random;
                return true;
            default:
                mode = BusSchedulingMode.Default;
                return false;
        }
    }
}
