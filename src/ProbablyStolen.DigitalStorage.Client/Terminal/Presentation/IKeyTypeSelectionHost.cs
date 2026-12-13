namespace ProbablyStolen.DigitalStorage.Client.Terminal.Presentation;

/// <summary>A screen or menu that lets the player choose which key types it shows.</summary>
public interface IKeyTypeSelectionHost
{
    /// <summary>Gets the selection.</summary>
    KeyTypeSelection GetKeyTypeSelection();
}
