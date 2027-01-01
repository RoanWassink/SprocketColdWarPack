using System.Numerics;

namespace SprocketTacticalAI.Tests;

public static class TerrainMathTests
{
    public static int Run()
    {
        var passed = 0;

        void Assert(bool condition, string message)
        {
            if (!condition)
                throw new InvalidOperationException("TerrainMathTests failed: " + message);
            passed++;
        }

        // 1. Hull-down scoring & candidate generation
        var profile = new TacticalProfile(
            Archetype: TacticalArchetype.HullDownMbt,
            OptimalMinRangeM: 150f,
            OptimalMaxRangeM: 600f,
            TooCloseRetreatRangeM: 90f,
            PreferredHullAngleDeg: 0f,
            CanAngleDuringReload: false,
            UseShootAndScoot: true,
            FireOnTheMoveAllowed: true,
            PreferHullDown: true,
            PreferWideFlank: false,
            FlankLateralOffsetM: 75f,
            GunDepressionMagnitudeDeg: 10f,
            GunElevationMagnitudeDeg: 20f);

        var unitPos = new Vector2(0f, 0f);
        var targetPos = new Vector2(0f, 350f);

        var hdCandidates = TerrainMath.GenerateHullDownCandidates(unitPos, targetPos, profile);
        Assert(hdCandidates.Length >= 6 && hdCandidates.Length <= 8,
            $"Expected 6-8 hull-down candidates, got {hdCandidates.Length}");

        var hullDownScore = TerrainMath.ScoreHullDownSample(
            new Vector2(0f, 25f), unitPos, targetPos, profile,
            turretHasLos: true, lowerHullBlocked: true, gunElevationFeasible: true);
        var flatOpenScore = TerrainMath.ScoreHullDownSample(
            new Vector2(0f, 0f), unitPos, targetPos, profile,
            turretHasLos: true, lowerHullBlocked: false, gunElevationFeasible: true);
        var noTurretLosScore = TerrainMath.ScoreHullDownSample(
            new Vector2(0f, 15f), unitPos, targetPos, profile,
            turretHasLos: false, lowerHullBlocked: true, gunElevationFeasible: true);
        var badDepressionScore = TerrainMath.ScoreHullDownSample(
            new Vector2(0f, 20f), unitPos, targetPos, profile,
            turretHasLos: true, lowerHullBlocked: true, gunElevationFeasible: false);

        Assert(hullDownScore > flatOpenScore + 150f,
            $"Hull-down ({hullDownScore}) should strongly beat open flat ground ({flatOpenScore})");
        Assert(float.IsNegativeInfinity(noTurretLosScore),
            "Sample without turret LOS must score -Infinity");
        Assert(float.IsNegativeInfinity(badDepressionScore),
            "Sample without gun depression feasibility must score -Infinity");

        // 2. Gun depression feasibility (-5 deg T-72 rejected on 8 deg reverse upslope where -10 deg Leopard 2 succeeds)
        var eightDegRad = 8f * MathF.PI / 180f;
        // Moving toward +Z (target at (0, 350)) goes uphill by 8 deg, so normal tilts toward -Z.
        var reverseSlopeNormal = new Vector3(0f, MathF.Cos(eightDegRad), -MathF.Sin(eightDegRad));
        var levelTargetY = 0f + 1.85f; // same elevation as gun muzzle

        var t72Feasible = TerrainMath.IsGunElevationFeasible(
            unitPos, 0f, reverseSlopeNormal, 1.85f, targetPos, levelTargetY,
            maxDepressionDeg: 5f, maxElevationDeg: 14f);
        var leo2Feasible = TerrainMath.IsGunElevationFeasible(
            unitPos, 0f, reverseSlopeNormal, 1.85f, targetPos, levelTargetY,
            maxDepressionDeg: 10f, maxElevationDeg: 20f);

        Assert(!t72Feasible, "-5 deg gun depression must be rejected on 8 deg reverse slope");
        Assert(leo2Feasible, "-10 deg gun depression must succeed on 8 deg reverse slope");

        // Steep slope > 25 deg must be rejected even with generous depression
        var twentySevenDegRad = 27f * MathF.PI / 180f;
        var steepNormal = new Vector3(0f, MathF.Cos(twentySevenDegRad), -MathF.Sin(twentySevenDegRad));
        var steepFeasible = TerrainMath.IsGunElevationFeasible(
            unitPos, 0f, steepNormal, 1.85f, targetPos, levelTargetY,
            maxDepressionDeg: 35f, maxElevationDeg: 35f);
        Assert(!steepFeasible, "Slope > 25 deg must always be rejected");

        // 3. Wheeled vs tracked flank arc smoothness & 65-85 deg side approach relative to enemy forward
        var enemyPos = new Vector2(0f, 300f);
        var enemyForward = new Vector2(0f, -1f); // enemy facing straight toward us
        var flankerPos = new Vector2(0f, 0f);
        var flankerForward = new Vector2(0f, 1f); // driving straight north toward enemy front

        var trackedFlank = TerrainMath.ComputeFlankArcCandidates(
            flankerPos, flankerForward, enemyPos, enemyForward,
            flankSign: +1, lateralOffsetM: 80f, isWheeled: false);
        var wheeledFlank = TerrainMath.ComputeFlankArcCandidates(
            flankerPos, flankerForward, enemyPos, enemyForward,
            flankSign: +1, lateralOffsetM: 80f, isWheeled: true);

        Assert(trackedFlank.Length >= 2, "Tracked flank should produce multiple waypoints");
        Assert(wheeledFlank.Length >= 2, "Wheeled flank should produce smooth arc waypoints");

        // Final anchor for both should approach 65-85 deg off targetForwardXZ
        var trackedEndOffset = Vector2.Normalize(trackedFlank[^1] - enemyPos);
        var trackedOffTargetDeg = MathF.Acos(Math.Clamp(Vector2.Dot(enemyForward, trackedEndOffset), -1f, 1f)) * 180f / MathF.PI;
        Assert(trackedOffTargetDeg >= 64f && trackedOffTargetDeg <= 86f,
            $"Tracked flank anchor angle off enemy front expected 65-85 deg, got {trackedOffTargetDeg:F1}");

        var wheeledEndOffset = Vector2.Normalize(wheeledFlank[^1] - enemyPos);
        var wheeledOffTargetDeg = MathF.Acos(Math.Clamp(Vector2.Dot(enemyForward, wheeledEndOffset), -1f, 1f)) * 180f / MathF.PI;
        Assert(wheeledOffTargetDeg >= 64f && wheeledOffTargetDeg <= 86f,
            $"Wheeled flank anchor angle off enemy front expected 65-85 deg, got {wheeledOffTargetDeg:F1}");

        // Check wheeled smooth forward-tangent constraint when unit is initially angled away from the flank
        var sharpWheeledForward = Vector2.Normalize(new Vector2(-0.85f, 0.52f)); // pointing NW while flank (+1) goes East
        var sharpWheeledArc = TerrainMath.ComputeFlankArcCandidates(
            flankerPos, sharpWheeledForward, enemyPos, enemyForward,
            flankSign: +1, lateralOffsetM: 90f, isWheeled: true);
        Assert(sharpWheeledArc.Length >= 2, "Sharp-turn wheeled flank should insert intermediate arc legs");

        var prevPos = flankerPos;
        var prevDir = sharpWheeledForward;
        for (var i = 0; i < sharpWheeledArc.Length; i++)
        {
            var legDir = Vector2.Normalize(sharpWheeledArc[i] - prevPos);
            var turnDeg = MathF.Acos(Math.Clamp(Vector2.Dot(prevDir, legDir), -1f, 1f)) * 180f / MathF.PI;
            Assert(turnDeg <= 45.01f,
                $"Wheeled leg {i} turn angle {turnDeg:F1} deg exceeded 45 deg tangent constraint");
            prevPos = sharpWheeledArc[i];
            prevDir = legDir;
        }

        // Tracked vehicle on same sharp heading does not need to insert wide tangent pre-legs
        var sharpTrackedArc = TerrainMath.ComputeFlankArcCandidates(
            flankerPos, sharpWheeledForward, enemyPos, enemyForward,
            flankSign: +1, lateralOffsetM: 90f, isWheeled: false);
        var firstTrackedLegDir = Vector2.Normalize(sharpTrackedArc[0] - flankerPos);
        var trackedInitialTurnDeg = MathF.Acos(Math.Clamp(Vector2.Dot(sharpWheeledForward, firstTrackedLegDir), -1f, 1f)) * 180f / MathF.PI;
        Assert(trackedInitialTurnDeg > 45f,
            $"Tracked flank should pivot directly toward flank without wheeled arc restriction (got {trackedInitialTurnDeg:F1} deg)");

        // 4. Reverse defilade selection (16 m, 26 m, 36 m directly behind, away from target)
        var defiladePoints = TerrainMath.ComputeReverseDefiladeCandidates(new Vector2(10f, 100f), new Vector2(10f, 400f));
        Assert(defiladePoints.Length == 3, $"Expected 3 reverse defilade candidates, got {defiladePoints.Length}");
        Assert(MathF.Abs(Vector2.Distance(new Vector2(10f, 100f), defiladePoints[0]) - 16f) < 0.01f, "Defilade 0 should be 16 m behind");
        Assert(MathF.Abs(Vector2.Distance(new Vector2(10f, 100f), defiladePoints[1]) - 26f) < 0.01f, "Defilade 1 should be 26 m behind");
        Assert(MathF.Abs(Vector2.Distance(new Vector2(10f, 100f), defiladePoints[2]) - 36f) < 0.01f, "Defilade 2 should be 36 m behind");
        Assert(defiladePoints[2].Y < 100f, "Defilade points must retreat away from target");

        var lateralDefilade = TerrainMath.ComputeReverseDefiladeLateralCandidates(new Vector2(10f, 100f), new Vector2(10f, 400f), 8f);
        Assert(lateralDefilade.Length == 4, "Lateral defilade should provide +/-8 m offsets");
        Assert(MathF.Abs(MathF.Abs(lateralDefilade[0].X - 10f) - 8f) < 0.01f, "Lateral defilade should offset by 8 m");
        Assert(TerrainMath.IsTrueDefilade(turretHasLos: false, lowerHullBlocked: true), "True defilade requires blocked turret and blocked hull");
        Assert(!TerrainMath.IsTrueDefilade(turretHasLos: true, lowerHullBlocked: true), "Exposed turret is hull-down, not defilade");

        // 5. RaycastBudget enforcement
        var budget = new RaycastBudget(24);
        Assert(budget.MaxRays == 24 && budget.RemainingRays == 24, "Default RaycastBudget should be 24");
        Assert(budget.TryConsume(10), "Consuming 10 of 24 rays should succeed");
        Assert(budget.RemainingRays == 14, "RemainingRays should be 14");
        Assert(budget.TryConsume(14), "Consuming remaining 14 rays should succeed");
        Assert(!budget.TryConsume(1), "Consuming past budget cap must fail");
        budget.Reset(12);
        Assert(budget.MaxRays == 12 && budget.UsedRays == 0 && budget.RemainingRays == 12,
            "Reset(12) should update max rays and clear used rays");

        // 6. Static environment blocker filtering (compartment/rigidbody self-hit regression guard)
        Assert(!TerrainMath.IsStaticEnvironmentBlocker(true, false, false, false, false, 0.4f, 300f),
            "Shooter compartment collider must never block gun LOS");
        Assert(!TerrainMath.IsStaticEnvironmentBlocker(false, true, false, false, false, 299f, 300f),
            "Target compartment collider must never block gun LOS");
        Assert(!TerrainMath.IsStaticEnvironmentBlocker(false, false, true, false, false, 45f, 300f),
            "Articulated turret/vehicle Rigidbody collider must not trigger false terrain HoldFire");
        Assert(!TerrainMath.IsStaticEnvironmentBlocker(false, false, false, true, false, 120f, 300f),
            "WorldBounds volume collider must never block gun LOS");
        Assert(!TerrainMath.IsStaticEnvironmentBlocker(false, false, false, false, false, 0.8f, 300f),
            "Non-terrain equipment proxy right at muzzle (< 1.6m) must be ignored");
        Assert(TerrainMath.IsStaticEnvironmentBlocker(false, false, false, false, true, 0.9f, 300f),
            "Genuine TerrainCollider ridge right in front of barrel MUST block gun LOS");
        Assert(TerrainMath.IsStaticEnvironmentBlocker(false, false, false, false, false, 85f, 300f),
            "Static map building/bunker collider mid-flight MUST block gun LOS");

        // 7. LOS / depression-seek candidates never return 0m self-waypoints and include forward crest-clearing step
        var losSeekPts = TerrainMath.GenerateLosSeekCandidates(unitPos, new Vector2(0f, 131f));
        Assert(losSeekPts.Length >= 6, "GenerateLosSeekCandidates should return >= 6 forward + lateral points");
        for (var i = 0; i < losSeekPts.Length; i++)
        {
            var d = Vector2.Distance(unitPos, losSeekPts[i]);
            Assert(d >= TerrainMath.MinRelocationDistanceM,
                $"LOS seek candidate {i} distance {d:F1}m must be >= {TerrainMath.MinRelocationDistanceM}m (never 0m)");
        }
        Assert(losSeekPts[0].Y >= 24f && MathF.Abs(losSeekPts[0].X) < 0.01f,
            "First LOS/depression seek candidate at 131m should step forward across the dune crest");

        // 8. Dune crest clearance margin & shooter-side dune vs distant hull-down target (0.1.6)
        Assert(TerrainMath.IsCrestMarginTerrainBlocker(isTerrainCollider: true, hitDistance: 12f, totalRayDistance: 450f),
            "Sand dune skimming within margin 12m in front of shooter MUST block gun LOS");
        Assert(TerrainMath.IsCrestMarginTerrainBlocker(isTerrainCollider: true, hitDistance: 220f, totalRayDistance: 450f),
            "Mid-flight dune ridge within 85% of range MUST block grazing shots");
        Assert(!TerrainMath.IsCrestMarginTerrainBlocker(isTerrainCollider: true, hitDistance: 410f, totalRayDistance: 450f),
            "Cover right in front of distant hull-down target (> 85% of range) must NOT block turret shots");
        Assert(!TerrainMath.IsCrestMarginTerrainBlocker(isTerrainCollider: false, hitDistance: 12f, totalRayDistance: 450f),
            "Non-terrain colliders are ignored by crest-margin check");

        Assert(!TerrainMath.CanUseTurretOnlyAimHeight(nearestHullBlockerDistance: 15f, totalRayDistance: 450f, turretRayClear: true),
            "Shooter-side sand dune (15m / 450m) blocking center-of-mass MUST reject turret-only grazing");
        Assert(TerrainMath.CanUseTurretOnlyAimHeight(nearestHullBlockerDistance: 390f, totalRayDistance: 450f, turretRayClear: true),
            "Target-side hull-down berm (390m / 450m) MUST still allow shooting exposed enemy turret");

        return passed;
    }
}
