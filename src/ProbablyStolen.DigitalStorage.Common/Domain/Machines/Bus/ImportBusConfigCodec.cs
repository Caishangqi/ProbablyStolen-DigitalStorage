using System;
using System.Text;

namespace ProbablyStolen.DigitalStorage.Common.Domain.Machines.Bus;

/// <summary>Import settings use v4. Earlier v3 settings still load with their Keep value discarded.</summary>
public static class ImportBusConfigCodec
{
    private const string Version = "v4";
    private const string KeepVersion = "v3";

    /// <summary>Encodes a configuration in the current <c>v4</c> format.</summary>
    public static string Encode(BusConfig config)
    {
        if (config == null) throw new ArgumentNullException(nameof(config));
        var builder = new StringBuilder(Version);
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
        if (lines[0] != Version && lines[0] != KeepVersion)
        {
            failure = BusConfigFailure.UnknownVersion;
            return false;
        }

        failure = BusSlotLineCodec.DecodeSlots(lines, 1, lines[0] == KeepVersion, out var slots, out droppedRules);
        if (failure != BusConfigFailure.None) return false;
        config = BusConfig.Of(slots);
        return true;
    }

    /// <summary>Gets whether two configurations encode to the same text.</summary>
    public static bool SameAs(BusConfig left, BusConfig right) =>
        string.Equals(Encode(left), Encode(right), StringComparison.Ordinal);
}
