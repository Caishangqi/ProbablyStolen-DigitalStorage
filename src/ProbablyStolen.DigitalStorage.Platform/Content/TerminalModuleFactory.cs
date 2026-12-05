using System;
using ProbablyStolen.DigitalStorage.Client.Terminal.Features.CategoryTerminal;
using ProbablyStolen.DigitalStorage.Client.Terminal.Features.Stacking;

namespace ProbablyStolen.DigitalStorage.Platform.Content;

/// <summary>
/// Creates terminal modules: 2x2 modules of a type only terminal module bays accept, so they never fit a cell or a
/// vanilla machine.
/// </summary>
internal sealed class TerminalModuleFactory
{
    internal const string StackDisplaySprite = "module_type_stack_display";
    internal const string CategoryTerminalSprite = "module_category_terminal";
    internal const int Width = 2;
    internal const int Height = 2;
    private readonly ItemAppearance _appearance;

    internal TerminalModuleFactory(ItemAppearance appearance) =>
        _appearance = appearance ?? throw new ArgumentNullException(nameof(appearance));

    /// <summary>Creates a stack display module.</summary>
    internal GameItem CreateStackDisplay() => Create(StackingModule.ModuleId, StackDisplaySprite);

    /// <summary>Creates a category terminal module.</summary>
    internal GameItem CreateCategoryTerminal() => Create(CategoryTerminalModule.ModuleId, CategoryTerminalSprite);

    private GameItem Create(string id, string sprite)
    {
        _appearance.EnsureReady(sprite);
        var item = ItemDirectory.CreateEmptyItem(id);
        try
        {
            _appearance.Apply(item, sprite, Width, Height);
            ModuleHelper.InitModuleItem(item, StackingModule.TerminalModuleType, isShipModule: false);
            item.mayStackItemFunc = (_, _) => false;
            item.maxSlotAmountItemFunc = (_, _, _) => 1;
            return item;
        }
        catch
        {
            item.Destroy();
            throw;
        }
    }
}
