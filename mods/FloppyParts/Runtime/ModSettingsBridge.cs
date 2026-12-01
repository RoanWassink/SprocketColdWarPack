using System.Reflection;
using BepInEx.Configuration;

namespace SprocketFloppyParts;

internal static class ModSettingsBridge
{
    private const string Author = "Nero";
    private const string DisplayName = "Floppy Parts";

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
            try { kbType?.GetMethod("RegisterModMetadata", BindingFlags.Public | BindingFlags.Static, null, new[] { typeof(string), typeof(string), typeof(string) }, null)?.Invoke(null, new object[] { Plugin.PluginGuid, Author, DisplayName }); } catch { }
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
                reg.Invoke(null, new object[] { Plugin.PluginGuid, entry, opt });
            }

            Func<bool> simOn = () => Plugin.SimulationEnabled.Value;
            Add(Plugin.SimulationEnabled, "Simulation", "Simulation enabled");
            Add(Plugin.SurfaceCollisionEnabled, "Simulation", "Surface collision", visibleWhen: simOn);
            Add(Plugin.HingedAttachmentsEnabled, "Simulation", "Hinged attachments", visibleWhen: simOn);
            Add(Plugin.MuzzleBlastEnabled, "Simulation", "Muzzle blast", visibleWhen: simOn);
            Add(Plugin.ExhaustAndVentAirflowEnabled, "Simulation", "Exhaust & vent airflow", visibleWhen: simOn);
            Add(Plugin.MaxSimulatedPlates, "Simulation", "Max simulated plates", step: 1f, advanced: true, visibleWhen: simOn);
            Add(Plugin.TrustUnknownGameBuild, "Compatibility", "Trust unknown game build", advanced: true, requiresRestart: true);
            Add(Plugin.AutoAdoptExpandedBallisticsLooks, "Compatibility", "Auto-adopt EB material looks", advanced: true);
            Add(Plugin.DetailedLogging, "Diagnostics", "Detailed logging");
        }
        catch (Exception ex) { Plugin.ModLog.LogWarning("[FloppyParts] Mod Settings registration skipped: " + ex.Message); }
    }
}
