using System.Diagnostics;

namespace ProbablyStolen.DigitalStorage.Platform.Logistics;

/// <summary>Times each step of the moves in one export run.</summary>
internal sealed class ExportMoveProfile
{
    private long _last;

    internal long ExpelTicks { get; private set; }
    internal long SearchTicks { get; private set; }
    internal long AcceptTicks { get; private set; }
    internal long ReturnTicks { get; private set; }

    /// <summary>Gets how many items stayed in their cell because the target had already refused them.</summary>
    internal int Skipped { get; private set; }

    internal void Start() => _last = Stopwatch.GetTimestamp();
    internal void Expelled() => ExpelTicks += Lap();
    internal void Searched() => SearchTicks += Lap();
    internal void Accepted() => AcceptTicks += Lap();
    internal void Returned() => ReturnTicks += Lap();
    internal void Skip() => Skipped++;

    private long Lap()
    {
        var now = Stopwatch.GetTimestamp();
        var elapsed = now - _last;
        _last = now;
        return elapsed;
    }
}
