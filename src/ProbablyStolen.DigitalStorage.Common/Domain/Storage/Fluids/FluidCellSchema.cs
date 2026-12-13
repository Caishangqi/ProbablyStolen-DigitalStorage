namespace ProbablyStolen.DigitalStorage.Common.Domain.Storage.Fluids;

/// <summary>Format version of the fluid cell tags. A cell with an unknown version is left untouched and unavailable.</summary>
public static class FluidCellSchema
{
    /// <summary>The content tag value that marks a fluid cell; item cells carry no content tag.</summary>
    public const string ContentValue = "fluid";

    /// <summary>The fluid format version this build reads and writes.</summary>
    public const int Current = 1;

    /// <summary>Gets whether this build can read cells of <paramref name="version"/>.</summary>
    public static bool IsReadable(int version) => version == Current;
}
