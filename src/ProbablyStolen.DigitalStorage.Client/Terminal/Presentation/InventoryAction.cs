namespace ProbablyStolen.DigitalStorage.Client.Terminal.Presentation;

/// <summary>What the player asks the terminal to do with the container they carry.</summary>
public enum InventoryAction
{
    /// <summary>Fill the carried container from a bucket.</summary>
    FillItem = 0,

    /// <summary>Pour the carried container into the network.</summary>
    EmptyItem = 1
}
