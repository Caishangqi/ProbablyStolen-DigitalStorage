using System;
using ProbablyStolen.DigitalStorage.Common.Domain.Network.Energy;
using ProbablyStolen.DigitalStorage.Common.Ports;

namespace ProbablyStolen.DigitalStorage.Platform.Energy;

/// <summary>
/// The energy buffer of a controller, kept in one private tag as an <see cref="EnergyBalanceRecord"/>.
/// </summary>
/// <remarks>
/// A missing tag is an empty balance: a machine that left the store has its tag removed. <c>GameItem.Clone</c> copies
/// the state but not the unique ID the record names, so a copy reads as empty. A malformed tag reads as unavailable
/// and is left as it is.
/// </remarks>
internal sealed class NativeEnergyBalance : IEnergyBalancePort
{
    internal const string Tag = "digital_storage.energy";
    private readonly GameItem _machine;
    private readonly Func<GameItem, bool>? _blocked;

    internal NativeEnergyBalance(GameItem machine, Func<GameItem, bool>? blocked = null)
    {
        _machine = machine ?? throw new ArgumentNullException(nameof(machine));
        _blocked = blocked;
    }

    /// <summary>Gets whether a tag key belongs to the energy balance, which is not part of an item's type.</summary>
    internal static bool IsEnergyTag(string key) => string.Equals(key, Tag, StringComparison.Ordinal);

    public bool TryRead(out long amount)
    {
        amount = 0;
        return _blocked?.Invoke(_machine) != true && TryRead(_machine, out amount);
    }

    public bool TryWrite(long expected, long replacement)
    {
        if (replacement < 0 || replacement > int.MaxValue || SaveManager.IsDecoding) return false;
        if (!TryRead(out var current) || current != expected) return false;
        if (replacement == current) return true;
        if (replacement == 0)
        {
            Clear(_machine);
        }
        else
        {
            var value = EnergyBalanceRecord.Encode(_machine.GetUniqueID(), replacement);
            _machine.ModifyTag(Tag, tag => tag.Enable().SetString(value), skipValidate: true);
        }

        return TryRead(_machine, out var written) && written == replacement;
    }

    /// <summary>Removes the balance; used when the machine leaves the store.</summary>
    internal static void Clear(GameItem machine)
    {
        if (machine.state?.dict is { } tags && tags.ContainsKey(Tag)) tags.Remove(Tag);
    }

    private static bool TryRead(GameItem machine, out long amount)
    {
        amount = 0;
        // Read the saved state directly: GetTagReadonly adds missing entries to the derived tag dictionary.
        if (machine.state?.dict is not { } tags) return false;
        if (!tags.TryGetValue(Tag, out var tag)) return true;
        if (tag == null || !tag.IsEnabled()) return false;
        return EnergyBalanceRecord.TryDecode(tag.GetString(), machine.uniqueId, out amount);
    }
}
