using System;

namespace ProbablyStolen.DigitalStorage.Client.Ui;

/// <summary>A fully constructed but not yet visible page candidate.</summary>
public interface IUiPreparedPage : IDisposable
{
    /// <summary>The window session and generation used to construct this page.</summary>
    UiBuildContext Context { get; }
    /// <summary>Whether all required page controls and bindings are ready.</summary>
    bool IsValid { get; }
    /// <summary>Publishes the page and its dock together. If it throws, it restores the previously visible surface.</summary>
    void Commit();
    /// <summary>Rolls back a partially published commit. Must be idempotent and must not throw.</summary>
    void Rollback();
    /// <summary>Finishes ownership transfer after the new navigation state is published. Must not throw.</summary>
    void Complete();
}

/// <summary>Coordinates atomic replacement of a window's active page.</summary>
public sealed class UiFrameCommitCoordinator
{
    private readonly Func<UiBuildContext> _currentContext;
    private IUiPreparedPage? _active;

    /// <summary>Creates a coordinator using the current identity of its window.</summary>
    public UiFrameCommitCoordinator(Func<UiBuildContext> currentContext)
    {
        _currentContext = currentContext ?? throw new ArgumentNullException(nameof(currentContext));
    }

    /// <summary>The currently published page.</summary>
    public IUiPreparedPage? Active => _active;

    /// <summary>Rejects stale or invalid candidates without changing the active page.</summary>
    public bool TryCommit(IUiPreparedPage candidate, Action? publish = null)
    {
        if (candidate is null) throw new ArgumentNullException(nameof(candidate));
        if (!candidate.IsValid || !candidate.Context.Equals(_currentContext()))
        {
            candidate.Dispose();
            return false;
        }

        var previous = _active;
        try
        {
            candidate.Commit();
            if (!candidate.Context.Equals(_currentContext()))
            {
                candidate.Rollback();
                candidate.Dispose();
                return false;
            }
            _active = candidate;
        }
        catch
        {
            candidate.Rollback();
            candidate.Dispose();
            throw;
        }

        publish?.Invoke();
        previous?.Dispose();
        if (!ReferenceEquals(_active, candidate)) return false;
        candidate.Complete();
        return ReferenceEquals(_active, candidate);
    }

    /// <summary>Releases the currently published page.</summary>
    public void Close()
    {
        var active = _active;
        _active = null;
        active?.Dispose();
    }
}
