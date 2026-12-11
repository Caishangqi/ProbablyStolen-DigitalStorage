using System;
using System.Runtime.CompilerServices;
using ProbablyStolen.DigitalStorage.Common.Domain.Machines.Bus.Quantity;

namespace ProbablyStolen.DigitalStorage.Platform.Logistics;

/// <summary>
/// Reads and writes the quantity limits stored on a bus. The tag is part of the native <c>itemState</c>, so the save
/// graph keeps it with the bus, including while the module is removed. A write is accepted only when the tag reads back
/// as the requested limits; unreadable text is kept as it is and never overwritten.
/// </summary>
internal sealed class AdvancedLogisticsConfigStore
{
    internal const string Tag = "digital_storage.advanced_logistics.data";

    private readonly ConditionalWeakTable<GameItem, Cached> _cache = new();
    private readonly Action<GameItem> _changed;

    /// <param name="changed">Called after limits were written, so the bus runs again under them.</param>
    internal AdvancedLogisticsConfigStore(Action<GameItem> changed) =>
        _changed = changed ?? throw new ArgumentNullException(nameof(changed));

    /// <summary>Reads a bus's limits; reading never rewrites the tag.</summary>
    internal AdvancedLogisticsReadResult Read(GameItem bus)
    {
        if (bus == null) throw new ArgumentNullException(nameof(bus));
        var text = ReadText(bus);
        if (_cache.TryGetValue(bus, out var cached) && string.Equals(cached.Text, text, StringComparison.Ordinal))
            return cached.Result;
        var result = AdvancedLogisticsCodec.Decode(text);
        _cache.AddOrUpdate(bus, new Cached(text, result));
        return result;
    }

    /// <summary>Writes limits; false leaves the stored limits in effect.</summary>
    internal bool TryCommit(GameItem bus, AdvancedLogisticsConfig candidate)
    {
        if (bus == null) throw new ArgumentNullException(nameof(bus));
        if (candidate == null) throw new ArgumentNullException(nameof(candidate));
        if (SaveManager.IsDecoding) return false;
        var current = Read(bus);
        if (current.Status == AdvancedLogisticsReadStatus.Unreadable) return false;
        if (candidate.Equals(current.Config)) return true;

        string? text;
        try { text = AdvancedLogisticsCodec.Encode(candidate); }
        catch (ArgumentException) { return false; }

        try
        {
            // Limits without any node remove the tag, so a bus that never used the module carries no extra state.
            if (text == null) bus.DisableTag(Tag);
            else bus.ModifyTag(Tag, tag => tag.SetString(text).Enable(), skipValidate: true);
        }
        catch (Exception)
        {
            return false;
        }

        var read = Read(bus);
        var stored = text == null
            ? read.Status == AdvancedLogisticsReadStatus.Missing
            : read.Status == AdvancedLogisticsReadStatus.Ok && candidate.Equals(read.Config);
        if (stored) _changed(bus);
        return stored;
    }

    // GetTag creates absent entries, so reading goes through the state dictionary.
    private static string? ReadText(GameItem bus) =>
        bus.state?.dict is { } tags && tags.TryGetValue(Tag, out var tag) && tag.IsEnabled() ? tag.GetString() : null;

    private sealed class Cached
    {
        internal Cached(string? text, AdvancedLogisticsReadResult result) => (Text, Result) = (text, result);

        internal string? Text { get; }
        internal AdvancedLogisticsReadResult Result { get; }
    }
}
