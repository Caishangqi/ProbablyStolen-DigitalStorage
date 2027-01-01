using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using ProbablyStolen.DigitalStorage.Client.Machines.Bus;
using ProbablyStolen.DigitalStorage.Client.Network;
using ProbablyStolen.DigitalStorage.Client.Terminal.Features.Controller;
using ProbablyStolen.DigitalStorage.Client.Terminal.Presentation;
using ProbablyStolen.DigitalStorage.Common.Domain.Network;
using ProbablyStolen.DigitalStorage.Common.Domain.Network.Pathing;
using ProbablyStolen.DigitalStorage.Common.Domain.Terminal.Stacking;
using ProbablyStolen.DigitalStorage.Common.Ports;
using ProbablyStolen.DigitalStorage.Api.Networking;
using ProbablyStolen.DigitalStorage.Platform.Api;
using ProbablyStolen.DigitalStorage.Platform.Client;
using ProbablyStolen.DigitalStorage.Platform.Client.Bridge;
using ProbablyStolen.DigitalStorage.Platform.Compatibility;
using ProbablyStolen.DigitalStorage.Platform.Content;
using ProbablyStolen.DigitalStorage.Platform.Localization;
using ProbablyStolen.DigitalStorage.Platform.Network;
using ProbablyStolen.DigitalStorage.Platform.Storage;

namespace ProbablyStolen.DigitalStorage.IntegrationTests;

[TestFixture]
public sealed class NetworkBridgeTests
{
    private static readonly IGridLinkableHandler Handler = NetworkBridgeItem.LinkableHandler.Instance;
    private NativeNetworkScanner _scanner = null!;
    private GameGridInventory _shop = null!;
    private GameGridInventory _back = null!;
    private EmporiumEntry _entry = null!;
    private int _nextId;

    [SetUp]
    public void SetUp()
    {
        _scanner = new NativeNetworkScanner(new PowerSettings());
        _shop = new GameGridInventory();
        _back = new GameGridInventory();
        _entry = EmporiumEntry.Instance = new EmporiumEntry(_shop, _back);
        _nextId = 100;
    }

    [TearDown]
    public void TearDown()
    {
        EmporiumEntry.Instance = null;
        GamePatchStatus.Publish(System.Array.Empty<GameFeature>());
        SaveManager.IsDecoding = false;
    }

    [Test]
    public void Capture_LinkedBridge_JoinsBothInventoriesFromEveryMachine()
    {
        var (controller, bridge, drive) = LinkedPair();

        foreach (var focus in new[] { controller, bridge, drive })
        {
            var snapshot = _scanner.Capture(focus);
            var grid = snapshot.FindGrid(focus);
            Assert.That(grid.Nodes.Select(snapshot.FindMachine), Is.EquivalentTo(new[] { controller, bridge, drive }));
            Assert.That(grid.Connections, Has.Count.EqualTo(2));
            Assert.That(grid.GetPathingService().GetControllerState(), Is.EqualTo(ControllerState.Online));
            Assert.That(grid.Nodes.Sum(node => node.PowerUsage), Is.EqualTo(3 + 5 + 2));
        }
    }

    [Test]
    public void Capture_BridgeWithoutLink_ConnectsOnlyItsNeighbors()
    {
        var controller = Place(ControllerItem.ItemId, _shop);
        var bridge = Place(NetworkBridgeItem.ItemId, _back);
        var drive = Place(DriveItem.ItemId, _back);
        _back.Touch(bridge, drive);

        var snapshot = _scanner.Capture(drive);
        Assert.That(snapshot.FindGrid(drive).Nodes.Select(snapshot.FindMachine), Is.EquivalentTo(new[] { bridge, drive }));
        Assert.That(snapshot.FindGrid(drive).ControllerCount, Is.Zero);
        Assert.That(_scanner.Capture(controller).FindGrid(controller).Nodes, Has.Count.EqualTo(1));
    }

    [Test]
    public void Capture_BridgeBesideItsOwnController_IsConnectedOnce()
    {
        var controller = Place(ControllerItem.ItemId, _shop);
        var bridge = Place(NetworkBridgeItem.ItemId, _shop);
        _shop.Touch(controller, bridge);
        Handler.Link(bridge, controller);

        Assert.That(_scanner.Capture(bridge).FindGrid(bridge).Connections, Has.Count.EqualTo(1));
    }

    [Test]
    public void Capture_SeveralBridges_ShareOneController()
    {
        var (controller, _, _) = LinkedPair();
        var hidden = new GameGridInventory();
        _entry.hiddenElement = hidden;
        var second = Place(NetworkBridgeItem.ItemId, hidden);
        Handler.Link(second, controller);

        Assert.That(_scanner.Capture(second).FindGrid(second).Nodes, Has.Count.EqualTo(4));
        Assert.That(_scanner.ConnectedMachines(controller), Has.Count.EqualTo(2));
    }

    [Test]
    public void Capture_ControllerBesideTheBridge_ConflictsOnBothSidesUntilRemoved()
    {
        var (controller, bridge, drive) = LinkedPair();
        var other = Place(ControllerItem.ItemId, _back);
        _back.Touch(bridge, other);

        foreach (var focus in new[] { controller, drive, other })
            Assert.That(State(focus), Is.EqualTo(ControllerState.ControllerConflict));

        _back.Separate(other);
        _back.Expel(other);
        Assert.That(State(drive), Is.EqualTo(ControllerState.Online));
    }

    [Test]
    public void TopologyRevision_ContainerCarriedAway_ChangesAndDisconnects()
    {
        var bay = Container(_back, out var inside);
        var controller = Place(ControllerItem.ItemId, _shop);
        var bridge = Place(NetworkBridgeItem.ItemId, inside);
        Handler.Link(bridge, controller);
        Assert.That(_scanner.FindBridge(bridge)!.Status, Is.EqualTo(NetworkBridgeStatus.Linked));
        var before = _scanner.TopologyRevision;
        Assert.That(_scanner.TopologyRevision, Is.EqualTo(before));
        _scanner.TakeLinkChange();

        _back.Expel(bay);

        Assert.That(_scanner.TopologyRevision, Is.Not.EqualTo(before));
        Assert.That(_scanner.TakeLinkChange(), Is.True);
        Assert.That(_scanner.TakeLinkChange(), Is.False);
        Assert.That(_scanner.FindBridge(bridge)!.Status, Is.EqualTo(NetworkBridgeStatus.Unreachable));
        Assert.That(_scanner.Capture(controller).FindGrid(controller).Nodes, Has.Count.EqualTo(1));

        _entry.afterhourInventory.UncheckedAccept(bay);
        Assert.That(_scanner.FindBridge(bridge)!.IsActive, Is.False);
        _entry.afterhourInventory.Expel(bay);
        _shop.UncheckedAccept(bay);
        Assert.That(_scanner.FindBridge(bridge)!.IsActive, Is.True);
    }

    [Test]
    public void Locations_HiddenStash_ConnectsABridgeOnlyWhileParked()
    {
        var holder = new GameGridInventory();
        var stash = Container(holder, out var inside, "dumping_ground_stash");
        var controller = Place(ControllerItem.ItemId, _shop);
        var bridge = Place(NetworkBridgeItem.ItemId, inside);
        Handler.Link(bridge, controller);
        Assert.That(_scanner.FindBridge(bridge)!.IsActive, Is.False, "Stored items in the stash would age at night.");
        GamePatchStatus.Publish(new[] { GameFeature.HiddenStashScanFilter });
        Assert.That(_scanner.FindBridge(bridge)!.IsActive, Is.True);

        holder.Expel(stash);
        _entry.afterhourInventory.UncheckedAccept(stash);
        Assert.That(_scanner.FindBridge(bridge)!.Status, Is.EqualTo(NetworkBridgeStatus.Unreachable));

        _entry.afterhourInventory.Expel(stash);
        holder.UncheckedAccept(stash);
        Assert.That(_scanner.FindBridge(bridge)!.IsActive, Is.True);

        var parked = Place(ControllerItem.ItemId, inside);
        Handler.Link(bridge, parked);
        Assert.That(_scanner.FindBridge(bridge)!.Status, Is.EqualTo(NetworkBridgeStatus.Unreachable));
    }

    [TestCase(true)]
    [TestCase(false)]
    public void Locations_EndThatIsNoLongerOwned_IsNotConnected(bool controllerSide)
    {
        var (controller, bridge, _) = LinkedPair();
        Assert.That(_scanner.FindBridge(bridge)!.IsActive, Is.True);

        (controllerSide ? controller : bridge).Owned = false;

        Assert.That(_scanner.FindBridge(bridge)!.Status, Is.EqualTo(NetworkBridgeStatus.Unreachable));
    }

    [Test]
    public void Locations_UnknownInventory_IsNotConnected()
    {
        var controller = Place(ControllerItem.ItemId, _shop);
        var bridge = Place(NetworkBridgeItem.ItemId, new GameGridInventory());
        Handler.Link(bridge, controller);

        Assert.That(_scanner.FindBridge(bridge)!.Status, Is.EqualTo(NetworkBridgeStatus.Unreachable));
    }

    [Test]
    public void Link_ReplacesTheControllerAndUnlinkRestoresTheUnlinkedItem()
    {
        var (first, bridge, _) = LinkedPair();
        var second = Place(ControllerItem.ItemId, _shop);

        Handler.Link(bridge, second);
        Assert.That(_scanner.FindBridge(bridge)!.LinkTarget, Is.EqualTo(second.uniqueId));
        Assert.That(_scanner.ConnectedMachines(first), Is.Empty);
        Assert.That(bridge.IsTag(GeneralHelper.CONFIGURE_TAG), Is.True);

        Handler.Unlink(bridge);
        Assert.That(_scanner.FindBridge(bridge)!.Status, Is.EqualTo(NetworkBridgeStatus.Unlinked));
        Assert.That(bridge.IsTag(GeneralHelper.CONFIGURE_TAG), Is.False);
        Assert.That(bridge.GetTagReadonly(NetworkBridgeItem.LinkTargetTag).valueString, Is.Empty,
            "Leftover text would keep the bridge from merging with a new one in storage.");
        Assert.That(bridge.parentInventory, Is.SameAs(_back));
    }

    [Test]
    public void CanLink_RefusesOtherItemsUnownedItemsAndLoading()
    {
        var (controller, bridge, drive) = LinkedPair();
        Assert.That(Handler.CanLink(bridge, controller), Is.True);
        Assert.That(Handler.CanLink(bridge, drive), Is.False);
        Assert.That(Handler.CanLink(drive, controller), Is.False);
        SaveManager.IsDecoding = true;
        Assert.That(Handler.CanLink(bridge, controller), Is.False);
        SaveManager.IsDecoding = false;
        controller.Owned = false;
        Assert.That(Handler.CanLink(bridge, controller), Is.False);
    }

    [TestCase("")]
    [TestCase("1:")]
    [TestCase("1:-5")]
    [TestCase("1:0")]
    [TestCase("1: 101")]
    [TestCase("1:99999999999")]
    [TestCase("2:101")]
    [TestCase("text")]
    public void Status_UnreadableLink_StaysDisconnectedAndKeepsTheSavedText(string text)
    {
        var (controller, bridge, _) = LinkedPair();
        bridge.ModifyTag(NetworkBridgeItem.LinkTargetTag, state => state.SetString(text));

        Assert.That(_scanner.FindBridge(bridge)!.Status, Is.EqualTo(NetworkBridgeStatus.Unreadable));
        Assert.That(_scanner.Capture(controller).FindGrid(controller).Nodes, Has.Count.EqualTo(1));
        Assert.That(bridge.GetTagReadonly(NetworkBridgeItem.LinkTargetTag).GetString(), Is.EqualTo(text));

        Handler.Link(bridge, controller);
        Assert.That(_scanner.FindBridge(bridge)!.IsActive, Is.True);
    }

    [Test]
    public void Status_CopyWithTheSameId_DoesNotReplaceThePlacedController()
    {
        var (controller, bridge, _) = LinkedPair();
        var copy = Track(new GameItem(ControllerItem.ItemId) { uniqueId = controller.uniqueId });
        _back.UncheckedAccept(copy);
        Assert.That(_scanner.FindBridge(bridge)!.Controller, Is.SameAs(controller));

        _shop.Expel(controller);
        Assert.That(_scanner.FindBridge(bridge)!.Controller, Is.SameAs(copy));
    }

    [Test]
    public void ResetPlacements_ForgetsMachinesOfThePreviousGame()
    {
        var (controller, bridge, _) = LinkedPair();
        _scanner.ResetPlacements();

        Assert.That(_scanner.FindBridge(bridge), Is.Null);
        Assert.That(_scanner.ConnectedMachines(controller), Is.Empty);
    }

    [Test]
    public void CapturePlacedEnergy_ReadsTheRemoteMachinesAndNeedsBothPlacements()
    {
        var controller = Place(ControllerItem.ItemId, _shop, new GridShape(0, 0));
        var bridge = Place(NetworkBridgeItem.ItemId, _back, new GridShape(0, 0));
        var drive = Place(DriveItem.ItemId, _back, new GridShape(1, 0));
        Handler.Link(bridge, controller);

        var snapshot = _scanner.CapturePlacedEnergy(controller)!;
        Assert.That(snapshot.FindGrid(controller).Nodes.Select(snapshot.FindMachine),
            Is.EquivalentTo(new[] { controller, bridge, drive }));

        var unknown = new GameGridInventory();
        _entry.hiddenElement = unknown;
        _back.Expel(bridge);
        unknown.Place(bridge);
        Assert.That(_scanner.FindBridge(bridge)!.IsActive, Is.True);
        Assert.That(_scanner.CapturePlacedEnergy(controller), Is.Null);
    }

    [Test]
    public void Store_ContainerAroundARemoteMember_IsRefusedAndNothingMoves()
    {
        using var fixture = new IoPortTransferFixture();
        var scanner = fixture.Scanner;
        var terminal = fixture.AddTerminal();
        fixture.Grid.Expel(fixture.Controller);
        scanner.TrackMachine(fixture.Controller);
        fixture.Grid.UncheckedAccept(fixture.Controller);
        var outer = Container(fixture.Grid, out var outerGrid);
        var inner = Container(outerGrid, out var innerGrid);
        var bridge = new GameItem(NetworkBridgeItem.ItemId) { uniqueId = 60 };
        scanner.TrackMachine(bridge);
        innerGrid.UncheckedAccept(bridge);

        Assert.That(fixture.Storage.StoreRefusals(terminal, new[] { outer }, checkCapacity: false), Is.EqualTo(new string?[] { null }));
        Handler.Link(bridge, fixture.Controller);

        foreach (var item in new[] { outer, inner, bridge })
        {
            var home = item.parentInventory;
            var result = fixture.Storage.Store(terminal, new[] { item }, null);
            Assert.That(result.MessageKey, Is.EqualTo(NetworkStoreAdmission.NetworkMemberKey));
            Assert.That(item.parentInventory, Is.SameAs(home));
        }

        Assert.That(fixture.Roots(fixture.DriveCell!), Is.Empty);
        Handler.Unlink(bridge);
        Assert.That(fixture.Storage.Store(terminal, new[] { bridge }, null).Status, Is.EqualTo(TerminalInsertionStatus.Success));
        Assert.That(scanner.FindBridge(bridge)!.IsActive, Is.False);
    }

    [Test]
    public void Store_FromARemoteTerminal_ReachesTheDriveAndStopsWhenUnlinked()
    {
        using var fixture = new IoPortTransferFixture();
        var remote = new GameGridInventory();
        EmporiumEntry.Instance!.hiddenElement = remote;
        var bridge = new GameItem(NetworkBridgeItem.ItemId) { uniqueId = 60 };
        fixture.Scanner.TrackMachine(bridge);
        fixture.Scanner.TrackMachine(fixture.Controller);
        fixture.Grid.Expel(fixture.Controller);
        fixture.Grid.UncheckedAccept(fixture.Controller);
        remote.UncheckedAccept(bridge);
        var terminal = new GameItem(TerminalItem.ItemId) { uniqueId = 61 };
        remote.UncheckedAccept(terminal);
        remote.Touch(bridge, terminal);
        GameItem first = new GameItemElement("remote_first"), second = new GameItemElement("remote_second");
        remote.UncheckedAccept(first);
        remote.UncheckedAccept(second);

        Assert.That(fixture.Storage.Store(terminal, new[] { first }, null).Status, Is.Not.EqualTo(TerminalInsertionStatus.Success));
        Assert.That(first.parentInventory, Is.SameAs(remote));
        Handler.Link(bridge, fixture.Controller);
        Assert.That(fixture.Storage.Store(terminal, new[] { first }, null).Status, Is.EqualTo(TerminalInsertionStatus.Success));
        Assert.That(fixture.Roots(fixture.DriveCell!), Is.EqualTo(new[] { first }));

        Handler.Unlink(bridge);
        Assert.That(fixture.Storage.Store(terminal, new[] { second }, null).Status, Is.Not.EqualTo(TerminalInsertionStatus.Success));
        Assert.That(second.parentInventory, Is.SameAs(remote));
        Assert.That(fixture.Roots(fixture.DriveCell!), Is.EqualTo(new[] { first }));
    }

    [Test]
    public void AcceptLinks_DropOnAController_LinksAndOtherItemsAreIgnored()
    {
        var controller = Place(ControllerItem.ItemId, _shop);
        var bridge = Place(NetworkBridgeItem.ItemId, _back);
        var drive = Place(DriveItem.ItemId, _back);
        NetworkBridgeItem.AcceptLinks(controller, new ModText());

        Assert.That(controller.mayItemTargetThisFunc!(bridge, controller), Is.True);
        Assert.That(controller.canItemTargetThisFunc!(bridge, controller), Is.True);
        Assert.That(controller.mayItemTargetThisFunc!(drive, controller), Is.False);
        controller.onItemTargetThisFunc!(drive, controller);
        Assert.That(drive.IsTag(NetworkBridgeItem.LinkTargetTag), Is.False);
        controller.onItemTargetThisFunc!(bridge, controller);
        Assert.That(_scanner.FindBridge(bridge)!.IsActive, Is.True);
        Assert.That(_scanner.TakeLinkChange(), Is.True);
    }

    [Test]
    public void UnlinkFromMenu_RemovesAnOwnedBridgesLinkAtOnce()
    {
        var (controller, bridge, _) = LinkedPair();

        bridge.Owned = false;
        NetworkBridgeItem.UnlinkFromMenu(bridge);
        Assert.That(_scanner.FindBridge(bridge)!.LinkTarget, Is.EqualTo(controller.uniqueId));

        bridge.Owned = true;
        NetworkBridgeItem.UnlinkFromMenu(bridge);
        Assert.That(_scanner.FindBridge(bridge)!.Status, Is.EqualTo(NetworkBridgeStatus.Unlinked));
        Assert.That(bridge.IsTag(GeneralHelper.CONFIGURE_TAG), Is.False);
    }

    [Test]
    public void UnlinkFromMenu_ClearsAnUnreadableLink()
    {
        var (_, bridge, _) = LinkedPair();
        bridge.ModifyTag(NetworkBridgeItem.LinkTargetTag, state => state.SetString("9:x"));

        NetworkBridgeItem.UnlinkFromMenu(bridge);

        Assert.That(_scanner.FindBridge(bridge)!.Status, Is.EqualTo(NetworkBridgeStatus.Unlinked));
    }

    [Test]
    public void Tooltip_ShowsTheIdTheLocationAndEveryConflictingController()
    {
        var (controller, bridge, _) = LinkedPair();
        Assert.That(TooltipOf(controller), Is.EqualTo(new[] { "network_id:101" }));
        Assert.That(TooltipOf(bridge), Is.EqualTo(new[] { "network_id:101", "network_bridge_controller_location:at " + ControllerItem.ItemId }));

        var other = Place(ControllerItem.ItemId, _back);
        _back.Touch(bridge, other);
        foreach (var machine in new[] { controller, bridge, other })
            Assert.That(TooltipOf(machine), Does.Contain("network_conflict_ids:#101, #104"));
    }

    [Test]
    public void Tooltip_BrokenLink_KeepsShowingTheIdAndUnlinkedShowsHowToLink()
    {
        var (controller, bridge, _) = LinkedPair();
        _shop.Expel(controller);
        _entry.afterhourInventory.UncheckedAccept(controller);
        Assert.That(TooltipOf(bridge), Is.EqualTo(new[]
        {
            "network_id:101", "network_bridge_controller_location:at " + ControllerItem.ItemId, "network_bridge_unreachable"
        }));

        bridge.ModifyTag(NetworkBridgeItem.LinkTargetTag, state => state.SetString("bad"));
        Assert.That(TooltipOf(bridge), Is.EqualTo(new[] { "network_bridge_unreadable" }));
        Handler.Unlink(bridge);
        Assert.That(TooltipOf(bridge), Is.EqualTo(new[] { " network_bridge_link_hint" }));
    }

    [Test]
    public void Color_IsSavedAsATagOnlyWhenItDiffersFromTheDefault()
    {
        var bridge = Place(NetworkBridgeItem.ItemId, _back);
        Assert.That(NetworkBridgeItem.GetColor(bridge), Is.EqualTo(NetworkBridgeItem.DefaultColor));

        NetworkBridgeItem.SetColor(bridge, NetworkBridgeItem.DefaultColor);
        Assert.That(bridge.TagWrites, Is.Zero);

        NetworkBridgeItem.SetColor(bridge, new StackingMarker(0x4DA3FF));
        Assert.That(bridge.GetTagReadonly(NetworkBridgeItem.ColorTag).GetString(), Is.EqualTo("#4DA3FF"));
        Assert.That(NetworkBridgeItem.GetColor(bridge).Rgb, Is.EqualTo(0x4DA3FF));
        NetworkBridgeItem.SetColor(bridge, new StackingMarker(0x4DA3FF));
        Assert.That(bridge.TagWrites, Is.EqualTo(1));

        NetworkBridgeItem.SetColor(bridge, NetworkBridgeItem.DefaultColor);
        Assert.That(bridge.IsTag(NetworkBridgeItem.ColorTag), Is.False);
        Assert.That(bridge.GetTagReadonly(NetworkBridgeItem.ColorTag).GetString(), Is.Empty);
    }

    [Test]
    public void Color_UnreadableText_ShowsTheDefaultAndStaysUntilAColorIsChosen()
    {
        var bridge = Place(NetworkBridgeItem.ItemId, _back);
        bridge.ModifyTag(NetworkBridgeItem.ColorTag, state => state.Enable().SetString("blue"));

        Assert.That(NetworkBridgeItem.GetColor(bridge), Is.EqualTo(NetworkBridgeItem.DefaultColor));
        Assert.That(bridge.GetTagReadonly(NetworkBridgeItem.ColorTag).GetString(), Is.EqualTo("blue"));

        NetworkBridgeItem.SetColor(bridge, new StackingMarker(0xFF5C5C));
        Assert.That(NetworkBridgeItem.GetColor(bridge).Rgb, Is.EqualTo(0xFF5C5C));
    }

    [Test]
    public void Color_AndLink_DoNotAffectEachOther()
    {
        var (controller, bridge, _) = LinkedPair();
        NetworkBridgeItem.SetColor(bridge, new StackingMarker(0xFF5C5C));
        Assert.That(_scanner.FindBridge(bridge)!.LinkTarget, Is.EqualTo(controller.uniqueId));

        Handler.Unlink(bridge);
        Assert.That(NetworkBridgeItem.GetColor(bridge).Rgb, Is.EqualTo(0xFF5C5C));
    }

    [Test]
    public void Panel_Linked_ShowsTheBridgeAndTheNetwork()
    {
        var network = new NetworkStatus(new[] { ("controller", "Controller", 3L), ("bridge", "Bridge", 5L) },
            GridNetworkDisplayStatus.Online, 100, 500, 8);

        Assert.That(Panel(NetworkBridgeStatus.Linked, 101, "shop", network, 101), Is.EqualTo(new[]
        {
            "bus_info_state:bus_state_connected", "network_bridge_location:back", "network_tooltip_state:network_status_online",
            "network_bridge_machines:2,8"
        }));
    }

    [Test]
    public void Panel_ExplainsWhyThereIsNoConnection()
    {
        Assert.That(Panel(NetworkBridgeStatus.Unlinked, 0, null, null), Is.EqualTo(new[]
        {
            "bus_info_state:bus_state_unlinked", "network_bridge_location:back"
        }));
        Assert.That(Panel(NetworkBridgeStatus.Unreadable, 0, null, null), Is.EqualTo(new[]
        {
            "bus_info_state:network_bridge_state_unreadable", "network_bridge_location:back", "network_bridge_unreadable"
        }));
        Assert.That(Panel(NetworkBridgeStatus.Unreachable, 101, null, null), Is.EqualTo(new[]
        {
            "bus_info_state:network_bridge_state_interrupted", "network_bridge_location:back",
            "network_bridge_unreachable"
        }));
    }

    [TestCase(101, "shop", new[] { "network_id:101", "network_bridge_controller_location:shop" })]
    [TestCase(101, null, new[] { "network_id:101" })]
    [TestCase(0, null, new[] { "network_bridge_target_hint" })]
    public void LinkLines_ShowTheLinkedControllerOrHowToLinkOne(int target, string? controller, string[] expected) =>
        Assert.That(NetworkBridgePanel.LinkLines(new NetworkBridgeReading { LinkTarget = target, ControllerLocation = controller })
            .Select(Describe), Is.EqualTo(expected));

    [Test]
    public void Panel_Conflict_ListsEveryController() =>
        Assert.That(Panel(NetworkBridgeStatus.Linked, 101, "shop", null, 104, 101), Does.Contain("network_conflict_ids:#101, #104"));

    private static string[] Panel(NetworkBridgeStatus status, int target, string? controller, NetworkStatus? network,
        params int[] controllers) => NetworkBridgePanel.Lines(new NetworkBridgeReading
        {
            Status = status,
            LinkTarget = target,
            BridgeLocation = "back",
            ControllerLocation = controller,
            Network = network,
            ControllerIds = controllers
        }).Select(Describe).ToArray();

    private static string Describe(PanelText line) => line.Args.Length == 0 ? line.Key
        : line.Key + ":" + string.Join(",", line.Args.Select(arg => arg is PanelText nested ? Describe(nested) : arg));

    [Test]
    public void FindOnlineGrids_ScopeHoldingOnlyABridge_FindsTheNetworkOnce()
    {
        var controller = Place(ControllerItem.ItemId, _shop);
        var drive = Place(DriveItem.ItemId, _shop);
        _shop.Touch(controller, drive);
        var first = Place(NetworkBridgeItem.ItemId, _back);
        var second = Place(NetworkBridgeItem.ItemId, _back);
        Handler.Link(first, controller);
        var power = new GridNetworkPowerCoordinator { Stored = 500 };
        var lookup = new GridLookup(_scanner, power.GetEnergyService, _ => throw new System.InvalidOperationException());

        var grid = lookup.FindOnlineGrids(_back).Single();
        Assert.That(((IGridControllerIdentity)grid).Controller, Is.SameAs(controller));

        Handler.Link(second, controller);
        Assert.That(lookup.FindOnlineGrids(_back), Has.Count.EqualTo(1));
        Handler.Unlink(first);
        Handler.Unlink(second);
        Assert.That(lookup.FindOnlineGrids(_back), Is.Empty);
    }

    private IReadOnlyList<string> TooltipOf(GameItem machine)
    {
        var builder = new RichTextBuilder();
        var context = new NativeTooltipContext(builder, machine, _scanner);
        new NetworkLinkTooltipDetail(new ModText(), _scanner.FindBridge, item => "at " + item.identifier)
            .Append(context, context.Snapshot.FindGrid(machine));
        return builder.Lines;
    }

    private ControllerState State(GameItem machine) =>
        _scanner.Capture(machine).FindGrid(machine).GetPathingService().GetControllerState();

    private (GameItem Controller, GameItem Bridge, GameItem Drive) LinkedPair()
    {
        var controller = Place(ControllerItem.ItemId, _shop);
        var bridge = Place(NetworkBridgeItem.ItemId, _back);
        var drive = Place(DriveItem.ItemId, _back);
        _back.Touch(bridge, drive);
        Handler.Link(bridge, controller);
        return (controller, bridge, drive);
    }

    private GameItem Place(string id, GameGridInventory grid, GridShape? shape = null)
    {
        var machine = Track(new GameItem(id) { uniqueId = ++_nextId });
        if (shape != null) machine.modifiedShape = shape;
        grid.UncheckedAccept(machine);
        return machine;
    }

    private GameItem Track(GameItem machine)
    {
        _scanner.TrackMachine(machine);
        return machine;
    }

    private static GameItem Container(GameGridInventory home, out GameGridInventory inside, string id = "storage_bay")
    {
        var container = new GameItem(id);
        inside = new GameGridInventory { Owner = container };
        var window = new PixelWindow();
        window.parentItems.Add(container);
        inside.parent = window;
        home.UncheckedAccept(container);
        return container;
    }

    private sealed class PowerSettings : IGridPowerSettingsPort
    {
        public int GetPowerUsage(GridNodeKind kind) => kind switch
        {
            GridNodeKind.Controller => 3,
            GridNodeKind.Drive => 2,
            GridNodeKind.NetworkBridge => 5,
            _ => 0
        };
    }
}
