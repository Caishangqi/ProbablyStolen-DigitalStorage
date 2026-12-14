using System;
using System.Collections.Generic;
using System.Linq;
using ProbablyStolen.DigitalStorage.Common.Application.Transfers;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage;
using ProbablyStolen.DigitalStorage.Common.Ports;

namespace ProbablyStolen.DigitalStorage.Platform.Storage;

/// <summary>Suppresses native page notices until the transfer confirms a change or protects the cell.</summary>
internal static class FluidCellSettlement
{
    internal static IFluidCellGuard Guard { get; } = new CellGuard();

    internal static FluidTransferResult Execute(FluidTransferService service, FluidTransferRequest request, FluidTransferScene scene) =>
        Run(scene, () => service.Execute(request, scene),
            result => result.CellChanged && result.Target is { } target ? new[] { target.CellToken } : Array.Empty<int>());

    internal static FluidDrainResult Drain(FluidTransferService service, FluidDrainRequest request, FluidTransferScene scene) =>
        Run(scene, () => service.Drain(request, scene),
            result => result.Entries.Where(entry => entry.Outcome is FluidTransferOutcome.Moved or FluidTransferOutcome.Uncertain)
                .Select(entry => entry.Target.CellToken));

    private static T Run<T>(FluidTransferScene scene, Func<T> operation, Func<T, IEnumerable<int>> changedTokens)
    {
        var touched = new Dictionary<int, GameItem>();
        scene.BeginCellMutation = token =>
        {
            if (FluidCellTokens.Find(token) is { } cell && touched.TryAdd(token, cell)) FluidCellTokens.BeginSettlement(cell);
        };
        HashSet<int>? changed = null;
        try
        {
            var result = operation();
            changed = new HashSet<int>(changedTokens(result));
            return result;
        }
        finally
        {
            scene.BeginCellMutation = null;
            foreach (var cell in touched.Values) FluidCellTokens.EndSettlement(cell);
            foreach (var (token, cell) in touched)
            {
                if (changed == null) Protect(cell);
                if (changed == null || changed.Contains(token)) CellPages.NotifyContentsChanged(cell);
            }
        }
    }

    private static void Protect(GameItem cell) =>
        CellHealth.Set(cell, new CellHealthState(CellHealthStatus.Protected, CellUnavailableReason.RecordInvalid), notify: false);

    private sealed class CellGuard : IFluidCellGuard
    {
        public void Protect(int cellToken)
        {
            if (FluidCellTokens.Find(cellToken) is { } cell) FluidCellSettlement.Protect(cell);
        }
    }
}
