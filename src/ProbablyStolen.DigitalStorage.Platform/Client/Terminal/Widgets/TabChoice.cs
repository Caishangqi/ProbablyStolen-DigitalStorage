using UnityEngine.UI;

namespace ProbablyStolen.DigitalStorage.Platform.Client.Terminal.Widgets;

/// <summary>A button drawn as one of a row of native tabs.</summary>
internal static class TabChoice
{
    /// <summary>
    /// Draws a choice the way the game draws its tabs (<c>MachineryTabs.RefreshTabs</c>): a tab plate that is brighter
    /// and brighter-labelled when selected, with no press or hover change.
    /// </summary>
    internal static void Style(UiButton choice, bool selected)
    {
        if (choice.Image != null)
        {
            var plate = MachineryStyle.TAB_PLATE;
            plate.a = selected ? MachineryStyle.TAB_PLATE_ALPHA_ACTIVE : MachineryStyle.TAB_PLATE_ALPHA;
            choice.Image.sprite = MachineryStyle.TabPlate;
            choice.Image.type = Image.Type.Sliced;
            choice.Image.color = plate;
        }

        if (choice.Button != null) choice.Button.transition = Selectable.Transition.None;
        if (choice.Text != null) choice.Text.color = selected ? MachineryStyle.TAB_TEXT_ACTIVE : MachineryStyle.TAB_TEXT;
    }
}
