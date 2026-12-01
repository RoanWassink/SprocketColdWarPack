using System;
using System.Reflection;
using BepInEx.Configuration;

namespace SprocketEmitter;

internal static class ModSettingsBridge
{
    private const string OwnerId = "sprocket.emitter";
    private const string Author = "Nero";
    private const string DisplayName = "Emitter";

    internal static void Register(Plugin p)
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

            void Add(ConfigEntryBase entry, string group, string label, float? step = null, bool advanced = false, bool requiresRestart = false)
            {
                var opt = Activator.CreateInstance(optType);
                if (opt == null) return;
                optType.GetProperty("Group")?.SetValue(opt, group);
                optType.GetProperty("Label")?.SetValue(opt, label);
                if (step.HasValue) optType.GetProperty("Step")?.SetValue(opt, step.Value);
                if (advanced) optType.GetProperty("Advanced")?.SetValue(opt, true);
                if (requiresRestart) optType.GetProperty("RequiresRestart")?.SetValue(opt, true);
                reg.Invoke(null, new object[] { OwnerId, entry, opt });
            }

            Add(p.MaxObjects, "Limits", "Max active objects", step: 4f, requiresRestart: true);
            Add(p.MaxLifetime, "Limits", "Max lifetime (s)", step: 1f);
            Add(p.UseNativeMaterial, "Visuals", "Use native rack material");
            Add(p.MaxCasts, "Limits", "Max raycasts per frame", step: 32f, advanced: true);
            Add(p.Slope, "Physics", "Max resting slope (deg)", step: 1f, advanced: true);
            Add(p.Friction, "Physics", "Sliding friction", step: 0.05f, advanced: true);
            Add(p.Detailed, "Diagnostics", "Detailed logging");
        }
        catch (Exception ex) { p.Log.LogWarning("[EMITTER] Mod Settings registration skipped: " + ex.Message); }
    }
}
