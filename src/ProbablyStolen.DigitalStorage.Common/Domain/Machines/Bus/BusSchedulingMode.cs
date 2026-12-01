namespace ProbablyStolen.DigitalStorage.Common.Domain.Machines.Bus;

/// <summary>The order in which a bus works through its slots and their list entries.</summary>
public enum BusSchedulingMode
{
    /// <summary>Always starts from the first; an entry is served until the network runs out of it.</summary>
    Default,

    /// <summary>Starts after the last entry that moved something.</summary>
    RoundRobin,

    /// <summary>Starts at a random entry each run, visiting every entry once.</summary>
    Random,
}
