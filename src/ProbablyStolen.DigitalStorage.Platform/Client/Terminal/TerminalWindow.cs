using System;
using ProbablyStolen.DigitalStorage.Client.Terminal.Host;
using ProbablyStolen.DigitalStorage.Platform.Client.Terminal.Features.StorageTerminal;

namespace ProbablyStolen.DigitalStorage.Platform.Client.Terminal;

/// <summary>Storage terminal adapter that supplies storage services to the shared terminal window host.</summary>
internal sealed class TerminalWindow : TerminalWindowHost
{
    private readonly StorageTerminalServices _storage;
    private TerminalFlyoutInputHandler? _flyoutInput;

    internal TerminalWindow(TerminalRegistry registry, StorageTerminalServices storage, ITerminalViewSettings settings,
        Func<bool> testViewEnabled, ButtonIcons icons, SlotMetricsService slotMetrics)
        : base(registry, storage, settings, testViewEnabled, icons, slotMetrics)
    {
        _storage = storage;
    }

    protected override void SubscribeHostSources()
    {
        base.SubscribeHostSources();
        ModLoader.OnTrustRefreshed += RefreshButtons;
    }

    protected override void OnHostOpened()
    {
        _flyoutInput = CustomWindow.root.AddComponent<TerminalFlyoutInputHandler>();
        _flyoutInput.Initialize(CustomWindow, () => HasOpenActionGroup && SessionIsCurrent(),
            ((ITerminalViewHost)this).Diagnostics);
    }

    protected override void OnHostClosed(bool actualClose)
    {
        ModLoader.OnTrustRefreshed -= RefreshButtons;
        _flyoutInput?.Release();
        _flyoutInput = null;
    }

    internal override ITerminalView CreateStorageView() => new StorageTerminalView(_storage, this);

    /// <summary>The storage services of this terminal, used by pages that read the stored items.</summary>
    internal StorageTerminalServices Storage => _storage;
}
