using System.Collections.Generic;
using ProbablyStolen.DigitalStorage.Api.Client;
using UnityEngine;
using UnityEngine.UI;

namespace ProbablyStolen.DigitalStorage.Platform.Client;

internal sealed class UiItemPreview
{
    internal static readonly Color32 BorderColor = new(57, 51, 65, 255);
    internal static readonly Color32 BackgroundColor = new(35, 32, 45, 255);

    private readonly ItemPictureCapture _pictures;
    private readonly RectTransform _view;
    private readonly Image _fallback;
    private readonly List<Image> _layers = new();

    private UiItemPreview(ItemPictureCapture pictures, RectTransform view, Image fallback) =>
        (_pictures, _view, _fallback) = (pictures, view, fallback);

    internal static UiBuildResult<UiItemPreview> Create(Transform? parent, ItemPictureCapture pictures, UiMetricsSnapshot metrics,
        string name = "ui_item_preview")
    {
        if (parent == null)
            return UiBuildResult<UiItemPreview>.Failure(new UiBuildError(UiBuildErrorCode.InvalidParent,
                "Cannot create item preview: the parent transform is unavailable."));
        return UiCandidate.Build(name, () => UiComponentFactory.CreateRect(name).gameObject, owner =>
        {
            owner.transform.SetParent(parent, false);
            var root = (RectTransform)owner.transform;
            var size = metrics.SlotPixels;
            root.sizeDelta = new Vector2(size, size);
            var layout = owner.AddComponent<LayoutElement>();
            layout.minWidth = layout.preferredWidth = size;
            layout.minHeight = layout.preferredHeight = size;
            var border = UiComponentFactory.AttachImage(root);
            border.color = BorderColor;
            border.raycastTarget = false;
            var background = UiComponentFactory.CreateImage("preview_background", root);
            background.Image.color = BackgroundColor;
            background.Image.raycastTarget = false;
            Stretch(background.Rect, UiMetricsSnapshot.BorderPadding);
            var view = UiComponentFactory.CreateRect("item_layers", background.Rect);
            Stretch(view, metrics.IconInset);
            var fallback = UiComponentFactory.CreateArtwork(background.Rect, null);
            Stretch(fallback.Rect, metrics.IconInset);
            return new UiItemPreview(pictures, view, fallback.Image);
        }, UiStaging.Destroy);
    }

    private static void Stretch(RectTransform rect, float inset)
    {
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = new Vector2(inset, inset);
        rect.offsetMax = -rect.offsetMin;
    }

    internal void Show(ItemPicture? picture, bool occupied = true) => _pictures.Show(_view, _layers, _fallback, picture, occupied);
}
