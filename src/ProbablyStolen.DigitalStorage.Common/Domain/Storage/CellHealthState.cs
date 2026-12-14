namespace ProbablyStolen.DigitalStorage.Common.Domain.Storage;

/// <summary>What a cell may do this session.</summary>
public enum CellHealthStatus
{
    /// <summary>The cell stores and releases items.</summary>
    Available = 0,

    /// <summary>Removing empty pages failed and was rolled back; the cell stays usable.</summary>
    CompactionBlocked = 2,

    /// <summary>The cell uses an older format and is kept out of storage operations.</summary>
    Locked = 3,

    /// <summary>The cell cannot be used; see the reason.</summary>
    Unavailable = 4,

    /// <summary>The cell contains protected pages; healthy pages may still be extracted.</summary>
    Protected = 5
}

/// <summary>Why a cell is unavailable.</summary>
public enum CellUnavailableReason
{
    /// <summary>The cell is not unavailable.</summary>
    None = 0,

    /// <summary>Native decoding did not rebuild every recorded page.</summary>
    RestoreFailed = 1,

    /// <summary>The layout or page count tag cannot be read.</summary>
    InvalidLayout = 2,

    /// <summary>A newer mod wrote the cell.</summary>
    SchemaTooNew = 3,

    /// <summary>Removing empty pages failed and so did its rollback.</summary>
    RollbackFailed = 5,

    /// <summary>A type limit extension is invalid.</summary>
    InvalidTypeLimit = 6,

    /// <summary>A check the cell's family adds to the load audit failed, such as a fluid cell's bucket record.</summary>
    RecordInvalid = 7,

    /// <summary>The recorded schema is missing or invalid.</summary>
    InvalidSchema = 8
}

/// <summary>The session state of one cell.</summary>
public readonly struct CellHealthState
{
    /// <summary>Creates a state.</summary>
    public CellHealthState(CellHealthStatus status, CellUnavailableReason reason = CellUnavailableReason.None)
    {
        Status = status;
        Reason = reason;
    }

    /// <summary>Gets an available state.</summary>
    public static CellHealthState Available => new(CellHealthStatus.Available);

    /// <summary>Gets the status.</summary>
    public CellHealthStatus Status { get; }

    /// <summary>Gets the reason a cell or a subset of its pages is restricted.</summary>
    public CellUnavailableReason Reason { get; }

    /// <summary>Gets whether the session policy requires a save warning.</summary>
    /// <remarks>Native roots and tags are retained, so recovery faults never prohibit saving.</remarks>
    public bool RisksItemLoss => false;

    /// <summary>Gets whether the cell may be mounted in a network.</summary>
    public bool IsMountable => Status is CellHealthStatus.Available or
        CellHealthStatus.CompactionBlocked or CellHealthStatus.Protected;

    /// <summary>Assesses a cell against its format and native page record.</summary>
    /// <param name="gate">The schema classification.</param>
    /// <param name="layoutValid">Whether the layout could be read.</param>
    /// <param name="pagesComplete">Whether the native pages match the layout.</param>
    public static CellHealthState AfterLoad(SchemaGate gate, bool layoutValid, bool pagesComplete)
    {
        if (gate == SchemaGate.TooNew)
            return new CellHealthState(CellHealthStatus.Unavailable, CellUnavailableReason.SchemaTooNew);
        if (gate == SchemaGate.Invalid)
            return new CellHealthState(CellHealthStatus.Unavailable, CellUnavailableReason.InvalidSchema);
        var locked = gate is SchemaGate.TooOld or SchemaGate.Migrate;
        if (!layoutValid || !pagesComplete) return new CellHealthState(
            locked ? CellHealthStatus.Unavailable : CellHealthStatus.Protected,
            !layoutValid ? CellUnavailableReason.InvalidLayout : CellUnavailableReason.RestoreFailed);
        return locked ? new CellHealthState(CellHealthStatus.Locked) : Available;
    }
}
