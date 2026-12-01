using System;
using System.Reflection;
using BepInEx.Configuration;

namespace SprocketEngineExpansion;

internal static class ModSettingsBridge
{
    private const string Author = "Nero";
    private const string DisplayName = "Engine Expansion";

    internal static void Register(
        ConfigEntry<bool> ecEnabled,
        ConfigEntry<bool> ecSpool,
        ConfigEntry<bool> ecFire,
        ConfigEntry<bool> ecExhaust,
        ConfigEntry<bool> ecAudio,
        ConfigEntry<double> ecAudioVol,
        ConfigEntry<bool> unlimitedAngle,
        ConfigEntry<double> transVol,
        ConfigEntry<double> shaftAngle,
        ConfigEntry<bool> ppModelEnabled,
        ConfigEntry<bool> ppCasing,
        ConfigEntry<Core.PowerpackTurboLayout> ppTurbo,
        ConfigEntry<bool> ppCollision,
        ConfigEntry<Core.PowerpackDriveshaftCollisionMode> ppDriveshaft,
        ConfigEntry<double> ppSize,
        ConfigEntry<double> ppLength,
        ConfigEntry<double> ppHeight,
        ConfigEntry<bool> detailed)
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

            Func<bool> ecOn = () => ecEnabled.Value;
            Add(ecEnabled, "Engine Character", "Engine character enabled");
            Add(ecSpool, "Engine Character", "Spool lag & fuel burn", visibleWhen: ecOn);
            Add(ecFire, "Engine Character", "Engine fire risk", visibleWhen: ecOn);
            Add(ecExhaust, "Engine Character", "Exhaust smoke & soot", visibleWhen: ecOn);
            Add(ecAudio, "Engine Character", "Turbine / diesel audio", visibleWhen: ecOn);
            Add(ecAudioVol, "Engine Character", "Audio volume", step: 0.05f, visibleWhen: () => ecOn() && ecAudio.Value);

            Add(unlimitedAngle, "Drivetrain", "Unlimited driveshaft angle");
            Add(transVol, "Drivetrain", "Transmission volume multiplier", step: 0.05f, advanced: true, requiresRestart: true);
            Add(shaftAngle, "Drivetrain", "Driveshaft angle multiplier", step: 0.1f, advanced: true, requiresRestart: true, visibleWhen: () => !unlimitedAngle.Value);

            Add(ppModelEnabled, "Powerpack", "Powerpack model enabled", requiresRestart: true);
            Add(ppCasing, "Powerpack", "Powerpack casing", requiresRestart: true, visibleWhen: () => ppModelEnabled.Value);
            Add(ppTurbo, "Powerpack", "Turbo layout", requiresRestart: true, visibleWhen: () => ppModelEnabled.Value);
            Add(ppCollision, "Powerpack", "Powerpack internal collision filter", advanced: true);
            Add(ppDriveshaft, "Powerpack", "Driveshaft collision mode", advanced: true, visibleWhen: () => ppCollision.Value);
            Add(ppSize, "Powerpack", "Model size factor", step: 0.05f, advanced: true, requiresRestart: true, visibleWhen: () => ppModelEnabled.Value);
            Add(ppLength, "Powerpack", "Model length factor", step: 0.05f, advanced: true, requiresRestart: true, visibleWhen: () => ppModelEnabled.Value);
            Add(ppHeight, "Powerpack", "Model height factor", step: 0.05f, advanced: true, requiresRestart: true, visibleWhen: () => ppModelEnabled.Value);

            Add(detailed, "Diagnostics", "Detailed logging");
        }
        catch (Exception ex) { Plugin.ModLog.LogWarning("Engine Expansion Mod Settings registration skipped: " + ex.Message); }
    }
}
