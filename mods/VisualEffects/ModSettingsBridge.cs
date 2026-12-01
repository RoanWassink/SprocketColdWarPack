using System;
using System.Reflection;
using BepInEx.Configuration;

namespace SprocketVisualEffects;

internal static class ModSettingsBridge
{
    private const string OwnerId = "sprocket.visualeffects";
    private const string Author = "Nero";
    private const string DisplayName = "Visual Effects";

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
                reg.Invoke(null, new object[] { OwnerId, entry, opt });
            }

            Func<bool> on = () => p.Enabled.Value;
            Func<bool> impOn = () => on() && p.ImpactsEnabled.Value;

            // Muzzle & General
            Add(p.Enabled, "Muzzle & General", "Visual effects enabled");
            Add(p.Multiplier, "Muzzle & General", "Muzzle scale multiplier", step: 0.05f, visibleWhen: on);
            Add(p.MuzzleLight, "Muzzle & General", "Muzzle flash light", visibleWhen: on);
            Add(p.MuzzleFireIntensity, "Muzzle & General", "Muzzle fire intensity", step: 0.1f, visibleWhen: on);
            Add(p.MuzzleSparks, "Muzzle & General", "Muzzle sparks", visibleWhen: on);
            Add(p.MuzzleShockwave, "Muzzle & General", "Muzzle shockwave", visibleWhen: on);
            Add(p.GroundDust, "Muzzle & General", "Ground dust ring", visibleWhen: on);
            Add(p.WindSpeed, "Muzzle & General", "Wind speed (m/s)", step: 0.5f, visibleWhen: on);
            Add(p.WindDirection, "Muzzle & General", "Wind direction (deg)", step: 15f, visibleWhen: on);

            // Smoke & Dust
            Add(p.SmokeAmount, "Smoke & Dust", "Smoke amount", step: 0.1f, visibleWhen: on);
            Add(p.SmokeSize, "Smoke & Dust", "Smoke puff size", step: 0.1f, visibleWhen: on);
            Add(p.SmokeLifetime, "Smoke & Dust", "Smoke lifetime", step: 0.1f, visibleWhen: on);
            Add(p.SmokeBrightness, "Smoke & Dust", "Smoke brightness", step: 0.05f, visibleWhen: on);
            Add(p.DustAmount, "Smoke & Dust", "Ground dust amount", step: 0.1f, visibleWhen: on);

            // Impacts
            Add(p.ImpactsEnabled, "Impacts", "Impact effects enabled", visibleWhen: on);
            Add(p.ImpactSparks, "Impacts", "Impact sparks", visibleWhen: impOn);
            Add(p.ImpactShockwaves, "Impacts", "Impact shockwaves", visibleWhen: impOn);
            Add(p.ImpactLights, "Impacts", "Impact flash lights", visibleWhen: impOn);
            Add(p.CookoffEffects, "Impacts", "Ammo cookoff effects", visibleWhen: impOn);
            Add(p.ImpactScaleMultiplier, "Impacts", "Impact scale multiplier", step: 0.1f, visibleWhen: impOn);
            Add(p.SparkIntensity, "Impacts", "Spark intensity", step: 0.1f, visibleWhen: impOn);
            Add(p.ExplosionFireballIntensity, "Impacts", "Explosion fireball intensity", step: 0.1f, visibleWhen: impOn);

            // Lamps
            Add(p.LampDefaultOn, "Lamps", "Lamps start on in Play");
            Add(p.LensBrightness, "Lamps", "Lens brightness", step: 0.1f);
            Add(p.HaloStrength, "Lamps", "Lens halo strength", step: 0.05f);

            // Performance (Advanced)
            Add(p.Minimum, "Performance", "Min muzzle calibre (mm)", step: 5f, advanced: true, visibleWhen: on);
            Add(p.Distance, "Performance", "Muzzle max distance (m)", step: 100f, advanced: true, visibleWhen: on);
            Add(p.ImpactMaxDistance, "Performance", "Impact max distance (m)", step: 100f, advanced: true, visibleWhen: impOn);
            Add(p.RaymarchSteps, "Performance", "Volumetric raymarch steps", step: 2f, advanced: true, requiresRestart: true, visibleWhen: on);
            Add(p.MaxVolumes, "Performance", "Max muzzle volumes", step: 1f, advanced: true, requiresRestart: true, visibleWhen: on);
            Add(p.MaxImpactVolumes, "Performance", "Max impact volumes", step: 1f, advanced: true, requiresRestart: true, visibleWhen: impOn);
            Add(p.MaxSparks, "Performance", "Max sparks pool", step: 128f, advanced: true, requiresRestart: true, visibleWhen: on);
            Add(p.MaxPuffs, "Performance", "Max smoke/dust puffs", step: 32f, advanced: true, visibleWhen: on);
            Add(p.Capacity, "Performance", "Max concurrent billboard effects", step: 1f, advanced: true, requiresRestart: true, visibleWhen: on);
            Add(p.MaxLamps, "Performance", "Max real lamp lights", step: 2f, advanced: true);
            Add(p.LampDistance, "Performance", "Lamp light max distance (m)", step: 25f, advanced: true);

            // Diagnostics
            Add(p.Detailed, "Diagnostics", "Detailed logging");
        }
        catch (Exception ex) { p.Log.LogWarning("[VFX] Mod Settings registration skipped: " + ex.Message); }
    }
}
