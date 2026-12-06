using System;
using System.Collections.Generic;
using System.Linq;

namespace ProbablyStolen.DigitalStorage.Platform.Storage;

internal interface ICellRecoveryStrategy
{
    void Run();
}

internal sealed class CellRecovery
{
    private readonly IReadOnlyList<ICellRecoveryStrategy> _strategies;

    internal CellRecovery(IEnumerable<ICellRecoveryStrategy> strategies)
    {
        _strategies = (strategies ?? throw new ArgumentNullException(nameof(strategies))).ToArray();
        if (_strategies.Count == 0) throw new ArgumentException("At least one recovery strategy is required.", nameof(strategies));
    }

    internal void Run()
    {
        if (SaveManager.IsDecoding) return;
        foreach (var strategy in _strategies) strategy.Run();
    }
}
