namespace ProbablyStolen.DigitalStorage.Api.Client.Tooltips;

/// <summary>A panel owned by its tooltip group.</summary>
public abstract class UiTooltipPanel
{
    /// <summary>Sets plain text. The service reflows it when its width changes.</summary>
    public abstract void SetText(string text);

    /// <summary>Sets native rich content. Resubmit the builder after changing it.</summary>
    public abstract void SetRichText(RichTextBuilder builder);

    /// <summary>Sets the frame, background and default plain text style.</summary>
    public abstract void SetStyle(UiTooltipStyle style);
}
