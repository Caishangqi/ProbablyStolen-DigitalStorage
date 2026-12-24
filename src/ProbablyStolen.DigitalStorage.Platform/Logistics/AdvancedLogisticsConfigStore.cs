using System;
using System.Runtime.CompilerServices;
using ProbablyStolen.DigitalStorage.Common.Domain.Machines.Bus.Quantity;

namespace ProbablyStolen.DigitalStorage.Platform.Logistics;

/// <summary>
/// Reads and writes the quantity limits stored on a bus. The tag is part of the native <c>itemState</c>, so the save
/// graph keeps it with the bus, including while the module is removed. Limits saved by versions up to 1.4.7 are read from
/// their own tag until this version writes, and that tag is never changed. A write is accepted only when the tag reads
/// back as the requested limits.
/// </summary>
internal sealed class AdvancedLogisticsConfigStore
{
    internal const string Tag = "digital_storage.advanced_logistics.records";
    internal const string PreviousTag = "digital_storage.advanced_logistics.data";

    private readonly ConditionalWeakTable<GameItem, Cached> _cache = new();
    private readonly Action<GameItem> _changed;

    /// <param name="changed">Called after limits were written, so the bus runs again under them.</param>
    internal AdvancedLogisticsConfigStore(Action<GameItem> changed) =>
        _changed = changed ?? throw new ArgumentNullException(nameof(changed));

    /// <summary>Reads a bus's limits; reading never rewrites the tag.</summary>
    internal AdvancedLogisticsConfig Read(GameItem bus)
    {
        if (bus == null) throw new ArgumentNullException(nameof(bus));
        var text = ReadText(bus, Tag);
        var previous = text == null ? ReadText(bus, PreviousTag) : null;
        if (_cache.TryGetValue(bus, out var cached) && string.Equals(cached.Text, text, StringComparison.Ordinal) &&
            string.Equals(cached.Previous, previous, StringComparison.Ordinal)) return cached.Limits;
        var limits = text != null ? AdvancedLogisticsCodec.Decode(text) : AdvancedLogisticsCodec.DecodePrevious(previous);
        _cache.AddOrUpdate(bus, new Cached(text, previous, limits));
        return limits;
    }

    /// <summary>Writes limits; false leaves the stored limits in effect.</summary>
    internal bool TryCommit(GameItem bus, AdvancedLogisticsConfig candidate)
    {
        if (bus == null) throw new ArgumentNullException(nameof(bus));
        if (candidate == null) throw new ArgumentNullException(nameof(candidate));
        if (SaveManager.IsDecoding) return false;
        if (candidate.Equals(Read(bus))) return true;

        try
        {
            // The tag stays even without limits; removing it would bring back the limits of an earlier version.
            var text = AdvancedLogisticsCodec.Encode(candidate);
            bus.ModifyTag(Tag, tag => tag.SetString(text).Enable(), skipValidate: true);
        }
        catch (Exception)
        {
            return false;
        }

        if (!candidate.Equals(Read(bus))) return false;
        _changed(bus);
        return true;
    }

    // GetTag creates absent entries, so reading goes through the state dictionary.
    private static string? ReadText(GameItem bus, string name) =>
        bus.state?.dict is { } tags && tags.TryGetValue(name, out var tag) && tag.IsEnabled() ? tag.GetString() : null;

    private sealed class Cached
    {
        internal Cached(string? text, string? previous, AdvancedLogisticsConfig limits) =>
            (Text, Previous, Limits) = (text, previous, limits);

        internal string? Text { get; }
        internal string? Previous { get; }
        internal AdvancedLogisticsConfig Limits { get; }
    }
}
