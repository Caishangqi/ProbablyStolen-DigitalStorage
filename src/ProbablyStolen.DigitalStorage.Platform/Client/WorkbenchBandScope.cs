using System;

namespace ProbablyStolen.DigitalStorage.Platform.Client;

internal sealed class WorkbenchBandScope<TWindow, TBay> where TWindow : class where TBay : class
{
    internal TWindow? Window { get; private set; }
    private TBay? _bay;

    internal bool TryBegin(TWindow window, TBay bay, bool dragSurface, bool overItem, bool onBandSurface)
    {
        if (dragSurface || overItem || !onBandSurface) return false;
        (Window, _bay) = (window, bay);
        return true;
    }

    internal TBay? Candidate(TWindow window, TBay? currentBay, bool eligible) =>
        eligible && ReferenceEquals(window, Window) && ReferenceEquals(_bay, currentBay) ? _bay : null;

    internal void Clear(TWindow? window = null)
    {
        if (window == null || ReferenceEquals(window, Window)) (Window, _bay) = (null, null);
    }
}
