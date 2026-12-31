using System;
using System.Collections.Generic;
using ProbablyStolen.DigitalStorage.Api;
using ProbablyStolen.DigitalStorage.Api.Content;
using ProbablyStolen.DigitalStorage.Api.Integration;
using ProbablyStolen.DigitalStorage.Api.Registries;

namespace ProbablyStolen.DigitalStorage.Compat.ItemDrawer;

/// <summary>Stores the items inside a drawer instead of the drawer.</summary>
[IntegrationPlugin]
public sealed class ItemDrawerPlugin : IntegrationPlugin
{
    private const string ModId = "item_drawer";
    private const string DrawerItemId = "item_drawer";
    private const string ScopePath = "drawer";
    private DrawerContents? _contents;

    /// <inheritdoc />
    public override string PluginUid => "digital_storage:item_drawer";

    /// <inheritdoc />
    public override string RequiredModId => ModId;

    /// <inheritdoc />
    public override IReadOnlyCollection<string> VerifiedVersions { get; } = Array.AsReadOnly(new[] { "0.11.3" });

    /// <inheritdoc />
    public override string SettingSectionKey => "integration_item_drawer_section";

    /// <inheritdoc />
    public override string SettingLabelKey => "integration_item_drawer_label";

    /// <inheritdoc />
    public override string SettingTooltipKey => "integration_item_drawer_tooltip";

    /// <inheritdoc />
    public override void RegisterContent(IContentRegistrationBatch batch)
    {
        DeferredRegister<InventoryScope>.Create(batch.Registries, DigitalStorageRegistries.InventoryScope, ModId)
            .Register(ScopePath, () => new InventoryScope(PluginUid, owningItemIds: new[] { DrawerItemId }));
        DeferredRegister<InventoryTargetPolicy>.Create(batch.Registries, DigitalStorageRegistries.InventoryTargetPolicy, ModId)
            .Register(ScopePath, () => new InventoryTargetPolicy(Contents));
        DeferredRegister<InventoryContainer>.Create(batch.Registries, DigitalStorageRegistries.InventoryContainer, ModId)
            .Register(ScopePath, () => new InventoryContainer(Contents));
    }

    private DrawerContents Contents() => _contents ?? throw new InvalidOperationException("The drawer services are unavailable.");

    /// <inheritdoc />
    public override void Register(IIntegrationRegistration registration)
    {
        _contents = null;
        var stored = ModHelper.Lookup<Func<GameItem, GameItem>>(ModId, "stored");
        var withdraw = ModHelper.Lookup<Func<GameItem, int, (GameItem item, bool stays)>>(ModId, "withdraw");
        var deposit = ModHelper.Lookup<Func<GameItem, GameItem, bool>>(ModId, "deposit");
        if (stored == null || withdraw == null || deposit == null)
        {
            registration.Fail("item_drawer_services_missing");
            return;
        }

        _contents = new DrawerContents(stored, withdraw, deposit);
    }

    private sealed class DrawerContents : IInventoryTargetPolicy, IInventoryContainer
    {
        private readonly Func<GameItem, GameItem> _stored;
        private readonly Func<GameItem, int, (GameItem item, bool stays)> _withdraw;
        private readonly Func<GameItem, GameItem, bool> _deposit;

        internal DrawerContents(Func<GameItem, GameItem> stored, Func<GameItem, int, (GameItem item, bool stays)> withdraw,
            Func<GameItem, GameItem, bool> deposit) => (_stored, _withdraw, _deposit) = (stored, withdraw, deposit);

        public InventoryTargetDecision Classify(GameInventory inventory, InventoryUse use) =>
            use == InventoryUse.BusExport ? InventoryTargetDecision.Native : InventoryTargetDecision.Managed;

        public GameItem? GetStock(GameItem container) => _stored(container);

        public GameItem? TakeOne(GameItem container) => _withdraw(container, 1).item;

        public bool PutBack(GameItem container, GameItem unit) => _deposit(container, unit);
    }
}
