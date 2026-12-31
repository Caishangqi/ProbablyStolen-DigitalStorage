namespace ProbablyStolen.DigitalStorage.Common.Domain.Network;

/// <summary>The platform-independent kind of a machine node in a DigitalStorage grid.</summary>
public enum GridNodeKind
{
    /// <summary>The only controller in a connected network.</summary>
    Controller,

    /// <summary>A storage drive attached to the network.</summary>
    Drive,

    /// <summary>A terminal attached to the network.</summary>
    Terminal,

    /// <summary>An IO Port attached to the network.</summary>
    IoPort,

    /// <summary>An import bus that moves items from linked shop grids into the network.</summary>
    ImportBus,

    /// <summary>An export bus that moves items from the network into linked shop grids.</summary>
    ExportBus,

    /// <summary>A bridge that joins the machines beside it to a controller in another inventory.</summary>
    NetworkBridge
}

