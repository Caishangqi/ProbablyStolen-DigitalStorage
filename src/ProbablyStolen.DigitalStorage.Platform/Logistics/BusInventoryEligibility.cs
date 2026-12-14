using System;
using ProbablyStolen.DigitalStorage.Api.Integration;
using ProbablyStolen.DigitalStorage.Common.Domain.Machines.Bus;
using ProbablyStolen.DigitalStorage.Platform.Integration;
using ProbablyStolen.DigitalStorage.Platform.Network;
using ProbablyStolen.DigitalStorage.Platform.Storage;

namespace ProbablyStolen.DigitalStorage.Platform.Logistics;

/// <summary>
/// Decides whether a <see cref="GameInventory"/> is a genuine player-accessible storage target rather than a transient
/// buffer, a storage cell page, or a network machine's own bay.
/// </summary>
internal static class BusInventoryEligibility
{
    private const int DossierFixtureId = -101;
    private const int TrashcanFixtureId = -102;
    private const int CassetteFixtureId = -103;

    /// <summary>
    /// Validates whether <paramref name="grid"/> may be linked or resolved as a bus target.
    /// </summary>
    internal static bool TryValidate(GameInventory? grid, IOBusKind kind, InventoryPolicies? sources,
        out string? refusalKey, out BusTargetLoss loss) => TryValidate(grid, kind, sources, out refusalKey, out loss, out _);

    internal static bool TryValidate(GameInventory? grid, IOBusKind kind, InventoryPolicies? sources,
        out string? refusalKey, out BusTargetLoss loss, out bool watchesStacks)
    {
        watchesStacks = false;
        if (!LiveInventoryRegistry.IsAlive(grid))
            return Fail("bus_refuse_not_grid", BusTargetLoss.NotGrid, out refusalKey, out loss);

        var target = grid!;
        var store = EmporiumEntry.Instance;
        if (store != null)
        {
            if (ReferenceEquals(target, store.frontInvinvElement))
                return Fail("bus_refuse_front_counter", BusTargetLoss.TargetInaccessible, out refusalKey, out loss);
            if (IsForbiddenNativeSlot(store, target))
                return Fail("bus_refuse_not_grid", BusTargetLoss.NotGrid, out refusalKey, out loss);
        }

        if (StoredItemVisibility.IsStoredInventory(target))
            return Fail("bus_refuse_network_machine", BusTargetLoss.TargetInaccessible, out refusalKey, out loss);

        var owner = target.GetParentItem();
        if (owner != null)
        {
            var root = owner;
            for (var current = owner; current != null; current = current.parentInventory?.GetParentItem())
            {
                if (!LiveInventoryRegistry.IsItemAlive(current))
                    return Fail("bus_refuse_not_grid", BusTargetLoss.ItemMissing, out refusalKey, out loss);
                if (NativeNetworkScanner.IsNetworkMachine(current))
                    return Fail("bus_refuse_network_machine", BusTargetLoss.TargetInaccessible, out refusalKey, out loss);
                root = current;
            }

            if (StoredItemVisibility.IsStoredInventory(root.parentInventory))
                return Fail("bus_refuse_network_machine", BusTargetLoss.TargetInaccessible, out refusalKey, out loss);

            var ownerId = owner.GetUniqueID();
            if (ownerId < 0)
            {
                if (!IsAllowedNativeFixture(store, owner, ownerId))
                    return Fail("bus_refuse_not_grid", BusTargetLoss.TargetInaccessible, out refusalKey, out loss);
            }
            else if (ownerId == 0)
            {
                return Fail("bus_refuse_not_grid", BusTargetLoss.NotGrid, out refusalKey, out loss);
            }
            else
            {
                for (var current = owner; current != null; current = current.parentInventory?.GetParentItem())
                {
                    if (IsAllowedNativeFixture(store, current, current.GetUniqueID())) continue;
                    if (!GeneralHelper.IsItemOwned(current))
                        return Fail("bus_refuse_not_owned", BusTargetLoss.TargetInaccessible, out refusalKey, out loss);
                }
            }
        }

        var match = sources?.Classify(target, kind == IOBusKind.Export ? InventoryUse.BusExport : InventoryUse.BusImport);
        if (match?.Decision == InventoryTargetDecision.Denied)
            return Fail("bus_refuse_inventory_unavailable", BusTargetLoss.TargetInaccessible, out refusalKey, out loss);

        watchesStacks = match?.WatchesStacks == true;
        refusalKey = null;
        loss = BusTargetLoss.None;
        return true;
    }

    /// <summary>Checks whether a linked target can receive automatic output even when its window is closed.</summary>
    internal static bool CanReceiveExport(GameInventory target, InventoryPolicies? sources) =>
        TryValidate(target, IOBusKind.Export, sources, out _, out _) &&
        target is not GameGridScrollableInventory { alwaysStack: true } &&
        !target.IsInsertLocked() && GeneralHelper.MayPlayerInsertInto(target);

    private static bool IsForbiddenNativeSlot(EmporiumEntry store, GameInventory grid) =>
        ReferenceEquals(grid, store.swapBufferElement) ||
        ReferenceEquals(grid, store.soldElement) ||
        ReferenceEquals(grid, store.bazarLeftinvElement) ||
        ReferenceEquals(grid, store.backInvinvElementCounter) ||
        ReferenceEquals(grid, store.responseInventory) ||
        ReferenceEquals(grid, store.responseInventoryClosable) ||
        ReferenceEquals(grid, store.docInvElement) ||
        ReferenceEquals(grid, store.trashInvElement) ||
        ReferenceEquals(grid, store.drainInvElement) ||
        ReferenceEquals(grid, store.faucetElement) ||
        ReferenceEquals(grid, store.cassettePlayerElement) ||
        ReferenceEquals(grid, store.vendingMachineElement) ||
        ReferenceEquals(grid, store.vendingFountainElement);

    private static bool IsAllowedNativeFixture(EmporiumEntry? store, GameItem item, int uniqueId)
    {
        if (store == null) return false;
        return uniqueId switch
        {
            DossierFixtureId => ReferenceEquals(item, store.docInvElement?.childItem),
            TrashcanFixtureId => ReferenceEquals(item, store.trashInvElement?.childItem),
            CassetteFixtureId => ReferenceEquals(item, store.cassettePlayerElement?.childItem),
            _ => false,
        };
    }

    private static bool Fail(string refusal, BusTargetLoss reason, out string? refusalKey, out BusTargetLoss loss)
    {
        refusalKey = refusal;
        loss = reason;
        return false;
    }
}
