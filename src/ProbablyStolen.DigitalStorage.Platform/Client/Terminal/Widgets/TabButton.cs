using System;
using UnityEngine.UI;

namespace ProbablyStolen.DigitalStorage.Platform.Client.Terminal.Widgets;

/// <summary>
/// The back button of a sub-screen: a square button with a left arrow.
/// </summary>
internal static class TabButton
{
    private const float Size = 32f;

    internal static UiButton Add(UiComposition builder, string tooltip, Action onClick)
    {
        var button = builder.AddPointerButton(string.Empty, onClick);
        TerminalControls.SetSize(button, Size, Size);
        var arrow = PixelArrow.Add(button.Root.transform, PixelArrow.Direction.Left, MachineryStyle.BUTTON_TEXT);
        arrow.gameObject.AddComponent<LayoutElement>().ignoreLayout = true;
        TerminalTooltipPresenter.SetButtonText(button, tooltip);
        return button;
    }
}
