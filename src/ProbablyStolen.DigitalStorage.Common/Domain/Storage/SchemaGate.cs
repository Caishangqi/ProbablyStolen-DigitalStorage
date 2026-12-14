namespace ProbablyStolen.DigitalStorage.Common.Domain.Storage;

/// <summary>What the running mod may do with a cell of a given storage schema.</summary>
public enum SchemaGate
{
    /// <summary>The cell uses the current schema.</summary>
    Current = 0,

    /// <summary>A migration to the current schema is registered for this older version.</summary>
    Migrate = 1,

    /// <summary>The cell is older and no migration to the current schema is registered.</summary>
    TooOld = 2,

    /// <summary>The cell was written by a newer mod; it is unavailable.</summary>
    TooNew = 3,

    /// <summary>The recorded schema is not a positive number; the cell is unavailable.</summary>
    Invalid = 4
}
