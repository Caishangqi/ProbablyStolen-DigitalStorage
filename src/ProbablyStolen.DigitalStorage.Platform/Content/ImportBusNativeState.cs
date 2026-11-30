using System;
using ProbablyStolen.DigitalStorage.Common.Domain.Machines.Bus;

namespace ProbablyStolen.DigitalStorage.Platform.Content;

/// <summary>Whether a bus's saved configuration can be used.</summary>
internal enum ImportBusConfigState
{
    /// <summary>Neither tag exists: a new bus with no configured slot.</summary>
    Unconfigured,
    /// <summary>The configuration was read.</summary>
    Readable,
    /// <summary>The tags exist but cannot be read; the bus stays idle and its tags are never rewritten.</summary>
    Unreadable,
}

/// <summary>The outcome of reading a bus's tags.</summary>
internal readonly struct ImportBusReadResult
{
    internal ImportBusReadResult(ImportBusConfigState state, ImportBusConfig config, ImportBusConfigFailure failure)
    {
        State = state;
        Config = config;
        Failure = failure;
    }

    internal ImportBusConfigState State { get; }

    /// <summary>Gets the configuration; empty unless the state is readable.</summary>
    internal ImportBusConfig Config { get; }

    internal ImportBusConfigFailure Failure { get; }

    /// <summary>Gets whether the configuration may be edited and run.</summary>
    internal bool Usable => State != ImportBusConfigState.Unreadable;
}

/// <summary>The raw values of a bus's two tags, compared to tell whether a decoded configuration is still current.</summary>
internal readonly struct ImportBusTags : IEquatable<ImportBusTags>
{
    internal ImportBusTags(bool disabled, bool hasSchema, int? schema, bool hasData, string? data)
    {
        Disabled = disabled;
        HasSchema = hasSchema;
        Schema = schema;
        HasData = hasData;
        Data = data;
    }

    /// <summary>Gets whether a tag exists but is disabled or empty, which makes the bus unreadable.</summary>
    internal bool Disabled { get; }
    internal bool HasSchema { get; }
    internal int? Schema { get; }
    internal bool HasData { get; }
    internal string? Data { get; }

    public bool Equals(ImportBusTags other) =>
        Disabled == other.Disabled && HasSchema == other.HasSchema && Schema == other.Schema && HasData == other.HasData &&
        string.Equals(Data, other.Data, StringComparison.Ordinal);

    public override bool Equals(object? obj) => obj is ImportBusTags other && Equals(other);

    public override int GetHashCode() => (Disabled, HasSchema, Schema, HasData, Data).GetHashCode();
}

/// <summary>
/// The import bus configuration, kept in a schema tag and a data tag on the machine. Unknown or damaged text makes the
/// bus unreadable: it moves nothing, the panel is read-only, and the original tags stay exactly as they were.
/// </summary>
internal static class ImportBusNativeState
{
    internal const string SchemaTag = "digital_storage.import_bus.schema";
    internal const string DataTag = "digital_storage.import_bus.data";
    internal const int SchemaVersion = ImportBusConfigCodec.CurrentSchema;

    /// <summary>Reads the saved configuration without creating missing tags.</summary>
    internal static ImportBusReadResult Read(GameItem bus) => Decode(ReadTags(bus));

    /// <summary>Reads the raw tag values without decoding them or creating missing tags.</summary>
    internal static ImportBusTags ReadTags(GameItem bus)
    {
        if (bus == null) throw new ArgumentNullException(nameof(bus));
        if (bus.state?.dict is not { } tags) return default;
        // GetTag would create missing entries in the derived tag dictionary.
        var hasSchema = tags.TryGetValue(SchemaTag, out var schema);
        var hasData = tags.TryGetValue(DataTag, out var data);
        if ((hasSchema && (schema == null || !schema.IsEnabled())) || (hasData && (data == null || !data.IsEnabled())))
            return new ImportBusTags(true, hasSchema, null, hasData, null);
        return new ImportBusTags(false, hasSchema, hasSchema ? schema!.GetInt() : null, hasData, hasData ? data!.GetString() : null);
    }

    /// <summary>Interprets raw tag values.</summary>
    internal static ImportBusReadResult Decode(ImportBusTags tags) =>
        tags.Disabled
            ? new ImportBusReadResult(ImportBusConfigState.Unreadable, ImportBusConfig.Empty, ImportBusConfigFailure.MissingTag)
            : Decode(tags.HasSchema, tags.Schema, tags.HasData, tags.Data);

    /// <summary>Interprets the two tag values.</summary>
    internal static ImportBusReadResult Decode(bool hasSchema, int? schema, bool hasData, string? data)
    {
        if (!hasSchema && !hasData)
            return new ImportBusReadResult(ImportBusConfigState.Unconfigured, ImportBusConfig.Empty, ImportBusConfigFailure.None);
        if (hasSchema != hasData)
            return new ImportBusReadResult(ImportBusConfigState.Unreadable, ImportBusConfig.Empty, ImportBusConfigFailure.MissingTag);
        if (schema is not { } version)
            return new ImportBusReadResult(ImportBusConfigState.Unreadable, ImportBusConfig.Empty, ImportBusConfigFailure.MissingTag);
        return ImportBusConfigCodec.TryDecode(version, data, out var config, out var failure)
            ? new ImportBusReadResult(ImportBusConfigState.Readable, config, ImportBusConfigFailure.None)
            : new ImportBusReadResult(ImportBusConfigState.Unreadable, ImportBusConfig.Empty, failure);
    }

    /// <summary>
    /// Encodes a configuration and checks that it decodes to the same configuration; returns null when it does not,
    /// so a codec fault can never replace good tags with text that cannot be read back.
    /// </summary>
    internal static string? EncodeVerified(ImportBusConfig config)
    {
        if (config == null) throw new ArgumentNullException(nameof(config));
        var text = ImportBusConfigCodec.Encode(config);
        return ImportBusConfigCodec.TryDecode(text, out var decoded, out _) &&
            string.Equals(ImportBusConfigCodec.Encode(decoded), text, StringComparison.Ordinal) ? text : null;
    }

    /// <summary>Writes a configuration; refuses while a save loads, when the stored tags are unreadable, or when the check fails.</summary>
    internal static bool TryWrite(GameItem bus, ImportBusConfig config)
    {
        if (bus == null) throw new ArgumentNullException(nameof(bus));
        if (SaveManager.IsDecoding || !Read(bus).Usable) return false;
        var text = EncodeVerified(config);
        if (text == null) return false;
        // These tags are private bookkeeping; the item's shape and modules do not depend on them.
        bus.ModifyTag(SchemaTag, tag => tag.Enable().SetInt(SchemaVersion), skipValidate: true);
        bus.ModifyTag(DataTag, tag => tag.Enable().SetString(text), skipValidate: true);
        return true;
    }
}
