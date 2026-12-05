using UnityEngine.UI;

namespace ProbablyStolen.DigitalStorage.Platform.Client.Terminal.Widgets;

/// <summary>A button drawn as one of a row of native tabs.</summary>
internal static class TabChoice
{
    /// <summary>
    /// Draws a choice the way the game draws its tabs (<c>MachineryTabs.RefreshTabs</c>): a tab plate that is brighter
    /// and brighter-labelled when selected, with no press or hover change.
    /// </summary>
    internal static void Style(CustomUIElement choice, bool selected)
    {
        if (choice.image != null)
        {
            var plate = MachineryStyle.TAB_PLATE;
            plate.a = selected ? MachineryStyle.TAB_PLATE_ALPHA_ACTIVE : MachineryStyle.TAB_PLATE_ALPHA;
            choice.image.sprite = MachineryStyle.TabPlate;
            choice.image.type = Image.Type.Sliced;
            choice.image.color = plate;
        }

        if (choice.button != null) choice.button.transition = Selectable.Transition.None;
        if (choice.text != null) choice.text.color = selected ? MachineryStyle.TAB_TEXT_ACTIVE : MachineryStyle.TAB_TEXT;
    }
}
