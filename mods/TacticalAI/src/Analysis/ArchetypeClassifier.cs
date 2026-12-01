using System;

namespace SprocketTacticalAI;

/// <summary>
/// Pure-C# classifier that derives a vehicle's <see cref="TacticalProfile"/> from its measured
/// <see cref="TankSpecs"/> (or an explicit per-design override).
/// Contains no UnityEngine or Il2Cpp references so it compiles and tests on standard net8.0.
/// </summary>
public static class ArchetypeClassifier
{
    /// <summary>
    /// Classifies a vehicle into one of the six tactical archetypes and computes its era-scaled
    /// <see cref="TacticalProfile"/>.
    /// </summary>
    public static TacticalProfile Classify(in TankSpecs specs, TacticalArchetype? forcedOverride = null)
    {
        TacticalArchetype archetype = forcedOverride ?? DetermineArchetype(in specs);
        return BuildProfile(in specs, archetype);
    }

    /// <summary>
    /// Parses a semicolon-separated override string of the form
    /// <c>DesignName=HullDownMbt;OtherName=LightFlanker</c> for <paramref name="designName"/>.
    /// </summary>
    public static bool TryParseArchetypeOverride(
        string? configText,
        string? designName,
        out TacticalArchetype archetype)
    {
        archetype = default;
        if (string.IsNullOrWhiteSpace(configText) || string.IsNullOrWhiteSpace(designName))
            return false;

        string targetName = designName.Trim();
        string[] entries = configText.Split(new[] { ';', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
        for (int i = 0; i < entries.Length; i++)
        {
            string entry = entries[i].Trim();
            if (entry.Length == 0) continue;

            int eq = entry.IndexOf('=');
            if (eq <= 0 || eq >= entry.Length - 1) continue;

            string key = entry.Substring(0, eq).Trim();
            if (!string.Equals(key, targetName, StringComparison.OrdinalIgnoreCase)) continue;

            string rawValue = entry.Substring(eq + 1).Trim();
            if (int.TryParse(rawValue, out _)) continue;
            if (Enum.TryParse(rawValue, ignoreCase: true, out TacticalArchetype parsed) &&
                Enum.IsDefined(typeof(TacticalArchetype), parsed))
            {
                archetype = parsed;
                return true;
            }
        }

        return false;
    }

    private static TacticalArchetype DetermineArchetype(in TankSpecs specs)
    {
        // a) Casemate / fixed-gun sniper
        if (specs.IsCasemate)
            return TacticalArchetype.CasemateSniper;

        // b) IFV / rapid-fire / dedicated light ATGM support
        if ((specs.IsAutocannonOrRapidFire && (specs.HasAtgmLauncher || specs.MassTons < 38f)) ||
            (specs.HasAtgmLauncher && (specs.MainGunCaliberMm < 90f || (specs.MassTons < 32f && specs.FrontHullEffectiveMm < 80f))))
        {
            return TacticalArchetype.IfvSupport;
        }

        // c) Light flanker (wheeled vehicles except 140mm+ slow-reload derp hybrids, light tanks, or agile glass cannons)
        bool isWheeledDerpHybrid = specs.IsWheeled &&
                                   specs.MainGunCaliberMm >= 140f &&
                                   specs.BaseReloadSeconds >= 12.0f;

        if (!isWheeledDerpHybrid &&
            (specs.IsWheeled ||
             specs.MassTons < 22f ||
             (specs.MassTons < 28f &&
              specs.FrontHullEffectiveMm < 55f &&
              specs.FrontTurretEffectiveMm < 65f &&
              specs.PowerToWeightHpPerTon >= 16f)))
        {
            return TacticalArchetype.LightFlanker;
        }

        // d) High-caliber slow-reload peek-a-boom (including wheeled 140mm+ derp hybrids)
        if ((specs.BaseReloadSeconds >= 13.5f || isWheeledDerpHybrid) &&
            specs.MainGunCaliberMm >= 115f &&
            !specs.IsCasemate)
        {
            return TacticalArchetype.PeekABoom;
        }

        // e) Hull-down MBT vs Heavy Brawler
        bool turretSignificantlyStronger =
            specs.FrontTurretEffectiveMm >= specs.FrontHullEffectiveMm * 1.18f ||
            (specs.FrontTurretEffectiveMm - specs.FrontHullEffectiveMm) >= 55f;

        if (turretSignificantlyStronger &&
            specs.DepressionMagnitudeDeg >= 7.0f &&
            specs.PowerToWeightHpPerTon >= 12f)
        {
            return TacticalArchetype.HullDownMbt;
        }

        return TacticalArchetype.HeavyBrawler;
    }

    private static TacticalProfile BuildProfile(in TankSpecs specs, TacticalArchetype archetype)
    {
        GetEraScaling(specs.CreationYear, out float eraScale, out float eraNorm);
        float depression = specs.DepressionMagnitudeDeg;
        float elevation = specs.ElevationMagnitudeDeg;

        switch (archetype)
        {
            case TacticalArchetype.CasemateSniper:
            {
                float minRange = Lerp(350f, 500f, eraNorm);
                float maxRange = Lerp(520f, 950f, eraNorm);
                float retreatRange = Lerp(160f, 240f, eraNorm);
                return new TacticalProfile(
                    Archetype: TacticalArchetype.CasemateSniper,
                    OptimalMinRangeM: minRange,
                    OptimalMaxRangeM: maxRange,
                    TooCloseRetreatRangeM: retreatRange,
                    PreferredHullAngleDeg: 0f,
                    CanAngleDuringReload: false,
                    UseShootAndScoot: specs.CanReverseTactically,
                    FireOnTheMoveAllowed: specs.IsStabilized,
                    PreferHullDown: depression >= 6f,
                    PreferWideFlank: false,
                    FlankLateralOffsetM: 35f,
                    GunDepressionMagnitudeDeg: depression,
                    GunElevationMagnitudeDeg: elevation);
            }

            case TacticalArchetype.IfvSupport:
            {
                float atgmBonus = specs.HasAtgmLauncher ? 120f * eraScale : 0f;
                float minRange = 220f * eraScale;
                float maxRange = 640f * eraScale + atgmBonus;
                float retreatRange = 115f * eraScale;
                float flankOffset = Math.Clamp(75f + 25f * eraNorm + (specs.IsWheeled ? 15f : 0f), 70f, 115f);
                return new TacticalProfile(
                    Archetype: TacticalArchetype.IfvSupport,
                    OptimalMinRangeM: minRange,
                    OptimalMaxRangeM: maxRange,
                    TooCloseRetreatRangeM: retreatRange,
                    PreferredHullAngleDeg: 0f,
                    CanAngleDuringReload: false,
                    UseShootAndScoot: specs.CanReverseTactically,
                    FireOnTheMoveAllowed: specs.IsStabilized || specs.IsAutocannonOrRapidFire,
                    PreferHullDown: depression >= 6f,
                    PreferWideFlank: true,
                    FlankLateralOffsetM: flankOffset,
                    GunDepressionMagnitudeDeg: depression,
                    GunElevationMagnitudeDeg: elevation);
            }

            case TacticalArchetype.LightFlanker:
            {
                float minRange = 190f * eraScale;
                float maxRange = 540f * eraScale;
                float retreatRange = 105f * eraScale;
                float flankOffset = Math.Clamp(95f + 35f * eraNorm + (specs.IsWheeled ? 15f : 0f), 95f, 145f);
                return new TacticalProfile(
                    Archetype: TacticalArchetype.LightFlanker,
                    OptimalMinRangeM: minRange,
                    OptimalMaxRangeM: maxRange,
                    TooCloseRetreatRangeM: retreatRange,
                    PreferredHullAngleDeg: 0f,
                    CanAngleDuringReload: false,
                    UseShootAndScoot: specs.CanReverseTactically,
                    FireOnTheMoveAllowed: specs.IsStabilized || specs.PowerToWeightHpPerTon >= 20f,
                    PreferHullDown: depression >= 7f,
                    PreferWideFlank: true,
                    FlankLateralOffsetM: flankOffset,
                    GunDepressionMagnitudeDeg: depression,
                    GunElevationMagnitudeDeg: elevation);
            }

            case TacticalArchetype.PeekABoom:
            {
                bool wheeledHybrid = specs.IsWheeled;
                float minRange = Lerp(180f, 350f, eraNorm);
                float maxRange = Lerp(420f, 720f, eraNorm);
                float retreatRange = Lerp(110f, 170f, eraNorm);
                float flankOffset = wheeledHybrid ? Math.Clamp(95f + 35f * eraNorm, 95f, 145f) : 35f;
                return new TacticalProfile(
                    Archetype: TacticalArchetype.PeekABoom,
                    OptimalMinRangeM: minRange,
                    OptimalMaxRangeM: maxRange,
                    TooCloseRetreatRangeM: retreatRange,
                    PreferredHullAngleDeg: 0f,
                    CanAngleDuringReload: false,
                    UseShootAndScoot: wheeledHybrid ? specs.CanReverseTactically : true,
                    FireOnTheMoveAllowed: specs.IsStabilized,
                    PreferHullDown: depression >= 7f,
                    PreferWideFlank: wheeledHybrid,
                    FlankLateralOffsetM: flankOffset,
                    GunDepressionMagnitudeDeg: depression,
                    GunElevationMagnitudeDeg: elevation);
            }

            case TacticalArchetype.HullDownMbt:
            {
                float minRange = Lerp(220f, 400f, eraNorm);
                float maxRange = Lerp(520f, 900f, eraNorm);
                float retreatRange = Lerp(120f, 190f, eraNorm);
                return new TacticalProfile(
                    Archetype: TacticalArchetype.HullDownMbt,
                    OptimalMinRangeM: minRange,
                    OptimalMaxRangeM: maxRange,
                    TooCloseRetreatRangeM: retreatRange,
                    PreferredHullAngleDeg: 0f,
                    CanAngleDuringReload: false,
                    UseShootAndScoot: specs.CanReverseTactically,
                    FireOnTheMoveAllowed: specs.IsStabilized,
                    PreferHullDown: true,
                    PreferWideFlank: false,
                    FlankLateralOffsetM: 45f,
                    GunDepressionMagnitudeDeg: depression,
                    GunElevationMagnitudeDeg: elevation);
            }

            case TacticalArchetype.HeavyBrawler:
            default:
            {
                float minRange = Lerp(110f, 240f, eraNorm);
                float maxRange = Lerp(320f, 680f, eraNorm);
                float retreatRange = Lerp(55f, 105f, eraNorm);
                bool canAngle =
                    specs.SideHullEffectiveMm >= specs.FrontHullEffectiveMm * 0.48f &&
                    specs.SideHullEffectiveMm >= 60f &&
                    !specs.HasFrontEraOrComposite;

                return new TacticalProfile(
                    Archetype: TacticalArchetype.HeavyBrawler,
                    OptimalMinRangeM: minRange,
                    OptimalMaxRangeM: maxRange,
                    TooCloseRetreatRangeM: retreatRange,
                    PreferredHullAngleDeg: canAngle ? 20f : 0f,
                    CanAngleDuringReload: canAngle,
                    UseShootAndScoot: specs.CanReverseTactically,
                    FireOnTheMoveAllowed: specs.IsStabilized,
                    PreferHullDown: depression >= 8.0f,
                    PreferWideFlank: false,
                    FlankLateralOffsetM: 25f,
                    GunDepressionMagnitudeDeg: depression,
                    GunElevationMagnitudeDeg: elevation);
            }
        }
    }

    private static void GetEraScaling(int creationYear, out float eraScale, out float eraNorm)
    {
        int year = creationYear > 0 ? creationYear : 1943;

        if (year < 1925)
        {
            eraScale = 0.42f;
            eraNorm = 0.00f;
        }
        else if (year < 1939)
        {
            eraScale = 0.52f;
            eraNorm = 0.12f;
        }
        else if (year <= 1945)
        {
            eraScale = 0.70f;
            eraNorm = 0.35f;
        }
        else if (year <= 1970)
        {
            eraScale = 0.85f;
            eraNorm = 0.70f;
        }
        else
        {
            eraScale = 1.00f;
            eraNorm = 1.00f;
        }
    }

    private static float Lerp(float a, float b, float t) => a + (b - a) * Math.Clamp(t, 0f, 1f);
}
