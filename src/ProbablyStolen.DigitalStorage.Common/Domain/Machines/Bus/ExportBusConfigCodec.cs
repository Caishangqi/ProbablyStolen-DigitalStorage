using System;
using System.Linq;
using System.Text;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage.Partition;

namespace ProbablyStolen.DigitalStorage.Common.Domain.Machines.Bus;

/// <summary>
/// Encodes export bus configuration as versioned text for one item tag:
/// <c>e1</c>, then <c>S TAB scheduling</c> with <c>D</c>, <c>R</c> or <c>X</c>, then one configured slot per line in
/// ordinal order in the form of <see cref="BusSlotLineCodec"/>. Export slots are whitelists only, so a slot line with
/// any other list mode is damaged text. The round-robin position is not saved.
/// </summary>
public static class ExportBusConfigCodec
{
    private const string Version = "e1";
    private const string SettingsPrefix = "S\t";

    /// <summary>Encodes a configuration in the current <c>e1</c> format.</summary>
    public static string Encode(BusConfig config)
    {
        if (config == null) throw new ArgumentNullException(nameof(config));
        if (config.Slots.Any(slot => slot.Mode != PartitionMode.Whitelist))
            throw new ArgumentException("Export bus slots are whitelists.", nameof(config));
        var builder = new StringBuilder(Version).Append('\n').Append(SettingsPrefix).Append(Code(config.Scheduling));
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
        if (lines[0] != Version)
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

        failure = BusSlotLineCodec.DecodeSlots(lines, 2, out var slots, out droppedRules);
        if (failure != BusConfigFailure.None) return false;
        if (slots.Any(slot => slot.Mode != PartitionMode.Whitelist))
        {
            failure = BusConfigFailure.MalformedLine;
            return false;
        }

        config = BusConfig.Of(slots, scheduling);
        return true;
    }

    /// <summary>Gets whether two configurations encode to the same text.</summary>
    public static bool SameAs(BusConfig left, BusConfig right) =>
        string.Equals(Encode(left), Encode(right), StringComparison.Ordinal);

    private static char Code(BusSchedulingMode mode) => mode switch
    {
        BusSchedulingMode.Default => 'D',
        BusSchedulingMode.RoundRobin => 'R',
        BusSchedulingMode.Random => 'X',
        _ => throw new ArgumentOutOfRangeException(nameof(mode)),
    };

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
