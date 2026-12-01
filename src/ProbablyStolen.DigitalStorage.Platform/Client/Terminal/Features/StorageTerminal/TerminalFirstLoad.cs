using System;
using System.Collections.Generic;
using ProbablyStolen.DigitalStorage.Platform.Storage;

namespace ProbablyStolen.DigitalStorage.Platform.Client.Terminal.Features.StorageTerminal;

internal enum TerminalLoadState { Pending, Complete, Obsolete, Cancelled, Failed }

internal enum TerminalLayoutOutcome
{
    SyncOnly, RejectedOrBusy, Pending, Succeeded, TimeoutFallback, CancelledFallback, FailedFallback, Obsolete, Cancelled, Failed
}

internal sealed class TerminalFirstLoad : IDisposable
{
    internal const int MaximumAttempts = 3;

    internal readonly struct Attempt
    {
        internal static Attempt First => new(1, true);

        internal Attempt(int number, bool allowsBackgroundLayout)
        {
            Number = number;
            AllowsBackgroundLayout = allowsBackgroundLayout;
        }

        internal int Number { get; }
        internal bool AllowsBackgroundLayout { get; }
    }

    private readonly IEnumerator<TerminalLoadProgress> _steps;
    private readonly Func<bool> _commit;
    private readonly Func<long> _clock;
    private readonly long _budget;
    private readonly Attempt _attempt;
    private readonly long[] _stageTicks = new long[Enum.GetValues(typeof(TerminalLoadStage)).Length];
    private long _layoutSubmittedAt;
    private bool _waitedForLayout;
    private bool _disposed;
    private bool _advancing;

    internal TerminalFirstLoad(IEnumerable<TerminalLoadProgress> steps, Func<bool> commit, Func<long> clock, long budget,
        Attempt? attempt = null)
    {
        _steps = steps.GetEnumerator();
        _commit = commit;
        _clock = clock;
        _budget = budget;
        _attempt = attempt ?? Attempt.First;
    }

    // Only a rejected commit after yielding for layout gets a fresh read at the same stock attempt number.
    internal Attempt NextAttempt => new(_attempt.Number + (State == TerminalLoadState.Obsolete && _waitedForLayout ? 0 : 1), false);
    internal TerminalLoadProgress Progress { get; private set; }
    internal TerminalLoadState State { get; private set; }
    internal Exception? Error { get; private set; }
    internal long LongestSlice { get; private set; }
    internal TerminalLayoutOutcome LayoutOutcome { get; private set; }
    internal long LayoutElapsedTicks { get; private set; }
    internal long LayoutWorkerTicks { get; private set; }
    internal long TicksFor(TerminalLoadStage stage) => _stageTicks[(int)stage];

    internal void RejectLayoutSubmission() => LayoutOutcome = TerminalLayoutOutcome.RejectedOrBusy;

    internal void BeginLayoutSubmission(long submittedAt)
    {
        _layoutSubmittedAt = submittedAt;
        LayoutOutcome = TerminalLayoutOutcome.Pending;
    }

    internal void FinishLayout(TerminalLayoutOutcome outcome, long finishedAt, long workerTicks = 0)
    {
        LayoutOutcome = outcome;
        LayoutElapsedTicks = finishedAt - _layoutSubmittedAt;
        LayoutWorkerTicks = workerTicks;
    }

    internal void Advance(Func<bool> isCurrent)
    {
        if (State != TerminalLoadState.Pending) return;
        var start = _clock();
        _advancing = true;
        try
        {
            do
            {
                if (!isCurrent() || State != TerminalLoadState.Pending)
                {
                    Dispose();
                    break;
                }
                var stepStart = _clock();
                if (_steps.MoveNext())
                {
                    Progress = _steps.Current;
                    _stageTicks[(int)Progress.Stage] += _clock() - stepStart;
                    if (Progress.YieldFrame)
                    {
                        _waitedForLayout |= Progress.Stage == TerminalLoadStage.Layout && LayoutOutcome == TerminalLayoutOutcome.Pending;
                        break;
                    }
                    continue;
                }
                if (!isCurrent() || State != TerminalLoadState.Pending) Dispose();
                else
                {
                    var committed = _commit();
                    if (State == TerminalLoadState.Pending)
                        State = committed ? TerminalLoadState.Complete :
                            _waitedForLayout || _attempt.Number < MaximumAttempts ? TerminalLoadState.Obsolete : TerminalLoadState.Failed;
                }
                _stageTicks[(int)TerminalLoadStage.Validate] += _clock() - stepStart;
                break;
            } while (_clock() - start < _budget);
        }
        catch (Exception error) when (error is not OutOfMemoryException && error is not StackOverflowException &&
                                      error is not AccessViolationException)
        {
            Error = error;
            if (State == TerminalLoadState.Pending) State = TerminalLoadState.Failed;
        }
        finally
        {
            _advancing = false;
            LongestSlice = Math.Max(LongestSlice, _clock() - start);
            if (State != TerminalLoadState.Pending) Dispose();
        }
    }

    public void Dispose()
    {
        if (State == TerminalLoadState.Pending) State = TerminalLoadState.Cancelled;
        if (_disposed || _advancing) return;
        _disposed = true;
        if (LayoutOutcome == TerminalLayoutOutcome.Pending)
            FinishLayout(State switch
            {
                TerminalLoadState.Cancelled => TerminalLayoutOutcome.Cancelled,
                TerminalLoadState.Failed => TerminalLayoutOutcome.Failed,
                _ => TerminalLayoutOutcome.Obsolete
            }, _clock());
        _steps.Dispose();
    }
}
