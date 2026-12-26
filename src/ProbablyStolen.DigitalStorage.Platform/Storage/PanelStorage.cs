using System.Linq;

namespace ProbablyStolen.DigitalStorage.Platform.Storage;

/// <summary>Finds an inventory in a machine panel, even when another mod has wrapped the panel's content.</summary>
internal static class PanelStorage
{
    internal static T? Find<T>(GameItem item, string role, string identifier) where T : GameInventory =>
        (item.contentWindow?.childElement as MachineryPanelRow)?.GetPanel(role) is { } panel
            ? MachineryContainerUtils.Collect(panel.content).OfType<T>()
                .FirstOrDefault(inventory => inventory.identifier == identifier)
            : null;
}
