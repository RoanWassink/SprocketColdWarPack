using System.Reflection;
using BepInEx.Configuration;

namespace SprocketTelescopicMast;

internal static class ModSettingsBridge
{
    private const string Author = "Nero";
    private const string DisplayName = "Telescopic Mast";

    internal static void Register(
        ConfigEntry<bool> enabled,
        ConfigEntry<float> stroke,
        ConfigEntry<float> speed,
        ConfigEntry<bool>? detailedLogging)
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
            try { kbType?.GetMethod("RegisterModMetadata", BindingFlags.Public | BindingFlags.Static, null, new[] { typeof(string), typeof(string), typeof(string) }, null)?.Invoke(null, new object[] { Plugin.ModGuid, Author, DisplayName }); } catch { }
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
                reg.Invoke(null, new object[] { Plugin.ModGuid, entry, opt });
            }

            Add(enabled, "General", "Enabled");
            Add(stroke, "Mechanism", "Stroke (m)", step: 0.05f, visibleWhen: () => enabled.Value);
            Add(speed, "Mechanism", "Speed (m/s)", step: 0.05f, visibleWhen: () => enabled.Value);
            Add(detailedLogging, "Diagnostics", "Detailed logging");
        }
        catch (Exception ex) { Plugin.Instance.Log.LogWarning("[Mast] Mod Settings registration skipped: " + ex.Message); }
    }
}
