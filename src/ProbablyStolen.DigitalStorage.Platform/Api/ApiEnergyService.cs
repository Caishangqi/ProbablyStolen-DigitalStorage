using System;
using ProbablyStolen.DigitalStorage.Api.Config;
using ProbablyStolen.DigitalStorage.Api.Networking.Energy;
using ProbablyStolen.DigitalStorage.Common.Domain.Network.Energy;

namespace ProbablyStolen.DigitalStorage.Platform.Api;

/// <summary>
/// The energy of a network as other mods see it. Balances are game state, so moves are refused off the game thread
/// and while a save loads; a move that changes the stored total is reported like the mod's own moves, so terminals,
/// buses and I/O ports follow it.
/// </summary>
internal sealed class ApiEnergyService : IEnergyService
{
    private readonly EnergyService _energy;
    private readonly ApiThread _thread;
    private readonly Func<bool> _isLive;
    private readonly Action<bool, bool, bool> _changed;

    /// <param name="energy">The network's energy.</param>
    /// <param name="thread">The game thread.</param>
    /// <param name="isLive">Checks that the captured component can still be used.</param>
    /// <param name="changed">Reports the powered state before and after a commit and whether stored energy increased.</param>
    internal ApiEnergyService(EnergyService energy, ApiThread thread, Func<bool> isLive, Action<bool, bool, bool> changed)
    {
        _energy = energy ?? throw new ArgumentNullException(nameof(energy));
        _thread = thread ?? throw new ArgumentNullException(nameof(thread));
        _isLive = isLive ?? throw new ArgumentNullException(nameof(isLive));
        _changed = changed ?? throw new ArgumentNullException(nameof(changed));
    }

    private bool CanMove => _thread.IsMain && !SaveManager.IsDecoding && _isLive();

    /// <inheritdoc />
    public double GetIdlePowerUsage() => CanMove ? _energy.GetIdlePowerUsage() : 0;

    /// <inheritdoc />
    public double GetChannelPowerUsage() => CanMove ? _energy.GetChannelPowerUsage() : 0;

    /// <inheritdoc />
    public double GetAvgPowerUsage() => CanMove ? _energy.GetAvgPowerUsage() : 0;

    /// <inheritdoc />
    public double GetAvgPowerInjection() => CanMove ? _energy.GetAvgPowerInjection() : 0;

    /// <inheritdoc />
    public bool IsNetworkPowered() => CanMove && _energy.IsNetworkPowered();

    /// <inheritdoc />
    public double GetStoredPower() => CanMove ? _energy.GetStoredPower() : 0;

    /// <inheritdoc />
    public double GetMaxStoredPower() => CanMove ? _energy.GetMaxStoredPower() : 0;

    /// <inheritdoc />
    public double GetEnergyDemand(double maxRequired) => CanMove ? _energy.GetEnergyDemand(maxRequired) : 0;

    /// <inheritdoc />
    public double ExtractPower(double amount, Actionable mode, PowerMultiplier multiplier)
    {
        if (multiplier == null) throw new ArgumentNullException(nameof(multiplier));
        return CanMove ? Move(() => _energy.ExtractPower(amount, mode, multiplier), mode) : 0;
    }

    /// <inheritdoc />
    public double InjectPower(double amount, Actionable mode) =>
        CanMove ? Move(() => _energy.InjectPower(amount, mode), mode) : amount;

    private double Move(Func<double> move, Actionable mode)
    {
        if (mode != Actionable.Modulate) return move();
        var wasPowered = _energy.IsNetworkPowered();
        var before = _energy.GetStoredPower();
        var result = move();
        var after = _energy.GetStoredPower();
        if (after != before) _changed(wasPowered, _energy.IsNetworkPowered(), after > before);
        return result;
    }
}
