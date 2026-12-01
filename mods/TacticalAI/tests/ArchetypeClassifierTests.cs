using System;

namespace SprocketTacticalAI.Tests;

public static class ArchetypeClassifierTests
{
    public static int Run()
    {
        int passed = 0;

        // 1. Tiger I (WW2 HeavyBrawler with strong sides -> angles ~20 deg during reload)
        var tigerI = MakeSpecs(
            name: "Tiger I",
            massTons: 57f,
            hpPerTon: 12.3f,
            fwdKph: 38f,
            revKph: 8f,
            frontHullMm: 102f,
            frontTurretMm: 110f,
            sideHullMm: 82f,
            hasEra: false,
            hasTurret: true,
            azimuthArc: 360f,
            traverseRate: 12f,
            depression: -8f,
            elevation: 15f,
            caliberMm: 88f,
            muzzleVel: 773f,
            penMm: 165f,
            reloadSec: 7.4f,
            year: 1942);
        var tigerProfile = ArchetypeClassifier.Classify(in tigerI);
        Assert(tigerProfile.Archetype == TacticalArchetype.HeavyBrawler, "Tiger I should be HeavyBrawler");
        Assert(tigerProfile.CanAngleDuringReload, "Tiger I (82mm sides vs 102mm front) should angle");
        Assert(MathF.Abs(tigerProfile.PreferredHullAngleDeg - 20f) < 1f, "Tiger I preferred hull angle ~20 deg");
        Assert(!tigerProfile.UseShootAndScoot, "Tiger I (8 kph reverse) should not use shoot-and-scoot");
        passed += 4;

        // 2. T-72B (Cold War HeavyBrawler: -5 deg depression, 4 km/h reverse, ERA/composite -> NO angling, NO shoot-and-scoot)
        var t72b = MakeSpecs(
            name: "T-72B",
            massTons: 44.5f,
            hpPerTon: 18.9f,
            fwdKph: 60f,
            revKph: 4.2f,
            frontHullMm: 480f,
            frontTurretMm: 520f,
            sideHullMm: 80f,
            hasEra: true,
            hasTurret: true,
            azimuthArc: 360f,
            traverseRate: 24f,
            depression: -5f,
            elevation: 14f,
            caliberMm: 125f,
            muzzleVel: 1700f,
            penMm: 460f,
            reloadSec: 7.1f,
            autoloader: true,
            stabilized: true,
            year: 1985);
        var t72Profile = ArchetypeClassifier.Classify(in t72b);
        Assert(t72Profile.Archetype == TacticalArchetype.HeavyBrawler, "T-72B should be HeavyBrawler");
        Assert(!t72Profile.CanAngleDuringReload, "T-72B with front ERA/composite must NOT angle");
        Assert(t72Profile.PreferredHullAngleDeg == 0f, "T-72B preferred hull angle must be 0");
        Assert(!t72Profile.UseShootAndScoot, "T-72B (4.2 kph reverse) must not shoot-and-scoot");
        Assert(t72Profile.FireOnTheMoveAllowed, "Stabilized T-72B allows fire on the move");
        passed += 5;

        // 3. Maus (WW2 super-heavy HeavyBrawler, angles ~20 deg)
        var maus = MakeSpecs(
            name: "Pz.Kpfw. Maus",
            massTons: 188f,
            hpPerTon: 6.4f,
            fwdKph: 20f,
            revKph: 20f,
            frontHullMm: 240f,
            frontTurretMm: 235f,
            sideHullMm: 185f,
            hasEra: false,
            hasTurret: true,
            azimuthArc: 360f,
            traverseRate: 7f,
            depression: -7f,
            elevation: 23f,
            caliberMm: 128f,
            muzzleVel: 930f,
            penMm: 270f,
            reloadSec: 12.2f,
            year: 1945);
        var mausProfile = ArchetypeClassifier.Classify(in maus);
        Assert(mausProfile.Archetype == TacticalArchetype.HeavyBrawler, "Maus should be HeavyBrawler");
        Assert(mausProfile.CanAngleDuringReload, "Maus (185mm sides) should angle");
        Assert(mausProfile.UseShootAndScoot, "Maus electric drive (20 kph reverse) can reverse tactically");
        passed += 3;

        // 4. Leopard 2A6 & M1IP (HullDownMbt, fast reverse, -9/-10 deg depression, stabilized)
        var leo2a6 = MakeSpecs(
            name: "Leopard 2A6",
            massTons: 62f,
            hpPerTon: 24.2f,
            fwdKph: 68f,
            revKph: 31f,
            frontHullMm: 450f,
            frontTurretMm: 780f,
            sideHullMm: 70f,
            hasEra: true,
            hasTurret: true,
            azimuthArc: 360f,
            traverseRate: 40f,
            depression: -9f,
            elevation: 20f,
            caliberMm: 120f,
            muzzleVel: 1750f,
            penMm: 620f,
            reloadSec: 6.0f,
            stabilized: true,
            smoke: true,
            year: 2001);
        var leoProfile = ArchetypeClassifier.Classify(in leo2a6);
        Assert(leoProfile.Archetype == TacticalArchetype.HullDownMbt, "Leopard 2A6 should be HullDownMbt");
        Assert(leoProfile.PreferHullDown, "Leopard 2A6 should prefer hull-down");
        Assert(leoProfile.UseShootAndScoot, "Leopard 2A6 should use shoot-and-scoot");
        Assert(leoProfile.FireOnTheMoveAllowed, "Leopard 2A6 should allow fire on the move");
        passed += 4;

        var m1ip = MakeSpecs(
            name: "M1IP Abrams",
            massTons: 55f,
            hpPerTon: 27.2f,
            fwdKph: 72f,
            revKph: 38f,
            frontHullMm: 360f,
            frontTurretMm: 520f,
            sideHullMm: 65f,
            hasEra: true,
            hasTurret: true,
            azimuthArc: 360f,
            traverseRate: 40f,
            depression: -10f,
            elevation: 20f,
            caliberMm: 105f,
            muzzleVel: 1500f,
            penMm: 420f,
            reloadSec: 5.5f,
            stabilized: true,
            smoke: true,
            year: 1984);
        var m1Profile = ArchetypeClassifier.Classify(in m1ip);
        Assert(m1Profile.Archetype == TacticalArchetype.HullDownMbt, "M1IP should be HullDownMbt");
        Assert(m1Profile.PreferHullDown && m1Profile.UseShootAndScoot && m1Profile.FireOnTheMoveAllowed,
            "M1IP should support hull-down, shoot-and-scoot, and stabilized firing");
        passed += 2;

        // 5. VRRC 8x8 (wheeled LightFlanker)
        var vrrc8x8 = MakeSpecs(
            name: "VRRC 8x8",
            massTons: 23f,
            hpPerTon: 23.5f,
            fwdKph: 92f,
            revKph: 35f,
            frontHullMm: 35f,
            frontTurretMm: 40f,
            sideHullMm: 20f,
            hasEra: false,
            hasTurret: true,
            azimuthArc: 360f,
            traverseRate: 36f,
            depression: -8f,
            elevation: 18f,
            caliberMm: 105f,
            muzzleVel: 1450f,
            penMm: 390f,
            reloadSec: 6.7f,
            stabilized: true,
            wheeled: true,
            year: 2004);
        var vrrcProfile = ArchetypeClassifier.Classify(in vrrc8x8);
        Assert(vrrcProfile.Archetype == TacticalArchetype.LightFlanker, "VRRC 8x8 should be LightFlanker");
        Assert(vrrcProfile.PreferWideFlank, "VRRC 8x8 should prefer wide flank");
        Assert(vrrcProfile.FlankLateralOffsetM >= 95f && vrrcProfile.FlankLateralOffsetM <= 145f,
            "VRRC 8x8 flank offset must be 95-145m");
        Assert(vrrcProfile.UseShootAndScoot && vrrcProfile.FireOnTheMoveAllowed,
            "VRRC 8x8 should shoot-and-scoot and fire on the move");
        passed += 4;

        // 6. M18 Hellcat (tracked LightFlanker)
        var hellcat = MakeSpecs(
            name: "M18 Hellcat",
            massTons: 17.7f,
            hpPerTon: 22.6f,
            fwdKph: 72f,
            revKph: 20f,
            frontHullMm: 20f,
            frontTurretMm: 25f,
            sideHullMm: 13f,
            hasEra: false,
            hasTurret: true,
            azimuthArc: 360f,
            traverseRate: 24f,
            depression: -10f,
            elevation: 20f,
            caliberMm: 76f,
            muzzleVel: 792f,
            penMm: 149f,
            reloadSec: 5.9f,
            year: 1944);
        var hellcatProfile = ArchetypeClassifier.Classify(in hellcat);
        Assert(hellcatProfile.Archetype == TacticalArchetype.LightFlanker, "M18 Hellcat should be LightFlanker");
        Assert(hellcatProfile.PreferWideFlank, "M18 Hellcat should prefer wide flank");
        Assert(hellcatProfile.FireOnTheMoveAllowed, "M18 Hellcat (hp/t >= 20) allows fire on the move");
        Assert(hellcatProfile.OptimalMaxRangeM < vrrcProfile.OptimalMaxRangeM,
            "WW2 LightFlanker max range should be shorter than Modern LightFlanker");
        passed += 4;

        // 7. M3A3 Bradley (IfvSupport + ATGM)
        var bradley = MakeSpecs(
            name: "M3A3 Bradley",
            massTons: 29.9f,
            hpPerTon: 20.1f,
            fwdKph: 61f,
            revKph: 14f,
            frontHullMm: 45f,
            frontTurretMm: 50f,
            sideHullMm: 30f,
            hasEra: false,
            hasTurret: true,
            azimuthArc: 360f,
            traverseRate: 45f,
            depression: -9f,
            elevation: 59f,
            caliberMm: 25f,
            muzzleVel: 1345f,
            penMm: 100f,
            reloadSec: 0.30f,
            stabilized: true,
            atgm: true,
            year: 2000);
        var bradleyProfile = ArchetypeClassifier.Classify(in bradley);
        Assert(bradleyProfile.Archetype == TacticalArchetype.IfvSupport, "M3A3 Bradley should be IfvSupport");
        Assert(bradleyProfile.FireOnTheMoveAllowed, "Bradley autocannon+stab allows fire on the move");
        Assert(bradleyProfile.UseShootAndScoot, "Bradley (14 kph reverse) uses shoot-and-scoot");
        passed += 3;

        // 8. BMPT Terminator & 2S38 (IfvSupport rapid fire)
        var bmpt = MakeSpecs(
            name: "BMPT Terminator",
            massTons: 48f,
            hpPerTon: 20.8f,
            fwdKph: 65f,
            revKph: 4.5f,
            frontHullMm: 480f,
            frontTurretMm: 90f,
            sideHullMm: 80f,
            hasEra: true,
            hasTurret: true,
            azimuthArc: 360f,
            traverseRate: 40f,
            depression: -5f,
            elevation: 45f,
            caliberMm: 30f,
            muzzleVel: 970f,
            penMm: 105f,
            reloadSec: 0.20f,
            autoloader: true,
            stabilized: true,
            atgm: true,
            year: 2018);
        var bmptProfile = ArchetypeClassifier.Classify(in bmpt);
        Assert(bmptProfile.Archetype == TacticalArchetype.IfvSupport, "BMPT Terminator should be IfvSupport");
        Assert(!bmptProfile.UseShootAndScoot, "BMPT (4.5 kph reverse) should not use shoot-and-scoot");
        passed += 2;

        var s38 = MakeSpecs(
            name: "2S38 Derivatsiya",
            massTons: 18.5f,
            hpPerTon: 27f,
            fwdKph: 70f,
            revKph: 20f,
            frontHullMm: 35f,
            frontTurretMm: 30f,
            sideHullMm: 20f,
            hasEra: false,
            hasTurret: true,
            azimuthArc: 360f,
            traverseRate: 50f,
            depression: -5f,
            elevation: 75f,
            caliberMm: 57f,
            muzzleVel: 1500f,
            penMm: 225f,
            reloadSec: 0.5f,
            autoloader: true,
            stabilized: true,
            year: 2020);
        var s38Profile = ArchetypeClassifier.Classify(in s38);
        Assert(s38Profile.Archetype == TacticalArchetype.IfvSupport, "2S38 (57mm rapid-fire <38t) should be IfvSupport");
        passed += 1;

        // 9. Jagdpanther & Grille (CasemateSniper + era scaling)
        var jagdpanther = MakeSpecs(
            name: "Jagdpanther",
            massTons: 45.5f,
            hpPerTon: 15.4f,
            fwdKph: 46f,
            revKph: 8f,
            frontHullMm: 138f,
            frontTurretMm: 138f,
            sideHullMm: 55f,
            hasEra: false,
            hasTurret: false,
            azimuthArc: 22f,
            traverseRate: 0f,
            depression: -8f,
            elevation: 14f,
            caliberMm: 88f,
            muzzleVel: 1000f,
            penMm: 237f,
            reloadSec: 7.5f,
            year: 1944);
        var jpProfile = ArchetypeClassifier.Classify(in jagdpanther);
        Assert(jpProfile.Archetype == TacticalArchetype.CasemateSniper, "Jagdpanther should be CasemateSniper");
        Assert(jpProfile.PreferHullDown, "Jagdpanther (-8 deg depression) should prefer hull-down");
        Assert(jpProfile.OptimalMinRangeM >= 350f && jpProfile.OptimalMaxRangeM <= 950f,
            "Jagdpanther range must be within 350-950m");
        Assert(jpProfile.TooCloseRetreatRangeM >= 160f && jpProfile.TooCloseRetreatRangeM <= 240f,
            "Jagdpanther retreat range must be 160-240m");
        passed += 4;

        var grille15 = MakeSpecs(
            name: "Grille 15",
            massTons: 40f,
            hpPerTon: 22f,
            fwdKph: 60f,
            revKph: 15f,
            frontHullMm: 30f,
            frontTurretMm: 20f,
            sideHullMm: 20f,
            hasEra: false,
            hasTurret: true,
            azimuthArc: 48f,
            traverseRate: 16f,
            depression: -7f,
            elevation: 15f,
            caliberMm: 150f,
            muzzleVel: 900f,
            penMm: 279f,
            reloadSec: 15f,
            year: 1975);
        var grilleProfile = ArchetypeClassifier.Classify(in grille15);
        Assert(grilleProfile.Archetype == TacticalArchetype.CasemateSniper,
            "Grille (<60 deg traverse arc) should be CasemateSniper");
        Assert(grilleProfile.OptimalMaxRangeM > jpProfile.OptimalMaxRangeM,
            "Modern CasemateSniper should have longer max range than WW2 CasemateSniper");
        passed += 2;

        // 10. KV-2 & VRRC-155 (PeekABoom + wheeled hybrid)
        var kv2 = MakeSpecs(
            name: "KV-2 (1939)",
            massTons: 52f,
            hpPerTon: 11.5f,
            fwdKph: 34f,
            revKph: 6f,
            frontHullMm: 75f,
            frontTurretMm: 75f,
            sideHullMm: 75f,
            hasEra: false,
            hasTurret: true,
            azimuthArc: 360f,
            traverseRate: 6f,
            depression: -5f,
            elevation: 12f,
            caliberMm: 152f,
            muzzleVel: 530f,
            penMm: 110f,
            reloadSec: 26f,
            year: 1940);
        var kv2Profile = ArchetypeClassifier.Classify(in kv2);
        Assert(kv2Profile.Archetype == TacticalArchetype.PeekABoom, "KV-2 should be PeekABoom");
        Assert(kv2Profile.UseShootAndScoot, "KV-2 PeekABoom uses shoot-and-scoot");
        Assert(kv2Profile.OptimalMinRangeM >= 180f && kv2Profile.OptimalMinRangeM <= 350f,
            "KV-2 OptimalMinRangeM should be 180-350m");
        Assert(!kv2Profile.PreferWideFlank, "KV-2 should not prefer wide flank");
        passed += 4;

        var vrrc155 = MakeSpecs(
            name: "VRRC-155",
            massTons: 26f,
            hpPerTon: 21f,
            fwdKph: 85f,
            revKph: 30f,
            frontHullMm: 35f,
            frontTurretMm: 35f,
            sideHullMm: 20f,
            hasEra: false,
            hasTurret: true,
            azimuthArc: 360f,
            traverseRate: 22f,
            depression: -5f,
            elevation: 35f,
            caliberMm: 155f,
            muzzleVel: 820f,
            penMm: 185f,
            reloadSec: 16.5f,
            wheeled: true,
            year: 2005);
        var vrrc155Profile = ArchetypeClassifier.Classify(in vrrc155);
        Assert(vrrc155Profile.Archetype == TacticalArchetype.PeekABoom,
            "VRRC-155 (wheeled 155mm slow reload) should be PeekABoom");
        Assert(vrrc155Profile.PreferWideFlank, "VRRC-155 wheeled hybrid keeps PreferWideFlank");
        Assert(vrrc155Profile.UseShootAndScoot, "VRRC-155 (30 kph reverse) keeps UseShootAndScoot");
        passed += 3;

        var vrrc155Fast = vrrc155 with { BaseReloadSeconds = 13.0f };
        Assert(ArchetypeClassifier.Classify(in vrrc155Fast).Archetype == TacticalArchetype.PeekABoom,
            "Wheeled 155mm with 13.0s reload should also classify as PeekABoom");

        var lightAtgmCarrier = MakeSpecs(
            name: "Light ATGM Carrier",
            massTons: 10.1f,
            hpPerTon: 19.3f,
            fwdKph: 62f,
            revKph: 9f,
            frontHullMm: 6f,
            frontTurretMm: 16f,
            sideHullMm: 5f,
            hasEra: false,
            hasTurret: true,
            azimuthArc: 360f,
            traverseRate: 28f,
            depression: -10f,
            elevation: 20f,
            caliberMm: 149f,
            muzzleVel: 220f,
            penMm: 204f,
            reloadSec: 12.3f,
            atgm: true,
            year: 1978);
        Assert(ArchetypeClassifier.Classify(in lightAtgmCarrier).Archetype == TacticalArchetype.IfvSupport,
            "10t thin-armoured 149mm ATGM carrier should classify as IfvSupport standoff unit");
        passed += 2;

        // 10b. 36.7t tracked medium tank with thin armour ('NTZ - M.48 (Spatha)') must NOT classify as LightFlanker
        var m48Spatha = MakeSpecs(
            name: "NTZ - M.48 (Spatha)",
            massTons: 36.7f,
            hpPerTon: 16.2f,
            fwdKph: 48f,
            revKph: 10f,
            frontHullMm: 37f,
            frontTurretMm: 42f,
            sideHullMm: 50f,
            hasEra: false,
            hasTurret: true,
            azimuthArc: 360f,
            traverseRate: 24f,
            depression: -3.0f,
            elevation: 18f,
            caliberMm: 105f,
            muzzleVel: 1450f,
            penMm: 290f,
            reloadSec: 8.0f,
            year: 1965);
        Assert(ArchetypeClassifier.Classify(in m48Spatha).Archetype == TacticalArchetype.HeavyBrawler,
            "36.7t tracked medium tank (>= 28t) must classify as HeavyBrawler rather than LightFlanker");
        passed++;

        // 11. Config override parsing & forcedOverride
        const string overrideCfg = "Tiger I=HullDownMbt;VRRC 8x8=IfvSupport;InvalidTank=NotAnEnum";
        Assert(ArchetypeClassifier.TryParseArchetypeOverride(overrideCfg, "Tiger I", out var ov1) &&
               ov1 == TacticalArchetype.HullDownMbt,
            "Override parse should match Tiger I=HullDownMbt");
        Assert(ArchetypeClassifier.TryParseArchetypeOverride(overrideCfg, "vrrc 8x8", out var ov2) &&
               ov2 == TacticalArchetype.IfvSupport,
            "Override parse should be case-insensitive");
        Assert(!ArchetypeClassifier.TryParseArchetypeOverride(overrideCfg, "InvalidTank", out _),
            "Invalid archetype enum name must fail parse");
        Assert(!ArchetypeClassifier.TryParseArchetypeOverride(overrideCfg, "Missing", out _),
            "Missing design name must return false");

        var forced = ArchetypeClassifier.Classify(in tigerI, TacticalArchetype.LightFlanker);
        Assert(forced.Archetype == TacticalArchetype.LightFlanker && forced.PreferWideFlank,
            "forcedOverride should apply LightFlanker profile");
        passed += 5;

        return passed;
    }

    private static TankSpecs MakeSpecs(
        string name,
        float massTons,
        float hpPerTon,
        float fwdKph,
        float revKph,
        float frontHullMm,
        float frontTurretMm,
        float sideHullMm,
        bool hasEra,
        bool hasTurret,
        float azimuthArc,
        float traverseRate,
        float depression,
        float elevation,
        float caliberMm,
        float muzzleVel,
        float penMm,
        float reloadSec,
        int year,
        bool autoloader = false,
        bool stabilized = false,
        bool wheeled = false,
        bool hydro = false,
        bool atgm = false,
        bool mixedAmmo = false,
        bool smoke = false)
    {
        return new TankSpecs(
            DesignName: name,
            MassTons: massTons,
            PowerToWeightHpPerTon: hpPerTon,
            MaxForwardSpeedKph: fwdKph,
            MaxReverseSpeedKph: revKph,
            FrontHullEffectiveMm: frontHullMm,
            FrontTurretEffectiveMm: frontTurretMm,
            SideHullEffectiveMm: sideHullMm,
            HasFrontEraOrComposite: hasEra,
            HasTurretRing: hasTurret,
            TotalAzimuthArcDeg: azimuthArc,
            TurretTraverseDegPerSec: traverseRate,
            GunDepressionDeg: depression,
            GunElevationDeg: elevation,
            MainGunCaliberMm: caliberMm,
            MainGunMuzzleVelocityMps: muzzleVel,
            EstimatedPenetrationMm: penMm,
            BaseReloadSeconds: reloadSec,
            HasAutoloader: autoloader,
            IsStabilized: stabilized,
            IsWheeled: wheeled,
            HasHydropneumatic: hydro,
            HasAtgmLauncher: atgm,
            HasMixedAmmo: mixedAmmo,
            HasSmokeLaunchers: smoke,
            CreationYear: year);
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException("ArchetypeClassifierTests failed: " + message);
    }
}
