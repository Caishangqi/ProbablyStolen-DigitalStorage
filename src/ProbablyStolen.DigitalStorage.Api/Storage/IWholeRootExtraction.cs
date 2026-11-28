using ProbablyStolen.DigitalStorage.Api.Config;
using ProbablyStolen.DigitalStorage.Api.Networking.Security;

namespace ProbablyStolen.DigitalStorage.Api.Storage;

/// <summary>Moves a chosen root only when the destination can accept every unit without splitting it.</summary>
internal interface IWholeRootExtraction
{
    StorageResult ExtractWholeRoot(GameItem root, GameGridInventory destination, Actionable mode, IActionSource source);
}
