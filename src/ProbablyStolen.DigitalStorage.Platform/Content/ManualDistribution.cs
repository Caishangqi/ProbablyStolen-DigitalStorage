using System;

namespace ProbablyStolen.DigitalStorage.Platform.Content;

internal sealed class ManualDistribution
{
    private readonly Func<bool> _ownsFactory;
    private readonly Func<bool> _resourcesReady;
    private readonly Action _offer;
    private readonly Func<bool> _grant;
    private readonly Action<string> _notify;
    private readonly Action<string, Exception> _error;

    internal ManualDistribution(Func<bool> ownsFactory, Func<bool> resourcesReady, Action offer, Func<bool> grant,
        Action<string> notify, Action<string, Exception> error)
    {
        _ownsFactory = ownsFactory;
        _resourcesReady = resourcesReady;
        _offer = offer;
        _grant = grant;
        _notify = notify;
        _error = error;
    }

    internal void Offer(Func<bool>? visitEligible = null)
    {
        try
        {
            if ((visitEligible == null || visitEligible()) && IsAvailable()) _offer();
        }
        catch (Exception error)
        {
            _error("manual_offer_failed", error);
        }
    }

    internal void GrantStarter()
    {
        var notice = "digital_storage_manual_unavailable";
        try
        {
            if (IsAvailable())
            {
                if (_grant()) return;
                notice = "digital_storage_manual_reward_full";
            }
        }
        catch (Exception error)
        {
            _error("manual_reward_failed", error);
        }

        try { _notify(notice); }
        catch (Exception error) { _error("manual_notice_failed", error); }
    }

    private bool IsAvailable() => _ownsFactory() && _resourcesReady();
}
