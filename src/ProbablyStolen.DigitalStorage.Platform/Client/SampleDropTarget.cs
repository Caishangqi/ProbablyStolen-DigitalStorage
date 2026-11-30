using System;

namespace ProbablyStolen.DigitalStorage.Platform.Client;

internal readonly struct SampleDropTarget
{
    private readonly object _surface;
    private readonly object _config;

    internal SampleDropTarget(object surface, object config, int position) =>
        (_surface, _config, Position) = (surface, config, position);

    internal int Position { get; }

    internal bool Matches(SampleDropTarget? current) => current is { } target &&
        ReferenceEquals(target._surface, _surface) && ReferenceEquals(target._config, _config) && target.Position == Position;

    internal static bool CompleteRelease(Func<bool> cancel, Func<bool> sourceStillValid, Func<bool> targetStillValid,
        Action<Func<bool>> sample)
    {
        if (!cancel()) return false;
        bool StillValid() => sourceStillValid() && targetStillValid();
        if (StillValid()) sample(StillValid);
        return true;
    }
}
