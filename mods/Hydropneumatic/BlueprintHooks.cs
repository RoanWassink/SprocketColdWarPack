using HarmonyLib;
using Sprocket.Blueprints;
using Sprocket.Vehicles.Tracks;

namespace SprocketHydropneumatic;

internal static class Profiles
{
    private const int MaximumEntries = 1024;
    private sealed record Entry(TrackBlueprint Blueprint, HydroSettings Settings);
    private static readonly Dictionary<IntPtr, Entry> Entries = new();
    internal const string SaveKey = "sprocketHydropneumaticV1";

    internal static bool TryGet(TrackBlueprint blueprint, out HydroSettings settings)
    {
        if (Entries.TryGetValue(blueprint.Pointer, out var entry))
        {
            settings = entry.Settings;
            return true;
        }
        settings = null!;
        return false;
    }

    internal static HydroSettings Get(TrackBlueprint blueprint)
    {
        if (!Entries.TryGetValue(blueprint.Pointer, out var entry))
        {
            if (Entries.Count >= MaximumEntries) Entries.Clear();
            Entries[blueprint.Pointer] = entry = new(blueprint, new());
        }
        return entry.Settings;
    }

    internal static void Set(TrackBlueprint blueprint, HydroSettings settings)
    {
        if (!Entries.ContainsKey(blueprint.Pointer) && Entries.Count >= MaximumEntries) Entries.Clear();
        Entries[blueprint.Pointer] = new(blueprint, settings);
    }

    internal static void Remove(TrackBlueprint blueprint) => Entries.Remove(blueprint.Pointer);
}

[HarmonyPatch]
internal static class BlueprintHooks
{
    [HarmonyPostfix, HarmonyPatch(typeof(TrackBlueprint), nameof(TrackBlueprint.Save))]
    private static void Save(TrackBlueprint __instance, IBlueprintSerializer __0)
    {
        try
        {
            if (Profiles.TryGet(__instance, out var settings) && settings.Enabled && settings.IsValid())
                __0.AddValue(Profiles.SaveKey, settings.Serialize());
        }
        catch (Exception ex) { RuntimeHydro.Warn("Blueprint save", ex); }
    }

    [HarmonyPostfix, HarmonyPatch(typeof(TrackBlueprint), nameof(TrackBlueprint.Load))]
    private static void Load(TrackBlueprint __instance, IBlueprintDeserializer __0)
    {
        string? json;
        // Old/vanilla blueprints do not have the optional key.
        try { json = __0.GetString(Profiles.SaveKey); }
        catch { Profiles.Remove(__instance); return; }
        if (string.IsNullOrWhiteSpace(json)) { Profiles.Remove(__instance); return; }
        try { Profiles.Set(__instance, HydroSettings.Parse(json)); }
        catch (Exception ex) { Profiles.Remove(__instance); RuntimeHydro.Warn("Invalid saved hydro settings; vanilla selected", ex); }
    }

    [HarmonyPostfix, HarmonyPatch(typeof(Blueprint), nameof(Blueprint.Copy))]
    private static void Copy(Blueprint __0, Blueprint __1)
    {
        try
        {
            var source = __0.TryCast<TrackBlueprint>();
            var destination = __1.TryCast<TrackBlueprint>();
            if (source == null || destination == null) return;
            if (Profiles.TryGet(source, out var settings))
                Profiles.Set(destination, settings.Copy());
            else
                Profiles.Remove(destination);
        }
        catch (Exception ex) { RuntimeHydro.Warn("Blueprint copy", ex); }
    }
}
