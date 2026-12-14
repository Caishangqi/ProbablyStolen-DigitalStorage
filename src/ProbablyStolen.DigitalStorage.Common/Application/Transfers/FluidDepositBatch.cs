using System;
using System.Collections.Generic;
using System.Linq;
using ProbablyStolen.DigitalStorage.Common.Contracts.Storage;

namespace ProbablyStolen.DigitalStorage.Common.Application.Transfers;

/// <summary>
/// Deposits several containers one at a time. Each container is its own request read against the latest state, so a
/// later one may choose another bucket; a failure does not undo the ones before it.
/// </summary>
public static class FluidDepositBatch
{
    /// <summary>Runs every deposit; <paramref name="resolve"/> reads the scene again just before each one.</summary>
    public static FluidDepositSummary Run(FluidTransferService service, IEnumerable<FluidTransferRequest> requests,
        Func<FluidTransferRequest, FluidTransferScene> resolve)
    {
        if (service == null) throw new ArgumentNullException(nameof(service));
        if (resolve == null) throw new ArgumentNullException(nameof(resolve));
        return Settle(requests, request => service.Execute(request, resolve(request)));
    }

    /// <summary>Runs a batch with per-request settlement.</summary>
    public static FluidDepositSummary Settle(IEnumerable<FluidTransferRequest> requests,
        Func<FluidTransferRequest, FluidTransferResult> execute)
    {
        if (requests == null) throw new ArgumentNullException(nameof(requests));
        if (execute == null) throw new ArgumentNullException(nameof(execute));
        var results = new List<FluidTransferResult>();
        foreach (var request in requests)
        {
            if (request.Kind != FluidTransferKind.Deposit)
                throw new ArgumentException("A deposit batch holds deposits only.", nameof(requests));
            results.Add(execute(request));
        }

        return new FluidDepositSummary(results);
    }
}

/// <summary>The summary of a deposit batch.</summary>
public sealed class FluidDepositSummary
{
    internal FluidDepositSummary(IReadOnlyList<FluidTransferResult> results) => Results = results;

    /// <summary>Gets one result per container, in order.</summary>
    public IReadOnlyList<FluidTransferResult> Results { get; }

    /// <summary>Gets the containers that gave liquid.</summary>
    public int Succeeded => Results.Count(result => result.Outcome == FluidTransferOutcome.Moved);

    /// <summary>Gets the containers that gave nothing.</summary>
    public int Rejected => Results.Count - Succeeded;

    /// <summary>Gets the microlitres stored.</summary>
    public long Amount => Results.Where(result => result.Outcome == FluidTransferOutcome.Moved)
        .Aggregate(0L, (sum, result) => checked(sum + result.Amount));

    /// <summary>Gets how many containers each reason stopped or limited, leaving out the ones that went in full.</summary>
    public IReadOnlyDictionary<FluidStoreReason, int> Reasons => Results
        .Where(result => result.Reason != FluidStoreReason.None)
        .GroupBy(result => result.Reason)
        .ToDictionary(group => group.Key, group => group.Count());
}
