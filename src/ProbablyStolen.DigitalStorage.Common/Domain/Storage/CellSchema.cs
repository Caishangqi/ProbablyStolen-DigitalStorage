using System;
using System.Collections.Generic;

namespace ProbablyStolen.DigitalStorage.Common.Domain.Storage;

/// <summary>
/// Item format and shared native page envelope version (<c>digital_storage.schema</c>).
/// </summary>
public static class CellSchema
{
    /// <summary>The schema of a cell without a schema tag: 12x12 pages counted by <c>page_count</c>.</summary>
    public const int Untagged = 1;

    /// <summary>The schema written by this version: strip pages described by <c>digital_storage.layout</c>.</summary>
    public const int Current = 2;

    // The release that ships schema 2 and migrates schema 1 cells.
    private const string StripReleaseVersion = "0.4.0";

    /// <summary>
    /// Maps each older schema to the last mod version that can still migrate it; lore names this version when a
    /// cell is <see cref="SchemaGate.TooOld"/>.
    /// </summary>
    public static IReadOnlyDictionary<int, string> UpgradePath { get; } = new Dictionary<int, string>
    {
        [1] = StripReleaseVersion
    };

    /// <summary>Classifies a recorded schema against this version's <see cref="Current"/> schema.</summary>
    public static SchemaGate Classify(int schema) => Classify(schema, Current, hasRegisteredMigration: false);

    /// <summary>Classifies a recorded schema against the supported version and explicit migration availability.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The current schema is not positive.</exception>
    public static SchemaGate Classify(int schema, int current, bool hasRegisteredMigration)
    {
        if (current < 1) throw new ArgumentOutOfRangeException(nameof(current), current, "A schema is positive.");
        if (schema < 1) return SchemaGate.Invalid;
        if (schema == current) return SchemaGate.Current;
        if (schema > current) return SchemaGate.TooNew;
        return hasRegisteredMigration ? SchemaGate.Migrate : SchemaGate.TooOld;
    }
}
