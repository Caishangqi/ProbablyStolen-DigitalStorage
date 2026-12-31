using HarmonyLib;
using ProbablyStolen.DigitalStorage.Platform.Client;
using ProbablyStolen.DigitalStorage.Platform.Compatibility;

namespace ProbablyStolen.DigitalStorage.Mod.Patches;

/// <summary>
/// Names the native "Configure" menu entry of a linked bridge after what it does. The game writes the entry's text each
/// time it colors the button, so the text is replaced right after, in the same color.
/// </summary>
internal static class NetworkBridgeMenuLabelPatch
{
    internal static GamePatchGroup Group() => new GamePatchGroup(GameFeature.NetworkBridgeMenuLabel, GamePatchTier.Enhancement,
            new GamePatch("ItemContextHandler.SetButtonColor",
                () => AccessTools.Method(typeof(ItemContextHandler), "SetButtonColor",
                    new[] { typeof(RichTextElement), typeof(RichTextElement), typeof(bool) }),
                postfix: AccessTools.Method(typeof(NetworkBridgeMenuLabelPatch), nameof(Postfix))))
        .Requires("ItemContextHandler.currentItem",
            () => AccessTools.Field(typeof(ItemContextHandler), "currentItem")?.FieldType == typeof(GameItem))
        .Requires("ItemContextHandler.buttonConfigure",
            () => AccessTools.Field(typeof(ItemContextHandler), "buttonConfigure")?.FieldType == typeof(RichTextElement))
        .Requires("ItemContextHandler.textColor",
            () => AccessTools.Field(typeof(ItemContextHandler), "textColor")?.FieldType == typeof(RenderHandler.ColorPalette))
        .Requires("ItemContextHandler.textDisabledColor",
            () => AccessTools.Field(typeof(ItemContextHandler), "textDisabledColor")?.FieldType == typeof(RenderHandler.ColorPalette))
        .Requires("ItemContextHandler.textSelectColor",
            () => AccessTools.Field(typeof(ItemContextHandler), "textSelectColor")?.FieldType == typeof(RenderHandler.ColorPalette))
        .Requires("ItemContextHandler.textSelectDisabledColor",
            () => AccessTools.Field(typeof(ItemContextHandler), "textSelectDisabledColor")?.FieldType == typeof(RenderHandler.ColorPalette));

    private static void Postfix(RichTextElement button, RichTextElement selectedButton, bool isEnabled, GameItem ___currentItem,
        RichTextElement ___buttonConfigure, RenderHandler.ColorPalette ___textColor, RenderHandler.ColorPalette ___textDisabledColor,
        RenderHandler.ColorPalette ___textSelectColor, RenderHandler.ColorPalette ___textSelectDisabledColor)
    {
        if (button == null || button != ___buttonConfigure || NetworkBridgeMenu.Label(___currentItem) is not { } label) return;
        var selected = button == selectedButton;
        button.SetText(label, 10000, isEnabled
            ? selected ? ___textSelectColor : ___textColor
            : selected ? ___textSelectDisabledColor : ___textDisabledColor);
    }
}
