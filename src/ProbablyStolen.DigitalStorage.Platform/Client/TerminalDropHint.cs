using ProbablyStolen.DigitalStorage.Client.Terminal.Features.StorageTerminal;
using ProbablyStolen.DigitalStorage.Platform.Client.Terminal.Keys;
using ProbablyStolen.DigitalStorage.Platform.Localization;

namespace ProbablyStolen.DigitalStorage.Platform.Client;

/// <summary>
/// The tooltip shown while items are dragged over a terminal: green when a single-item preview accepts, red when it
/// refuses, and neutral when a group will be checked after release. A held container names its buttons, the way a left
/// release and a right click differ for it.
/// </summary>
internal static class TerminalDropHint
{
    /// <summary>Builds the hint; pending feedback makes no claim about capacity.</summary>
    internal static RichText Build(ModText text, int count, GameItem? refused, string? refusal, bool pending = false,
        bool canAttemptOthers = false, ContainerDragHint? container = null)
    {
        var target = "<u>" + text.Get("terminal_name") + "</u>";
        var builder = new RichTextBuilder(80);
        var left = container?.Left ?? (pending
            ? new HintLine(text.Get("terminal_storage_drag_pending", count, target), RenderHandler.ColorPalette.LightGray)
            : refusal == null
                ? new HintLine(text.Get("terminal_storage_drag_hint", count, target), RenderHandler.ColorPalette.LightGreen)
                : new HintLine(text.Get("terminal_storage_drag_refused", refused?.GetDisplayName(preferCustomName: true) ??
                    string.Empty, target, text.Get(DropRefusalReasons.ReasonKey(refusal))), RenderHandler.ColorPalette.Red));
        builder.Add(container == null ? left.Text : text.Get("terminal_drop_left", left.Text), left.Color);
        if (container?.Left == null && refusal != null && !pending && canAttemptOthers)
            builder.Add(" " + text.Get("terminal_storage_drag_try_others"), RenderHandler.ColorPalette.LightGray);
        if (container?.Right is { } right)
        {
            for (var index = 0; index < right.Count; index++)
                builder.Add("\n" + (index == 0 ? text.Get("terminal_drop_right", right[index].Text) : right[index].Text),
                    right[index].Color);
        }
        return builder.Build();
    }
}
