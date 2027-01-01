using System;
using System.Reflection;
using BepInEx.Configuration;

namespace SprocketExpandedBallistics;

internal static class ModSettingsBridge
{
    private const string OwnerId = "sprocket.expandedballistics";
    private const string Author = "Nero";
    private const string DisplayName = "Expanded Ballistics";

    internal static void Register(ConfigFile config)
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

            ConfigEntryBase? Find(string section, string key)
            {
                var def = new ConfigDefinition(section, key);
                return config.ContainsKey(def) ? config[def] : null;
            }

            bool BoolVal(string section, string key, bool fallback = true)
                => Find(section, key)?.BoxedValue is bool b ? b : fallback;

            int count = 0;
            void Add(string section, string key, string group, string label, float? step = null, bool advanced = false, bool requiresRestart = false, Func<bool>? visibleWhen = null)
            {
                var entry = Find(section, key);
                if (entry == null) return;
                var opt = Activator.CreateInstance(optType);
                if (opt == null) return;
                optType.GetProperty("Group")?.SetValue(opt, group);
                optType.GetProperty("Label")?.SetValue(opt, label);
                if (step.HasValue) optType.GetProperty("Step")?.SetValue(opt, step.Value);
                if (advanced) optType.GetProperty("Advanced")?.SetValue(opt, true);
                if (requiresRestart) optType.GetProperty("RequiresRestart")?.SetValue(opt, true);
                if (visibleWhen != null) optType.GetProperty("VisibleWhen")?.SetValue(opt, visibleWhen);
                if (reg.Invoke(null, new object[] { OwnerId, entry, opt }) != null) count++;
            }

            Add("Sandbox", "Flat range", "Sandbox", "Flat sandbox targets");
            Add("APFSDS", "Tracer", "APFSDS", "Show tracers");
            Add("APFSDS", "Impact", "APFSDS", "Show distant armour impacts");
            // Protection & Composite
            Add("Protection", "ProjectileDependentComposites", "Protection", "Projectile-dependent APFSDS protection");
            Add("Protection", "CompositeProtectionScale", "Protection", "Composite protection scale", step: 0.05f);
            Add("Composite fill", "Maximum thickness (mm)", "Protection", "Composite fill max thickness (mm)", step: 10f);
            Add("Protection", "GroupedBlockMode", "Protection", "Grouped block mode", advanced: true);

            // Ammunition HUD
            Func<bool> ammoHudOn = () => BoolVal("Ammunition loadout", "HUD");
            Add("Ammunition loadout", "HUD", "Ammunition HUD", "Show ammunition HUD");
            Add("Ammunition HUD", "Corner", "Ammunition HUD", "HUD corner", visibleWhen: ammoHudOn);
            Add("Ammunition HUD", "Offset X", "Ammunition HUD", "HUD offset X", step: 4f, visibleWhen: ammoHudOn);
            Add("Ammunition HUD", "Offset Y", "Ammunition HUD", "HUD offset Y", step: 4f, visibleWhen: ammoHudOn);

            // Hit panel
            Add("Hit panel", "Mode", "Hit Panel", "Hit panel mode");
            Add("Hit panel", "Max hits", "Hit Panel", "Max visible hits", step: 1f);
            Add("Hit panel", "Seconds", "Hit Panel", "Display duration (s)", step: 1f);
            Add("Hit panel", "Scale", "Hit Panel", "Hit panel scale", step: 0.05f);

            // Damage feed
            Add("Damage feed", "Enabled", "Damage Feed", "Show live damage feed");
            Add("Damage feed", "Corner", "Damage Feed", "Damage feed corner", visibleWhen: () => BoolVal("Damage feed", "Enabled", false));

            // ATGM
            Func<bool> atgmOn = () => BoolVal("ATGM guidance", "Enabled");
            Add("ATGM guidance", "Enabled", "ATGM", "ATGM guidance enabled");
            Add("ATGM guidance", "TopAttackLockSeconds", "ATGM", "Top-attack lock hold (s)", step: 0.1f, visibleWhen: atgmOn);
            Add("ATGM Audio", "Enabled", "ATGM", "Custom ATGM launch audio");
            Add("ATGM Audio", "VolumeMultiplier", "ATGM", "ATGM audio volume", step: 0.05f, requiresRestart: true, visibleWhen: () => BoolVal("ATGM Audio", "Enabled"));
            Add("ATGM guidance sight", "Scope mask", "ATGM Sight", "ATGM sight scope mask");
            Add("ATGM guidance sight", "HUD style", "ATGM Sight", "ATGM sight HUD style");
            Add("ATGM guidance sight", "Range readout", "ATGM Sight", "Show laser range readout");
            Add("ATGM guidance sight", "Flight timer", "ATGM Sight", "Show flight timer");
            Add("ATGM guidance sight", "Status lamps", "ATGM Sight", "Show status lamps");
            Add("ATGM guidance sight", "Reticle", "ATGM Sight", "Show ATGM reticle");
            Add("ATGM guidance sight", "Digital from year", "ATGM Sight", "Digital HUD from year", step: 1f, advanced: true);
            Add("ATGM guidance sight", "HeadYawRate", "ATGM Sight", "Sight head yaw speed (deg/s)", step: 5f, advanced: true);
            Add("ATGM guidance sight", "HeadPitchRate", "ATGM Sight", "Sight head pitch speed (deg/s)", step: 5f, advanced: true);
            Add("ATGM Visuals", "Enabled", "ATGM", "ATGM smoke trail & visuals");
            Add("ATGM Visuals", "GuidanceFlare", "ATGM", "Guidance flare", visibleWhen: () => BoolVal("ATGM Visuals", "Enabled"));
            Add("ATGM Visuals", "ImpactVisuals", "ATGM", "ATGM impact visuals", visibleWhen: () => BoolVal("ATGM Visuals", "Enabled"));

            // Plate visual
            Add("Plate visual", "Mode", "Plate Visual", "Composite layer overlay mode");
            Add("Plate visual", "Opacity", "Plate Visual", "Overlay opacity", step: 0.05f);
            Add("Plate visual", "Layer box look", "Plate Visual", "Layered plate appearance");

            // Advanced & Diagnostics
            Add("Combat report", "Use UI Kit", "UI", "Combat report uses UI Kit", advanced: true, requiresRestart: true);
            Add("Material editor", "Use UI Kit", "UI", "Material editor uses UI Kit", advanced: true, requiresRestart: true);
            Add("Shell editor", "Use UI Kit", "UI", "Shell editor uses UI Kit", advanced: true, requiresRestart: true);
            Add("Game build gate", "TrustUnknownGameBuild", "Compatibility", "Trust unknown game build", advanced: true, requiresRestart: true);
            Add("Diagnostics", "Detailed logging", "Diagnostics", "Detailed logging");

            Plugin.ModLog.LogInfo($"[EB] Registered {count} setting(s) in Sprocket Mod Settings.");
        }
        catch (Exception ex) { Plugin.ModLog.LogWarning("[EB] Mod Settings registration skipped: " + ex.Message); }
    }
}
