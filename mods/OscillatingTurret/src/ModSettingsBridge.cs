using System;
using System.Reflection;
using BepInEx.Configuration;

namespace SprocketOscillatingTurret;

internal static class ModSettingsBridge
{
    private const string Author = "Nero";
    private const string DisplayName = "Oscillating Turret";

    internal static void Register(ConfigEntry<bool>? compactPivotHousing)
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
            try { kbType?.GetMethod("RegisterModMetadata", BindingFlags.Public | BindingFlags.Static, null, new[] { typeof(string), typeof(string), typeof(string) }, null)?.Invoke(null, new object[] { PluginInfo.Guid, Author, DisplayName }); } catch { }
            var reg = msType.GetMethod("Register", BindingFlags.Public | BindingFlags.Static, null, new[] { typeof(string), typeof(ConfigEntryBase), optType }, null);
            if (reg == null) return;

            void Add(ConfigEntryBase? entry, string group, string label, float? step = null, bool advanced = false, bool requiresRestart = false, Func<bool>? visibleWhen = null)
            {
                if (entry == null) return;
                var opt = Activator.CreateInstance(optType);
                if (opt == null) return;
                optType.GetProperty("Group")?.SetValue(opt, group);
                optType.GetProperty("Label")?.SetValue(opt, label);
                if (step.HasValue) optType.GetProperty("Step")?.SetValue(opt, step.Value);
                if (advanced) optType.GetProperty("Advanced")?.SetValue(opt, true);
                if (requiresRestart) optType.GetProperty("RequiresRestart")?.SetValue(opt, true);
                if (visibleWhen != null) optType.GetProperty("VisibleWhen")?.SetValue(opt, visibleWhen);
                reg.Invoke(null, new object[] { PluginInfo.Guid, entry, opt });
            }

            Add(Plugin.EnabledSetting, "General", "Enabled", requiresRestart: true);
            Add(Plugin.VisualRotateSetting, "Visual", "Rotate ring model");
            Add(compactPivotHousing, "Visual", "Compact pivot housing", requiresRestart: true);
            Add(Plugin.VisualRollSetting, "Visual", "Ring model roll (deg)", step: 5f, advanced: true, visibleWhen: () => Plugin.VisualRotateSetting?.Value ?? true);
            Add(HeavyTrunnion.TorqueEntry, "Heavy Trunnion", "Torque multiplier", step: 0.1f, advanced: true);
            Add(HeavyTrunnion.MassEntry, "Heavy Trunnion", "Extra mass (kg)", step: 25f, advanced: true);
            Add(HeavyTrunnion.CostEntry, "Heavy Trunnion", "Cost multiplier", step: 0.1f, advanced: true);
            Add(HeavyTrunnion.DistanceEntry, "Heavy Trunnion", "Max distance factor", step: 0.1f, advanced: true);
            Add(Diagnostics.DetailedEntry, "Diagnostics", "Detailed logging");
        }
        catch (Exception ex) { Plugin.Warn("Mod Settings registration skipped: " + ex.Message); }
    }
}
