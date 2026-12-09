using ProbablyStolen.DigitalStorage.Api.Client;
using ProbablyStolen.DigitalStorage.Api.Integration;
using ProbablyStolen.DigitalStorage.Api.Registries;

namespace ProbablyStolen.DigitalStorage.Api.Content;

/// <summary>
/// Keys of the builtin registries. Contribute with
/// <c>DeferredRegister&lt;T&gt;.Create(batch.Registries, DigitalStorageRegistries.Customer, "my_mod")</c>; the
/// registry puts its entries into the game when the registries freeze.
/// </summary>
public static class DigitalStorageRegistries
{
    /// <summary>Gets the store customer registry; entries are added to the game's customer catalog.</summary>
    public static readonly ResourceKey<Registry<CustomerDefinition>> Customer =
        ResourceKey.CreateRegistryKey<CustomerDefinition>(Identifier.Parse(CustomerIdentity.RegistryId));

    /// <summary>Gets the module bay definition registry; an entry id must equal its definition id.</summary>
    public static readonly ResourceKey<Registry<ModuleBayDefinition>> ModuleBayDefinition =
        ResourceKey.CreateRegistryKey<ModuleBayDefinition>(Identifier.Parse("digital_storage:module_bay_definition"));

    /// <summary>Gets the module bay binding registry; each native item has at most one binding.</summary>
    public static readonly ResourceKey<Registry<ModuleBayBinding>> ModuleBayBinding =
        ResourceKey.CreateRegistryKey<ModuleBayBinding>(Identifier.Parse("digital_storage:module_bay_binding"));

    /// <summary>Gets the module bay provider registry; an entry id must equal its provider id.</summary>
    public static readonly ResourceKey<Registry<IModuleBayProvider>> ModuleBayProvider =
        ResourceKey.CreateRegistryKey<IModuleBayProvider>(Identifier.Parse("digital_storage:module_bay_provider"));

    /// <summary>
    /// Gets the registry of item features left out of stored item types; an entry's namespace must be its owner's id.
    /// </summary>
    public static readonly ResourceKey<Registry<VolatileItemFeature>> VolatileItemFeature =
        ResourceKey.CreateRegistryKey<VolatileItemFeature>(Identifier.Parse("digital_storage:volatile_item_feature"));

    /// <summary>Gets the named terminal group registry. The entry id names the group and belongs to the batch owner.</summary>
    public static readonly ResourceKey<Registry<TerminalActionGroupDefinition>> TerminalActionGroup =
        ResourceKey.CreateRegistryKey<TerminalActionGroupDefinition>(Identifier.Parse("digital_storage:terminal_action_group"));

    /// <summary>Gets the terminal action registry. The entry id names the action and belongs to the batch owner.</summary>
    public static readonly ResourceKey<Registry<TerminalActionDefinition>> TerminalAction =
        ResourceKey.CreateRegistryKey<TerminalActionDefinition>(Identifier.Parse("digital_storage:terminal_action"));

    /// <summary>Gets the inventory scope registry.</summary>
    public static readonly ResourceKey<Registry<InventoryScope>> InventoryScope =
        ResourceKey.CreateRegistryKey<InventoryScope>(Identifier.Parse("digital_storage:inventory_scope"));

    /// <summary>Gets the inventory target policy registry.</summary>
    public static readonly ResourceKey<Registry<InventoryTargetPolicy>> InventoryTargetPolicy =
        ResourceKey.CreateRegistryKey<InventoryTargetPolicy>(Identifier.Parse("digital_storage:inventory_target_policy"));

    /// <summary>Gets the inventory transfer policy registry.</summary>
    public static readonly ResourceKey<Registry<InventoryTransferPolicy>> InventoryTransferPolicy =
        ResourceKey.CreateRegistryKey<InventoryTransferPolicy>(Identifier.Parse("digital_storage:inventory_transfer_policy"));

    /// <summary>Gets the inventory ledger registry.</summary>
    public static readonly ResourceKey<Registry<InventoryLedger>> InventoryLedger =
        ResourceKey.CreateRegistryKey<InventoryLedger>(Identifier.Parse("digital_storage:inventory_ledger"));
}
