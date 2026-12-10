namespace ProbablyStolen.DigitalStorage.Platform.Client;

/// <summary>Obtains the game's frame/window handle before owned controls are composed.</summary>
internal static class CustomWindowFrame
{
    internal static CustomUIWindow? Create(string id, string title, string layer = "overlay",
        CustomUIManager.Style style = CustomUIManager.Style.Auto)
    {
        var manager = CustomUIManager.Instance;
        return manager == null ? null : manager.CreateWindow(id, title, layer, null, style)?.Handle;
    }

    internal static void EnableDrag(CustomUIWindow window)
    {
        if (window.frame != null && window.frame.dragHandle != null)
            window.frame.dragHandle.enabled = true;
        else if (window.root != null && window.root.GetComponent<UIDragHandler>() == null)
            window.root.AddComponent<UIDragHandler>();
    }
}
