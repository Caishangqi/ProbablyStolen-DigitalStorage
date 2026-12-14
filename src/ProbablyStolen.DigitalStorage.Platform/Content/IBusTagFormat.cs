using ProbablyStolen.DigitalStorage.Common.Domain.Machines.Bus;

namespace ProbablyStolen.DigitalStorage.Platform.Content;

/// <summary>How one kind of bus stores its configuration in item tags.</summary>
internal interface IBusTagFormat
{
    /// <summary>Gets the schema tag that older records may carry, or null when the format has none.</summary>
    string? SchemaTag { get; }

    /// <summary>Gets the tag holding the configuration text.</summary>
    string DataTag { get; }

    /// <summary>Gets the version written by this format.</summary>
    string Version { get; }

    /// <summary>Reads the configuration from the raw tag values.</summary>
    BusReadResult Decode(BusTags tags);

    /// <summary>Encodes a configuration in the format's current version.</summary>
    string Encode(BusConfig config);
}

/// <summary>The import bus record: v5 text, with v4 still readable.</summary>
internal sealed class ImportBusTagFormat : IBusTagFormat
{
    private ImportBusTagFormat()
    {
    }

    /// <summary>Gets the only instance; it holds no state.</summary>
    internal static ImportBusTagFormat Instance { get; } = new();

    /// <inheritdoc />
    public string? SchemaTag => "digital_storage.import_bus.schema";

    /// <inheritdoc />
    public string DataTag => "digital_storage.import_bus.data";

    /// <inheritdoc />
    public string Version => ImportBusConfigCodec.Version;

    /// <inheritdoc />
    public BusReadResult Decode(BusTags tags)
    {
        if (!tags.HasData && !tags.HasSchema) return new BusReadResult(BusConfigState.Unconfigured, BusConfig.Empty);
        if (!tags.HasData || !tags.DataEnabled || tags.Data == null) return RecoveryNeeded(BusConfigFailure.MissingTag);
        return ImportBusConfigCodec.TryDecode(tags.Data, out var config, out var failure, out var dropped)
            ? new BusReadResult(BusConfigState.Readable, config, droppedRules: dropped)
            : RecoveryNeeded(failure);
    }

    /// <inheritdoc />
    public string Encode(BusConfig config) => ImportBusConfigCodec.Encode(config);

    private static BusReadResult RecoveryNeeded(BusConfigFailure failure) =>
        new(BusConfigState.RecoveryNeeded, BusConfig.Empty, failure);
}

/// <summary>The export bus record: <c>e2</c> text in the data tag, <c>e1</c> still reads; the version is part of the text.</summary>
internal sealed class ExportBusTagFormat : IBusTagFormat
{
    private ExportBusTagFormat()
    {
    }

    /// <summary>Gets the only instance; it holds no state.</summary>
    internal static ExportBusTagFormat Instance { get; } = new();

    /// <inheritdoc />
    public string? SchemaTag => null;

    /// <inheritdoc />
    public string DataTag => "digital_storage.export_bus.data";

    /// <inheritdoc />
    public string Version => ExportBusConfigCodec.Version;

    /// <inheritdoc />
    public BusReadResult Decode(BusTags tags)
    {
        if (!tags.HasData) return new BusReadResult(BusConfigState.Unconfigured, BusConfig.Empty);
        if (!tags.DataEnabled || tags.Data == null)
            return new BusReadResult(BusConfigState.RecoveryNeeded, BusConfig.Empty, BusConfigFailure.MissingTag);
        return ExportBusConfigCodec.TryDecode(tags.Data, out var config, out var failure, out var dropped)
            ? new BusReadResult(BusConfigState.Readable, config, droppedRules: dropped)
            : new BusReadResult(BusConfigState.RecoveryNeeded, BusConfig.Empty, failure);
    }

    /// <inheritdoc />
    public string Encode(BusConfig config) => ExportBusConfigCodec.Encode(config);
}
