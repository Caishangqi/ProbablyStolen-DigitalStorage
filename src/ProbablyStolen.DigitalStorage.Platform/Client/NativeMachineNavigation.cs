using System;

namespace ProbablyStolen.DigitalStorage.Platform.Client;

internal sealed class NativeMachineNavigation
{
    private bool _backRequested;
    private bool _handling;
    private bool _finished;

    internal bool HandlingBack => _handling;

    internal void RequestBack() => _backRequested = true;

    internal bool HandleBack(bool allowBack, Func<bool> back, Action remember, Action restore)
    {
        if (_handling || _finished || !_backRequested || !allowBack) return false;
        _backRequested = false;
        _handling = true;
        try
        {
            if (back())
            {
                _finished = true;
                remember();
            }
            else restore();
            return true;
        }
        finally { _handling = false; }
    }

    internal void Hidden(Action cleanup, Action close)
    {
        if (_handling || _finished) return;
        _finished = true;
        cleanup();
        close();
    }
}
