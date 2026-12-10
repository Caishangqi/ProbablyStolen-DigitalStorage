namespace ProbablyStolen.DigitalStorage.Platform.Storage;

internal enum TerminalLoadStage { Connect, Cells, Entries, Keys, Layout, Icons, Validate, Slots }

internal readonly struct TerminalLoadProgress
{
    internal TerminalLoadProgress(TerminalLoadStage stage, int completed = 0, int total = 0, bool yieldFrame = false)
    {
        Stage = stage;
        Completed = completed;
        Total = total;
        YieldFrame = yieldFrame;
    }

    internal TerminalLoadStage Stage { get; }
    internal int Completed { get; }
    internal int Total { get; }
    internal bool YieldFrame { get; }
}
