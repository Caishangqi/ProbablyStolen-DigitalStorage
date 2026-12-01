using System;
using ProbablyStolen.DigitalStorage.Common.Domain.Machines.Bus;

namespace ProbablyStolen.DigitalStorage.Platform.Logistics;

/// <summary>
/// Marks bus moves while they run. A target change a bus move causes is not a reason for any bus to run on that
/// target: an item an export bus just placed does not wake an import bus there, and a stack it just topped up does not
/// wake the export bus itself. Nothing else changes items while a move runs, so every target callback seen then comes
/// from the move. Changes of the network's contents are not muted: an import bus collecting a product that an export
/// bus then sends on to the next machine is a legitimate chain.
/// </summary>
internal sealed class BusTransferScope
{
    private int _import;
    private int _export;

    /// <summary>Marks the moves of <paramref name="kind"/> as running until the returned scope is disposed.</summary>
    internal IDisposable Enter(IOBusKind kind)
    {
        Adjust(kind, 1);
        return new Exit(this, kind);
    }

    /// <summary>Gets whether a move of <paramref name="kind"/> is running.</summary>
    internal bool IsActive(IOBusKind kind) => (kind == IOBusKind.Import ? _import : _export) > 0;

    /// <summary>Gets whether any bus move is running.</summary>
    internal bool Running => _import > 0 || _export > 0;

    private void Adjust(IOBusKind kind, int delta)
    {
        if (kind == IOBusKind.Import) _import += delta;
        else if (kind == IOBusKind.Export) _export += delta;
        else throw new ArgumentOutOfRangeException(nameof(kind));
    }

    private sealed class Exit : IDisposable
    {
        private BusTransferScope? _scope;
        private readonly IOBusKind _kind;

        internal Exit(BusTransferScope scope, IOBusKind kind) => (_scope, _kind) = (scope, kind);

        public void Dispose()
        {
            _scope?.Adjust(_kind, -1);
            _scope = null;
        }
    }
}
