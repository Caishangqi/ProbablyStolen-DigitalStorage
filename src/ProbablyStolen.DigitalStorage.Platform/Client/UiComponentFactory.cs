using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using ElementKind = CustomUIManager.ElementKind;

namespace ProbablyStolen.DigitalStorage.Platform.Client;

internal sealed class UiComponentFactory
{
    private readonly CustomUIWindow? _window;

    internal UiComponentFactory(CustomUIWindow? window = null) => _window = window;

    internal UiBuildResult<UiPanel> CreatePanel(Transform? parent, string name = "panel") =>
        Create(parent, name, ElementKind.Panel, (root, rect) => new UiPanel(rect, Child<Image>(root)));

    internal UiBuildResult<UiButton> CreateButton(Transform? parent, string text, Action onClick, string name = "button") =>
        Create(parent, name, ElementKind.Button, (root, rect) =>
        {
            var image = Child<Image>(root);
            var button = Child<Button>(root);
            var label = root.GetComponentInChildren<TextMeshProUGUI>(true);
            if (label != null) label.text = text;
            else if (!string.IsNullOrEmpty(text)) throw new UiMissingComponentException(nameof(TextMeshProUGUI));
            button.onClick.AddListener(() => onClick());
            button.navigation = new Navigation { mode = Navigation.Mode.None };
            // A staged parent can apply the default disabled tint before Machinery switches to sprite swapping.
            if (button.transition == Selectable.Transition.SpriteSwap && button.targetGraphic != null)
                button.targetGraphic.CrossFadeColor(Color.white, 0f, true, true);
            return new UiButton(rect, image, button, label);
        });

    internal UiBuildResult<UiText> CreateText(Transform? parent, string value, string name = "label") =>
        CreateText(parent, value, name, ElementKind.Label);

    internal UiBuildResult<UiText> CreateHeader(Transform? parent, string value, string name = "header") =>
        CreateText(parent, value, name, ElementKind.Header);

    internal UiBuildResult<UiText> CreateWarning(Transform? parent, string value) =>
        CreateText(parent, value, "warning", ElementKind.Warning);

    internal UiBuildResult<UiButton> CreateCloseButton(Transform? parent, Action onClick) =>
        Create(parent, "close_button", ElementKind.CloseButton, (root, rect) =>
        {
            var image = Child<Image>(root);
            var button = Child<Button>(root);
            button.onClick.AddListener(() => onClick());
            return new UiButton(rect, image, button, root.GetComponentInChildren<TextMeshProUGUI>(true));
        });

    private UiBuildResult<UiText> CreateText(Transform? parent, string value, string name, ElementKind kind) =>
        Create(parent, name, kind, (root, rect) =>
        {
            var text = Child<TextMeshProUGUI>(root);
            text.text = value;
            return new UiText(rect, text, root.GetComponentInChildren<Image>(true));
        });

    internal UiBuildResult<UiInput> CreateInput(Transform? parent, string placeholder, string initial,
        Action<string>? onChanged = null, Action<string>? onTyping = null, string name = "input") =>
        Create(parent, name, ElementKind.Input, (root, rect) =>
        {
            var result = BindInput(rect, Child<TMP_InputField>(root));
            if (_window != null) AttachInputLocalizer(result.Input);
            ConfigureInput(result, placeholder, initial, onChanged, onTyping);
            return result;
        });

    internal UiBuildResult<UiScrollView> CreateScrollView(Transform? parent) =>
        Create(parent, "scroll", ElementKind.ScrollView, (root, rect) => BindScroll(rect, Child<ScrollRect>(root)));

    internal static UiImage CreateArtwork(Transform parent, Sprite? sprite)
    {
        var artwork = CreateImage("image", parent);
        artwork.Image.sprite = sprite;
        artwork.Image.enabled = sprite != null;
        artwork.Image.raycastTarget = false;
        artwork.Image.preserveAspect = true;
        return artwork;
    }

    internal static UiBuildResult<UiText> CreateButtonTooltip(GameObject prefab, RectTransform parent) =>
        UiCandidate.Build("Digital Storage Button Tooltip", () => UnityEngine.Object.Instantiate(prefab, parent, false), clone =>
        {
            clone.name = "Digital Storage Button Tooltip";
            clone.SetActive(false);
            var rect = Require(clone.transform as RectTransform, nameof(RectTransform));
            var label = Child<TextMeshProUGUI>(clone);
            var fitter = Require(clone.GetComponent<ContentSizeFitter>(), nameof(ContentSizeFitter));
            var group = clone.GetComponent<CanvasGroup>() ?? clone.AddComponent<CanvasGroup>();
            group.blocksRaycasts = false;
            fitter.horizontalFit = ContentSizeFitter.FitMode.Unconstrained;
            return new UiText(rect, label);
        }, UiStaging.Destroy);

    internal UiBuildResult<UiToggle> CreateToggle(Transform? parent, string text, bool initial, Action<bool> onChanged) =>
        Create(parent, "toggle", ElementKind.Toggle, (root, rect) =>
        {
            var toggle = Child<Toggle>(root);
            var label = root.GetComponentInChildren<TextMeshProUGUI>(true);
            if (label != null)
            {
                label.text = text;
                if (string.IsNullOrEmpty(text)) label.gameObject.SetActive(false);
            }
            else if (!string.IsNullOrEmpty(text)) throw new UiMissingComponentException(nameof(TextMeshProUGUI));
            toggle.SetIsOnWithoutNotify(initial);
            toggle.onValueChanged.AddListener(value => onChanged(value));
            return new UiToggle(rect, toggle, label);
        });

    internal UiBuildResult<UiInput> CreateInlineInput(Transform parent, string name, string placeholder, string initial,
        Action<string> onTyping) => UiCandidate.Build(name, () => CreateRect(name, parent), rect =>
    {
        rect.gameObject.SetActive(false);
        var background = AttachImage(rect);
        background.sprite = MachineryStyle.Intake;
        background.type = Image.Type.Sliced;
        background.pixelsPerUnitMultiplier = 0.5f;
        background.raycastTarget = true;
        var input = rect.gameObject.AddComponent<TMP_InputField>();
        input.targetGraphic = background;
        input.transition = Selectable.Transition.None;
        var viewport = CreateRect(name + "_viewport", rect);
        viewport.anchorMin = Vector2.zero;
        viewport.anchorMax = Vector2.one;
        viewport.offsetMin = new Vector2(8f, 0f);
        viewport.offsetMax = new Vector2(-8f, 0f);
        viewport.gameObject.AddComponent<RectMask2D>();
        var text = CreateText(viewport, initial, name + "_text").Require().Text;
        var hint = CreateText(viewport, placeholder, name + "_placeholder").Require().Text;
        foreach (var label in new[] { text, hint })
        {
            label.rectTransform.anchorMin = Vector2.zero;
            label.rectTransform.anchorMax = Vector2.one;
            label.rectTransform.offsetMin = label.rectTransform.offsetMax = Vector2.zero;
            label.alignment = TextAlignmentOptions.MidlineLeft;
            label.enableWordWrapping = false;
            label.raycastTarget = false;
        }
        hint.color = MachineryStyle.BUTTON_TEXT_DISABLED;
        input.textViewport = viewport;
        input.textComponent = text;
        input.placeholder = hint;
        input.lineType = TMP_InputField.LineType.SingleLine;
        var result = BindInput(rect, input);
        AttachInputLocalizer(result.Input);
        ConfigureInput(result, placeholder, initial, null, onTyping);
        rect.gameObject.SetActive(true);
        return result;
    }, rect => UiStaging.Destroy(rect.gameObject));

    internal UiBuildResult<UiScrollView> CreateClippedScrollView(Transform parent, string name, string contentName) =>
        Create(parent, name, ElementKind.ScrollView, (root, rect) =>
        {
            var view = BindScroll(rect, Child<ScrollRect>(root));
            Require(view.Scroll.verticalScrollbar, "ScrollRect vertical scrollbar");
            CustomUIMachineryStyle.Reskin(root);
            if (view.Viewport.TryGetComponent<Mask>(out var mask)) mask.enabled = false;
            var image = AttachImage(view.Viewport);
            image.color = Color.clear;
            image.raycastTarget = true;
            if (!view.Viewport.TryGetComponent<RectMask2D>(out _)) view.Viewport.gameObject.AddComponent<RectMask2D>();
            view.Content.name = contentName;
            return view;
        });

    private UiBuildResult<T> Create<T>(Transform? parent, string name, ElementKind kind,
        Func<GameObject, RectTransform, T> bind) where T : class
    {
        if (parent == null)
            return UiBuildResult<T>.Failure(new UiBuildError(UiBuildErrorCode.InvalidParent,
                $"Cannot build '{name}': the parent transform is unavailable."));
        return UiCandidate.Build(name, () => Spawn(kind, parent, name), root =>
            bind(root, Require(root.transform as RectTransform, nameof(RectTransform))), UiStaging.Destroy);
    }

    private GameObject? Spawn(ElementKind kind, Transform parent, string name)
    {
        var manager = CustomUIManager.Instance;
        var root = _window == null && kind is not (ElementKind.Input or ElementKind.ScrollView)
            ? CustomUIMachineryStyle.Create(kind, parent)
            : manager != null ? manager.SpawnElement(kind, parent, _window, name) : null;
        if (root == null) return null;
        root.name = name;
        return root;
    }

    private static UiInput BindInput(RectTransform rect, TMP_InputField input) => new(rect, input,
        Require(input.textComponent, "TMP input text component"), Require(input.placeholder as TMP_Text, "TMP input placeholder"));

    private static void AttachInputLocalizer(TMP_InputField field)
    {
        if (field.GetComponent<TMPInputFieldLocalizer>() == null)
            field.gameObject.AddComponent<TMPInputFieldLocalizer>().fontRole = FontLoader.FontRole.Noto_Sans;
    }

    private static void ConfigureInput(UiInput input, string placeholder, string initial, Action<string>? onChanged,
        Action<string>? onTyping)
    {
        var field = input.Input;
        input.Placeholder.text = placeholder;
        field.SetTextWithoutNotify(initial);
        if (onChanged != null) field.onEndEdit.AddListener(value => onChanged(value));
        if (onTyping != null) field.onValueChanged.AddListener(value => onTyping(value));
    }

    private static UiScrollView BindScroll(RectTransform rect, ScrollRect scroll) => new(rect, scroll,
        Require(scroll.viewport, "ScrollRect viewport"), Require(scroll.content, "ScrollRect content"));

    private static T Child<T>(GameObject root) where T : Component => Require(root.GetComponentInChildren<T>(true), typeof(T).Name);

    private static T Require<T>(T? part, string name) where T : UnityEngine.Object =>
        UiMissingComponentException.Require(part != null ? part : null, name);

    internal static RectTransform CreateRect(string name, Transform? parent = null)
    {
        var rect = (RectTransform)new GameObject(name, typeof(RectTransform)).transform;
        if (parent != null) rect.SetParent(parent, false);
        return rect;
    }

    internal static UiImage CreateImage(string name, Transform? parent = null)
    {
        var rect = CreateRect(name, parent);
        return new UiImage(rect, AttachImage(rect));
    }

    internal static Image AttachImage(RectTransform rect) => rect.GetComponent<Image>() ?? rect.gameObject.AddComponent<Image>();

    internal static UiText CreateUnstyledText(string name, Transform? parent = null)
    {
        var rect = CreateRect(name, parent);
        return new UiText(rect, rect.gameObject.AddComponent<TextMeshProUGUI>());
    }
}

internal static class UiBuildResultExtensions
{
    internal static T Require<T>(this UiBuildResult<T> result) where T : class
    {
        if (result.Value is { } control) return control;
        var message = result.Error!.Message;
        Debug.LogError($"[Digital Storage] {message}");
        throw new InvalidOperationException(message);
    }
}
