using System;
using System.Reflection;
using BepInEx.Configuration;

namespace SprocketFreeformFuelTank;

internal static class ModSettingsBridge
{
    private const string Author = "Nero";
    private const string DisplayName = "Freeform Fuel Tank";

    internal static void Register(
        ConfigEntry<float> fillEfficiency,
        ConfigEntry<bool> requireClosedMesh,
        ConfigEntry<float> fuelDensity,
        ConfigEntry<bool> detailedLogging)
    {
        try
        {
            Type? kbType = null, msType = null, optType = null;
            foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
            {
                kbType ??= asm.GetType("SprocketKeybinds.Keybinds", false);
                msType ??= asm.GetType("SprocketKeybinds.ModSettings", false);
                optType ??= asm.GetType("SprocketKeybinds.SettingOptions", false);
                if (kbType != null && msType != null && optType != null) break;
            }
            if (msType == null || optType == null) return;
            try { kbType?.GetMethod("RegisterModMetadata", BindingFlags.Public | BindingFlags.Static, null, new[] { typeof(string), typeof(string), typeof(string) }, null)?.Invoke(null, new object[] { Plugin.PluginGuid, Author, DisplayName }); } catch { }
            var reg = msType.GetMethod("Register", BindingFlags.Public | BindingFlags.Static, null, new[] { typeof(string), typeof(ConfigEntryBase), optType }, null);
            if (reg == null) return;

            void Add(ConfigEntryBase entry, string group, string label, float? step = null, bool advanced = false)
            {
                var opt = Activator.CreateInstance(optType);
                if (opt == null) return;
                optType.GetProperty("Group")?.SetValue(opt, group);
                optType.GetProperty("Label")?.SetValue(opt, label);
                if (step.HasValue) optType.GetProperty("Step")?.SetValue(opt, step.Value);
                if (advanced) optType.GetProperty("Advanced")?.SetValue(opt, true);
                reg.Invoke(null, new object[] { Plugin.PluginGuid, entry, opt });
            }

            Add(fillEfficiency, "Fuel Tank", "Fill efficiency", step: 0.05f);
            Add(requireClosedMesh, "Fuel Tank", "Require closed mesh");
            Add(fuelDensity, "Fuel Tank", "Fuel density (kg/L)", step: 0.01f, advanced: true);
            Add(detailedLogging, "Diagnostics", "Detailed logging");
        }
        catch (Exception ex) { Plugin.ModLog.LogWarning("[FreeformFuelTank] Mod Settings registration skipped: " + ex.Message); }
    }
}
