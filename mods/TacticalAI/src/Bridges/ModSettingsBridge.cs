using System;
using System.Collections.Generic;
using System.Reflection;
using BepInEx.Configuration;

namespace SprocketTacticalAI;

/// <summary>
/// Safe soft-dependency bridge to <c>SprocketKeybinds.ModSettings</c> (no Harmony hooks).
/// Registers player-facing and advanced settings from <see cref="TacticalAiConfig"/>.
/// </summary>
public static class ModSettingsBridge
{
    public const string DefaultOwnerId = "sprocket.tacticalai";
    private const string Author = "Nero";
    private const string DisplayName = "Tactical AI";

    private static readonly List<ConfigDefinition> Registered = new();
    private static string registeredOwnerId = DefaultOwnerId;

    public static void TryRegister(string ownerId = DefaultOwnerId, Action<string>? warnLog = null, Action<string>? infoLog = null)
    {
        try
        {
            registeredOwnerId = string.IsNullOrWhiteSpace(ownerId) ? DefaultOwnerId : ownerId;
            Type? kbType = null, msType = null, optType = null;
            foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
            {
                kbType ??= asm.GetType("SprocketKeybinds.Keybinds", false);
                msType ??= asm.GetType("SprocketKeybinds.ModSettings", false);
                optType ??= asm.GetType("SprocketKeybinds.SettingOptions", false);
                if (kbType != null && msType != null && optType != null) break;
            }
            if (msType == null || optType == null) return;

            try
            {
                kbType?.GetMethod("RegisterModMetadata", BindingFlags.Public | BindingFlags.Static, null,
                        new[] { typeof(string), typeof(string), typeof(string) }, null)
                    ?.Invoke(null, new object[] { registeredOwnerId, Author, DisplayName });
            }
            catch { }

            var registerMethod = msType.GetMethod("Register", BindingFlags.Public | BindingFlags.Static, null,
                new[] { typeof(string), typeof(ConfigEntryBase), optType }, null);
            if (registerMethod == null) return;

            var groupProp = optType.GetProperty("Group");
            var labelProp = optType.GetProperty("Label");
            var descProp = optType.GetProperty("Description");
            var stepProp = optType.GetProperty("Step");
            var advancedProp = optType.GetProperty("Advanced");
            var restartProp = optType.GetProperty("RequiresRestart");
            var visibleWhenProp = optType.GetProperty("VisibleWhen");

            int count = 0;
            void Add(
                ConfigEntryBase? entry,
                string group,
                string label,
                string? description = null,
                float? step = null,
                bool advanced = false,
                bool requiresRestart = false,
                Func<bool>? visibleWhen = null)
            {
                if (entry == null) return;
                var opt = Activator.CreateInstance(optType);
                if (opt == null) return;
                groupProp?.SetValue(opt, group);
                labelProp?.SetValue(opt, label);
                if (!string.IsNullOrEmpty(description)) descProp?.SetValue(opt, description);
                if (step.HasValue) stepProp?.SetValue(opt, step.Value);
                if (advanced) advancedProp?.SetValue(opt, true);
                if (requiresRestart) restartProp?.SetValue(opt, true);
                if (visibleWhen != null) visibleWhenProp?.SetValue(opt, visibleWhen);

                if (registerMethod.Invoke(null, new object[] { registeredOwnerId, entry, opt }) != null)
                {
                    if (!Registered.Contains(entry.Definition))
                        Registered.Add(entry.Definition);
                    count++;
                }
            }

            Func<bool> masterEnabled = () => TacticalAiConfig.Enabled?.Value ?? true;

            // Normal settings
            Add(TacticalAiConfig.Enabled, "General", "Enabled",
                "Enable Tactical AI vehicle doctrine and maneuvering.");
            Add(TacticalAiConfig.EnableInCustomBattles, "General", "Enable in Custom Battles",
                "Apply Tactical AI in Custom Battles.",
                visibleWhen: masterEnabled);
            Add(TacticalAiConfig.EnableInExpedition, "General", "Enable in Expedition",
                "Apply Tactical AI in Sprocket Expedition battles (preserves Boss characters).",
                visibleWhen: masterEnabled);

            Add(TacticalAiConfig.ControlEnemyAi, "Teams", "Control enemy AI",
                "Command enemy AI vehicles with Tactical AI.",
                visibleWhen: masterEnabled);
            Add(TacticalAiConfig.ControlFriendlyAi, "Teams", "Control friendly AI",
                "Command friendly AI vehicles. Manual player and AI Orders (F9 / M) commands always take priority.",
                visibleWhen: masterEnabled);

            Add(TacticalAiConfig.EnableHullDownSeeking, "Features", "Hull-down seeking",
                "Seek hull-down crest and defilade firing positions.",
                visibleWhen: masterEnabled);
            Add(TacticalAiConfig.EnableSmartAmmoSwitch, "Features", "Smart ammo switching",
                "Select appropriate APFSDS/HEAT/HE/ATGM rounds from Expanded Ballistics mixed loadouts.",
                visibleWhen: masterEnabled);
            Add(TacticalAiConfig.EnableDefensiveSmoke, "Features", "Defensive smoke salvos",
                "Deploy smoke launchers defensively when taking fire or retreating.",
                visibleWhen: masterEnabled);

            Add(TacticalAiConfig.ArchetypeOverrides, "Overrides", "Archetype overrides",
                "Semicolon-separated overrides (DesignName=HullDownMbt;OtherTank=LightFlanker).",
                visibleWhen: masterEnabled);

            Add(TacticalAiConfig.DetailedLogging, "Diagnostics", "Detailed logging",
                "Verbose trace lines in BepInEx\\LogOutput.log for testing.");

            // Advanced settings
            Add(TacticalAiConfig.ForgiveAiBlueprintIssues, "Features", "Forgive AI blueprint ammo errors",
                "Automatically repair over-capacity AI ammo mixes, unavailable shell types, and blocked autoloaders in battle so blueprint mistakes never disarm AI vehicles.",
                advanced: true, visibleWhen: masterEnabled);
            Add(TacticalAiConfig.MaxTerrainRaysPerFrame, "Performance", "Max terrain rays / frame",
                "Maximum terrain probe raycasts per frame across all AI units (6-96).",
                step: 2f, advanced: true, visibleWhen: masterEnabled);
            Add(TacticalAiConfig.ScanIntervalSeconds, "Performance", "Doctrine scan interval (s)",
                "Seconds between tactical doctrine updates per unit (0.10-1.00).",
                step: 0.05f, advanced: true, visibleWhen: masterEnabled);
            Add(TacticalAiConfig.TrustUnknownGameBuild, "Compatibility", "Trust unknown game build",
                "Load Tactical AI even if GameAssembly.dll has an untested hash.",
                advanced: true, requiresRestart: true);

            infoLog?.Invoke($"[TacticalAI] Registered {count} setting(s) in Sprocket Mod Settings.");
        }
        catch (Exception ex)
        {
            warnLog?.Invoke("[TacticalAI] Mod Settings registration skipped: " + ex.Message);
        }
    }

    public static void TryUnregister()
    {
        if (Registered.Count == 0) return;
        try
        {
            var msType = BridgeReflection.FindType("SprocketKeybinds.ModSettings");
            var unregister = msType?.GetMethod("Unregister", BindingFlags.Public | BindingFlags.Static, null,
                new[] { typeof(string), typeof(ConfigDefinition) }, null);
            if (unregister != null)
            {
                foreach (var def in Registered)
                    unregister.Invoke(null, new object[] { registeredOwnerId, def });
            }
        }
        catch { }
        finally { Registered.Clear(); }
    }
}
