using System;
using ProbablyStolen.DigitalStorage.Client.Terminal.Features.VisibleKeyTypes;
using ProbablyStolen.DigitalStorage.Client.Terminal.Presentation;
using ProbablyStolen.DigitalStorage.Platform.Client.Terminal.Widgets;
using TMPro;

namespace ProbablyStolen.DigitalStorage.Platform.Client.Terminal.Features.VisibleKeyTypes;

/// <summary>
/// The visible types page: one switch per type the player can use. The last shown type's switch is locked, and a line
/// below the panel says how to start when fluids are allowed but the network has no fluid cell.
/// </summary>
internal sealed class KeyTypeSelectionScreen : SubScreen
{
    private readonly Func<bool> _hasFluidCells;

    internal KeyTypeSelectionScreen(TerminalWindowHost window, Func<bool> hasFluidCells) : base(window) =>
        _hasFluidCells = hasFluidCells ?? throw new ArgumentNullException(nameof(hasFluidCells));

    /// <inheritdoc />
    public override string ScreenId => KeyTypeSelectionFeature.ScreenId;

    internal override float MinimumContentWidth => 384f;
    internal override bool FitsContentHeight => true;

    internal override SubScreen CreateLayoutPage() => new KeyTypeSelectionScreen(Window, _hasFluidCells);

    protected override bool BuildContent(UiComposition builder)
    {
        if (Window is not IKeyTypeSelectionHost host) return false;
        var text = Window.Text;
        var width = 384f;
        var menu = new KeyTypeSelectionMenu(host.GetKeyTypeSelection(), _hasFluidCells);
        MachinerySection.BeginPanel(builder, text.Get(KeyTypeSelectionFeature.TitleKey), width);
        foreach (var toggle in menu.Toggles())
        {
            var type = toggle.Type;
            var control = builder.AddToggle(text.Get(toggle.LabelKey), toggle.On, _ =>
            {
                menu.Toggle(type);
                RefreshContent();
            });
            control.Toggle.interactable = toggle.CanSwitch;
        }

        builder.End();
        if (menu.StatusKey() is { } status)
        {
            var line = builder.AddLabel(text.Get(status));
            if (line.Text != null)
            {
                line.Text.fontSize = 14f;
                line.Text.enableWordWrapping = true;
                line.Text.overflowMode = TextOverflowModes.Overflow;
            }

            TerminalControls.SetSize(line, width, -1f);
        }

        return true;
    }
}
