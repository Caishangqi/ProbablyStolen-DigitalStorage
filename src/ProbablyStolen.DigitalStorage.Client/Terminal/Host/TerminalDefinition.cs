using System;

namespace ProbablyStolen.DigitalStorage.Client.Terminal.Host;

/// <summary>
/// A terminal view one terminal item can switch to.
/// </summary>
public sealed class TerminalDefinition
{
    /// <summary>Creates a definition.</summary>
    /// <param name="terminalName">The unique name, stored as the current terminal.</param>
    /// <param name="order">The sort order; ties sort by name.</param>
    /// <param name="translationKey">The key of the display name.</param>
    /// <param name="isAvailable">Whether the view can be used in a context, for example with its module installed.</param>
    /// <param name="createView">Creates the platform view for a platform window. Client code does not know either type.</param>
    public TerminalDefinition(string terminalName, int order, string translationKey,
        Func<TerminalContext, bool> isAvailable, Func<object, object> createView)
        : this(terminalName, order, translationKey, "button_placeholder", isAvailable, createView, null)
    {
    }

    /// <summary>Creates a definition with an icon resource key.</summary>
    /// <param name="terminalName">The unique name, stored as the current terminal.</param>
    /// <param name="order">The sort order; ties sort by name.</param>
    /// <param name="translationKey">The key of the display name.</param>
    /// <param name="iconKey">The icon resource key, shown on the current terminal button.</param>
    /// <param name="isAvailable">Whether the view can be used in a context, for example with its module installed.</param>
    /// <param name="createView">Creates the platform view for a platform window.</param>
    /// <param name="baseTerminal">
    /// The view whose buttons, extensions and dock titles this view also shows, or null for a root view.
    /// </param>
    public TerminalDefinition(string terminalName, int order, string translationKey, string iconKey,
        Func<TerminalContext, bool> isAvailable, Func<object, object> createView, string? baseTerminal = null)
    {
        if (baseTerminal != null && string.IsNullOrWhiteSpace(baseTerminal))
            throw new ArgumentException("A base terminal name must not be blank.", nameof(baseTerminal));
        IconKey = string.IsNullOrWhiteSpace(iconKey)
            ? throw new ArgumentException("An icon key is required.", nameof(iconKey)) : iconKey;
        TerminalName = string.IsNullOrEmpty(terminalName)
            ? throw new ArgumentException("A terminal name is required.", nameof(terminalName))
            : terminalName;
        Order = order;
        TranslationKey = string.IsNullOrEmpty(translationKey)
            ? throw new ArgumentException("A translation key is required.", nameof(translationKey))
            : translationKey;
        IsAvailable = isAvailable ?? throw new ArgumentNullException(nameof(isAvailable));
        CreateView = createView ?? throw new ArgumentNullException(nameof(createView));
        BaseTerminal = baseTerminal;
    }

    /// <summary>Gets the view this one extends, or null for a root view.</summary>
    public string? BaseTerminal { get; }

    /// <summary>Gets the unique name.</summary>
    public string TerminalName { get; }

    /// <summary>Gets the sort order.</summary>
    public int Order { get; }

    /// <summary>Gets the key of the display name.</summary>
    public string TranslationKey { get; }

    /// <summary>Gets the icon resource key.</summary>
    public string IconKey { get; }

    /// <summary>Gets whether the view can be used in a context.</summary>
    public Func<TerminalContext, bool> IsAvailable { get; }

    /// <summary>Gets the platform view factory; its argument is <see cref="TerminalContext.Window"/>.</summary>
    public Func<object, object> CreateView { get; }
}
