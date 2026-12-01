using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using ProbablyStolen.DigitalStorage.Api.Registries;
using ProbablyStolen.DigitalStorage.Client.Terminal.Features.Stacking;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage;

using ProbablyStolen.DigitalStorage.Platform.Client;
using ProbablyStolen.DigitalStorage.Platform.Storage;
using ProbablyStolen.DigitalStorage.Platform.Diagnostics;

namespace ProbablyStolen.DigitalStorage.Platform.Content;

internal sealed class StorageContentRegistration : IDisposable
{
    private readonly CategoryLog _log;
    private readonly ItemContentService _service;
    private readonly RegistryManager _manager = new();
    private readonly Registry<FactoryBinding> _factories;
    private ModItemDirectory? _directory;
    private bool _enabled;
    private bool _disposed;
    private int _threadId;

    internal StorageContentRegistration(TerminalItem terminal, DriveItem drive, StorageCellItem cell,
        ControllerItem controller, StorageComponentFactory component, MaterialItem housing,
        CellWorkbenchItem workbench, CellModuleFactory modules, TerminalModuleFactory terminalModules, IoPortItem ioPort,
        IOBusItem importBus, IOBusItem exportBus, BusModuleFactory busModules, ItemContentService service, CategoryLog log)
    {
        _log = log ?? throw new ArgumentNullException(nameof(log));
        _service = service ?? throw new ArgumentNullException(nameof(service));
        var registryId = Identifier.Parse("digital_storage:item_factories");
        _manager.NewRegistry += e => e.Create<FactoryBinding>(registryId);
        var deferred = DeferredRegister<FactoryBinding>.Create(_manager, registryId);
        var order = 0;
        void Add(string id, Func<GameItem> factory)
        {
            var index = order++;
            deferred.Register<FactoryBinding>(id,
                () => new FactoryBinding(id, index, factory));
        }
        Add(TerminalItem.ItemId, () => Create(terminal.Create));
        Add(DriveItem.ItemId, () => Create(drive.Create));
        Add(ControllerItem.ItemId, () => Create(controller.Create));
        Add(MaterialItem.ItemId, () => Create(housing.Create));
        Add(CellWorkbenchItem.ItemId, () => Create(workbench.Create));
        Add(CellUpgradeInventory.TypeLimitId, () => Create(modules.CreateTypeLimit));
        Add(CellUpgradeInventory.EqualDistributionId, () => Create(modules.CreateEqualDistribution));
        Add(StackingModule.ModuleId, () => Create(terminalModules.CreateStackDisplay));
        foreach (var tier in StorageCellTier.All)
        {
            Func<GameItem> createComponent = () => Create(() => component.Create(tier));
            Add(tier.ComponentId, createComponent);
            Add(tier.CellId, () => Create(() => cell.Create(tier, createComponent)));
        }
        Add(IoPortItem.ItemId, () => Create(ioPort.Create));
        Add(IOBusDefinition.ImportItemId, () => Create(importBus.Create));
        Add(BusModuleFactory.SlotExpansionId, () => Create(busModules.CreateSlotExpansion));
        Add(IOBusDefinition.ExportItemId, () => Create(exportBus.Create));
        _manager.CreateRegistries();
        _manager.RegisterEntries();
        _manager.Freeze();
        _factories = _manager.Get<FactoryBinding>(registryId);
    }

    private sealed class FactoryBinding
    {
        internal FactoryBinding(string id, int order, Func<GameItem> factory) { Key = id; Order = order; Value = factory; }
        internal string Key { get; }
        internal int Order { get; }
        internal Func<GameItem> Value { get; }
    }

    private GameItem Create(Func<GameItem> factory)
    {
        var item = factory();
        _service.Initialize(item);
        item.onItemTargetThisFunc += (source, target) =>
        {
            if (source?.identifier == "module_bay_expansion_kit") _service.Changed(target);
        };
        if (StorageCellTier.FromCellId(item.identifier) != null || item.identifier == MaterialItem.ItemId)
            CellContentWindow.RefreshTitle(item);
        item.onLoaded += loaded =>
        {
            if (!_enabled || _disposed) return;
            _service.Loaded(loaded);
        };
        return item;
    }

    internal void Enable()
    {
        if (_disposed)
        {
            throw new ObjectDisposedException(nameof(StorageContentRegistration));
        }

        if (_enabled)
        {
            return;
        }

        _threadId = Thread.CurrentThread.ManagedThreadId;
        _enabled = true;
        ModHook.OnModItemDirectoryInit += Register;
    }

    internal void Register(ModItemDirectory directory)
    {
        if (!_enabled)
        {
            return;
        }

        if (Thread.CurrentThread.ManagedThreadId != _threadId)
        {
            _log.Error("item_registration_rejected", "item registration rejected outside the enabling thread.");
            return;
        }

        if (directory == null || directory.factoryDictionary == null)
        {
            _log.Error("item_directory_unavailable", "item directory is unavailable.");
            return;
        }

        // Native Add can remove another directory's entry. Preflight the entire group first.
        foreach (var entry in _factories.Entries.OrderBy(entry => entry.Value.Order))
        {
            var binding = entry.Value;
            var ownedHere = ReferenceEquals(_directory, directory) &&
                directory.factoryDictionary.TryGetValue(binding.Key, out var local) && ReferenceEquals(local, binding.Value);
            if ((DirectoryMaster.Has<GameItem>(binding.Key) &&
                 !(ownedHere && ReferenceEquals(DirectoryMaster.GetFactory<GameItem>(binding.Key), binding.Value))) ||
                (directory.Has(binding.Key) && !ownedHere))
            {
                _log.Error("item_identifier_collision", $"item identifier collision: {binding.Key}.");
                return;
            }
        }

        var added = new List<FactoryBinding>();
        try
        {
            foreach (var entry in _factories.Entries.OrderBy(entry => entry.Value.Order))
            {
                var binding = entry.Value;
                if (directory.factoryDictionary.TryGetValue(binding.Key, out var existing) && ReferenceEquals(existing, binding.Value))
                {
                    continue;
                }

                // Track the attempted entry as well: a virtual Add may insert and then throw.
                added.Add(binding);
                if (!directory.Add(binding.Key, binding.Value) ||
                    !directory.factoryDictionary.TryGetValue(binding.Key, out var actual) || !ReferenceEquals(actual, binding.Value))
                {
                    throw new InvalidOperationException($"Item registration failed: {binding.Key}.");
                }
            }

            _directory = directory;
            _log.Info("content_factories_registered", "content factories registered.");
        }
        catch (Exception error)
        {
            for (var index = added.Count - 1; index >= 0; index--)
            {
                var binding = added[index];
                if (directory.factoryDictionary.TryGetValue(binding.Key, out var actual) && ReferenceEquals(actual, binding.Value))
                {
                    directory.Remove(binding.Key);
                }
            }

            _log.Error("content_group_failed", $"content group registration failed ({error.GetType().Name}).");
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _enabled = false;
        _disposed = true;
        ModHook.OnModItemDirectoryInit -= Register;
        _manager.Dispose();
        // Native types may already be referenced by saved or placed items; keep them registered.
    }
}
