using System;
using System.Text;

namespace ProbablyStolen.DigitalStorage.Common.Domain.Machines.Bus;

/// <summary>Import settings use v5. Earlier v4 settings load in sequential mode.</summary>
public static class ImportBusConfigCodec
{
    internal const string Version = "v5";
    private const string SequentialVersion = "v4";

    /// <summary>Encodes a configuration in the current <c>v5</c> format.</summary>
    public static string Encode(BusConfig config)
    {
        if (config == null) throw new ArgumentNullException(nameof(config));
        var settings = config.Scheduling switch
        {
            BusSchedulingMode.Default => "S\tD",
            BusSchedulingMode.RoundRobin => "S\tR",
            _ => throw new ArgumentException("Import bus scheduling must be sequential or round-robin.", nameof(config)),
        };
        var builder = new StringBuilder(Version).Append('\n').Append(settings);
        foreach (var slot in config.Slots) BusSlotLineCodec.Append(builder, slot);
        return builder.ToString();
    }

    /// <summary>
    /// Decodes the active format; a damaged slot line refuses the whole text, while rules that cannot be used are
    /// dropped and counted in <paramref name="droppedRules"/>.
    /// </summary>
    public static bool TryDecode(string? text, out BusConfig config, out BusConfigFailure failure, out int droppedRules)
    {
        config = BusConfig.Empty;
        droppedRules = 0;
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

        failure = BusSlotLineCodec.DecodeSlots(lines, firstSlot, legacyKeep: false, out var slots, out droppedRules);
        if (failure != BusConfigFailure.None) return false;
        config = BusConfig.Of(slots, scheduling);
        return true;
    }

    /// <summary>Gets whether two configurations encode to the same text.</summary>
    public static bool SameAs(BusConfig left, BusConfig right) =>
        string.Equals(Encode(left), Encode(right), StringComparison.Ordinal);
}
