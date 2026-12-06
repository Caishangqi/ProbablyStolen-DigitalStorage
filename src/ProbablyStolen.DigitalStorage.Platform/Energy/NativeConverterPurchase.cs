using System;
using System.Reflection;

namespace ProbablyStolen.DigitalStorage.Platform.Energy;

internal enum ConverterPurchase
{
    Refused,
    Delivered,
    Uncertain
}

/// <summary>Checks the cash and reactor debits of one native daytime supply.</summary>
internal static class NativeConverterPurchase
{
    private const BindingFlags PublicStatic = BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly;
    private static readonly MethodInfo? StoreEnergy = typeof(ReactorHelper).GetMethod("GetStoreEnergy", PublicStatic,
        null, Type.EmptyTypes, null);
    private static readonly FieldInfo? StoreEnergyFrame = typeof(ReactorHelper).GetField("storeEnergyFrame",
        BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.DeclaredOnly);
    private static readonly Func<int>? ReactorEnergy = StoreEnergy?.ReturnType == typeof(int)
        ? (Func<int>)StoreEnergy.CreateDelegate(typeof(Func<int>)) : null;

    internal static bool IsPaused => CurrentConverterHelper.isNightCycle || EnergyCycleHooks.InNight ||
        EndOfDayUIManager.Instance is { IsOpen: true } || IsDayEndTransition();

    private static bool IsDayEndTransition()
    {
        // The saving label stays active after Escape hides the tablet and until the game settles the quote.
        var storeUi = StoreUIManager.Instance;
        var saving = storeUi == null ? null : storeUi.savingTMP;
        return saving != null && saving.gameObject.activeSelf;
    }

    internal static ConverterPurchase Buy(GameItem source, PlayerStore store, int amount)
    {
        if (IsPaused || SaveManager.IsDecoding || !ReferenceEquals(PlayerStore.Instance, store))
            return ConverterPurchase.Refused;
        if ((StoreEnergy != null || StoreEnergyFrame != null) &&
            (ReactorEnergy == null || StoreEnergyFrame?.FieldType != typeof(int) || StoreEnergyFrame.IsInitOnly))
            return ConverterPurchase.Uncertain;

        var reactor = ReadReactorEnergy();
        if (reactor < 0) return ConverterPurchase.Uncertain;
        var reactorDebit = Math.Min(amount, reactor);
        var cashUnits = amount - reactorDebit;
        var rate = CurrentConverterHelper.GetRate(source);
        if (!(rate > 0) || float.IsInfinity(rate) || cashUnits * rate >= int.MaxValue)
            return ConverterPurchase.Refused;
        var fee = CurrentConverterHelper.ToCredits(cashUnits, rate);
        var cash = store.playerCash;
        if (fee < 0 || cash < fee || IsPaused) return ConverterPurchase.Refused;

        var supplied = CurrentConverterHelper.Supply(source, amount);
        var cashTaken = (long)cash - store.playerCash;
        var reactorTaken = (long)reactor - (ReactorEnergy?.Invoke() ?? 0);
        if (!ReferenceEquals(PlayerStore.Instance, store) || IsPaused) return ConverterPurchase.Uncertain;
        if (supplied && cashTaken == fee && reactorTaken == reactorDebit) return ConverterPurchase.Delivered;
        if (!supplied && cashTaken == 0 && reactorTaken == 0) return ConverterPurchase.Refused;
        return ConverterPurchase.Uncertain;
    }

    private static int ReadReactorEnergy()
    {
        if (ReactorEnergy == null) return 0;
        // A move or ownership change can leave the native quote cached in the same frame. Compare fresh totals
        // around Supply, which ignores the amount DrawStoreEnergy actually took.
        StoreEnergyFrame!.SetValue(null, -1);
        return ReactorEnergy();
    }
}
