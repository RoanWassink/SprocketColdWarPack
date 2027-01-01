using HarmonyLib;
using Sprocket;
using Sprocket.ArtificialIntelligence;
using Sprocket.Orders;
using Sprocket.Vehicles;
using Sprocket.Vehicles.Control;
using UnityEngine;

namespace SprocketSmokeLaunchers;

// Tactical AI, AI Orders and Expedition all read this same commander contact list.
// Use the actual observer (including elevated observation) and never add physics blockers.
[HarmonyPatch(typeof(CommanderAI), nameof(CommanderAI.SlowTick), new[] {typeof(float)})]
internal static class SmokeVision
{
    private static readonly List<VehicleBehaviour> tanks = new();
    private static float refreshAt;

    internal static void Clear()
    {
        tanks.Clear();
        refreshAt = 0;
    }

    [HarmonyPriority(Priority.Last)]
    private static void Prefix(CommanderAI __instance) => Filter(__instance);
    private static void Postfix(CommanderAI __instance) => Filter(__instance);

    private static void Filter(CommanderAI commander)
    {
        try
        {
            if (!CloudPool.HasSmoke || commander.observerTransform == null) return;
            var buffer = commander.visibleTargets;
            var visible = buffer?.visible;
            if (buffer == null || visible == null || buffer.visibleCount <= 0 || buffer.visibleCount > visible.Length) return;
            if (Time.unscaledTime >= refreshAt)
            {
                tanks.Clear();
                foreach (var tank in UnityEngine.Object.FindObjectsOfType<VehicleBehaviour>())
                    if (tank != null) tanks.Add(tank);
                refreshAt = Time.unscaledTime + .5f;
            }
            var eye = commander.observerTransform.position;
            for (int i = buffer.visibleCount - 1; i >= 0; i--)
            {
                var contact = visible[i];
                if (contact == null || !contact.Valid) continue;
                foreach (var tank in tanks)
                {
                    if (tank == null || tank.WasCollected || !EntityID.FilterMatch(contact.EntityID,tank.ID)) continue;
                    if (CloudPool.Blocks(eye,tank.Position + Vector3.up * 1.5f))
                    {
                        // Preserve all pooled contact objects for the next native scan.
                        int last = buffer.visibleCount - 1;
                        visible[i] = visible[last];
                        visible[last] = contact;
                        buffer.visibleCount--;
                    }
                    break;
                }
            }
        }
        catch (Exception ex) { Runtime.Warn("AI visibility filter",ex); }
    }
}

// Tactical AI 0.1.5 reproduces the old three-shot loop internally. Route its
// optional defensive salvo through the same capacity and timing rules as player input.
internal static class TacticalSalvo
{
    internal static void Install(Harmony harmony)
    {
        var bridge = Type.GetType("SprocketTacticalAI.SmokeBridge, SprocketTacticalAI",false);
        var method = bridge?.GetMethod("TryFireAiSmokeSalvo",new[]{typeof(VehicleBehaviour),typeof(Action<string>)});
        if (method == null || !method.IsStatic || method.ReturnType != typeof(bool)) return;
        harmony.Patch(method, prefix:new HarmonyMethod(typeof(TacticalSalvo),nameof(Prefix)));
    }
    private static bool Prefix(VehicleBehaviour __0, ref bool __result)
    {
        __result = false;
        try { if (__0 != null && !__0.WasCollected && (__0.Flags & VehicleFlags.Enabled) != 0) __result = Runtime.TryFire(__0); }
        catch (Exception ex) { Runtime.Warn("Tactical AI salvo",ex); }
        return false;
    }
}
