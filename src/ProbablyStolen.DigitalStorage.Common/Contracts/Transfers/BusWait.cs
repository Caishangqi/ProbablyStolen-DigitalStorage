namespace ProbablyStolen.DigitalStorage.Common.Contracts.Transfers;

/// <summary>What a bus slot is waiting for after a run, which decides what wakes it again.</summary>
public enum BusWait
{
    /// <summary>The slot is not waiting; it ran normally or had nothing configured to do.</summary>
    None,

    /// <summary>The network has none of the items the slot may move; a change to the network wakes it.</summary>
    Items,

    /// <summary>The target has no room; a change to the target wakes it.</summary>
    Room,

    /// <summary>A move could not be confirmed; only a later trigger or a reload tries again.</summary>
    Fault,
}
