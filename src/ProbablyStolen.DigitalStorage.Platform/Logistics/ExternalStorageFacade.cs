using System;
using System.Linq;
using ProbablyStolen.DigitalStorage.Api.Integration;
using ProbablyStolen.DigitalStorage.Platform.Diagnostics;
using ProbablyStolen.DigitalStorage.Platform.Integration;

namespace ProbablyStolen.DigitalStorage.Platform.Logistics;

/// <summary>Reads the units a bus can see in a target grid; items inside containers do not count.</summary>
internal sealed class ExternalStorageFacade
{
    private readonly InventoryPolicies _policies;
    private readonly CategoryLog _log;

    internal ExternalStorageFacade(InventoryPolicies policies, CategoryLog log)
    {
        _policies = policies ?? throw new ArgumentNullException(nameof(policies));
        _log = log ?? throw new ArgumentNullException(nameof(log));
    }

    /// <summary>Gets the units of an item id in a target grid, or null when they cannot be read.</summary>
    internal long? UnitsOf(GameInventory grid, string itemId)
    {
        if (grid == null) throw new ArgumentNullException(nameof(grid));
        if (itemId == null) throw new ArgumentNullException(nameof(itemId));
        try
        {
            var match = _policies.Classify(grid, InventoryUse.BusExport);
            if (match.Decision == InventoryTargetDecision.Denied) return null;
            if (match.Claimed && match.Ledger?.GetImportStock(grid, itemId) is { } logical) return Math.Max(0, logical);
            return grid.childItems.Where(item => item != null && ReferenceEquals(item.parentInventory, grid) &&
                    string.Equals(item.identifier, itemId, StringComparison.Ordinal) && item.unitCount > 0)
                .Distinct().Sum(item => (long)item.unitCount);
        }
        catch (Exception error)
        {
            _log.Warning("bus_target_units_failed", $"Reading the units a bus target holds failed ({error.GetType().Name}).");
            return null;
        }
    }
}
