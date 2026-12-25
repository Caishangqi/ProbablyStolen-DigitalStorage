using System;
using ProbablyStolen.DigitalStorage.Client.Terminal.Host;
using ProbablyStolen.DigitalStorage.Platform.Client.Terminal.Widgets;
using UnityEngine;
using UnityEngine.UI;

namespace ProbablyStolen.DigitalStorage.Platform.Client.Terminal;

/// <summary>
/// A page on the terminal window's sub-screen stack: a back <see cref="TabButton"/> at the top left, then the page
/// content. A page pushed above it hides it without removing its controls, so it comes back as it was; the back
/// button and the window's back key return one page. Only the terminal window itself closes the window.
/// </summary>
internal abstract class SubScreen : ITerminalBackHandler, ITerminalScreen
{
    /// <summary>The message shown when a page cannot be opened and names no message of its own.</summary>
    internal const string DefaultUnavailableKey = "terminal_page_unavailable";

    private RectTransform? _container;

    protected SubScreen(TerminalWindowHost window)
    {
        Window = window ?? throw new ArgumentNullException(nameof(window));
    }

    /// <inheritdoc />
    public virtual string ScreenId => GetType().Name;

    /// <summary>The status message key shown on the view when this page cannot be opened.</summary>
    internal virtual string UnavailableKey => DefaultUnavailableKey;

    internal virtual bool FitsContentHeight => false;

    /// <summary>The terminal window this page belongs to.</summary>
    protected TerminalWindowHost Window { get; }

    /// <summary>
    /// Builds the page into its own <paramref name="container"/>. Returns false when the page cannot be shown; the
    /// window then keeps the page or view below.
    /// </summary>
    internal bool Show(RectTransform container)
    {
        _container = container ?? throw new ArgumentNullException(nameof(container));
        var builder = new UiComposition(Window.CustomWindow, container);
        builder.BeginColumn(spacing: 6f);
        if (AddBackButton) TabButton.Add(builder, Window.Text.Get("terminal_back"), ReturnToParent);
        var shown = BuildContent(builder);
        builder.End();
        return shown;
    }

    /// <summary>Builds the content below the back button; false when the page cannot be shown.</summary>
    protected abstract bool BuildContent(UiComposition builder);

    /// <summary>Whether the page draws its own back button; none when the window's dock holds one for it.</summary>
    protected virtual bool AddBackButton => !Window.HasDockedBack(ScreenId);

    protected virtual void ReturnToParent() => Window.PopScreen();

    public virtual bool HandleBack() => false;

    /// <summary>Creates an independent body for a layout change.</summary>
    internal virtual SubScreen? CreateLayoutPage() => CreateReturnPage();

    internal virtual bool HasLayoutGesture => false;

    internal virtual bool HasTransientInteraction => false;

    /// <summary>Runs when another page is pushed above this one; its controls stay and are only hidden.</summary>
    internal virtual void OnCovered()
    {
    }

    /// <summary>Creates a separate body when returning needs updated controls.</summary>
    internal virtual SubScreen? CreateReturnPage() => null;

    /// <summary>Whether a return can still reach this page.</summary>
    internal virtual bool CanReveal => true;

    /// <summary>Restores page-specific layout state after the candidate has been fitted.</summary>
    internal virtual void FitPrepared()
    {
    }

    /// <summary>Transfers bindings that only the published body may own.</summary>
    internal virtual void Publish()
    {
    }

    /// <summary>Gets the native window the page is shown in.</summary>
    internal CustomUIWindow? CustomWindow => Window.CustomWindow;

    internal void RefreshContent() => Window.RefreshScreenContent(this);

    /// <summary>Changes controls of the shown page; when that fails halfway, the whole page is rebuilt.</summary>
    internal void Update(string name, Action change)
    {
        try
        {
            change();
        }
        catch (Exception error)
        {
            Window.WriteWarning($"{name} update failed ({error.GetType().Name}): {error.Message}");
            RefreshContent();
        }
    }

    /// <summary>Gets whether a part of the page can be redrawn now without disturbing typing, a press or an open list.</summary>
    internal bool CanRedrawRegion => _container != null && Window.IsTopScreen(this) && Window.CustomWindow.IsVisible &&
        !HasTransientInteraction && !UiPointerPress.HasFocusedInput(_container) && !Window.IsContentPress(_container);

    /// <summary>Replaces one part of the page, fitting the window only when the part changed its size.</summary>
    internal bool TryReplaceRegion(RectTransform host, RectTransform previous, string name, Action<UiComposition> draw,
        Action<RectTransform> publish)
    {
        var size = PreferredSize(previous);
        RectTransform? next = null;
        return UiStaging.TryReplace(host, previous, name, candidate =>
        {
            next = candidate;
            draw(new UiComposition(Window.CustomWindow, candidate));
        }, () =>
        {
            var measured = PreferredSize(next!);
            if (!Mathf.Approximately(size.x, measured.x) || !Mathf.Approximately(size.y, measured.y)) Window.FitSubScreenContent(this);
        }, publish, Window.WriteWarning, Window.CaptureGeometry());
    }

    private static Vector2 PreferredSize(RectTransform root) => root.gameObject.activeSelf
        ? new Vector2(LayoutUtility.GetPreferredWidth(root), LayoutUtility.GetPreferredHeight(root))
        : Vector2.zero;

    /// <summary>Releases a failed candidate without applying effects of a user returning from the page.</summary>
    internal virtual void DiscardCandidate() => Dispose();

    /// <summary>Releases anything the page borrowed, then removes its controls. Safe to call more than once.</summary>
    internal virtual void Dispose()
    {
        if (_container != null) UiComposition.Clear(_container);
        _container = null;
    }
}
