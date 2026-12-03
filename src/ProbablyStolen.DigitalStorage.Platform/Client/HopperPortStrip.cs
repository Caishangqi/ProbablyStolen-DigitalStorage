using System;
using UnityEngine;

namespace ProbablyStolen.DigitalStorage.Platform.Client;

/// <summary>Fits a row of native controls to the shared buffer. Its inventories still use their native coordinates.</summary>
internal sealed class HopperPortStrip : MachineryWidget
{
    private readonly PixelElement _row;
    private readonly GameGridInventory _buffer;

    internal HopperPortStrip(PixelElement row, GameGridInventory buffer)
    {
        _row = row;
        _buffer = buffer;
        handler = TreeNodeRender.Instantiate(this, "Hopper port row");
        handler.image.enabled = false;
        row.SetRenderingParent(this);
        Validate();
    }

    public bool fillWidth => false;
    public bool canResize => false;
    public int widthPixels => _buffer.widthPixels;
    public int heightPixels { get; private set; }
    public TreeNodeRender handler { get; }
    public RectTransform rectTransform => handler.rectTransform;
    public TreeNodeRender inner => handler;

    public void Validate()
    {
        MachineryContainerUtils.TryResize(_row, 0, 0);
        var scale = (float)widthPixels / Math.Max(1, _row.widthPixels);
        _row.rectTransform.localScale = new Vector3(scale, scale, 1f);
        _row.rectTransform.anchoredPosition = Vector2.zero;
        heightPixels = Mathf.CeilToInt(_row.heightPixels * scale);
        rectTransform.sizeDelta = new Vector2(widthPixels, heightPixels);
    }

    public void ResizePixels(int width, int height) => Validate();
    public int WidthPixelsClamp(int width) => widthPixels;
    public int HeightPixelsClamp(int height) => heightPixels;
    public int XClamp(int x) => 0;
    public int YClamp(int y) => 0;
    public bool Attach(PixelElement element) => false;
    public bool Detach(PixelElement element) => false;
}
