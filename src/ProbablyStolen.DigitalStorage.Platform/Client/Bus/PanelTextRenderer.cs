using System.Collections.Generic;
using System.Linq;
using ProbablyStolen.DigitalStorage.Client.Machines.Bus;
using ProbablyStolen.DigitalStorage.Platform.Localization;

namespace ProbablyStolen.DigitalStorage.Platform.Client.Bus;

/// <summary>Turns panel lines into text and into native-style tooltip lore.</summary>
internal static class PanelTextRenderer
{
    /// <summary>Localizes a line; arguments that are lines themselves are localized first.</summary>
    internal static string Text(ModText text, PanelText line) =>
        (line.Indented ? "    " : string.Empty) +
        text.Get(line.Key, line.Args.Select(arg => arg is PanelText nested ? Text(text, nested) : arg).ToArray());

    /// <summary>Builds tooltip lore in the mod's lore style.</summary>
    internal static RichTextBuilder Lore(ModText text, IEnumerable<PanelText> lines)
    {
        var builder = new RichTextBuilder(40);
        foreach (var line in lines)
        {
            var value = Text(text, line);
            _ = line.Tone switch
            {
                PanelTone.Title => builder.Title(value),
                PanelTone.Status => builder.Status(value),
                PanelTone.Warning => builder.Warning(value),
                PanelTone.Caution => builder.Caution(value),
                PanelTone.Muted => builder.Section(value),
                PanelTone.Hint => builder.Hint(value),
                _ => builder.Detail(value)
            };
        }

        return builder;
    }
}
