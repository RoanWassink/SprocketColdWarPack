using System;
using System.Reflection;
using BepInEx.Configuration;

namespace SprocketCarouselAutoloader;

internal static class ModSettingsBridge
{
    private const string Author = "Nero";
    private const string DisplayName = "Carousel Autoloader";

    internal static void Register(
        ConfigEntry<bool> audioEnabled,
        ConfigEntry<bool> nativeCookoff,
        ConfigEntry<bool> ownRounds,
        ConfigEntry<CarouselVisualModel> carouselModel,
        ConfigEntry<bool> carouselLift,
        ConfigEntry<double> turnSeconds,
        ConfigEntry<bool> hudEnabled,
        ConfigEntry<string> hudPlacement,
        ConfigEntry<string> hudCorner,
        ConfigEntry<float> hudOffsetX,
        ConfigEntry<float> hudOffsetY,
        ConfigEntry<bool> beltEnabled,
        ConfigEntry<double> beltMaxCalibre,
        ConfigEntry<double> beltMaxRpm,
        ConfigEntry<double> stackedCycleFactor,
        ConfigEntry<double> revolverCycleFactor,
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
            try { kbType?.GetMethod("RegisterModMetadata", BindingFlags.Public | BindingFlags.Static, null, new[] { typeof(string), typeof(string), typeof(string) }, null)?.Invoke(null, new object[] { Plugin.Guid, Author, DisplayName }); } catch { }
            var reg = msType.GetMethod("Register", BindingFlags.Public | BindingFlags.Static, null, new[] { typeof(string), typeof(ConfigEntryBase), optType }, null);
            if (reg == null) return;

            void Add(ConfigEntryBase entry, string group, string label, float? step = null, bool advanced = false, bool requiresRestart = false, Func<bool>? visibleWhen = null)
            {
                var opt = Activator.CreateInstance(optType);
                if (opt == null) return;
                optType.GetProperty("Group")?.SetValue(opt, group);
                optType.GetProperty("Label")?.SetValue(opt, label);
                if (step.HasValue) optType.GetProperty("Step")?.SetValue(opt, step.Value);
                if (advanced) optType.GetProperty("Advanced")?.SetValue(opt, true);
                if (requiresRestart) optType.GetProperty("RequiresRestart")?.SetValue(opt, true);
                if (visibleWhen != null) optType.GetProperty("VisibleWhen")?.SetValue(opt, visibleWhen);
                reg.Invoke(null, new object[] { Plugin.Guid, entry, opt });
            }

            Add(audioEnabled, "Audio & Damage", "Autoloader reload audio", requiresRestart: true);
            Add(nativeCookoff, "Audio & Damage", "Native ammo cookoff", requiresRestart: true);
            Add(Plugin.MinimumSpallGrams, "Audio & Damage", "Minimum fragment weight (g)", step: 1f);

            Add(ownRounds, "Visuals", "True-size shell models");
            Add(carouselModel, "Visuals", "Carousel basket model");
            Add(carouselLift, "Visuals", "Show cassette lift");
            Add(turnSeconds, "Visuals", "Carousel turn duration (s)", step: 0.05f, advanced: true);

            Add(hudEnabled, "HUD", "Autoloader HUD enabled", requiresRestart: true);
            Add(hudPlacement, "HUD", "HUD placement", requiresRestart: true, visibleWhen: () => hudEnabled.Value);
            Add(hudCorner, "HUD", "HUD corner", requiresRestart: true, visibleWhen: () => hudEnabled.Value);
            Add(hudOffsetX, "HUD", "HUD offset X", step: 4f, advanced: true, requiresRestart: true, visibleWhen: () => hudEnabled.Value);
            Add(hudOffsetY, "HUD", "HUD offset Y", step: 4f, advanced: true, requiresRestart: true, visibleWhen: () => hudEnabled.Value);

            Add(beltEnabled, "Balance", "Belt feed box enabled", advanced: true);
            Add(beltMaxCalibre, "Balance", "Belt max calibre (mm)", step: 1f, advanced: true, visibleWhen: () => beltEnabled.Value);
            Add(beltMaxRpm, "Balance", "Belt max RPM", step: 25f, advanced: true, visibleWhen: () => beltEnabled.Value);
            Add(stackedCycleFactor, "Balance", "Stacked carousel cycle factor", step: 0.05f, advanced: true);
            Add(revolverCycleFactor, "Balance", "Revolver cycle factor", step: 0.05f, advanced: true);

            Add(detailedLogging, "Diagnostics", "Detailed logging");
        }
        catch (Exception ex) { Plugin.ModLog.LogWarning("[Carousel] Mod Settings registration skipped: " + ex.Message); }
    }
}
