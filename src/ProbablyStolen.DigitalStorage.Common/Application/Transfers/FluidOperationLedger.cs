using System.Collections.Generic;

namespace ProbablyStolen.DigitalStorage.Common.Application.Transfers;

/// <summary>
/// The fluid requests of this session. A request id runs once, so neither a finished request nor one whose result
/// could not be confirmed is replayed.
/// </summary>
public sealed class FluidOperationLedger
{
    private readonly HashSet<long> _seen = new();

    /// <summary>Records the id; false when it was seen before.</summary>
    public bool TryBegin(long requestId) => _seen.Add(requestId);
}
