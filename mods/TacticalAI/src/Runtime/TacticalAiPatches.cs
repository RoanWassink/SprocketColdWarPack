using HarmonyLib;
using Sprocket.ArtificialIntelligence;
using Sprocket.Orders;
using Sprocket.Vehicles;
using Sprocket.Vehicles.Orders.Construction;
using UnityEngine;

namespace SprocketTacticalAI;

/// <summary>
/// Harmony patches for SprocketTacticalAI.
/// Every target method is verified unique (ICF = 1, non-trivial body) in GameAssembly dump 26757044:
/// - VehicleOrderConstruction.SelectConstructAndApply (RVA 0x202BC60, Len 0x11A, ICF=1)
/// - CommanderAI.Order                                (RVA 0x20194A0, Len 0x5A1, ICF=1)
/// - CommanderAI.UpdateFormationTasks                 (RVA 0x20187B0, Len 0x471, ICF=1)
/// - DriverAI.Step                                    (RVA 0x201D8E0, Len 0x1633, ICF=1)
/// - CommanderAI.SlowTick                             (RVA 0x2017270, Len 0xAC0, ICF=1)
/// </summary>
[HarmonyPatch(typeof(VehicleOrderConstruction), nameof(VehicleOrderConstruction.SelectConstructAndApply))]
internal static class PlayerCommandObserverPatch
{
    private static void Prefix(IVehicleBehaviour __0, Il2CppSystem.Collections.Generic.List<IOrderReceiver> __2)
    {
        try { TacticalAiController.ObservePlayerCommandIngress(__0, __2); }
        catch { }
    }
}

[HarmonyPatch(typeof(CommanderAI), nameof(CommanderAI.Order))]
internal static class CommanderOrderGuardPatch
{
    private static bool Prefix(CommanderAI __instance, Order __0)
    {
        try { return TacticalAiController.OnCommanderOrderPrefix(__instance, __0); }
        catch { return true; }
    }
}

[HarmonyPatch(typeof(CommanderAI), nameof(CommanderAI.UpdateFormationTasks))]
internal static class CommanderFormationGuardPatch
{
    private static bool Prefix(CommanderAI __instance)
    {
        try { return !TacticalAiController.ControlsCommander(__instance); }
        catch { return true; }
    }
}

[HarmonyPatch(typeof(DriverAI), nameof(DriverAI.Step), new[] { typeof(float), typeof(DriverUpdateFlags) })]
internal static class DriverReversePolicyPatch
{
    private static void Prefix(DriverAI __instance, DriverUpdateFlags __1, out bool? __state)
    {
        __state = null;
        try
        {
            if (!TacticalAiController.TryOverrideDriverReverse(__instance, __1, out var desired))
                return;
            if (__instance.reverseAllowed == desired) return;
            __state = __instance.reverseAllowed;
            __instance.reverseAllowed = desired;
        }
        catch { }
    }

    private static void Finalizer(DriverAI __instance, bool? __state)
    {
        try
        {
            if (__state.HasValue && __instance != null && !__instance.WasCollected)
                __instance.reverseAllowed = __state.Value;
        }
        catch { }
    }
}

[HarmonyPatch(typeof(CommanderAI), nameof(CommanderAI.SlowTick), new[] { typeof(float) })]
internal static class CommanderElevatedVisionPatch
{
    private static void Prefix(CommanderAI __instance, out Transform? __state)
    {
        __state = null;
        try { __state = TacticalAiController.TrySubstituteElevatedObserver(__instance); }
        catch { }
    }

    private static void Finalizer(CommanderAI __instance, Transform? __state)
    {
        try
        {
            if (__state != null && __instance != null && !__instance.WasCollected)
                __instance.observerTransform = __state;
        }
        catch { }
    }
}
