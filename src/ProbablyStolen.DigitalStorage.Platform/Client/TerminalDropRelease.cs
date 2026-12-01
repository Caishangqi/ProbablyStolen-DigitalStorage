using System;

namespace ProbablyStolen.DigitalStorage.Platform.Client;

internal static class TerminalDropRelease
{
    internal static bool IsOwned(string target) => target is "terminal" or "frame";

    internal static void CancelOwned(string target, Func<bool> cancel, ref bool consumed)
    {
        if (!IsOwned(target)) return;
        // Native release must not use its previous target even when cancellation cannot finish.
        consumed = true;
        cancel();
    }
}
