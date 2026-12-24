using System;
using System.Linq;
using System.Text;
using ProbablyStolen.DigitalStorage.Common.Domain.Machines.Bus;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage.Partition;

namespace ProbablyStolen.DigitalStorage.Common.Tests.Bus;

/// <summary>Writes the whole-text bus formats of versions up to 1.4.7, which the mod itself only reads.</summary>
internal static class LegacyBusText
{
    internal static string Import(BusConfig config) => "v5\nS\t" + (config.Scheduling switch
    {
        BusSchedulingMode.Default => "D",
        BusSchedulingMode.RoundRobin => "R",
        _ => throw new ArgumentException("Import buses have no random order.", nameof(config)),
    }) + Slots(config);

    internal static string Export(BusConfig config) => "e2\nS\t" + (config.Scheduling switch
    {
        BusSchedulingMode.Default => "D",
        BusSchedulingMode.RoundRobin => "R",
        _ => "X",
    }) + Slots(config);

    private static string Slots(BusConfig config) => string.Concat(config.Slots.Select(slot => "\n" + string.Join("\t",
        slot.Ordinal, slot.Target?.ToText() ?? "-", Optional(slot.LastPath), slot.Mode == PartitionMode.Whitelist ? "W" : "B",
        slot.Color.ToHex(), slot.Appearance?.Field ?? slot.OpaqueAppearance ?? "-", Optional(slot.Name),
        Text(PartitionRuleCodec.EncodeBus(slot.ItemRules)), Text(PartitionRuleCodec.EncodeBus(slot.GlobalRules)))));

    private static string Optional(string? value) => value == null ? "-" : Text(value);

    private static string Text(string value) => Convert.ToBase64String(Encoding.UTF8.GetBytes(value));
}
