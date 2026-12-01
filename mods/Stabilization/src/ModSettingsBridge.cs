using System;
using System.Reflection;
using BepInEx.Configuration;

namespace SprocketStabilization;

internal static class ModSettingsBridge
{
    private const string OwnerId = "sprocket.stabilization";
    private const string Author = "Nero";
    private const string DisplayName = "Stabilization";

    internal static void Register()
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
            try { kbType?.GetMethod("RegisterModMetadata", BindingFlags.Public | BindingFlags.Static, null, new[] { typeof(string), typeof(string), typeof(string) }, null)?.Invoke(null, new object[] { OwnerId, Author, DisplayName }); } catch { }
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

            Func<bool> enabled = () => Plugin.StabilizerEnabled?.Value ?? true;
            Func<bool> realistic = () => enabled() && (Plugin.RealisticLimits?.Value ?? true) && !(Plugin.OverrideRateLimits?.Value ?? false);
            Func<bool> overrideRates = () => enabled() && (Plugin.OverrideRateLimits?.Value ?? false);

            Add(Plugin.StabilizerEnabled, "Stabilizer", "Enabled");
            Add(Plugin.RealisticLimits, "Stabilizer", "Realistic limits", visibleWhen: enabled);
            Add(Plugin.HorizontalMaxTraverseRate, "Stabilizer", "Horizontal max traverse (deg/s)", step: 1f, visibleWhen: realistic);
            Add(Plugin.ElevationMaxTraverseRate, "Stabilizer", "Elevation max traverse (deg/s)", step: 0.5f, visibleWhen: realistic);
            Add(Plugin.ResponseTimeSeconds, "Stabilizer", "Response time (s)", step: 0.05f, visibleWhen: realistic);
            Add(Plugin.OverrideRateLimits, "Stabilizer", "Override rate limits", visibleWhen: enabled);
            Add(Plugin.BoostTorqueMultiplier, "Stabilizer", "Torque multiplier", step: 5f, advanced: true, visibleWhen: enabled);
            Add(Plugin.BoostMaxTraverseRate, "Stabilizer", "Override max traverse (deg/s)", step: 5f, advanced: true, visibleWhen: overrideRates);
            Add(Plugin.BoostMaxAcceleration, "Stabilizer", "Override max acceleration", step: 50f, advanced: true, visibleWhen: overrideRates);
            Add(Plugin.BoostMaxBrakeAcceleration, "Stabilizer", "Override max brake acceleration", step: 50f, advanced: true, visibleWhen: overrideRates);
            Add(Plugin.DetailedLogging, "Diagnostics", "Detailed logging");
        }
        catch (Exception ex) { Plugin.ModLog.LogWarning("[Stabilizer] Mod Settings registration skipped: " + ex.Message); }
    }
}
