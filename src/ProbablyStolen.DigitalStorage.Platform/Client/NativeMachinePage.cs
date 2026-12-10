using ProbablyStolen.DigitalStorage.Client.Terminal.Features.Modules;
using ProbablyStolen.DigitalStorage.Client.Terminal.Host;

namespace ProbablyStolen.DigitalStorage.Platform.Client;

internal sealed class NativeMachinePage : ITerminalScreen
{
    internal const string ModuleRole = "module";

    internal static NativeMachinePage Modules() => new(ModulesFeature.ScreenId, ModuleRole);

    internal NativeMachinePage(string screenId, string panelRole) => (ScreenId, PanelRole) = (screenId, panelRole);

    public string ScreenId { get; }

    internal string PanelRole { get; }

    internal static bool TryFindBay(GameItem item, out GameGridInventory bay)
    {
        bay = (item.contentWindow?.childElement as MachineryPanelRow)?.GetPanel(ModuleRole)?.content is MachineryIntake intake
            ? (intake.content as GameGridInventory)! : null!;
        return bay != null;
    }
}
