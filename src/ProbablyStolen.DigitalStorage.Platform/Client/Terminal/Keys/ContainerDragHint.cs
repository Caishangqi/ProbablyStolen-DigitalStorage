using System.Collections.Generic;

namespace ProbablyStolen.DigitalStorage.Platform.Client.Terminal.Keys;

/// <summary>One line of a drop hint in one color.</summary>
internal readonly struct HintLine
{
    internal HintLine(string text, RenderHandler.ColorPalette color) => (Text, Color) = (text, color);

    internal string Text { get; }
    internal RenderHandler.ColorPalette Color { get; }
}

/// <summary>
/// What a held container does over the terminal grid: <see cref="Left"/> replaces the item store line when a release
/// exchanges contents instead, and <see cref="Right"/> says what a right click pours, its first line naming the button.
/// </summary>
internal sealed class ContainerDragHint
{
    internal ContainerDragHint(HintLine? left, IReadOnlyList<HintLine>? right) => (Left, Right) = (left, right);

    internal HintLine? Left { get; }
    internal IReadOnlyList<HintLine>? Right { get; }
}
