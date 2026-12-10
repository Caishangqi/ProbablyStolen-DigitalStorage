using System;
using System.Collections.Generic;

namespace ProbablyStolen.DigitalStorage.Client.Ui;

/// <summary>Owns staged resources and reversible publication steps for a page presenter.</summary>
public sealed class UiBuildTransaction : IUiPreparedPage
{
    private readonly Action<string> _diagnostic;
    private readonly Stack<Action> _owned = new();
    private readonly Stack<Action> _abandon = new();
    private readonly Stack<Action> _rollback = new();
    private readonly Queue<Action> _published = new();
    private Action? _commit;
    private Action? _complete;
    private bool _disposed;

    /// <summary>Starts a candidate transaction for one window and page generation.</summary>
    public UiBuildTransaction(UiBuildContext context, Action<string> diagnostic) => (Context, _diagnostic) = (context, diagnostic);
    /// <inheritdoc />
    public UiBuildContext Context { get; }
    /// <inheritdoc />
    public bool IsValid => !_disposed && _commit != null;

    /// <summary>Releases a resource when the candidate fails or its published page is replaced.</summary>
    public void Own(Action release) => _owned.Push(release);

    /// <summary>Releases a candidate resource unless it transfers to the presenter on success.</summary>
    public void Abandon(Action release) => _abandon.Push(release);

    /// <summary>Registers compensation before applying a fallible publication step.</summary>
    public void Apply(Action apply, Action rollback)
    {
        _rollback.Push(rollback);
        apply();
    }

    /// <summary>Transfers staged ownership after the coordinator publishes the new page.</summary>
    public void OnPublished(Action publish) => _published.Enqueue(publish);

    /// <summary>Sets the reversible publication and the ownership transfer callback.</summary>
    public void Ready(Action commit, Action? complete = null) => (_commit, _complete) = (commit, complete);
    /// <inheritdoc />
    public void Commit() => (_commit ?? throw new InvalidOperationException("The page is not ready."))();
    /// <inheritdoc />
    public void Rollback() => Drain(_rollback, "rollback");

    /// <inheritdoc />
    public void Complete()
    {
        _rollback.Clear();
        _abandon.Clear();
        var complete = _complete;
        _complete = null;
        _commit = null;
        if (complete != null) Run(complete, "complete");
        while (_published.Count != 0) Run(_published.Dequeue(), "publish");
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _commit = _complete = null;
        _published.Clear();
        Drain(_owned, "dispose");
        Drain(_abandon, "abandon");
    }

    private void Drain(Stack<Action> actions, string stage)
    {
        while (actions.Count != 0) Run(actions.Pop(), stage);
    }

    private void Run(Action action, string stage)
    {
        try { action(); }
        catch (Exception error) { _diagnostic($"ui_page {stage}=failed error={error.GetType().Name}"); }
    }
}
