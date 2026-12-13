using System;
using ProbablyStolen.DigitalStorage.Api.Stacks;
using ProbablyStolen.DigitalStorage.Client.Terminal.Host;
using ProbablyStolen.DigitalStorage.Client.Terminal.Presentation;
using ProbablyStolen.DigitalStorage.Platform.Client.Terminal.Features.StorageTerminal;

namespace ProbablyStolen.DigitalStorage.Platform.Client.Terminal;

/// <summary>Storage terminal adapter that supplies storage services to the shared terminal window host.</summary>
internal sealed class TerminalWindow : TerminalWindowHost, IKeyTypeSelectionHost
{
    private readonly StorageTerminalServices _storage;
    private TerminalFlyoutInputHandler? _flyoutInput;
    private KeyTypeSelection? _keyTypes;

    internal TerminalWindow(TerminalRegistry registry, StorageTerminalServices storage, ITerminalViewSettings settings,
        Func<bool> testViewEnabled, ButtonIcons icons, UiMetricsService slotMetrics)
        : base(registry, storage, settings, testViewEnabled, icons, slotMetrics)
    {
        _storage = storage;
    }

    protected override void SubscribeHostSources()
    {
        base.SubscribeHostSources();
        ModLoader.OnTrustRefreshed += RefreshButtons;
    }

    /// <inheritdoc />
    public KeyTypeSelection GetKeyTypeSelection()
    {
        if (_keyTypes != null) return _keyTypes;
        var selection = new KeyTypeSelection(OnKeyTypesChanged, AllowsKeyType);
        selection.Read(CreateFeatureData());
        return _keyTypes = selection;
    }

    // Fluids are a choice wherever this build can move liquid, whether or not the fluid upgrade is bought.
    private bool AllowsKeyType(KeyType type) =>
        ReferenceEquals(type, KeyType.Items()) || ReferenceEquals(type, KeyType.Fluids()) && _storage.Fluids != null;

    private void OnKeyTypesChanged(KeyTypeSelection selection)
    {
        if (!ReferenceEquals(selection, _keyTypes)) return;
        selection.Write(CreateFeatureData());
        SettingChanged(KeyTypeSelection.DataKey);
        RefreshButtons();
    }

    protected override void OnHostOpened()
    {
        _keyTypes = null;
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
