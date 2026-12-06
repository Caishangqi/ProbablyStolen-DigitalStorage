using System;
using System.Collections.Generic;
using System.Linq;
using ProbablyStolen.DigitalStorage.Common.Domain.Network.Energy;
using ProbablyStolen.DigitalStorage.Common.Ports;
using ProbablyStolen.DigitalStorage.Platform.Events;
using ProbablyStolen.DigitalStorage.Platform.Network;

namespace ProbablyStolen.DigitalStorage.Platform.Energy;

/// <summary>Refills the cache for controllers whose energy or placement changed.</summary>
internal sealed class ControllerCacheRefill
{
    private readonly Action<Action> _schedule;
    private readonly Func<long> _capacity;
    private readonly Func<GameItem, EnergyService?> _energy;
    private readonly Action<GameItem, long, bool> _recordRefill;
    private readonly NativeNetworkEvents _events;
    private readonly Action<string> _failed;
    private readonly Dictionary<GameItem, Request> _pending = new();
    private readonly Dictionary<GameItem, bool> _quarantined = new();
    private GameItem? _writing;
    private bool _closed;

    internal ControllerCacheRefill(Action<Action> schedule, Func<long> capacity, Func<GameItem, EnergyService?> energy,
        Action<GameItem, long, bool> recordRefill, NativeNetworkEvents events, Action<string> failed)
    {
        (_schedule, _capacity, _energy, _recordRefill, _events, _failed) =
            (schedule, capacity, energy, recordRefill, events, failed);
    }

    internal bool IsBalanceBlocked(GameItem controller) => ReferenceEquals(_writing, controller) ||
        _quarantined.TryGetValue(controller, out var unreadable) && unreadable;

    internal void Queue(GameItem controller)
    {
        if (_closed || IsBalanceBlocked(controller) || SaveManager.IsDecoding ||
            !PlayerStore.HasInstance || EmporiumEntry.Instance is not { } entry ||
            NativeControllerSlot.RefillSource(controller) is not { } source ||
            NativeControllerSlot.IsConverter(source) && _quarantined.ContainsKey(controller) ||
            controller.parentInventory is not GameGridInventory placement || !CanRefillHere(controller, placement, entry)) return;
        if (!_pending.TryGetValue(controller, out var request) || !ReferenceEquals(request.Source, source) ||
            !ReferenceEquals(request.Placement, placement) || !ReferenceEquals(request.Store, PlayerStore.Instance) ||
            !ReferenceEquals(request.Entry, entry))
            _pending[controller] = request = new Request(source, placement, PlayerStore.Instance!, entry);
        Schedule(controller, request);
    }

    internal void Cancel(GameItem controller) => _pending.Remove(controller);

    internal void Resume()
    {
        foreach (var pair in _pending.ToArray()) Schedule(pair.Key, pair.Value);
    }

    internal void Reset()
    {
        _pending.Clear();
        _quarantined.Clear();
    }

    internal void Close()
    {
        _closed = true;
        Reset();
    }

    private void Schedule(GameItem controller, Request request)
    {
        if (request.Scheduled) return;
        request.Scheduled = true;
        try { _schedule(() => Run(controller, request)); }
        catch (Exception error)
        {
            Cancel(controller);
            _failed($"Could not schedule a controller refill ({error.GetType().Name}).");
        }
    }

    private void Run(GameItem controller, Request request)
    {
        if (!_pending.TryGetValue(controller, out var current) || !ReferenceEquals(current, request)) return;
        try
        {
            if (!Matches(controller, request)) return;
            var converter = NativeControllerSlot.IsConverter(request.Source);
            if (converter && NativeConverterPurchase.IsPaused)
            {
                request.Scheduled = false;
                return;
            }
            if (_energy(controller) is not { IsControllerOnline: true, IsAvailable: true } energy) return;
            if (!converter)
            {
                RefillFromSlot(controller, request, energy);
                return;
            }

            var port = new NativeEnergyBalance(controller);
            var balance = new EnergyBalance(port, Math.Clamp(_capacity(), 0, int.MaxValue));
            if (balance.Room == 0) return;
            var wasPowered = energy.IsNetworkPowered();
            var (outcome, cacheKnown) = Fill(controller, request, port, balance);
            if (outcome == ConverterPurchase.Delivered)
            {
                Cancel(controller);
                var powered = _energy(controller)?.IsNetworkPowered() == true;
                _recordRefill(controller, balance.Room, powered);
                _events.PostEnergyChanged(wasPowered, powered, increased: true);
            }
            if (outcome == ConverterPurchase.Uncertain)
            {
                _quarantined[controller] = !cacheKnown;
                _failed("Controller refill could not confirm its cash, reactor or cache balance. Automatic purchases are paused for this controller.");
            }
        }
        catch (Exception error)
        {
            _failed($"Controller refill failed ({error.GetType().Name}).");
        }
        finally
        {
            if (request.Scheduled && _pending.TryGetValue(controller, out current) && ReferenceEquals(current, request))
                Cancel(controller);
        }
    }

    private void RefillFromSlot(GameItem controller, Request request, EnergyService energy)
    {
        var wasPowered = energy.IsNetworkPowered();
        if (!Matches(controller, request)) return;
        var source = NativeControllerSlot.FunnelSource(controller);
        var moved = energy.Refill();
        var injected = source == null ? 0 : energy.Funnel(source);
        if (moved == 0 && injected == 0) return;
        if (Matches(controller, request)) Cancel(controller);
        var powered = energy.IsNetworkPowered();
        _recordRefill(controller, injected, powered);
        _events.PostEnergyChanged(wasPowered, powered, increased: injected > 0);
    }

    private (ConverterPurchase Outcome, bool CacheKnown) Fill(GameItem controller, Request request,
        IEnergyBalancePort port, EnergyBalance balance)
    {
        var before = balance.Amount;
        var full = before + balance.Room;
        _writing = controller;
        try
        {
            var purchase = ConverterPurchase.Refused;
            try
            {
                // Reserve the cache before any debit. Normal grid reads and writes cannot use the reservation.
                if (port.TryWrite(before, full))
                {
                    purchase = NativeConverterPurchase.Buy(request.Source, request.Store, (int)balance.Room);
                    if (purchase == ConverterPurchase.Delivered && Matches(controller, request) &&
                        _energy(controller)?.IsControllerOnline == true && port.TryRead(out var current) && current == full)
                        return (purchase, true);
                }
            }
            catch (Exception)
            {
                purchase = ConverterPurchase.Uncertain;
            }

            var restored = Restore(port, before, full);
            return (restored && purchase == ConverterPurchase.Refused ? purchase : ConverterPurchase.Uncertain, restored);
        }
        finally
        {
            _writing = null;
        }
    }

    private static bool Restore(IEnergyBalancePort port, long before, long full)
    {
        try { return port.TryRead(out var current) && (current == before || current == full && port.TryWrite(full, before)); }
        catch (Exception) { return false; }
    }

    private bool Matches(GameItem controller, Request request) =>
        _pending.TryGetValue(controller, out var current) && ReferenceEquals(current, request) &&
        !SaveManager.IsDecoding && ReferenceEquals(PlayerStore.Instance, request.Store) &&
        ReferenceEquals(EmporiumEntry.Instance, request.Entry) &&
        CanRefillHere(controller, request.Placement, request.Entry) &&
        ReferenceEquals(NativeControllerSlot.RefillSource(controller), request.Source);

    private static bool CanRefillHere(GameItem controller, GameGridInventory placement, EmporiumEntry entry) =>
        ReferenceEquals(controller.parentInventory, placement) && NativeNetworkScanner.IsLiveMachine(controller) &&
        NativeNetworkScanner.IsFloorInventory(placement) && NativeNetworkScanner.IsStoreGrid(placement, entry);

    private sealed class Request
    {
        internal Request(GameItem source, GameGridInventory placement, PlayerStore store, EmporiumEntry entry) =>
            (Source, Placement, Store, Entry) = (source, placement, store, entry);

        internal GameItem Source { get; }
        internal GameGridInventory Placement { get; }
        internal PlayerStore Store { get; }
        internal EmporiumEntry Entry { get; }
        internal bool Scheduled { get; set; }
    }
}
