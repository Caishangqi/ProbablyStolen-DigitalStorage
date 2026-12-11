namespace ProbablyStolen.DigitalStorage.Common.Domain.Machines.Bus.Quantity;

/// <summary>
/// The quantity limits an item rule may carry. Each is read against the item id of the moved item: the source is
/// the connected inventory for an import bus and the network for an export bus; the target is the other side.
/// </summary>
public enum QuantityKind
{
    /// <summary>The source keeps at least this many units.</summary>
    SourceFloor = 0,

    /// <summary>The target holds at most this many units.</summary>
    TargetCeiling = 1,

    /// <summary>Refilling starts only after the target drops below this many units.</summary>
    RestockThreshold = 2,

    /// <summary>One visit of the rule moves at most this many units before the next rule gets its turn.</summary>
    TransferChunk = 3,
}
