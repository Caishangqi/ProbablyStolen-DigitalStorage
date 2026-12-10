using System;

namespace ProbablyStolen.DigitalStorage.Client.Ui;

/// <summary>Identifies the window session and generation for which a page was prepared.</summary>
public readonly struct UiBuildContext : IEquatable<UiBuildContext>
{
    /// <summary>Creates the identity of a page build attempt.</summary>
    public UiBuildContext(Guid windowId, long session, long generation)
    {
        if (windowId == Guid.Empty) throw new ArgumentException("A window identifier is required.", nameof(windowId));
        if (session < 0) throw new ArgumentOutOfRangeException(nameof(session));
        if (generation < 0) throw new ArgumentOutOfRangeException(nameof(generation));
        WindowId = windowId;
        Session = session;
        Generation = generation;
    }

    /// <summary>The window that owns the candidate.</summary>
    public Guid WindowId { get; }
    /// <summary>The window session that owns the candidate.</summary>
    public long Session { get; }
    /// <summary>The latest page generation allowed to commit.</summary>
    public long Generation { get; }

    /// <summary>Compares all candidate validity coordinates.</summary>
    public bool Equals(UiBuildContext other) => WindowId == other.WindowId && Session == other.Session && Generation == other.Generation;
    /// <summary>Compares this context with another value.</summary>
    public override bool Equals(object? obj) => obj is UiBuildContext other && Equals(other);
    /// <summary>Returns a hash of the candidate validity coordinates.</summary>
    public override int GetHashCode() => HashCode.Combine(WindowId, Session, Generation);
}
