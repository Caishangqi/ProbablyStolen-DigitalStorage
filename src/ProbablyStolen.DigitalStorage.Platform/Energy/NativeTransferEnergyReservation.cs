using System;
using ProbablyStolen.DigitalStorage.Common.Ports;

namespace ProbablyStolen.DigitalStorage.Platform.Energy;

internal sealed class NativeTransferEnergyReservation : ITransferEnergyReservation
{
    private readonly Func<bool> _refund;
    private readonly Action? _committed;
    private bool _settled;

    internal NativeTransferEnergyReservation(Func<bool> refund, Action? committed)
    {
        _refund = refund ?? throw new ArgumentNullException(nameof(refund));
        _committed = committed;
    }

    public void Commit()
    {
        if (_settled) return;
        _settled = true;
        _committed?.Invoke();
    }

    public bool Cancel()
    {
        if (_settled) return false;
        // A failed refund may have reached the native balance. Never call it again.
        _settled = true;
        return _refund();
    }
}
