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
    internal const double MinimumBudgetMilliseconds = 2;
    internal const double MaximumBudgetMilliseconds = 12;
    internal const double BudgetShareOfFrame = 0.25;

    /// <summary>
    /// Gets the work time for one frame: a quarter of the last frame, from 2 ms to 12 ms. A fixed 2 ms slice turns a
    /// few hundred milliseconds of work into many seconds at a low frame rate; a share of the frame keeps the stretch
    /// of each frame in proportion to what the player already sees, while the overlay covers the window.
    /// </summary>
    internal static long BudgetFor(double lastFrameSeconds, long frequency)
    {
        var milliseconds = Math.Max(MinimumBudgetMilliseconds,
            Math.Min(MaximumBudgetMilliseconds, lastFrameSeconds * 1000d * BudgetShareOfFrame));
        return (long)(milliseconds * frequency / 1000d);
    }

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
    private readonly Func<long> _budget;
    private readonly Attempt _attempt;
    private readonly long[] _stageTicks = new long[Enum.GetValues(typeof(TerminalLoadStage)).Length];
    private long _layoutSubmittedAt;
    private long _firstSliceAt;
    private bool _waitedForLayout;
    private bool _disposed;
    private bool _advancing;

    internal TerminalFirstLoad(IEnumerable<TerminalLoadProgress> steps, Func<bool> commit, Func<long> clock, Func<long> budget,
        Attempt? attempt = null)
    {
        _steps = steps.GetEnumerator();
        _commit = commit;
        _clock = clock;
        _budget = budget;
        _attempt = attempt ?? Attempt.First;
    }

    // Only a rejected commit after waiting for background layout work gets a fresh read at the same stock attempt number.
    internal Attempt NextAttempt => new(_attempt.Number + (State == TerminalLoadState.Obsolete && _waitedForLayout ? 0 : 1), false);
    internal TerminalLoadProgress Progress { get; private set; }
    internal TerminalLoadState State { get; private set; }
    internal Exception? Error { get; private set; }
    internal long LongestSlice { get; private set; }
    internal long LongestBudget { get; private set; }
    internal int Slices { get; private set; }
    /// <summary>Time spent inside slices, including the checks between steps that no stage counts.</summary>
    internal long BusyTicks { get; private set; }
    /// <summary>Time from the first slice to the end of the last one, frames between included.</summary>
    internal long ElapsedTicks { get; private set; }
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
        var budget = _budget();
        LongestBudget = Math.Max(LongestBudget, budget);
        if (Slices++ == 0) _firstSliceAt = start;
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
                        // Every frame yielded while grouping waits for background work.
                        _waitedForLayout |= Progress.Stage is TerminalLoadStage.Keys or TerminalLoadStage.Layout;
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
            } while (_clock() - start < budget);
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
            var end = _clock();
            LongestSlice = Math.Max(LongestSlice, end - start);
            BusyTicks += end - start;
            ElapsedTicks = end - _firstSliceAt;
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
