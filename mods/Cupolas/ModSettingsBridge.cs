using System;
using System.Reflection;
using BepInEx.Configuration;

namespace SprocketCupolas;

internal static class ModSettingsBridge
{
    private const string OwnerId = "sprocket.cupolas";
    private const string Author = "Nero";
    private const string DisplayName = "Cupolas";

    internal static void Register(ConfigEntry<bool> detailedLogging)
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
            var opt = Activator.CreateInstance(optType);
            if (opt == null) return;
            optType.GetProperty("Group")?.SetValue(opt, "Diagnostics");
            optType.GetProperty("Label")?.SetValue(opt, "Detailed logging");
            optType.GetProperty("Advanced")?.SetValue(opt, true);
            reg.Invoke(null, new object[] { OwnerId, detailedLogging, opt });
        }
        catch (Exception ex) { Plugin.Instance.Log.LogWarning("[Cupola] Mod Settings registration skipped: " + ex.Message); }
    }
}
