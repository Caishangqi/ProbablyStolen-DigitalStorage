using System;
using System.Collections.Generic;
using ProbablyStolen.DigitalStorage.Common.Domain.Machines.Bus;
using ProbablyStolen.DigitalStorage.Platform.Client.Drag;
using ProbablyStolen.DigitalStorage.Platform.Client.Highlight;
using ProbablyStolen.DigitalStorage.Platform.Logistics;
using UnityEngine;

namespace ProbablyStolen.DigitalStorage.Platform.Client.Bus;

/// <summary>
/// Links a bus slot to a grid. Every visible grid that may be linked shows the native blue range. Under the pointer,
/// green marks a place whose items would be linked, cyan a container or slot whose liquid would be, and red one that
/// cannot be linked.
/// </summary>
internal sealed class BusTargetDragRules : ITargetDragRules<GameInventory>
{
    private static readonly Color FluidTint = new(0.25f, 0.85f, 1f);
    private readonly IOBusWindow _owner;
    private readonly Action<BusLinkPlan> _link;
    private readonly Action<string> _refuse;

    internal BusTargetDragRules(IOBusWindow owner, Action<BusLinkPlan> link, Action<string> refuse)
    {
        _owner = owner ?? throw new ArgumentNullException(nameof(owner));
        _link = link ?? throw new ArgumentNullException(nameof(link));
        _refuse = refuse ?? throw new ArgumentNullException(nameof(refuse));
    }

    public long Revision => _owner.Resolver.InventoryPolicyRevision;

    public IEnumerable<GameInventory> FindCandidates()
    {
        foreach (var grid in VisibleInventoryScanner.EnumerateVisible(_owner.Resolver.Registry))
            if (_owner.Resolver.TryCreateKey(grid, _owner.Kind, out _, out _)) yield return grid;
    }

    public GameInventory? CandidateAt(GameInventory? grid, GameItem? item) => grid;

    public void ShowCandidate(NativeHighlightView view, GameInventory candidate) =>
        view.ShowWhole(candidate, RenderHandler.BackgroundColor.Blue);

    public string? ShowHovered(NativeHighlightView view, GameInventory? grid, GameItem? item)
    {
        if (grid == null) return null;
        if (!_owner.Resolver.TryPlanLink(grid, item, _owner.Kind, out var plan, out var refusal))
        {
            view.ShowWhole(grid, RenderHandler.BackgroundColor.Red);
            return _owner.Text.Get(refusal ?? "bus_refuse_not_grid");
        }

        if (plan.Content == BusSlotContent.Items) view.ShowWhole(grid, RenderHandler.BackgroundColor.Green);
        else if (plan.Container is GameItemElement container) view.ShowTinted(container, FluidTint);
        else view.ShowTinted(grid, FluidTint);
        return _owner.Text.Get(plan.Content == BusSlotContent.Items ? "bus_link_items"
            : plan.Container != null ? "bus_link_container" : "bus_link_fluid_slot");
    }

    public void Drop(GameInventory? grid, GameItem? item)
    {
        if (grid == null) _refuse("bus_refuse_no_grid");
        else if (_owner.Resolver.TryPlanLink(grid, item, _owner.Kind, out var plan, out var refusal)) _link(plan);
        else _refuse(refusal ?? "bus_refuse_not_grid");
    }
}
