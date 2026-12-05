using System.Linq;
using ProbablyStolen.DigitalStorage.Client.Terminal.Host;

namespace ProbablyStolen.DigitalStorage.Client.Terminal.Features.CategoryTerminal;

/// <summary>Identifiers of the category terminal module and the terminal data it owns.</summary>
public static class CategoryTerminalModule
{
    /// <summary>The module item identifier.</summary>
    public const string ModuleId = "digital_storage.module_category_terminal";

    /// <summary>The terminal tag holding the player's categories. Removing the module keeps it.</summary>
    public const string ConfigTag = "digital_storage.terminal_categories";

    /// <summary>Whether the terminal of a context has the module installed.</summary>
    public static bool IsInstalled(TerminalContext context) => context.InstalledModules.Contains(ModuleId);
}
