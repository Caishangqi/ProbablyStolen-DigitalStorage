using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using ProbablyStolen.DigitalStorage.Api.Integration;

namespace ProbablyStolen.DigitalStorage.Compat.ClientDemandHighlight;

internal static class ClientDemandPatches
{
    internal static Action? Invalidate { private get; set; }

    internal static void Register(IIntegrationRegistration registration)
    {
        var postfix = AccessTools.DeclaredMethod(typeof(ClientDemandPatches), nameof(AfterDemandChanged), Type.EmptyTypes);
        var clientPostfix = AccessTools.DeclaredMethod(typeof(ClientDemandPatches), nameof(AfterClientDemandChanged),
            new[] { typeof(StoreClient) });
        // The loader requires a literal typeof receiver for each Harmony lookup.
        var store = AccessTools.GetDeclaredMethods(typeof(PlayerStore));
        var map = AccessTools.GetDeclaredMethods(typeof(MapUIManager));
        var client = AccessTools.GetDeclaredMethods(typeof(StoreClient));
        var dialog = AccessTools.GetDeclaredMethods(typeof(DialogUIManager));
        var dialogue = AccessTools.GetDeclaredMethods(typeof(Dialogue));
        var bargain = AccessTools.GetDeclaredMethods(typeof(BargainUIManager));

        Add(store, nameof(PlayerStore.GetNextClient), typeof(void));
        Add(store, nameof(PlayerStore.SetupWaitingClient), typeof(void), typeof(string));
        Add(store, nameof(PlayerStore.DismissCurrentClient), typeof(void), typeof(bool), typeof(bool), typeof(bool));
        Add(store, nameof(PlayerStore.Reset), typeof(void));
        Add(map, nameof(MapUIManager.ActivateClientOutsideStore), typeof(void));
        Add(map, nameof(MapUIManager.DeactivateClientOutsideStore), typeof(void));
        Add(store, nameof(PlayerStore.SellItem), typeof(void), typeof(GameItem));
        Add(store, nameof(PlayerStore.OnItemBought), typeof(void), typeof(GameItem), typeof(int));
        Add(client, nameof(StoreClient.OnDealAccepted), typeof(void), typeof(Dialogue));
        Add(client, nameof(StoreClient.SetBarterOffer), typeof(void), typeof(BarterOffer));
        Add(dialog, nameof(DialogUIManager.StartDialogue), typeof(bool), typeof(Dialogue), typeof(bool));
        Add(dialog, nameof(DialogUIManager.ContinueConversation), typeof(void));
        Add(dialog, nameof(DialogUIManager.SelectChoice), typeof(void), typeof(int));
        Add(dialogue, nameof(Dialogue.ExecuteEndAction), typeof(void));
        Add(bargain, nameof(BargainUIManager.OfferMarkup), typeof(void), typeof(int));
        Add(bargain, nameof(BargainUIManager.Blackmail), typeof(void));
        Add(bargain, nameof(BargainUIManager.DemandBuyingDiscount), typeof(void), typeof(int));
        Add(bargain, nameof(BargainUIManager.ThreatenAug), typeof(void));

        void Add(IReadOnlyList<MethodInfo> methods, string name, Type returnType, params Type[] parameterTypes)
        {
            var target = FindTarget(methods, name, returnType, parameterTypes);
            registration.Patch(target, postfix: target?.DeclaringType == typeof(StoreClient) ? clientPostfix : postfix);
        }
    }

    internal static MethodInfo? FindTarget(IReadOnlyList<MethodInfo> methods, string name, Type returnType, Type[] parameterTypes)
    {
        MethodInfo? match = null;
        foreach (var method in methods)
        {
            if (method.Name != name || !method.IsPublic || method.IsStatic || method.IsGenericMethod ||
                method.ReturnType != returnType || !HasExactParameters(method, parameterTypes)) continue;
            if (match != null) return null;
            match = method;
        }

        return match;
    }

    private static bool HasExactParameters(MethodInfo method, Type[] expected)
    {
        var parameters = method.GetParameters();
        if (parameters.Length != expected.Length) return false;
        for (var index = 0; index < expected.Length; index++)
            if (parameters[index].ParameterType != expected[index]) return false;
        return true;
    }

    private static void AfterDemandChanged() => Invalidate?.Invoke();

    private static void AfterClientDemandChanged(StoreClient __instance)
    {
        var invalidate = Invalidate;
        if (invalidate != null && ReferenceEquals(__instance, PlayerStore.Instance?.currentClientInstance?.GetClientBlueprint()))
            invalidate();
    }
}
