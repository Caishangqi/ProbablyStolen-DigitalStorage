namespace ProbablyStolen.DigitalStorage.Common.Domain.Machines.Bus;

/// <summary>Which way a bus moves items between the network and its targets.</summary>
public enum IOBusKind
{
    /// <summary>Moves items from targets into the network.</summary>
    Import,

    /// <summary>Moves items from the network into targets.</summary>
    Export,
}
