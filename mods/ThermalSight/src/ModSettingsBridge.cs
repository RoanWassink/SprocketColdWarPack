using System;
using System.Reflection;
using BepInEx.Configuration;

namespace SprocketThermalSight;

internal static class ModSettingsBridge
{
    private const string OwnerId = "sprocket.thermalsight";

    internal static void Register()
    {
        try
        {
            Type? msType = null, optType = null;
            foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
            {
                msType ??= asm.GetType("SprocketKeybinds.ModSettings", false);
                optType ??= asm.GetType("SprocketKeybinds.SettingOptions", false);
                if (msType != null && optType != null) break;
            }
            if (msType == null || optType == null) return;
            var reg = msType.GetMethod("Register", BindingFlags.Public | BindingFlags.Static, null, new[] { typeof(string), typeof(ConfigEntryBase), optType }, null);
            if (reg == null) return;

            void Add(ConfigEntryBase? entry, string group, string label, float? step = null, bool advanced = false, Func<bool>? visibleWhen = null)
            {
                if (entry == null) return;
                var opt = Activator.CreateInstance(optType);
                if (opt == null) return;
                optType.GetProperty("Group")?.SetValue(opt, group);
                optType.GetProperty("Label")?.SetValue(opt, label);
                if (step.HasValue) optType.GetProperty("Step")?.SetValue(opt, step.Value);
                if (advanced) optType.GetProperty("Advanced")?.SetValue(opt, true);
                if (visibleWhen != null) optType.GetProperty("VisibleWhen")?.SetValue(opt, visibleWhen);
                reg.Invoke(null, new object[] { OwnerId, entry, opt });
            }

            Func<bool> on = () => Runtime.EnabledEntry?.Value ?? true;
            Func<bool> hudOn = () => on() && (NightHud.EnabledEntry?.Value ?? true);
            Func<bool> heatOn = () => on() && (HeatTracker.EnabledEntry?.Value ?? true);
            Func<bool> rfOn = () => Rangefinder.EnabledEntry?.Value ?? true;

            Add(Runtime.EnabledEntry, "General", "Enabled");
            Add(Runtime.CooldownSecondsEntry, "Sensor", "Cooled detector startup (s)", step: 1f, visibleWhen: on);

            Add(NightHud.EnabledEntry, "HUD", "Night/thermal HUD", visibleWhen: on);
            Add(Runtime.RemoveThermalVignetteEntry, "HUD", "Remove round eyepiece mask", visibleWhen: on);
            Add(NightHud.DrawReticleEntry, "HUD", "Draw HUD reticle", visibleWhen: hudOn);

            Add(HeatTracker.EnabledEntry, "Heat", "Dynamic vehicle heat model", visibleWhen: on);
            Add(HeatTracker.AmbientEntry, "Heat", "Ambient temperature (C)", step: 1f, visibleWhen: heatOn);
            Add(HeatTracker.HullContrastEntry, "Heat", "Cold hull contrast", step: 0.05f, visibleWhen: heatOn);
            Add(HeatTracker.FullScaleEntry, "Heat", "Full-scale temp rise (K)", step: 5f, advanced: true, visibleWhen: heatOn);
            Add(HeatTracker.EngineScaleEntry, "Heat", "Engine heat scale", step: 0.1f, advanced: true, visibleWhen: heatOn);
            Add(HeatTracker.ExhaustScaleEntry, "Heat", "Exhaust heat scale", step: 0.1f, advanced: true, visibleWhen: heatOn);
            Add(HeatTracker.BarrelScaleEntry, "Heat", "Barrel heat scale", step: 0.1f, advanced: true, visibleWhen: heatOn);
            Add(HeatTracker.WreckScaleEntry, "Heat", "Wreck heat scale", step: 0.1f, advanced: true, visibleWhen: heatOn);
            Add(HeatTracker.PollHzEntry, "Heat", "Heat poll rate (Hz)", step: 0.5f, advanced: true, visibleWhen: heatOn);
            Add(HeatTracker.MaxRangeEntry, "Heat", "Heat max range (m)", step: 100f, advanced: true, visibleWhen: heatOn);

            Add(Rangefinder.EnabledEntry, "Rangefinder", "Laser rangefinder enabled");
            Add(Rangefinder.MaximumEntry, "Rangefinder", "Max range (m)", step: 100f, visibleWhen: rfOn);
            Add(Rangefinder.CooldownEntry, "Rangefinder", "Cooldown (s)", step: 0.5f, visibleWhen: rfOn);

            Add(Runtime.DetailedLoggingEntry, "Diagnostics", "Detailed logging");
        }
        catch (Exception ex) { Plugin.Instance.Log.LogWarning("[Thermal] Mod Settings registration skipped: " + ex.Message); }
    }
}
