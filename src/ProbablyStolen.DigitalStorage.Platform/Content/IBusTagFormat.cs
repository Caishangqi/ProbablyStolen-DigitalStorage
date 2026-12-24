using ProbablyStolen.DigitalStorage.Common.Domain.Machines.Bus;

namespace ProbablyStolen.DigitalStorage.Platform.Content;

/// <summary>How one kind of bus stores its configuration in item tags.</summary>
internal interface IBusTagFormat
{
    /// <summary>Gets the tag holding the configuration records, the only tag this version writes.</summary>
    string RecordsTag { get; }

    /// <summary>Gets the schema tag that records of earlier versions may carry, or null when there is none.</summary>
    string? SchemaTag { get; }

    /// <summary>
    /// Gets the tag that held the whole configuration up to 1.4.7. It is read once, until the records tag exists, and
    /// never written, so an earlier version still finds its own settings.
    /// </summary>
    string DataTag { get; }

    /// <summary>Reads the configuration from the raw tag values.</summary>
    BusReadResult Decode(BusTags tags);

    /// <summary>Encodes a configuration as records.</summary>
    string Encode(BusConfig config);
}

/// <summary>Reads the records tag, and the earlier tag of the same kind of bus while there are no records yet.</summary>
internal abstract class BusTagFormat : IBusTagFormat
{
    private readonly IOBusKind _kind;

    private protected BusTagFormat(IOBusKind kind) => _kind = kind;

    /// <inheritdoc />
    public abstract string RecordsTag { get; }

    /// <inheritdoc />
    public abstract string? SchemaTag { get; }

    /// <inheritdoc />
    public abstract string DataTag { get; }

    /// <inheritdoc />
    public BusReadResult Decode(BusTags tags)
    {
        if (tags.HasRecords)
            return tags.RecordsEnabled && tags.Records != null
                ? new BusReadResult(BusConfigState.Readable, BusConfigCodec.Decode(tags.Records, _kind))
                : RecoveryNeeded(BusConfigFailure.MissingTag);
        if (!tags.HasData && !tags.HasSchema) return new BusReadResult(BusConfigState.Unconfigured, BusConfig.Empty);
        if (!tags.HasData || !tags.DataEnabled || tags.Data == null) return RecoveryNeeded(BusConfigFailure.MissingTag);
        return TryDecodePrevious(tags.Data, out var config, out var failure)
            ? new BusReadResult(BusConfigState.Readable, config)
            : RecoveryNeeded(failure);
    }

    /// <inheritdoc />
    public string Encode(BusConfig config) => BusConfigCodec.Encode(config, _kind);

    private protected abstract bool TryDecodePrevious(string text, out BusConfig config, out BusConfigFailure failure);

    private static BusReadResult RecoveryNeeded(BusConfigFailure failure) =>
        new(BusConfigState.RecoveryNeeded, BusConfig.Empty, failure);
}

/// <summary>The import bus tags.</summary>
internal sealed class ImportBusTagFormat : BusTagFormat
{
    private ImportBusTagFormat() : base(IOBusKind.Import)
    {
    }

    /// <summary>Gets the only instance; it holds no state.</summary>
    internal static ImportBusTagFormat Instance { get; } = new();

    /// <inheritdoc />
    public override string RecordsTag => "digital_storage.import_bus.records";

    /// <inheritdoc />
    public override string? SchemaTag => "digital_storage.import_bus.schema";

    /// <inheritdoc />
    public override string DataTag => "digital_storage.import_bus.data";

    private protected override bool TryDecodePrevious(string text, out BusConfig config, out BusConfigFailure failure) =>
        ImportBusConfigCodec.TryDecode(text, out config, out failure);
}

/// <summary>The export bus tags.</summary>
internal sealed class ExportBusTagFormat : BusTagFormat
{
    private ExportBusTagFormat() : base(IOBusKind.Export)
    {
    }

    /// <summary>Gets the only instance; it holds no state.</summary>
    internal static ExportBusTagFormat Instance { get; } = new();

    /// <inheritdoc />
    public override string RecordsTag => "digital_storage.export_bus.records";

    /// <inheritdoc />
    public override string? SchemaTag => null;

    /// <inheritdoc />
    public override string DataTag => "digital_storage.export_bus.data";

    private protected override bool TryDecodePrevious(string text, out BusConfig config, out BusConfigFailure failure) =>
        ExportBusConfigCodec.TryDecode(text, out config, out failure);
}
