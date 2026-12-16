namespace ProbablyStolen.DigitalStorage.Platform.Client;

/// <summary>
/// The one lore style of this mod's tooltips, following the native tooltip colors: a bold white heading, light blue
/// states and control hints, light cyan details, red warnings and grey section headings. Every tooltip line goes
/// through these methods so that machines, cells, modules and pages read alike.
/// </summary>
internal static class LoreStyle
{
    /// <summary>The heading, such as an item, slot or rule name.</summary>
    internal static RichTextBuilder Title(this RichTextBuilder builder, string text) =>
        builder.AddLine(text, ignoreEmpty: true, RenderHandler.ColorPalette.White, bold: true);

    /// <summary>A state, such as a network or connection state.</summary>
    internal static RichTextBuilder Status(this RichTextBuilder builder, string text) =>
        builder.AddLine(text, ignoreEmpty: true, RenderHandler.ColorPalette.LightBlue);

    /// <summary>An ordinary detail, such as a count or a rate.</summary>
    internal static RichTextBuilder Detail(this RichTextBuilder builder, string text) =>
        builder.AddLine(text, ignoreEmpty: true, RenderHandler.ColorPalette.LightCyan);

    /// <summary>Something the player should notice.</summary>
    internal static RichTextBuilder Caution(this RichTextBuilder builder, string text) =>
        builder.AddLine(text, ignoreEmpty: true, RenderHandler.ColorPalette.Yellow);

    internal static RichTextBuilder Warning(this RichTextBuilder builder, string text) =>
        builder.AddLine(text, ignoreEmpty: true, RenderHandler.ColorPalette.Red);

    /// <summary>A section heading of lesser weight, such as the heading above control hints.</summary>
    internal static RichTextBuilder Section(this RichTextBuilder builder, string text) =>
        builder.AddLine(text, ignoreEmpty: true, RenderHandler.ColorPalette.Gray);

    /// <summary>A control hint, indented under its section heading.</summary>
    internal static RichTextBuilder Hint(this RichTextBuilder builder, string text) =>
        builder.AddLine(string.IsNullOrEmpty(text) ? text : " " + text, ignoreEmpty: true, RenderHandler.ColorPalette.LightBlue);

    /// <summary>A detail line indented beneath its heading.</summary>
    internal static RichTextBuilder IndentedDetail(this RichTextBuilder builder, string text) =>
        builder.AddLine(string.IsNullOrEmpty(text) ? text : " " + text, ignoreEmpty: true, RenderHandler.ColorPalette.LightCyan);

    /// <summary>A caution line indented beneath its heading.</summary>
    internal static RichTextBuilder IndentedCaution(this RichTextBuilder builder, string text) =>
        builder.AddLine(string.IsNullOrEmpty(text) ? text : " " + text, ignoreEmpty: true, RenderHandler.ColorPalette.Yellow);

    /// <summary>A status line indented beneath its heading.</summary>
    internal static RichTextBuilder IndentedStatus(this RichTextBuilder builder, string text) =>
        builder.AddLine(string.IsNullOrEmpty(text) ? text : " " + text, ignoreEmpty: true, RenderHandler.ColorPalette.LightBlue);
}
