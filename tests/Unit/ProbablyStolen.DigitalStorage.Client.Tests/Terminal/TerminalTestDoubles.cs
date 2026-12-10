using ProbablyStolen.DigitalStorage.Api.Client;
using ProbablyStolen.DigitalStorage.Api.Registries;
using System;
using System.Collections.Generic;
using System.Linq;
using ProbablyStolen.DigitalStorage.Client.Ui;
using ProbablyStolen.DigitalStorage.Client.Terminal.Host;
using ProbablyStolen.DigitalStorage.Client.Terminal.Presentation;
using ProbablyStolen.DigitalStorage.Client.Terminal.Widgets;

namespace ProbablyStolen.DigitalStorage.Client.Tests.Terminal;

internal enum Shade
{
    Light,
    Medium,
    Dark
}

internal sealed class MemoryConfig : IConfigManager
{
    private readonly Dictionary<string, object> _values = new();

    public int Writes { get; private set; }

    public T GetSetting<T>(Setting<T> setting) where T : struct, Enum =>
        _values.TryGetValue(setting.Name, out var value) ? (T)value : setting.Values[0];

    public void PutSetting<T>(Setting<T> setting, T value) where T : struct, Enum
    {
        _values[setting.Name] = value;
        Writes++;
    }

    public void Force<T>(string name, T value) where T : struct, Enum => _values[name] = value;
}

internal sealed class MemoryStore : ICurrentTerminalStore
{
    public string? Value { get; set; }

    public bool FailRead { get; set; }

    public bool FailWrite { get; set; }

    public List<string> Written { get; } = new();

    public string? Read() => FailRead ? throw new InvalidOperationException("read") : Value;

    public void Write(string terminalName)
    {
        if (FailWrite) throw new InvalidOperationException("write");
        Written.Add(terminalName);
        Value = terminalName;
    }
}

internal sealed class RecordingCommands : ITerminalCommands
{
    public List<string> Calls { get; } = new();

    public void PushScreen(ITerminalScreen screen) => Calls.Add("screen:" + screen.ScreenId);

    public void PopScreen() => Calls.Add("pop");

    public void PopToView() => Calls.Add("pop-all");

    public void ClearSelection() => Calls.Add("clear-selection");

    public void ShowMessage(string textKey) => Calls.Add("message:" + textKey);

    public void StoreState() => Calls.Add("store");

    public void Switch(string terminalName) => Calls.Add("switch:" + terminalName);

    public void ChangeViewSize(TerminalSize size, Action save) { save(); }

    public void NotifySettingChanged(string settingName) => Calls.Add("setting:" + settingName);

}

internal sealed class RecordingHostView : ITerminalPagePresenter
{
    public List<string> Calls { get; } = new();

    public HashSet<string> FailingViews { get; } = new();

    public Dictionary<string, object?> StateByView { get; } = new();

    public string? Shown { get; private set; }

    public object? LastRestored { get; private set; }

    public bool IsSessionCurrent { get; set; } = true;
    public Action<UiPageSnapshot>? OnCommit { get; set; }
    public UiPageSnapshot? Published { get; private set; }
    public IReadOnlyList<UiDockSnapshot> Projected { get; private set; } = Array.Empty<UiDockSnapshot>();
    public bool ButtonHeld { get; set; }
    public Action? BeforeLayoutSave { get; set; }
    public List<TerminalSize> PresentedSizes { get; } = new();

    public IUiPreparedPage? Prepare(UiPageSnapshot? current, UiPageSnapshot proposed, object? state)
    {
        var top = proposed.TopScreen;
        if (proposed.RefreshLayout) PresentedSizes.Add(proposed.Context.ViewSize!.Value);
        var changed = current?.Terminal != proposed.Terminal;
        if (changed)
        {
            Calls.Add("show:" + proposed.Terminal.TerminalName);
            if (FailingViews.Contains(proposed.Terminal.TerminalName)) return null;
        }
        var newScreen = proposed.Screens.Count > (current?.Screens.Count ?? 0);
        if (newScreen && !OpenScreen(top!, current?.TopScreen)) return null;
        var oldPage = Published;
        var oldDocks = Projected;
        var host = (TerminalHost)proposed.Context.Commands;
        var docks = proposed.ProjectDocks(host.Docks, preserveFlyout: proposed.RefreshLayout);
        var transaction = new UiBuildTransaction(proposed.Identity, _ => { });
        transaction.Ready(() => transaction.Apply(() =>
        {
            Published = proposed;
            Projected = docks;
            OnCommit?.Invoke(proposed);
        }, () => (Published, Projected) = (oldPage, oldDocks)), () =>
        {
            if (changed) (Shown, LastRestored) = (proposed.Terminal.TerminalName, state);
            if (current != null)
                for (var depth = current.Screens.Count; depth > proposed.Screens.Count; depth--)
                    CloseScreen(current.Screens[depth - 1], depth == 1 ? null : current.Screens[depth - 2]);
            if (proposed.RefreshLayout) BeforeLayoutSave?.Invoke();
            Calls.Add("refresh");
        });
        transaction.Own(() =>
        {
            if (host.ReadPage() != null || !ReferenceEquals(Published, proposed)) return;
            for (var depth = proposed.Screens.Count; depth > 0; depth--)
                CloseScreen(proposed.Screens[depth - 1], depth == 1 ? null : proposed.Screens[depth - 2]);
            StateByView.Clear();
        });
        return transaction;
    }

    public object? StoreState()
    {
        Calls.Add("store:" + Shown);
        return Shown != null && StateByView.TryGetValue(Shown, out var state) ? state : null;
    }

    /// <summary>Screens the platform cannot show; opening one reports false.</summary>
    public HashSet<string> FailingScreens { get; } = new();

    public IReadOnlyList<DisplayEntry> Selection { get; set; } = Array.Empty<DisplayEntry>();

    public void ShowMessage(string textKey) => Calls.Add("message:" + textKey);

    public void ClearSelection()
    {
        Calls.Add("clear-selection");
        Selection = Array.Empty<DisplayEntry>();
    }

    /// <summary>Runs inside OpenScreen, before it reports.</summary>
    public Action<ITerminalScreen>? OnOpen { get; set; }

    public bool OpenScreen(ITerminalScreen screen, ITerminalScreen? covered)
    {
        Calls.Add("open:" + screen.ScreenId + (covered == null ? string.Empty : "/over:" + covered.ScreenId));
        OnOpen?.Invoke(screen);
        return !FailingScreens.Contains(screen.ScreenId);
    }

    public void CloseScreen(ITerminalScreen screen, ITerminalScreen? revealed) =>
        Calls.Add("close:" + screen.ScreenId + (revealed == null ? string.Empty : "/reveal:" + revealed.ScreenId));

    public void RefreshButtons()
    {
        if (DockRefreshPolicy.CanRefresh(ButtonHeld)) Calls.Add("refresh");
    }

    public void SettingChanged(string settingName) => Calls.Add("setting:" + settingName);
}

internal static class TerminalFixtures
{
    public static readonly UiActionAppearance Appearance = new("label", "tooltip");

    public static TerminalDefinition View(string name, int order = 0, Func<TerminalContext, bool>? available = null) =>
        new(name, order, name + "_name", available ?? (_ => true), _ => new object());

    public static TerminalDefinition Derived(string name, string baseTerminal, int order = 0,
        Func<TerminalContext, bool>? available = null) =>
        new(name, order, name + "_name", "button_placeholder", available ?? (_ => true), _ => new object(), baseTerminal);

    public static TerminalDefinition Storage() => View(TerminalRegistry.StorageTerminalName, int.MinValue);

    public static UiDockAction Action(string id, int order = 0, UiActionPlacement? target = null,
        UiActionScope? scope = null, Func<TerminalContext, bool>? visible = null, Action<TerminalContext>? press = null,
        TerminalRailSide side = TerminalRailSide.Left) =>
        new(id, order, target ?? UiActionPlacement.Rail(side), scope ?? UiActionScope.AllViews, visible ?? (_ => true),
            _ => Appearance, press ?? (_ => { }));

    public static UiDockAction Group(string id, int order = 0, UiActionScope? scope = null,
        TerminalRailSide side = TerminalRailSide.Left) =>
        UiDockAction.Group(Identifier.Parse("test:" + id), side, scope ?? UiActionScope.AllViews, order, UiActionGroupLayout.Default,
            _ => true, _ => (Appearance, true));

    public static UiActionPlacement InGroup(string id) => UiActionPlacement.Group(Identifier.Parse("test:" + id));

    /// <summary>Creates a registry with both docks, as the storage terminal registers them.</summary>
    public static TerminalRegistry Registry(IConfigManager? config = null, Action<string>? log = null)
    {
        var registry = new TerminalRegistry(config ?? new MemoryConfig(), log ?? (_ => { }));
        registry.AddDock(TerminalRailSide.Left, "left_title");
        registry.AddDock(TerminalRailSide.Right, "right_title");
        return registry;
    }

    public static UiDockModel DockModel(TerminalRegistry registry) =>
        new(registry, new UniversalTerminalHandler(registry, new MemoryStore(), _ => { }), _ => { });

    public static UiDockSnapshot Rail(UiDockModel model, TerminalContext context, TerminalRailSide side) =>
        model.Project(context, preserveFlyout: true).Single(dock => dock.Side == side);

    public static IReadOnlyList<UiDockEntry> FlyoutEntries(UiDockModel model, TerminalContext context, TerminalRailSide side) =>
        Rail(model, context, side).Flyout?.Entries ?? Array.Empty<UiDockEntry>();

    public static void SelectOpen(UiDockModel model, TerminalContext context, string entryId) =>
        model.Select(context, model.OpenFlyout!, entryId);

    public static Setting<Shade> ShadeSetting(string name = "shade") =>
        new(name, new[] { Shade.Light, Shade.Medium, Shade.Dark },
            value => new UiActionAppearance("shade_" + value.ToString().ToLowerInvariant(), "shade_tip"));

    public static TerminalContext Context(string current = TerminalRegistry.StorageTerminalName,
        bool testView = false, ITerminalCommands? commands = null, params string[] modules) =>
        new(modules, testView, current, commands ?? new RecordingCommands(), Window);

    public static TerminalContext ScreenContext(string screenId, int depth = 1,
        string current = TerminalRegistry.StorageTerminalName) =>
        new(Array.Empty<string>(), false, current, new RecordingCommands(), Window, screenId: screenId, screenDepth: depth);

    public static readonly object Window = new();
}

internal sealed class TestScreen : ITerminalScreen
{
    public TestScreen(string screenId) => ScreenId = screenId;

    public string ScreenId { get; }

    public override string ToString() => ScreenId;
}
