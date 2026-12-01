using System.Reflection;
using BepInEx.Configuration;

namespace SprocketSmokeLaunchers;

internal static class ModSettingsBridge
{
    internal static void Register(ConfigEntry<bool> enabled, ConfigEntry<float> soundVolume, ConfigEntry<bool> detailedLogging)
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

            void Add(ConfigEntryBase entry, string group, string label, float? step = null, Func<bool>? visibleWhen = null)
            {
                var opt = Activator.CreateInstance(optType);
                if (opt == null) return;
                optType.GetProperty("Group")?.SetValue(opt, group);
                optType.GetProperty("Label")?.SetValue(opt, label);
                if (step.HasValue) optType.GetProperty("Step")?.SetValue(opt, step.Value);
                if (visibleWhen != null) optType.GetProperty("VisibleWhen")?.SetValue(opt, visibleWhen);
                reg.Invoke(null, new object[] { Plugin.Guid, entry, opt });
            }

            Add(enabled, "General", "Enabled");
            Add(soundVolume, "Audio", "Launch sound volume", step: 0.05f, visibleWhen: () => enabled.Value);
            Add(detailedLogging, "Diagnostics", "Detailed logging");
        }
        catch (Exception ex) { Plugin.Instance.Log.LogWarning("[Smoke] Mod Settings registration skipped: " + ex.Message); }
    }
}
