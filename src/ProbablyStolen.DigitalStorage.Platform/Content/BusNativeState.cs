using System;
using ProbablyStolen.DigitalStorage.Common.Domain.Machines.Bus;

namespace ProbablyStolen.DigitalStorage.Platform.Content;

internal enum BusConfigState { Unconfigured, Readable, RecoveryNeeded }

internal readonly struct BusReadResult
{
    internal BusReadResult(BusConfigState state, BusConfig config, BusConfigFailure failure = BusConfigFailure.None)
    {
        State = state;
        Config = config;
        Failure = failure;
    }

    internal BusConfigState State { get; }
    internal BusConfig Config { get; }
    internal BusConfigFailure Failure { get; }
}

/// <summary>Raw tag values used to reject a write if the record changed after decoding.</summary>
internal readonly struct BusTags : IEquatable<BusTags>
{
    internal BusTags(bool hasSchema, bool schemaEnabled, int? schema, bool hasData, bool dataEnabled, string? data,
        bool hasRecords = false, bool recordsEnabled = false, string? records = null)
    {
        (HasSchema, SchemaEnabled, Schema, HasData, DataEnabled, Data) = (hasSchema, schemaEnabled, schema, hasData, dataEnabled, data);
        (HasRecords, RecordsEnabled, Records) = (hasRecords, recordsEnabled, records);
    }

    internal bool HasRecords { get; }
    internal bool RecordsEnabled { get; }
    internal string? Records { get; }

    internal bool HasSchema { get; }
    internal bool SchemaEnabled { get; }
    internal int? Schema { get; }
    internal bool HasData { get; }
    internal bool DataEnabled { get; }
    internal string? Data { get; }

    public bool Equals(BusTags other) =>
        HasSchema == other.HasSchema && SchemaEnabled == other.SchemaEnabled && Schema == other.Schema &&
        HasData == other.HasData && DataEnabled == other.DataEnabled && string.Equals(Data, other.Data, StringComparison.Ordinal) &&
        HasRecords == other.HasRecords && RecordsEnabled == other.RecordsEnabled && string.Equals(Records, other.Records, StringComparison.Ordinal);

    public override bool Equals(object? obj) => obj is BusTags other && Equals(other);
    public override int GetHashCode() => (HasSchema, SchemaEnabled, Schema, HasData, DataEnabled, Data, Records).GetHashCode();
}

/// <summary>
/// Reads and writes a bus's configuration tags in the format of its kind. A write goes through only when the tags
/// still hold what was decoded and the new text reads back as written, so a record changed elsewhere or text this
/// build cannot read again is never overwritten.
/// </summary>
internal static class BusNativeState
{
    internal static BusTags ReadTags(GameItem bus, IBusTagFormat format)
    {
        if (format == null) throw new ArgumentNullException(nameof(format));
        if (bus.state?.dict is not { } tags) return default;
        // GetTag creates absent entries, so inspection uses the state dictionary directly.
        var hasSchema = false;
        TagState? schema = null;
        if (format.SchemaTag != null) hasSchema = tags.TryGetValue(format.SchemaTag, out schema);
        var hasData = tags.TryGetValue(format.DataTag, out var data);
        var hasRecords = tags.TryGetValue(format.RecordsTag, out var records);
        return new BusTags(hasSchema, schema?.IsEnabled() == true, schema?.GetInt(), hasData,
            data?.IsEnabled() == true, data?.GetString(), hasRecords, records?.IsEnabled() == true, records?.GetString());
    }

    internal static string? EncodeVerified(IBusTagFormat format, BusConfig config)
    {
        if (format == null) throw new ArgumentNullException(nameof(format));
        var text = format.Encode(config);
        var decoded = format.Decode(new BusTags(false, false, null, false, false, null, true, true, text));
        return decoded.State == BusConfigState.Readable &&
            string.Equals(format.Encode(decoded.Config), text, StringComparison.Ordinal) ? text : null;
    }

    internal static bool TryWrite(GameItem bus, IBusTagFormat format, BusTags expected, BusConfig config) =>
        !SaveManager.IsDecoding && format.Decode(expected).State != BusConfigState.RecoveryNeeded &&
        Write(bus, format, expected, config) == BusTagWrite.Saved;

    internal static BusTagWrite TryRecover(GameItem bus, IBusTagFormat format, BusTags expected) =>
        SaveManager.IsDecoding ? BusTagWrite.Deferred : format.Decode(expected).State == BusConfigState.RecoveryNeeded
            ? Write(bus, format, expected, BusConfig.Empty) : BusTagWrite.Superseded;

    private static BusTagWrite Write(GameItem bus, IBusTagFormat format, BusTags expected, BusConfig config)
    {
        try
        {
            var text = EncodeVerified(format, config);
            if (text == null) return BusTagWrite.Failed;
            if (!ReadTags(bus, format).Equals(expected)) return BusTagWrite.Superseded;
            // With validation skipped, native ModifyTag invokes only this setter on the existing tag state.
            bus.ModifyTag(format.RecordsTag, tag => tag.SetString(text).Enable(), skipValidate: true);
            var actual = ReadTags(bus, format);
            return actual.RecordsEnabled && string.Equals(actual.Records, text, StringComparison.Ordinal)
                ? BusTagWrite.Saved : BusTagWrite.Failed;
        }
        catch (Exception)
        {
            return BusTagWrite.Failed;
        }
    }
}

internal enum BusTagWrite { Saved, Failed, Superseded, Deferred }
