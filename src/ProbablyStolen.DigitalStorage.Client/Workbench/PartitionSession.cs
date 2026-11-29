using System;

namespace ProbablyStolen.DigitalStorage.Client.Workbench;

/// <summary>
/// Binds an editing session to one cell. When the cell leaves the workbench or is replaced, the session ends and every
/// later callback is dropped, so an old window can never write to another cell.
/// </summary>
public sealed class PartitionSession
{
    private readonly object _target;

    /// <summary>Starts a session for a target cell.</summary>
    public PartitionSession(object target)
    {
        _target = target ?? throw new ArgumentNullException(nameof(target));
        IsActive = true;
    }

    /// <summary>Gets whether the session still edits its cell.</summary>
    public bool IsActive { get; private set; }

    /// <summary>Ends the session; it never becomes active again.</summary>
    public void End() => IsActive = false;

    /// <summary>Gets whether a callback for this target may still act.</summary>
    public bool Accepts(object? target) => IsActive && ReferenceEquals(target, _target);
}
