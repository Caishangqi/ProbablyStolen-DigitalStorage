using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace ProbablyStolen.DigitalStorage.Platform.Client;

internal abstract class UiControl
{
    protected UiControl(RectTransform rect) => (Rect, Root) = (rect, rect.gameObject);
    internal RectTransform Rect { get; }
    internal GameObject Root { get; }
    internal virtual TMP_Text? TooltipText => null;
    internal LayoutElement Layout => Root.GetComponent<LayoutElement>() ?? Root.AddComponent<LayoutElement>();
    internal void SetVisible(bool visible) => Root.SetActive(visible);

    internal void SetPreferredSize(float width, float height)
    {
        var layout = Layout;
        if (width > 0f) layout.preferredWidth = width;
        if (height > 0f) layout.preferredHeight = height;
    }

    internal void SetFixedWidth(float width)
    {
        var layout = Layout;
        layout.minWidth = layout.preferredWidth = width;
        layout.flexibleWidth = 0f;
    }
}

internal sealed class UiPanel : UiControl
{
    internal UiPanel(RectTransform rect, Image image) : base(rect) => Image = image;
    internal Image Image { get; }
}

internal sealed class UiButton : UiControl
{
    internal UiButton(RectTransform rect, Image image, Button button, TextMeshProUGUI? text) : base(rect) =>
        (Image, Button, Text) = (image, button, text);
    internal Image Image { get; }
    internal Button Button { get; }
    internal TextMeshProUGUI? Text { get; }
    internal override TMP_Text? TooltipText => Text;

    internal void SetInteractable(bool interactable)
    {
        Button.interactable = interactable;
        if (Button.transition != Selectable.Transition.SpriteSwap || Button.spriteState.disabledSprite != null) return;
        var group = Root.GetComponent<CanvasGroup>() ?? Root.AddComponent<CanvasGroup>();
        group.alpha = interactable ? 1f : 0.45f;
        group.blocksRaycasts = interactable;
    }
}

internal sealed class UiText : UiControl
{
    internal UiText(RectTransform rect, TextMeshProUGUI text, Image? background = null) : base(rect) =>
        (Text, Background) = (text, background);
    internal TextMeshProUGUI Text { get; }
    internal Image? Background { get; }
    internal override TMP_Text TooltipText => Text;
    internal string GetText() => Text.text;
    internal void SetText(string value) => Text.text = value;
}

internal sealed class UiInput : UiControl
{
    internal UiInput(RectTransform rect, TMP_InputField input, TMP_Text text, TMP_Text placeholder) : base(rect) =>
        (Input, Text, Placeholder) = (input, text, placeholder);
    internal TMP_InputField Input { get; }
    internal TMP_Text Text { get; }
    internal TMP_Text Placeholder { get; }
    internal override TMP_Text TooltipText => Root.GetComponentInChildren<TextMeshProUGUI>(true) ?? Text;
}

internal sealed class UiScrollView : UiControl
{
    internal UiScrollView(RectTransform rect, ScrollRect scroll, RectTransform viewport, RectTransform content) : base(rect) =>
        (Scroll, Viewport, Content) = (scroll, viewport, content);
    internal ScrollRect Scroll { get; }
    internal RectTransform Viewport { get; }
    internal RectTransform Content { get; }
}

internal sealed class UiImage : UiControl
{
    internal UiImage(RectTransform rect, Image image) : base(rect) => Image = image;
    internal Image Image { get; }
}

internal sealed class UiToggle : UiControl
{
    internal UiToggle(RectTransform rect, Toggle toggle, TextMeshProUGUI? label) : base(rect) => (Toggle, Text) = (toggle, label);
    internal Toggle Toggle { get; }
    internal TextMeshProUGUI? Text { get; }
    internal override TMP_Text? TooltipText => Text;
}
