using System;

namespace ProbablyStolen.DigitalStorage.Client.Machines.Bus;

/// <summary>How a line is drawn, following the native tooltip colors.</summary>
public enum PanelTone
{
    /// <summary>Ordinary detail.</summary>
    Normal,
    /// <summary>The heading, such as the slot name.</summary>
    Title,
    /// <summary>A state, such as connected or the network state.</summary>
    Status,
    /// <summary>Something the player should notice.</summary>
    Warning,
    /// <summary>A section heading of lesser weight.</summary>
    Muted,
    /// <summary>A control hint.</summary>
    Hint,
    /// <summary>Something worth a second look that does not stop the action, such as diluting a bucket.</summary>
    Caution,
}

/// <summary>A localization key with its arguments; an argument that is itself a <see cref="PanelText"/> is localized too.</summary>
public readonly struct PanelText
{
    /// <summary>Creates an ordinary text.</summary>
    public PanelText(string key, params object[] args) : this(PanelTone.Normal, key, args)
    {
    }

    /// <summary>Creates a text drawn in a tone.</summary>
    public PanelText(PanelTone tone, string key, params object[] args) : this(tone, false, key, args)
    {
    }

    private PanelText(PanelTone tone, bool indented, string key, object[] args)
    {
        Tone = tone;
        Indented = indented;
        Key = key ?? throw new ArgumentNullException(nameof(key));
        Args = args ?? Array.Empty<object>();
    }

    /// <summary>Gets whether the line sits under the line before it.</summary>
    public bool Indented { get; }

    /// <summary>Returns the line indented under the one before it.</summary>
    public PanelText Indent() => new(Tone, true, Key, Args);

    /// <summary>Gets how the line is drawn.</summary>
    public PanelTone Tone { get; }

    /// <summary>Gets the localization key.</summary>
    public string Key { get; }

    /// <summary>Gets the format arguments.</summary>
    public object[] Args { get; }
}
