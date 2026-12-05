using System;
using ProbablyStolen.DigitalStorage.Api.Client;
using ProbablyStolen.DigitalStorage.Client.Terminal.Extensions;
using ProbablyStolen.DigitalStorage.Client.Terminal.Features.StorageTerminal;
using ProbablyStolen.DigitalStorage.Client.Terminal.Host;
using ProbablyStolen.DigitalStorage.Client.Terminal.Widgets;

namespace ProbablyStolen.DigitalStorage.Client.Terminal.Features.CategoryTerminal;

/// <summary>
/// The category terminal: the storage view with a category column on the left. It extends the storage view, so every
/// button and stage of that view shows here too; it adds the category stage and the button that opens its settings.
/// </summary>
public static class CategoryTerminalFeature
{
    /// <summary>The view name, stored as the current terminal.</summary>
    public const string TerminalName = "category";

    /// <summary>The key of the view's display name.</summary>
    public const string TranslationKey = "terminal_view_category";

    /// <summary>The icon of the view on the current terminal button.</summary>
    public const string IconKey = "button_terminal_category";

    /// <summary>The id of the button that opens the category settings.</summary>
    public const string ConfigActionId = "category.config";

    /// <summary>The id of the stage that filters the view by the selected categories and draws the column.</summary>
    public const string StageId = "category.column";

    /// <summary>The category list page.</summary>
    public const string ConfigScreenId = "category.config";

    /// <summary>The page editing one category: its name, color and rule cards.</summary>
    public const string EditScreenId = "category.edit";

    /// <summary>Registers the view, its stage, its settings button and the back buttons of its pages.</summary>
    /// <param name="registry">The registry; the storage view must be registered by freeze.</param>
    /// <param name="createView">Creates the platform view for a platform window; the storage view's factory.</param>
    /// <param name="attachStage">Creates the category stage of one window.</param>
    /// <param name="createConfigScreen">Creates the category list page for a platform window.</param>
    public static void Register(TerminalRegistry registry, Func<object, object> createView,
        Func<StorageStageHost, IStorageStage> attachStage, Func<object, ITerminalScreen> createConfigScreen)
    {
        if (registry == null) throw new ArgumentNullException(nameof(registry));
        if (createView == null) throw new ArgumentNullException(nameof(createView));
        if (attachStage == null) throw new ArgumentNullException(nameof(attachStage));
        if (createConfigScreen == null) throw new ArgumentNullException(nameof(createConfigScreen));
        // After the storage view, so a terminal without the module keeps the storage view as its only choice.
        registry.AddTerminal(new TerminalDefinition(TerminalName, 100, TranslationKey, IconKey,
            CategoryTerminalModule.IsInstalled, createView, TerminalRegistry.StorageTerminalName));
        registry.AddStorageStage(new StageProvider(attachStage));
        var config = new ButtonAppearance("button_category_config", "terminal_button_category_config_tip");
        // After the inherited sort (0, 10) and stacking (20) buttons of the storage view.
        registry.AddAction(new TerminalAction(ConfigActionId, 30, TerminalActionPlacement.Rail(TerminalRailSide.Left),
            TerminalActionScope.View(TerminalName), _ => true, _ => config,
            context => context.Commands.PushScreen(createConfigScreen(context.Window))));
        ScreenBackButton.Register(registry, ConfigScreenId, StorageTerminalFeature.RightDockTitleKey);
        ScreenBackButton.Register(registry, EditScreenId, StorageTerminalFeature.RightDockTitleKey);
    }

    private sealed class StageProvider : IStorageStageProvider
    {
        private readonly Func<StorageStageHost, IStorageStage> _attach;

        internal StageProvider(Func<StorageStageHost, IStorageStage> attach) => _attach = attach;

        public string Id => StageId;

        // Only this view; the storage view it extends never shows the column.
        public TerminalActionScope Scope { get; } = TerminalActionScope.View(TerminalName);

        public IStorageStage Attach(StorageStageHost host) => _attach(host);
    }
}
