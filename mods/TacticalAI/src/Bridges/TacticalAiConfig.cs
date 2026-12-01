using BepInEx.Configuration;

namespace SprocketTacticalAI;

/// <summary>
/// BepInEx configuration entries for <c>SprocketTacticalAI</c>.
/// All numeric entries bind with explicit <see cref="AcceptableValueRange{T}"/> for Mod Settings compatibility.
/// </summary>
public static class TacticalAiConfig
{
    public static ConfigEntry<bool> Enabled { get; private set; } = null!;
    public static ConfigEntry<bool> EnableInCustomBattles { get; private set; } = null!;
    public static ConfigEntry<bool> EnableInExpedition { get; private set; } = null!;

    public static ConfigEntry<bool> ControlEnemyAi { get; private set; } = null!;
    public static ConfigEntry<bool> ControlFriendlyAi { get; private set; } = null!;

    public static ConfigEntry<bool> EnableHullDownSeeking { get; private set; } = null!;
    public static ConfigEntry<bool> EnableSmartAmmoSwitch { get; private set; } = null!;
    public static ConfigEntry<bool> EnableDefensiveSmoke { get; private set; } = null!;
    public static ConfigEntry<bool> ForgiveAiBlueprintIssues { get; private set; } = null!;

    public static ConfigEntry<string> ArchetypeOverrides { get; private set; } = null!;
    public static ConfigEntry<bool> DetailedLogging { get; private set; } = null!;

    // Advanced
    public static ConfigEntry<int> MaxTerrainRaysPerFrame { get; private set; } = null!;
    public static ConfigEntry<float> ScanIntervalSeconds { get; private set; } = null!;
    public static ConfigEntry<bool> TrustUnknownGameBuild { get; private set; } = null!;

    public static bool IsDetailedLogging => DetailedLogging?.Value ?? false;

    public static void Bind(ConfigFile config)
    {
        Enabled = config.Bind(
            "General",
            "Enabled",
            true,
            "Enable Sprocket Tactical AI vehicle doctrine and maneuvering.");

        EnableInCustomBattles = config.Bind(
            "General",
            "EnableInCustomBattles",
            true,
            "Apply Tactical AI to AI vehicles during Custom Battles.");

        EnableInExpedition = config.Bind(
            "General",
            "EnableInExpedition",
            true,
            "Apply Tactical AI during Sprocket Expedition battles while preserving Expedition Boss characters.");

        ControlEnemyAi = config.Bind(
            "Teams",
            "ControlEnemyAi",
            true,
            "Allow Tactical AI to command enemy AI vehicles.");

        ControlFriendlyAi = config.Bind(
            "Teams",
            "ControlFriendlyAi",
            true,
            "Allow Tactical AI to command friendly AI vehicles. Manual player and AI Orders (F9 / M) commands always take priority.");

        EnableHullDownSeeking = config.Bind(
            "Features",
            "EnableHullDownSeeking",
            true,
            "Allow Tactical AI vehicles to seek hull-down crest and defilade firing positions.");

        EnableSmartAmmoSwitch = config.Bind(
            "Features",
            "EnableSmartAmmoSwitch",
            true,
            "Allow Tactical AI to select APFSDS/HEAT/HE/ATGM rounds from Expanded Ballistics mixed loadouts.");

        EnableDefensiveSmoke = config.Bind(
            "Features",
            "EnableDefensiveSmoke",
            true,
            "Allow Tactical AI vehicles with Smoke Launchers to deploy defensive smoke salvos under fire.");

        ForgiveAiBlueprintIssues = config.Bind(
            "Features",
            "ForgiveAiBlueprintIssues",
            true,
            "Automatically repair invalid or over-capacity AI ammunition mixes, date-locked AI shells, and blocked AI autoloaders in battle so blueprint mistakes never disarm AI tanks.");

        ArchetypeOverrides = config.Bind(
            "Overrides",
            "ArchetypeOverrides",
            string.Empty,
            "Semicolon-separated archetype overrides by design name, e.g. DesignName=HullDownMbt;OtherTank=LightFlanker.");

        DetailedLogging = config.Bind(
            "Diagnostics",
            "DetailedLogging",
            true,
            "Verbose trace lines in BepInEx\\LogOutput.log for testing. Warnings and errors are always logged.");

        MaxTerrainRaysPerFrame = config.Bind(
            "Performance",
            "MaxTerrainRaysPerFrame",
            48,
            new ConfigDescription(
                "Maximum terrain candidate probe raycasts executed per frame across all AI units (12-128).",
                new AcceptableValueRange<int>(12, 128)));

        ScanIntervalSeconds = config.Bind(
            "Performance",
            "ScanIntervalSeconds",
            0.25f,
            new ConfigDescription(
                "Seconds between tactical doctrine evaluations per unit (0.10-1.00).",
                new AcceptableValueRange<float>(0.10f, 1.00f)));

        TrustUnknownGameBuild = config.Bind(
            "Compatibility",
            "TrustUnknownGameBuild",
            false,
            "Allow Tactical AI to load on an untested Sprocket GameAssembly build (requires restart).");
    }
}
