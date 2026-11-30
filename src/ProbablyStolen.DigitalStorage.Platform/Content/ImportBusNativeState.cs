using System;
using ProbablyStolen.DigitalStorage.Common.Domain.Machines.Bus;

namespace ProbablyStolen.DigitalStorage.Platform.Content;

internal enum ImportBusConfigState { Unconfigured, Readable, Unreadable }

internal readonly struct ImportBusReadResult
{
    internal ImportBusReadResult(ImportBusConfigState state, ImportBusConfig config, ImportBusConfigFailure failure = ImportBusConfigFailure.None,
        bool needsUpgrade = false)
    {
        State = state;
        Config = config;
        Failure = failure;
        NeedsUpgrade = needsUpgrade;
    }

    internal ImportBusConfigState State { get; }
    internal ImportBusConfig Config { get; }
    internal ImportBusConfigFailure Failure { get; }
    internal bool NeedsUpgrade { get; }
    internal bool Usable => State != ImportBusConfigState.Unreadable;
}

/// <summary>Raw tag values used to reject a write if the record changed after decoding.</summary>
internal readonly struct ImportBusTags : IEquatable<ImportBusTags>
{
    internal ImportBusTags(bool hasSchema, bool schemaEnabled, int? schema, bool hasData, bool dataEnabled, string? data) =>
        (HasSchema, SchemaEnabled, Schema, HasData, DataEnabled, Data) = (hasSchema, schemaEnabled, schema, hasData, dataEnabled, data);

    internal bool HasSchema { get; }
    internal bool SchemaEnabled { get; }
    internal int? Schema { get; }
    internal bool HasData { get; }
    internal bool DataEnabled { get; }
    internal string? Data { get; }

    public bool Equals(ImportBusTags other) =>
        HasSchema == other.HasSchema && SchemaEnabled == other.SchemaEnabled && Schema == other.Schema &&
        HasData == other.HasData && DataEnabled == other.DataEnabled && string.Equals(Data, other.Data, StringComparison.Ordinal);

    public override bool Equals(object? obj) => obj is ImportBusTags other && Equals(other);
    public override int GetHashCode() => (HasSchema, SchemaEnabled, Schema, HasData, DataEnabled, Data).GetHashCode();
}

internal static class ImportBusNativeState
{
    internal const string SchemaTag = "digital_storage.import_bus.schema";
    internal const string DataTag = "digital_storage.import_bus.data";

    internal static ImportBusTags ReadTags(GameItem bus)
    {
        if (bus.state?.dict is not { } tags) return default;
        // GetTag creates absent entries, so inspection uses the state dictionary directly.
        var hasSchema = tags.TryGetValue(SchemaTag, out var schema);
        var hasData = tags.TryGetValue(DataTag, out var data);
        return new ImportBusTags(hasSchema, schema?.IsEnabled() == true, schema?.GetInt(), hasData,
            data?.IsEnabled() == true, data?.GetString());
    }

    internal static ImportBusReadResult Decode(ImportBusTags tags)
    {
        if (!tags.HasData && !tags.HasSchema) return new ImportBusReadResult(ImportBusConfigState.Unconfigured, ImportBusConfig.Empty);
        if (!tags.HasData || !tags.DataEnabled || tags.Data == null) return Unreadable(ImportBusConfigFailure.MissingTag);
        if (tags.Data is "v1" or "v2" || tags.Data.StartsWith("v1\n", StringComparison.Ordinal) ||
            tags.Data.StartsWith("v2\n", StringComparison.Ordinal)) return ProjectLegacy(tags);
        return ImportBusConfigCodec.TryDecode(tags.Data, out var config, out var failure)
            ? new ImportBusReadResult(ImportBusConfigState.Readable, config)
            : Unreadable(failure);
    }

    private static ImportBusReadResult ProjectLegacy(ImportBusTags tags)
    {
        if (!tags.SchemaEnabled || tags.Schema is not { } version) return Unreadable(ImportBusConfigFailure.MissingTag);
        return ImportBusConfigCodec.TryProjectLegacy(version, tags.Data, out var config, out var failure)
            ? new ImportBusReadResult(ImportBusConfigState.Readable, config, needsUpgrade: true)
            : Unreadable(failure);
    }

    private static ImportBusReadResult Unreadable(ImportBusConfigFailure failure) =>
        new(ImportBusConfigState.Unreadable, ImportBusConfig.Empty, failure);

    internal static string? EncodeVerified(ImportBusConfig config)
    {
        var text = ImportBusConfigCodec.Encode(config);
        return ImportBusConfigCodec.TryDecode(text, out var decoded, out _) &&
            string.Equals(ImportBusConfigCodec.Encode(decoded), text, StringComparison.Ordinal) ? text : null;
    }

    internal static bool TryWrite(GameItem bus, ImportBusTags expected, ImportBusConfig config)
    {
        if (SaveManager.IsDecoding) return false;
        try
        {
            var text = EncodeVerified(config);
            if (text == null || !ReadTags(bus).Equals(expected)) return false;
            // With validation skipped, native ModifyTag invokes only this setter on the existing tag state.
            bus.ModifyTag(DataTag, tag => tag.SetString(text).Enable(), skipValidate: true);
            var actual = ReadTags(bus);
            return actual.DataEnabled && string.Equals(actual.Data, text, StringComparison.Ordinal);
        }
        catch (Exception)
        {
            // The caller retains the validated projection only as long as the same raw record remains present.
            return false;
        }
    }
}
