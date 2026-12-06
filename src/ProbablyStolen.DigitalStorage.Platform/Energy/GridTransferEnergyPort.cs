using System;
using System.Diagnostics.CodeAnalysis;
using ProbablyStolen.DigitalStorage.Api.Config;
using ProbablyStolen.DigitalStorage.Api.Networking.Energy;
using ProbablyStolen.DigitalStorage.Common.Domain.Machines;
using ProbablyStolen.DigitalStorage.Common.Domain.Network.Energy;
using ProbablyStolen.DigitalStorage.Common.Ports;

namespace ProbablyStolen.DigitalStorage.Platform.Energy;

/// <summary>
/// Charges IO Port operation fees to the network's stored energy. A fee is only taken when the balance left still
/// covers a night of standby draw; the slot item never pays fees. Every call reads the balances again, so a session
/// that spans frames never works from a stale reading.
/// </summary>
internal sealed class GridTransferEnergyPort : ITransferEnergyPort
{
    private readonly Func<(EnergyService Service, Action? Commit)?> _energy;
    private readonly Action _changed;

    /// <param name="energy">Reads the network's energy and captures the notification for its controller.</param>
    /// <param name="changed">Told after a fee is taken or returned.</param>
    internal GridTransferEnergyPort(Func<(EnergyService Service, Action? Commit)?> energy, Action changed)
    {
        _energy = energy ?? throw new ArgumentNullException(nameof(energy));
        _changed = changed ?? throw new ArgumentNullException(nameof(changed));
    }

    internal IoPortRuntimeStatus? GetFeeSourceBlock(int amount) => Block(_energy()?.Service, amount);

    public bool TryReserve(int amount, [NotNullWhen(true)] out ITransferEnergyReservation? reservation)
    {
        if (amount <= 0) throw new ArgumentOutOfRangeException(nameof(amount));
        reservation = null;
        if (_energy() is not { } energy || Block(energy.Service, amount) != null) return false;
        var taken = energy.Service.ExtractPower(amount, Actionable.Modulate, PowerMultiplier.One);
        if (taken != amount)
        {
            if (taken > 0 && !Refund((long)taken))
                throw new InvalidOperationException("A partial operation fee could not be returned.");
            return false;
        }

        _changed();
        reservation = new NativeTransferEnergyReservation(() => Refund(amount), energy.Commit);
        return true;
    }

    // A partial refund still changed the balance, so it is reported, but the refund as a whole failed.
    private bool Refund(long amount)
    {
        if (_energy()?.Service is not { } service) return false;
        var left = service.InjectPower(amount, Actionable.Modulate);
        if (left < amount) _changed();
        return left == 0;
    }

    private static IoPortRuntimeStatus? Block(EnergyService? service, int amount)
    {
        if (amount < 0) throw new ArgumentOutOfRangeException(nameof(amount));
        if (service == null || !service.IsNetworkPowered()) return IoPortRuntimeStatus.Unpowered;
        if (amount == 0) return null;
        return service.GetStoredPower() - amount >= service.GetIdlePowerUsage() ? null : IoPortRuntimeStatus.Unpowered;
    }
}
