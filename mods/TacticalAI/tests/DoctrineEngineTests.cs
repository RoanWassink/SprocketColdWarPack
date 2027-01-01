using System;
using System.Collections.Generic;
using System.Numerics;

namespace SprocketTacticalAI.Tests;

public static class DoctrineEngineTests
{
    public static int Run()
    {
        int passed = 0;

        // 1. User standing rule: HasGunLos == true against impenetrable Maus front MUST keep HoldFire == false,
        //    and after 2 non-penetrating shots transitions to FlankArc rather than sitting still forever.
        {
            UnitTacticalState brawler = CreateState(
                TacticalArchetype.HeavyBrawler,
                MakeHeavySpecs("Sherman 76", penMm: 120f, reloadSec: 5.5f, reverseKph: 14f, canAngle: true),
                canAngle: true,
                useShootAndScoot: false,
                fireOnMove: false);
            brawler.PositionXZ = Vector2.Zero;
            brawler.GunLoaded = true;
            brawler.ConsecutiveNonPenShots = 0;

            TargetCandidate mausFront = new(
                TargetKey: 101,
                PositionXZ: new Vector2(0f, 320f),
                HeightY: 0f,
                ForwardXZ: new Vector2(0f, -1f),
                DistanceM: 320f,
                HasGunLos: true,
                GunDepressionReachable: true,
                FrontEffectiveMm: 310f,
                SideEffectiveMm: 185f,
                MainGunCaliberMm: 128f,
                FriendlyAttackersAssigned: 0,
                IsTargetingMe: true);

            TerrainSolutions terrain = EmptyTerrain();
            TacticalDecision firstTick = DoctrineEngine.Decide(brawler, new[] { mausFront }, in terrain, new Vector2(0f, 800f), false, 10f);
            Assert(!firstTick.HoldFire, "HoldFire MUST be false when HasGunLos == true even vs impenetrable Maus front");
            passed++;

            brawler.ConsecutiveNonPenShots = 2;
            brawler.TotalShotsFired = 2;
            TacticalDecision afterTwoNonPens = DoctrineEngine.Decide(brawler, new[] { mausFront }, in terrain, new Vector2(0f, 800f), false, 22f);
            Assert(!afterTwoNonPens.HoldFire, "HoldFire MUST remain false during manoeuvre after 2 non-pen shots");
            Assert(afterTwoNonPens.Intent == TacticalIntentKind.FlankArc, "After 2 non-pen shots, tank transitions to FlankArc manoeuvre");
            Assert(afterTwoNonPens.HasMoveWaypoint, "FlankArc after 2 non-pen shots issues a move waypoint");
            passed += 3;
        }

        // 2. HasGunLos == false (hill blocking barrel) MUST set HoldFire == true and SeekLineOfSight.
        {
            UnitTacticalState unit = CreateState(
                TacticalArchetype.HullDownMbt,
                MakeMbtSpecs("Leopard 2", penMm: 480f, reloadSec: 6.5f, reverseKph: 31f, stabilized: true),
                canAngle: false,
                useShootAndScoot: true,
                fireOnMove: true);

            TargetCandidate blockedTarget = new(
                TargetKey: 102,
                PositionXZ: new Vector2(0f, 500f),
                HeightY: 12f,
                ForwardXZ: new Vector2(0f, -1f),
                DistanceM: 500f,
                HasGunLos: false,
                GunDepressionReachable: true,
                FrontEffectiveMm: 380f,
                SideEffectiveMm: 80f,
                MainGunCaliberMm: 120f,
                FriendlyAttackersAssigned: 0,
                IsTargetingMe: false);

            TerrainSolutions terrain = new(
                HasHullDownPoint: false,
                HullDownXZ: Vector2.Zero,
                IsCurrentlyHullDown: false,
                HasDefiladePoint: false,
                DefiladeXZ: Vector2.Zero,
                HasFlankPoint: false,
                FlankXZ: Vector2.Zero,
                HasLosSeekPoint: true,
                LosSeekXZ: new Vector2(45f, 40f));

            TacticalDecision decision = DoctrineEngine.Decide(unit, new[] { blockedTarget }, in terrain, new Vector2(0f, 800f), false, 15f);
            Assert(decision.HoldFire, "HoldFire MUST be true when HasGunLos == false");
            Assert(decision.Intent == TacticalIntentKind.SeekLineOfSight, "Blocked gun LOS triggers SeekLineOfSight");
            Assert(decision.WaypointXZ == new Vector2(45f, 40f), "SeekLineOfSight uses terrain.LosSeekXZ");
            passed += 3;
        }

        // 3. Target prioritization: penetrable soft target / exposed flank outscores tough front,
        //    commitment hysteresis holds target for 3.0s unless LOS lost or much better penetrable target appears.
        {
            UnitTacticalState ifv = CreateState(
                TacticalArchetype.IfvSupport,
                MakeIfvSpecs("Bradley", penMm: 95f, atgm: true),
                canAngle: false,
                useShootAndScoot: false,
                fireOnMove: true);
            ifv.CurrentTargetKey = 201;
            ifv.TargetCommittedAt = 19f;

            TargetCandidate heavyFront = new(
                TargetKey: 201,
                PositionXZ: new Vector2(0f, 300f),
                HeightY: 0f,
                ForwardXZ: new Vector2(0f, -1f),
                DistanceM: 300f,
                HasGunLos: true,
                GunDepressionReachable: true,
                FrontEffectiveMm: 350f,
                SideEffectiveMm: 90f,
                MainGunCaliberMm: 125f,
                FriendlyAttackersAssigned: 0,
                IsTargetingMe: false);

            TargetCandidate softRecon = new(
                TargetKey: 202,
                PositionXZ: new Vector2(80f, 340f),
                HeightY: 0f,
                ForwardXZ: new Vector2(0f, -1f),
                DistanceM: 349f,
                HasGunLos: true,
                GunDepressionReachable: true,
                FrontEffectiveMm: 30f,
                SideEffectiveMm: 20f,
                MainGunCaliberMm: 30f,
                FriendlyAttackersAssigned: 0,
                IsTargetingMe: false);

            TargetCandidate? pick = TargetAndFirePolicy.SelectTarget(ifv, new[] { heavyFront, softRecon }, 20f);
            Assert(pick.HasValue && pick.Value.TargetKey == 202, "Autocannon IFV prioritizes penetrable soft target over tough heavy front");
            Assert(TargetAndFirePolicy.ChoosePreferredAmmo(in ifv.Specs, ifv.PositionXZ, in softRecon) == TacticalAmmoKind.HighExplosive,
                "Thin <= 35mm armour selects HighExplosive");
            passed += 2;

            // Aspect angle side shot switches presented armour to SideEffectiveMm.
            TargetCandidate exposedSideHeavy = heavyFront with
            {
                TargetKey = 203,
                PositionXZ = new Vector2(0f, 300f),
                ForwardXZ = new Vector2(1f, 0f) // Broadside = 90 deg
            };
            float sideArmour = TargetAndFirePolicy.GetPresentedArmourMm(ifv.PositionXZ, in exposedSideHeavy);
            Assert(MathF.Abs(sideArmour - 90f) < 0.1f, "90-deg broadside uses SideEffectiveMm");
            passed++;

            // Commitment hysteresis keeps current target within 3.0s against an equally tough peer.
            TargetCandidate peerHeavy = heavyFront with { TargetKey = 204, DistanceM = 280f };
            TargetCandidate? held = TargetAndFirePolicy.SelectTarget(ifv, new[] { heavyFront, peerHeavy }, 20.5f);
            Assert(held.HasValue && held.Value.TargetKey == 201, "Commitment hysteresis holds target within 3.0s against similar peer");
            passed++;
        }

        // 4. ATGM guidance hold & IFV ATGM ammo selection at >= 420m vs >= 80mm armour.
        {
            UnitTacticalState ifv = CreateState(
                TacticalArchetype.IfvSupport,
                MakeIfvSpecs("BMP-2", penMm: 85f, atgm: true),
                canAngle: false,
                useShootAndScoot: false,
                fireOnMove: true);
            ifv.CurrentTargetKey = 301;
            ifv.AtgmGuidanceHoldUntil = 55f;

            TargetCandidate distantMbt = new(
                TargetKey: 301,
                PositionXZ: new Vector2(0f, 550f),
                HeightY: 0f,
                ForwardXZ: new Vector2(0f, -1f),
                DistanceM: 550f,
                HasGunLos: true,
                GunDepressionReachable: true,
                FrontEffectiveMm: 260f,
                SideEffectiveMm: 80f,
                MainGunCaliberMm: 120f,
                FriendlyAttackersAssigned: 0,
                IsTargetingMe: false);

            TerrainSolutions terrain = EmptyTerrain();
            TacticalDecision hold = DoctrineEngine.Decide(ifv, new[] { distantMbt }, in terrain, new Vector2(0f, 800f), false, 52f);
            Assert(hold.Intent == TacticalIntentKind.HoldForAtgmGuidance, "Active ATGM flight triggers HoldForAtgmGuidance");
            Assert(hold.StopToFire && !hold.HasMoveWaypoint && !hold.HoldFire, "ATGM hold stops to guide and keeps HoldFire = false");
            Assert(hold.PreferredNextAmmo == TacticalAmmoKind.Atgm, "IFV at >= 420m vs >= 80mm selects ATGM");
            passed += 3;
        }

        // 5. Defensive smoke trigger on penetration / immobilization / thin hull hit + 45s cooldown.
        {
            UnitTacticalState mbt = CreateState(
                TacticalArchetype.HullDownMbt,
                MakeMbtSpecs("Abrams", penMm: 500f, reloadSec: 6f, reverseKph: 38f, stabilized: true, hasSmoke: true),
                canAngle: false,
                useShootAndScoot: true,
                fireOnMove: true);
            mbt.RecentPenetrationsTaken = 1;
            mbt.LastSmokeFiredAt = 10f;

            TargetCandidate enemy = MakeTarget(401, 400f, 300f, 80f, 120f, targetingMe: true);
            TerrainSolutions terrain = EmptyTerrain();

            TacticalDecision cooldownBlocked = DoctrineEngine.Decide(mbt, new[] { enemy }, in terrain, new Vector2(0f, 900f), false, 40f);
            Assert(!cooldownBlocked.TriggerSmokeSalvo, "Smoke respects 45s cooldown");

            TacticalDecision smokeTriggered = DoctrineEngine.Decide(mbt, new[] { enemy }, in terrain, new Vector2(0f, 900f), false, 60f);
            Assert(smokeTriggered.TriggerSmokeSalvo, "Smoke triggers on penetration taken after 45s cooldown");
            passed += 2;
        }

        // 6. Tiger reload angling vs T-72 non-angling.
        {
            UnitTacticalState tiger = CreateState(
                TacticalArchetype.HeavyBrawler,
                MakeHeavySpecs("Tiger I", penMm: 165f, reloadSec: 7.5f, reverseKph: 8f, canAngle: true),
                canAngle: true,
                useShootAndScoot: false,
                fireOnMove: false,
                preferredHullAngleDeg: 22f);
            tiger.GunLoaded = false;
            tiger.ReloadFraction = 0.45f;

            UnitTacticalState t72 = CreateState(
                TacticalArchetype.HeavyBrawler,
                MakeHeavySpecs("T-72", penMm: 420f, reloadSec: 7.1f, reverseKph: 4f, canAngle: false),
                canAngle: false,
                useShootAndScoot: false,
                fireOnMove: true,
                preferredHullAngleDeg: 0f);
            t72.GunLoaded = false;
            t72.ReloadFraction = 0.45f;

            TargetCandidate enemy = MakeTarget(501, 300f, 140f, 70f, 105f, targetingMe: true);
            TerrainSolutions terrain = EmptyTerrain();

            TacticalDecision tigerDec = DoctrineEngine.Decide(tiger, new[] { enemy }, in terrain, new Vector2(0f, 800f), false, 30f);
            TacticalDecision t72Dec = DoctrineEngine.Decide(t72, new[] { enemy }, in terrain, new Vector2(0f, 800f), false, 30f);

            Assert(tigerDec.Intent == TacticalIntentKind.AngleHullDuringReload, "Tiger diamond-angles during reload");
            Assert(Vector2.Dot(tigerDec.DesiredFacingXZ, new Vector2(0f, 1f)) < 0.96f, "Tiger DesiredFacingXZ is rotated off target line");
            Assert(t72Dec.Intent != TacticalIntentKind.AngleHullDuringReload, "T-72 does NOT diamond-angle during reload");
            passed += 3;
        }

        // 7. Leopard 2 reverse turret-peek vs T-72 staying forward.
        {
            UnitTacticalState leo2 = CreateState(
                TacticalArchetype.HullDownMbt,
                MakeMbtSpecs("Leopard 2A4", penMm: 490f, reloadSec: 6.5f, reverseKph: 31f, stabilized: true),
                canAngle: false,
                useShootAndScoot: true,
                fireOnMove: true);
            leo2.GunLoaded = false;
            leo2.ReloadFraction = 0.40f;

            UnitTacticalState t72Mbt = CreateState(
                TacticalArchetype.HullDownMbt,
                MakeMbtSpecs("T-72B", penMm: 440f, reloadSec: 7.1f, reverseKph: 4f, stabilized: true),
                canAngle: false,
                useShootAndScoot: false,
                fireOnMove: true);
            t72Mbt.GunLoaded = false;
            t72Mbt.ReloadFraction = 0.40f;

            TerrainSolutions hullDownTerrain = new(
                HasHullDownPoint: true,
                HullDownXZ: new Vector2(0f, 20f),
                IsCurrentlyHullDown: true,
                HasDefiladePoint: true,
                DefiladeXZ: new Vector2(0f, -25f),
                HasFlankPoint: false,
                FlankXZ: Vector2.Zero,
                HasLosSeekPoint: false,
                LosSeekXZ: Vector2.Zero);

            TargetCandidate enemy = MakeTarget(601, 450f, 300f, 80f, 120f, targetingMe: true);

            TacticalDecision leoReload = DoctrineEngine.Decide(leo2, new[] { enemy }, in hullDownTerrain, new Vector2(0f, 900f), false, 40f);
            TacticalDecision t72Reload = DoctrineEngine.Decide(t72Mbt, new[] { enemy }, in hullDownTerrain, new Vector2(0f, 900f), false, 40f);

            Assert(leoReload.Intent == TacticalIntentKind.ReverseIntoDefilade && leoReload.ForceReverseMove,
                "Leopard 2 reverses into defilade during reload");
            Assert(t72Reload.Intent == TacticalIntentKind.HoldAndEngage,
                "T-72 (no shoot-and-scoot) stays forward instead of reversing slowly");

            leo2.ReloadFraction = 0.90f;
            hullDownTerrain = hullDownTerrain with { IsCurrentlyHullDown = false };
            TacticalDecision leoPeek = DoctrineEngine.Decide(leo2, new[] { enemy }, in hullDownTerrain, new Vector2(0f, 900f), false, 43f);
            Assert(leoPeek.Intent == TacticalIntentKind.CreepOutToPeek, "Leopard 2 creeps out to peek when reload >= 0.85");
            passed += 3;
        }

        // 8. LightFlanker never sits stationary trading frontal shots.
        {
            UnitTacticalState light = CreateState(
                TacticalArchetype.LightFlanker,
                MakeLightSpecs("M18 Hellcat", penMm: 145f, stabilized: false),
                canAngle: false,
                useShootAndScoot: false,
                fireOnMove: false);

            TargetCandidate frontalEnemy = MakeTarget(701, 260f, 130f, 60f, 88f, targetingMe: true);
            TerrainSolutions terrain = EmptyTerrain();
            TacticalDecision dec = DoctrineEngine.Decide(light, new[] { frontalEnemy }, in terrain, new Vector2(0f, 800f), false, 20f);
            Assert(dec.Intent == TacticalIntentKind.FlankArc && dec.HasMoveWaypoint && !dec.HoldFire,
                "LightFlanker executes FlankArc off enemy front arc with HoldFire = false");
            passed++;
        }

        // 9. IfvSupport self-preservation against >= 75mm threat & CasemateSniper retreat when too close.
        {
            UnitTacticalState ifv = CreateState(
                TacticalArchetype.IfvSupport,
                MakeIfvSpecs("Warrior", penMm: 110f, atgm: false),
                canAngle: false,
                useShootAndScoot: false,
                fireOnMove: true);
            TerrainSolutions defiladeTerrain = new(
                HasHullDownPoint: false,
                HullDownXZ: Vector2.Zero,
                IsCurrentlyHullDown: false,
                HasDefiladePoint: true,
                DefiladeXZ: new Vector2(-20f, -30f),
                HasFlankPoint: false,
                FlankXZ: Vector2.Zero,
                HasLosSeekPoint: false,
                LosSeekXZ: Vector2.Zero);
            TargetCandidate mbtThreat = MakeTarget(801, 220f, 180f, 70f, 120f, targetingMe: true);
            TacticalDecision ifvDec = DoctrineEngine.Decide(ifv, new[] { mbtThreat }, in defiladeTerrain, new Vector2(0f, 800f), false, 70f);
            Assert(ifvDec.Intent == TacticalIntentKind.ReverseIntoDefilade && ifvDec.TriggerSmokeSalvo && !ifvDec.HoldFire,
                "IFV targeted by heavy gun reverses into defilade and pops smoke while suppressing");
            passed++;

            UnitTacticalState casemate = CreateState(
                TacticalArchetype.CasemateSniper,
                MakeCasemateSpecs("Jagdpanther", penMm: 235f, reverseKph: 14f),
                canAngle: false,
                useShootAndScoot: false,
                fireOnMove: false);
            TargetCandidate tooClose = MakeTarget(802, 120f, 150f, 75f, 85f, targetingMe: true);
            TacticalDecision tdRetreat = DoctrineEngine.Decide(casemate, new[] { tooClose }, in defiladeTerrain, new Vector2(0f, 800f), false, 80f);
            Assert(tdRetreat.Intent == TacticalIntentKind.RetreatToOverwatch && tdRetreat.ForceReverseMove && !tdRetreat.HoldFire,
                "CasemateSniper retreats to overwatch when enemy enters TooCloseRetreatRangeM");
            passed++;
        }

        // 10. KV-2 PeekABoom strict reload discipline.
        {
            UnitTacticalState kv2 = CreateState(
                TacticalArchetype.PeekABoom,
                MakeHeavySpecs("KV-2", penMm: 135f, reloadSec: 24f, reverseKph: 12f, canAngle: false),
                canAngle: false,
                useShootAndScoot: true,
                fireOnMove: false);
            kv2.GunLoaded = false;
            kv2.ReloadFraction = 0.30f;

            TerrainSolutions terrain = new(
                HasHullDownPoint: true,
                HullDownXZ: new Vector2(0f, 15f),
                IsCurrentlyHullDown: false,
                HasDefiladePoint: true,
                DefiladeXZ: new Vector2(0f, -20f),
                HasFlankPoint: false,
                FlankXZ: Vector2.Zero,
                HasLosSeekPoint: false,
                LosSeekXZ: Vector2.Zero);
            TargetCandidate target = MakeTarget(901, 280f, 100f, 60f, 76f, targetingMe: false);

            TacticalDecision pullBack = DoctrineEngine.Decide(kv2, new[] { target }, in terrain, new Vector2(0f, 800f), false, 10f);
            Assert(pullBack.Intent == TacticalIntentKind.ReverseIntoDefilade && pullBack.ForceReverseMove,
                "KV-2 pulls back into defilade during long reload");

            kv2.ReloadFraction = 0.90f;
            TacticalDecision creepOut = DoctrineEngine.Decide(kv2, new[] { target }, in terrain, new Vector2(0f, 800f), false, 28f);
            Assert(creepOut.Intent == TacticalIntentKind.CreepOutToPeek,
                "KV-2 creeps out when ReloadFraction >= 0.85");

            kv2.GunLoaded = true;
            kv2.ReloadFraction = 1.0f;
            TacticalDecision fireHeavy = DoctrineEngine.Decide(kv2, new[] { target }, in terrain, new Vector2(0f, 800f), false, 31f);
            Assert(fireHeavy.Intent == TacticalIntentKind.HoldAndEngage && fireHeavy.StopToFire && !fireHeavy.HoldFire,
                "KV-2 halts to fire loaded heavy round with HoldFire = false");
            passed += 3;
        }

        // 11. No visible targets -> SearchLastKnown within 22m of objective.
        {
            UnitTacticalState scout = CreateState(
                TacticalArchetype.LightFlanker,
                MakeLightSpecs("Scout", penMm: 90f, stabilized: true),
                canAngle: false,
                useShootAndScoot: false,
                fireOnMove: true);
            scout.PositionXZ = new Vector2(10f, 10f);
            TerrainSolutions terrain = EmptyTerrain();
            TacticalDecision search = DoctrineEngine.Decide(scout, Array.Empty<TargetCandidate>(), in terrain, new Vector2(20f, 10f), false, 5f);
            Assert(search.Intent == TacticalIntentKind.SearchLastKnown, "Within 22m of objective with no targets triggers SearchLastKnown");
            passed++;
        }

        // 12. Halt-to-shoot, anti-stall stride, snapshot brake, and dedicated ATGM standoff launch.
        {
            // Unstabilized loaded tank moving on waypoint halts up to 4.5s, then strides so it cannot stall forever.
            Assert(TargetAndFirePolicy.ShouldHaltToShoot(
                hasMoveWaypoint: true, stopToFireRequested: true, fireOnMoveAllowed: false, gunLoaded: true,
                haltElapsedSec: 1.5f, inForcedStrideWindow: false, loadedUnfiredSec: 1.5f,
                inSnapshotWindow: false, canStartSnapshot: false),
                "Unstabilized loaded tank halts to fire during waypoint move");
            Assert(!TargetAndFirePolicy.ShouldHaltToShoot(
                hasMoveWaypoint: true, stopToFireRequested: true, fireOnMoveAllowed: false, gunLoaded: true,
                haltElapsedSec: 4.6f, inForcedStrideWindow: false, loadedUnfiredSec: 4.6f,
                inSnapshotWindow: false, canStartSnapshot: false),
                "After 4.5s without firing, unstabilized tank resumes movement stride");
            Assert(!TargetAndFirePolicy.ShouldHaltToShoot(
                hasMoveWaypoint: true, stopToFireRequested: true, fireOnMoveAllowed: false, gunLoaded: false,
                haltElapsedSec: 0f, inForcedStrideWindow: false, loadedUnfiredSec: 0f,
                inSnapshotWindow: false, canStartSnapshot: false),
                "Reloading tank immediately resumes manoeuvre without halting");

            // Stabilized tank fires on the move initially, then takes a short snapshot brake if unfired >= 3.8s.
            Assert(!TargetAndFirePolicy.ShouldHaltToShoot(
                hasMoveWaypoint: true, stopToFireRequested: false, fireOnMoveAllowed: true, gunLoaded: true,
                haltElapsedSec: 0f, inForcedStrideWindow: false, loadedUnfiredSec: 1.2f,
                inSnapshotWindow: false, canStartSnapshot: true),
                "Stabilized tank keeps moving during initial aim window");
            Assert(TargetAndFirePolicy.ShouldHaltToShoot(
                hasMoveWaypoint: true, stopToFireRequested: false, fireOnMoveAllowed: true, gunLoaded: true,
                haltElapsedSec: 0f, inForcedStrideWindow: false, loadedUnfiredSec: 4.0f,
                inSnapshotWindow: false, canStartSnapshot: true),
                "Stabilized tank takes brief snapshot brake after >= 3.8s unfired on rough terrain");
            passed += 5;

            // Dedicated 149mm ATGM carrier at 280m halts to launch guided missile instead of charging in.
            TankSpecs atgmCarrierSpecs = new(
                DesignName: "Light ATGM Carrier",
                MassTons: 10.1f,
                PowerToWeightHpPerTon: 19.3f,
                MaxForwardSpeedKph: 62f,
                MaxReverseSpeedKph: 9f,
                FrontHullEffectiveMm: 6f,
                FrontTurretEffectiveMm: 16f,
                SideHullEffectiveMm: 5f,
                HasFrontEraOrComposite: false,
                HasTurretRing: true,
                TotalAzimuthArcDeg: 360f,
                TurretTraverseDegPerSec: 28f,
                GunDepressionDeg: -10f,
                GunElevationDeg: 20f,
                MainGunCaliberMm: 149f,
                MainGunMuzzleVelocityMps: 220f,
                EstimatedPenetrationMm: 204f,
                BaseReloadSeconds: 12.3f,
                HasAutoloader: false,
                IsStabilized: false,
                IsWheeled: false,
                HasHydropneumatic: false,
                HasAtgmLauncher: true,
                HasMixedAmmo: false,
                HasSmokeLaunchers: false,
                CreationYear: 1978);
            UnitTacticalState atgmState = CreateState(
                TacticalArchetype.IfvSupport,
                atgmCarrierSpecs,
                canAngle: false,
                useShootAndScoot: false,
                fireOnMove: false);
            atgmState.GunLoaded = true;
            TargetCandidate midRangeMbt = MakeTarget(1001, 280f, 150f, 80f, 105f, targetingMe: false);
            TerrainSolutions terrain = EmptyTerrain();
            TacticalDecision atgmDec = DoctrineEngine.Decide(atgmState, new[] { midRangeMbt }, in terrain, new Vector2(0f, 800f), false, 15f);
            Assert(atgmDec.Intent == TacticalIntentKind.HoldAndEngage && atgmDec.StopToFire && !atgmDec.HasMoveWaypoint && !atgmDec.HoldFire,
                "Dedicated ATGM carrier halts to fire at >= 130m");
            Assert(atgmDec.PreferredNextAmmo == TacticalAmmoKind.Atgm,
                "Dedicated ATGM carrier prefers ATGM round");
            passed += 2;
        }

        // 13. Dunes regressions (0.1.3):
        //     a) Unreachable depression with 0m stale HullDown/LosSeek never returns a < 14m self-waypoint;
        //     b) LightFlanker stationary displacement commits across 0.25s ticks instead of ping-ponging to HoldAndEngage;
        //     c) Fire-stall watchdog forces a committed FlankArc displacement after >= 4.5s stationary with 0 shots;
        //     d) Exposed flanker with HasGunLos=true decisively beats closer behind-hill enemy with HasGunLos=false.
        {
            // 13a. Puma II 250 (-3.8 deg depression) stuck on dune with 0m terrain points must pick >= 14m relocation!
            UnitTacticalState puma250 = CreateState(
                TacticalArchetype.PeekABoom,
                MakeHeavySpecs("Puma II 250", penMm: 249f, reloadSec: 24.7f, reverseKph: 9f, canAngle: false),
                canAngle: false,
                useShootAndScoot: false,
                fireOnMove: false);
            puma250.PositionXZ = new Vector2(100f, 100f);
            puma250.GunLoaded = true;
            puma250.ReloadFraction = 1.0f;

            TargetCandidate belowDuneEnemy = new(
                TargetKey: 1301,
                PositionXZ: new Vector2(100f, 231f),
                HeightY: -8f,
                ForwardXZ: new Vector2(0f, -1f),
                DistanceM: 131f,
                HasGunLos: true,
                GunDepressionReachable: false,
                FrontEffectiveMm: 40f,
                SideEffectiveMm: 20f,
                MainGunCaliberMm: 90f,
                FriendlyAttackersAssigned: 0,
                IsTargetingMe: false);

            // Simulate degenerate 0m terrain points at unit's exact position: DoctrineEngine must reject them!
            TerrainSolutions zeroDistTerrain = new(
                HasHullDownPoint: true,
                HullDownXZ: puma250.PositionXZ,
                IsCurrentlyHullDown: false,
                HasDefiladePoint: false,
                DefiladeXZ: Vector2.Zero,
                HasFlankPoint: false,
                FlankXZ: Vector2.Zero,
                HasLosSeekPoint: true,
                LosSeekXZ: puma250.PositionXZ);

            TacticalDecision pumaReloc = DoctrineEngine.Decide(puma250, new[] { belowDuneEnemy }, in zeroDistTerrain, new Vector2(100f, 500f), false, 20f);
            Assert(pumaReloc.HasMoveWaypoint && !pumaReloc.StopToFire && pumaReloc.HoldFire,
                "Depression-blocked PeekABoom must hold fire and move without braking in place");
            Assert(Vector2.Distance(puma250.PositionXZ, pumaReloc.WaypointXZ) >= TerrainMath.MinRelocationDistanceM,
                "Relocation waypoint must NEVER be < 14m from current position");
            passed += 2;

            // 13b. LightFlanker on enemy flank that sat stationary > 4s commits to FlankArc across 0.25s ticks (no ping-pong!).
            UnitTacticalState amx13 = CreateState(
                TacticalArchetype.LightFlanker,
                MakeLightSpecs("AMX-13-90", penMm: 220f, stabilized: false),
                canAngle: false,
                useShootAndScoot: true,
                fireOnMove: false);
            amx13.PositionXZ = Vector2.Zero;
            amx13.CurrentSpeedMps = 0f;
            amx13.StationarySince = 10f; // stationary for 5.0s at t=15.0s

            TargetCandidate broadsideEnemy = new(
                TargetKey: 1302,
                PositionXZ: new Vector2(0f, 160f),
                HeightY: 0f,
                ForwardXZ: new Vector2(1f, 0f), // 90-deg side aspect
                DistanceM: 160f,
                HasGunLos: true,
                GunDepressionReachable: true,
                FrontEffectiveMm: 120f,
                SideEffectiveMm: 60f,
                MainGunCaliberMm: 105f,
                FriendlyAttackersAssigned: 0,
                IsTargetingMe: false);

            TerrainSolutions emptyTerrain = EmptyTerrain();
            TacticalDecision tick1 = DoctrineEngine.Decide(amx13, new[] { broadsideEnemy }, in emptyTerrain, new Vector2(0f, 500f), false, 15.0f);
            amx13.ActiveIntent = tick1.Intent;
            amx13.IntentStartedAt = 15.0f;
            TacticalDecision tick2 = DoctrineEngine.Decide(amx13, new[] { broadsideEnemy }, in emptyTerrain, new Vector2(0f, 500f), false, 15.25f);
            Assert(tick1.Intent == TacticalIntentKind.FlankArc && !tick1.StopToFire,
                "Stationary LightFlanker initiates FlankArc with StopToFire = false");
            Assert(tick2.Intent == TacticalIntentKind.FlankArc && tick2.HasMoveWaypoint && !tick2.StopToFire,
                "0.25s later while still accelerating from 0 m/s, LightFlanker stays in FlankArc instead of snapping back to HoldAndEngage");
            passed += 2;

            // 13c. Fire-stall watchdog breaks stationary deadlock for any mobile tank after >= 4.5s with 0 shots fired.
            UnitTacticalState stalledBrawler = CreateState(
                TacticalArchetype.HeavyBrawler,
                MakeHeavySpecs("M48A5", penMm: 290f, reloadSec: 7.5f, reverseKph: 10f, canAngle: false),
                canAngle: false,
                useShootAndScoot: false,
                fireOnMove: false);
            stalledBrawler.GunLoaded = true;
            stalledBrawler.StalledAimSeconds = 4.8f;

            TacticalDecision stallBreak = DoctrineEngine.Decide(stalledBrawler, new[] { broadsideEnemy }, in emptyTerrain, new Vector2(0f, 500f), false, 30f);
            Assert(stallBreak.Intent == TacticalIntentKind.FlankArc && stallBreak.HasMoveWaypoint && !stallBreak.StopToFire && !stallBreak.HoldFire,
                "Fire-stall watchdog forces committed FlankArc move with StopToFire=false and HoldFire=false");
            passed++;

            // 13d. Flanking player in the open (HasGunLos=true) decisively outscores closer enemy behind hill (HasGunLos=false),
            //      even within the 3.0s commitment window!
            stalledBrawler.CurrentTargetKey = 1390;
            stalledBrawler.TargetCommittedAt = 39.0f;
            TargetCandidate closerBehindHill = new(
                TargetKey: 1390,
                PositionXZ: new Vector2(0f, 95f),
                HeightY: 0f,
                ForwardXZ: new Vector2(0f, -1f),
                DistanceM: 95f,
                HasGunLos: false,
                GunDepressionReachable: true,
                FrontEffectiveMm: 80f,
                SideEffectiveMm: 40f,
                MainGunCaliberMm: 90f,
                FriendlyAttackersAssigned: 0,
                IsTargetingMe: false);
            TargetCandidate flankingPlayer = new(
                TargetKey: 1391,
                PositionXZ: new Vector2(145f, 0f),
                HeightY: 0f,
                ForwardXZ: new Vector2(-1f, 0f),
                DistanceM: 145f,
                HasGunLos: true,
                GunDepressionReachable: true,
                FrontEffectiveMm: 120f,
                SideEffectiveMm: 80f,
                MainGunCaliberMm: 120f,
                FriendlyAttackersAssigned: 0,
                IsTargetingMe: true);

            TargetCandidate? switched = TargetAndFirePolicy.SelectTarget(stalledBrawler, new[] { closerBehindHill, flankingPlayer }, 40.0f);
            Assert(switched.HasValue && switched.Value.TargetKey == 1391,
                "Tank immediately switches off behind-hill enemy onto flanking player with clear LOS");
            passed++;

            // 13e. Spawn NeverLoaded guard (0.1.4): HullDownMbt / PeekABoom with TotalShotsFired == 0 and ReloadFraction == 0
            //      must NOT mistake initial unloaded breech for post-shot reload and reverse into defilade at t=0!
            UnitTacticalState freshLeo2 = CreateState(
                TacticalArchetype.HullDownMbt,
                MakeMbtSpecs("Leopard 2a6-AMAP", penMm: 369f, reloadSec: 9.4f, reverseKph: 21f, stabilized: true),
                canAngle: false,
                useShootAndScoot: true,
                fireOnMove: true);
            freshLeo2.TotalShotsFired = 0;
            freshLeo2.GunLoaded = false;
            freshLeo2.ReloadFraction = 0.0f;

            TerrainSolutions spawnTerrain = new(
                HasHullDownPoint: false,
                HullDownXZ: Vector2.Zero,
                IsCurrentlyHullDown: false,
                HasDefiladePoint: true,
                DefiladeXZ: new Vector2(0f, -26f),
                HasFlankPoint: false,
                FlankXZ: Vector2.Zero,
                HasLosSeekPoint: true,
                LosSeekXZ: new Vector2(24f, 20f));

            TacticalDecision spawnBlocked = DoctrineEngine.Decide(freshLeo2, new[] { closerBehindHill }, in spawnTerrain, new Vector2(0f, 500f), false, 1.0f);
            Assert(spawnBlocked.Intent != TacticalIntentKind.ReverseIntoDefilade,
                "Freshly spawned tank with 0 shots fired and 0% reload must seek LOS / advance, NOT reverse into defilade");

            TargetCandidate openTarget = closerBehindHill with { HasGunLos = true, IsTargetingMe = true };
            TacticalDecision spawnClear = DoctrineEngine.Decide(freshLeo2, new[] { openTarget }, in spawnTerrain, new Vector2(0f, 500f), false, 1.5f);
            Assert(spawnClear.Intent != TacticalIntentKind.ReverseIntoDefilade && !spawnClear.HoldFire,
                "Freshly spawned tank with clear LOS engages forward while loading round #1 instead of reversing");
            passed += 2;

            // 13f. Terrain / dune trigger hold (0.1.6): committed manoeuvre MUST hold fire whenever either
            //      HasGunLos or GunDepressionReachable drops false behind/on a sand dune, and release HoldFire
            //      immediately once both are true.
            UnitTacticalState oplot = CreateState(
                TacticalArchetype.HullDownMbt,
                MakeMbtSpecs("T-84 Oplot-M", penMm: 520f, reloadSec: 6.5f, reverseKph: 32f, stabilized: true),
                canAngle: false,
                useShootAndScoot: true,
                fireOnMove: true);
            oplot.PositionXZ = Vector2.Zero;
            TargetCandidate duneBlocked = MakeTarget(1401, 520f, 320f, 80f, 120f, targetingMe: true) with { HasGunLos = false };
            TacticalDecision seekLeg1 = DoctrineEngine.Decide(oplot, new[] { duneBlocked }, in spawnTerrain, new Vector2(0f, 800f), false, 10.0f);
            Assert(seekLeg1.HoldFire, "Initial blocked dune LOS sets HoldFire = true");

            // Next tick during committed leg: LOS cleared over crest, but hull still pitched uphill so depression unreachable!
            TargetCandidate uphillNoDep = duneBlocked with { HasGunLos = true, GunDepressionReachable = false };
            TacticalDecision seekLeg2 = DoctrineEngine.Decide(oplot, new[] { uphillNoDep }, in spawnTerrain, new Vector2(0f, 800f), false, 10.25f);
            Assert(seekLeg2.HoldFire && !seekLeg2.FireOnTheMove,
                "Committed manoeuvre on uphill dune backslope with unreachable depression MUST keep HoldFire = true");

            // Once tank crests 7m forward and both HasGunLos && GunDepressionReachable are true, HoldFire releases!
            oplot.PositionXZ = new Vector2(5f, 5f);
            TargetCandidate crestedClear = duneBlocked with { HasGunLos = true, GunDepressionReachable = true };
            TacticalDecision crestedDec = DoctrineEngine.Decide(oplot, new[] { crestedClear }, in spawnTerrain, new Vector2(0f, 800f), false, 11.0f);
            Assert(!crestedDec.HoldFire, "Once crest and gun depression are both clear, HoldFire releases immediately");
            passed += 3;
        }

        return passed;
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException("DoctrineEngineTests assertion failed: " + message);
    }

    private static TerrainSolutions EmptyTerrain() => new(
        HasHullDownPoint: false,
        HullDownXZ: Vector2.Zero,
        IsCurrentlyHullDown: false,
        HasDefiladePoint: false,
        DefiladeXZ: Vector2.Zero,
        HasFlankPoint: false,
        FlankXZ: Vector2.Zero,
        HasLosSeekPoint: false,
        LosSeekXZ: Vector2.Zero);

    private static TargetCandidate MakeTarget(
        long key,
        float distanceM,
        float frontMm,
        float sideMm,
        float caliberMm,
        bool targetingMe) => new(
            TargetKey: key,
            PositionXZ: new Vector2(0f, distanceM),
            HeightY: 0f,
            ForwardXZ: new Vector2(0f, -1f),
            DistanceM: distanceM,
            HasGunLos: true,
            GunDepressionReachable: true,
            FrontEffectiveMm: frontMm,
            SideEffectiveMm: sideMm,
            MainGunCaliberMm: caliberMm,
            FriendlyAttackersAssigned: 0,
            IsTargetingMe: targetingMe);

    private static UnitTacticalState CreateState(
        TacticalArchetype archetype,
        TankSpecs specs,
        bool canAngle,
        bool useShootAndScoot,
        bool fireOnMove,
        float preferredHullAngleDeg = 20f)
    {
        return new UnitTacticalState
        {
            UnitKey = 1,
            Slot = 0,
            Friendly = true,
            Specs = specs,
            Profile = new TacticalProfile(
                Archetype: archetype,
                OptimalMinRangeM: 120f,
                OptimalMaxRangeM: 600f,
                TooCloseRetreatRangeM: 180f,
                PreferredHullAngleDeg: preferredHullAngleDeg,
                CanAngleDuringReload: canAngle,
                UseShootAndScoot: useShootAndScoot,
                FireOnTheMoveAllowed: fireOnMove,
                PreferHullDown: archetype == TacticalArchetype.HullDownMbt,
                PreferWideFlank: archetype == TacticalArchetype.LightFlanker,
                FlankLateralOffsetM: 90f,
                GunDepressionMagnitudeDeg: specs.DepressionMagnitudeDeg,
                GunElevationMagnitudeDeg: specs.ElevationMagnitudeDeg),
            PositionXZ = Vector2.Zero,
            ForwardXZ = new Vector2(0f, 1f),
            Mobile = true,
            GunLoaded = true,
            ReloadFraction = 1f,
            FlankSign = 1
        };
    }

    private static TankSpecs MakeHeavySpecs(string name, float penMm, float reloadSec, float reverseKph, bool canAngle) => new(
        DesignName: name,
        MassTons: 55f,
        PowerToWeightHpPerTon: 12f,
        MaxForwardSpeedKph: 38f,
        MaxReverseSpeedKph: reverseKph,
        FrontHullEffectiveMm: canAngle ? 105f : 180f,
        FrontTurretEffectiveMm: 120f,
        SideHullEffectiveMm: 80f,
        HasFrontEraOrComposite: false,
        HasTurretRing: true,
        TotalAzimuthArcDeg: 360f,
        TurretTraverseDegPerSec: 16f,
        GunDepressionDeg: -7f,
        GunElevationDeg: 18f,
        MainGunCaliberMm: 88f,
        MainGunMuzzleVelocityMps: 800f,
        EstimatedPenetrationMm: penMm,
        BaseReloadSeconds: reloadSec,
        HasAutoloader: false,
        IsStabilized: false,
        IsWheeled: false,
        HasHydropneumatic: false,
        HasAtgmLauncher: false,
        HasMixedAmmo: true,
        HasSmokeLaunchers: true,
        CreationYear: 1943);

    private static TankSpecs MakeMbtSpecs(string name, float penMm, float reloadSec, float reverseKph, bool stabilized, bool hasSmoke = true) => new(
        DesignName: name,
        MassTons: 56f,
        PowerToWeightHpPerTon: 24f,
        MaxForwardSpeedKph: 68f,
        MaxReverseSpeedKph: reverseKph,
        FrontHullEffectiveMm: 450f,
        FrontTurretEffectiveMm: 620f,
        SideHullEffectiveMm: 80f,
        HasFrontEraOrComposite: true,
        HasTurretRing: true,
        TotalAzimuthArcDeg: 360f,
        TurretTraverseDegPerSec: 36f,
        GunDepressionDeg: -9f,
        GunElevationDeg: 20f,
        MainGunCaliberMm: 120f,
        MainGunMuzzleVelocityMps: 1650f,
        EstimatedPenetrationMm: penMm,
        BaseReloadSeconds: reloadSec,
        HasAutoloader: false,
        IsStabilized: stabilized,
        IsWheeled: false,
        HasHydropneumatic: false,
        HasAtgmLauncher: false,
        HasMixedAmmo: true,
        HasSmokeLaunchers: hasSmoke,
        CreationYear: 1985);

    private static TankSpecs MakeLightSpecs(string name, float penMm, bool stabilized) => new(
        DesignName: name,
        MassTons: 18f,
        PowerToWeightHpPerTon: 26f,
        MaxForwardSpeedKph: 72f,
        MaxReverseSpeedKph: 24f,
        FrontHullEffectiveMm: 25f,
        FrontTurretEffectiveMm: 25f,
        SideHullEffectiveMm: 15f,
        HasFrontEraOrComposite: false,
        HasTurretRing: true,
        TotalAzimuthArcDeg: 360f,
        TurretTraverseDegPerSec: 32f,
        GunDepressionDeg: -10f,
        GunElevationDeg: 20f,
        MainGunCaliberMm: 76f,
        MainGunMuzzleVelocityMps: 790f,
        EstimatedPenetrationMm: penMm,
        BaseReloadSeconds: 4.5f,
        HasAutoloader: false,
        IsStabilized: stabilized,
        IsWheeled: false,
        HasHydropneumatic: false,
        HasAtgmLauncher: false,
        HasMixedAmmo: true,
        HasSmokeLaunchers: true,
        CreationYear: 1944);

    private static TankSpecs MakeIfvSpecs(string name, float penMm, bool atgm) => new(
        DesignName: name,
        MassTons: 25f,
        PowerToWeightHpPerTon: 22f,
        MaxForwardSpeedKph: 65f,
        MaxReverseSpeedKph: 18f,
        FrontHullEffectiveMm: 45f,
        FrontTurretEffectiveMm: 50f,
        SideHullEffectiveMm: 25f,
        HasFrontEraOrComposite: false,
        HasTurretRing: true,
        TotalAzimuthArcDeg: 360f,
        TurretTraverseDegPerSec: 40f,
        GunDepressionDeg: -9f,
        GunElevationDeg: 45f,
        MainGunCaliberMm: 30f,
        MainGunMuzzleVelocityMps: 1100f,
        EstimatedPenetrationMm: penMm,
        BaseReloadSeconds: 0.3f,
        HasAutoloader: true,
        IsStabilized: true,
        IsWheeled: false,
        HasHydropneumatic: false,
        HasAtgmLauncher: atgm,
        HasMixedAmmo: true,
        HasSmokeLaunchers: true,
        CreationYear: 1982);

    private static TankSpecs MakeCasemateSpecs(string name, float penMm, float reverseKph) => new(
        DesignName: name,
        MassTons: 45f,
        PowerToWeightHpPerTon: 14f,
        MaxForwardSpeedKph: 46f,
        MaxReverseSpeedKph: reverseKph,
        FrontHullEffectiveMm: 160f,
        FrontTurretEffectiveMm: 160f,
        SideHullEffectiveMm: 50f,
        HasFrontEraOrComposite: false,
        HasTurretRing: false,
        TotalAzimuthArcDeg: 22f,
        TurretTraverseDegPerSec: 6f,
        GunDepressionDeg: -8f,
        GunElevationDeg: 14f,
        MainGunCaliberMm: 88f,
        MainGunMuzzleVelocityMps: 1000f,
        EstimatedPenetrationMm: penMm,
        BaseReloadSeconds: 7.2f,
        HasAutoloader: false,
        IsStabilized: false,
        IsWheeled: false,
        HasHydropneumatic: false,
        HasAtgmLauncher: false,
        HasMixedAmmo: true,
        HasSmokeLaunchers: false,
        CreationYear: 1944);
}
