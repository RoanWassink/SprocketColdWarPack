using System.Reflection;
using BepInEx.Configuration;

namespace SprocketColdWarExpansionPack;

internal static class ModSettingsBridge
{
    private const string OwnerId = "sprocket.coldwarexpansionpack";
    private const string Author = "Nero";
    private const string DisplayName = "Cold War Expansion Pack";

    internal static void Register(ConfigEntry<bool> enabled, ConfigEntry<bool> detailedLogging)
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

            void Add(ConfigEntryBase entry, string group, string label, bool requiresRestart = false)
            {
                var opt = Activator.CreateInstance(optType);
                if (opt == null) return;
                optType.GetProperty("Group")?.SetValue(opt, group);
                optType.GetProperty("Label")?.SetValue(opt, label);
                if (requiresRestart) optType.GetProperty("RequiresRestart")?.SetValue(opt, true);
                reg.Invoke(null, new object[] { OwnerId, entry, opt });
            }

            Add(enabled, "General", "Enabled", requiresRestart: true);
            Add(detailedLogging, "Diagnostics", "Detailed logging");
        }
        catch (Exception ex) { Plugin.ModLog.LogWarning("[CWEP] Mod Settings registration skipped: " + ex.Message); }
    }
}
