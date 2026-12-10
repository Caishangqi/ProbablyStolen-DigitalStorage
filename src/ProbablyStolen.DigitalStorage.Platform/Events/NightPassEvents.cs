namespace ProbablyStolen.DigitalStorage.Platform.Events;

/// <summary>The store's night pass (<c>PlayerStore.EndNight</c>) started; its scans are simulation scans until it ends.</summary>
internal readonly struct NightPassStarted
{
}

/// <summary>The store's night pass ended, normally or not.</summary>
internal readonly struct NightPassEnded
{
}

/// <summary>A native hopper window is about to run.</summary>
internal readonly struct HopperWindowStarting
{
    internal HopperWindowStarting(int window, bool duringNight)
    {
        Window = window;
        DuringNight = duringNight;
    }

    /// <summary>Gets the window number; the night pass runs windows 1 to 3.</summary>
    internal int Window { get; }

    /// <summary>Gets whether the window runs inside the store's night pass.</summary>
    internal bool DuringNight { get; }
}

/// <summary>A native hopper window has run.</summary>
internal readonly struct HopperWindowFinished
{
    internal HopperWindowFinished(int window, bool duringNight)
    {
        Window = window;
        DuringNight = duringNight;
    }

    /// <summary>Gets the window number; the night pass runs windows 1 to 3.</summary>
    internal int Window { get; }

    /// <summary>Gets whether the window ran inside the night pass.</summary>
    internal bool DuringNight { get; }
}
