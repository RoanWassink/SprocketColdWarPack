using System.Reflection;
using BepInEx.Configuration;

namespace SprocketGunSights;

internal static class ModSettingsBridge
{
    private const string Author = "Nero";
    private const string DisplayName = "Gun Sights";

    internal static void Register(
        ConfigEntry<bool> enabled,
        ConfigEntry<bool> hideStockReticle,
        ConfigEntry<bool> defaultSightFollowsGun,
        ConfigEntry<bool> showAmmunition,
        ConfigEntry<float> referenceFov,
        ConfigEntry<float> minimumLinePixels,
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

            Add(enabled, "General", "Enabled", requiresRestart: true);
            Add(hideStockReticle, "General", "Hide stock reticle", visibleWhen: () => enabled.Value);
            Add(defaultSightFollowsGun, "View", "Default sight follows gun", visibleWhen: () => enabled.Value);
            Add(showAmmunition, "View", "Show ammunition", visibleWhen: () => enabled.Value);
            Add(referenceFov, "Optics", "Reference FOV (deg)", step: 1f, advanced: true, visibleWhen: () => enabled.Value);
            Add(minimumLinePixels, "Optics", "Minimum line width (px)", step: 0.1f, advanced: true, visibleWhen: () => enabled.Value);
            Add(detailedLogging, "Diagnostics", "Detailed logging");
        }
        catch (Exception ex) { Plugin.Log.LogWarning("[Gun sights] Mod Settings registration skipped: " + ex.Message); }
    }
}
