using ProbablyStolen.DigitalStorage.Common.Domain.Terminal.Stacking;

namespace ProbablyStolen.DigitalStorage.Platform.Content;

internal sealed partial class NetworkBridgeItem
{
    /// <summary>Holds the chosen color as <c>#RRGGBB</c>; a bridge in the default color has no such tag.</summary>
    internal const string ColorTag = "digital_storage.network_bridge.color";

    /// <summary>White, which shows the overlay as it is drawn.</summary>
    internal static readonly StackingMarker DefaultColor = new(0xFFFFFF);

    /// <summary>Gets the bridge's color, or the default when none was chosen or the saved text cannot be read.</summary>
    internal static StackingMarker GetColor(GameItem bridge) =>
        bridge.IsTag(ColorTag) && StackingMarker.TryParse(bridge.GetTagReadonly(ColorTag).GetString(), out var color)
            ? color : DefaultColor;

    internal static void SetColor(GameItem bridge, StackingMarker color)
    {
        if (color.Equals(DefaultColor))
        {
            // As with the link, text left in a disabled tag would keep the bridge apart from a new one.
            if (bridge.IsTag(ColorTag)) bridge.ModifyTag(ColorTag, state => state.SetString(string.Empty).Disable());
        }
        else if (!bridge.IsTag(ColorTag) || !color.Equals(GetColor(bridge)))
        {
            bridge.ModifyTag(ColorTag, state => state.Enable().SetString(color.Format()));
        }
    }
}
