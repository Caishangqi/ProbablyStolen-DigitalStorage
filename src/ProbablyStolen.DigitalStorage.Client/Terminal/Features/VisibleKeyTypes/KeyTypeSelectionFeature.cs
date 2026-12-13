using System;
using ProbablyStolen.DigitalStorage.Client.Terminal.Features.StorageTerminal;
using ProbablyStolen.DigitalStorage.Client.Terminal.Host;

namespace ProbablyStolen.DigitalStorage.Client.Terminal.Features.VisibleKeyTypes;

/// <summary>
/// The visible types page of the storage terminal: a left rail button opens it or, with Shift, steps to the next
/// choice, and the dock's back button returns.
/// </summary>
public static class KeyTypeSelectionFeature
{
    /// <summary>The page identifier.</summary>
    public const string ScreenId = "key_types.selection";

    /// <summary>The back button identifier of the page.</summary>
    public const string BackActionId = ScreenId + ScreenBackButton.IdSuffix;

    /// <summary>The page heading.</summary>
    public const string TitleKey = "terminal_key_types_title";

    /// <summary>Registers the rail button and the page's back button.</summary>
    /// <param name="registry">The registry; its left dock must be registered by freeze.</param>
    /// <param name="order">The rail position.</param>
    /// <param name="createScreen">Creates the page for the context's window.</param>
    public static void Register(TerminalRegistry registry, int order, Func<object, ITerminalScreen> createScreen)
    {
        if (registry == null) throw new ArgumentNullException(nameof(registry));
        if (createScreen == null) throw new ArgumentNullException(nameof(createScreen));
        registry.AddAction(KeyTypeSelectionButton.Create(order, createScreen));
        ScreenBackButton.Register(registry, ScreenId, StorageTerminalFeature.RightDockTitleKey);
    }
}
