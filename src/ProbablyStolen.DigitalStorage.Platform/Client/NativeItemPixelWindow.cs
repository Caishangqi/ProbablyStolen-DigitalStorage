using System;
using ProbablyStolen.DigitalStorage.Platform.Storage;

namespace ProbablyStolen.DigitalStorage.Platform.Client;

internal abstract class NativeItemPixelWindow : PixelWindow
{
    private readonly NativeItemWindows _windows;
    private PlayerStore? _session;
    private bool _opened;

    protected NativeItemPixelWindow(NativeItemWindows windows) : base(true, null, WindowStyle.Machinery)
    {
        _windows = windows;
        _windows.Track(this);
        openCallback += RememberSession;
    }

    private void RememberSession()
    {
        _session = PlayerStore.Instance;
        _opened = true;
        openCallback -= RememberSession;
    }

    internal bool ModUiEnabled { get; private set; } = true;

    internal bool IsCurrentSession => !_windows.Closing && !SaveManager.IsDecoding &&
        (!_opened || ReferenceEquals(_session, PlayerStore.Instance));

    internal bool CanUse(GameItem owner) => ModUiEnabled && IsCurrentSession && owner is GameItemElement item &&
        !item.IsDestroyed() && ReferenceEquals(owner.contentWindow, this) && !StoredItemVisibility.IsStoredInventory(owner.parentInventory);

    internal event Action? ModUiDisabled;

    internal void DisableModUi()
    {
        if (!ModUiEnabled) return;
        ModUiEnabled = false;
        openCallback -= RememberSession;
        ModUiDisabled?.Invoke();
        ModUiDisabled = null;
    }
}
