namespace ProbablyStolen.DigitalStorage.Common.Domain.Machines.Bus;

/// <summary>Why saved bus configuration cannot be read.</summary>
public enum BusConfigFailure
{
    /// <summary>The configuration was read.</summary>
    None,
    /// <summary>The configuration data tag is absent or disabled.</summary>
    MissingTag,
    /// <summary>The data text starts with an unknown format version.</summary>
    UnknownVersion,
    /// <summary>A line does not have the expected fields or a field cannot be decoded.</summary>
    MalformedLine,
    /// <summary>Two lines name the same slot.</summary>
    DuplicateOrdinal,
    /// <summary>A value is outside its allowed range.</summary>
    ValueOutOfRange,
}
