using System.Numerics;

namespace SprocketTacticalAI;

/// <summary>
/// Tracks and enforces a per-frame physics raycast cap across all AI units.
/// </summary>
public sealed class RaycastBudget
{
    public const int DefaultMaxRaysPerFrame = 24;

    public int MaxRays { get; private set; }
    public int UsedRays { get; private set; }
    public int RemainingRays => Math.Max(0, MaxRays - UsedRays);

    public RaycastBudget(int maxRaysPerFrame = DefaultMaxRaysPerFrame)
    {
        MaxRays = Math.Max(0, maxRaysPerFrame);
    }

    public bool TryConsume(int rays = 1)
    {
        if (rays <= 0) return true;
        if (UsedRays + rays > MaxRays) return false;
        UsedRays += rays;
        return true;
    }

    public void Reset()
    {
        UsedRays = 0;
    }

    public void Reset(int maxRays)
    {
        MaxRays = Math.Max(0, maxRays);
        UsedRays = 0;
    }
}

/// <summary>
/// Pure 3D/XZ terrain tactics math with zero Unity or Il2Cpp dependencies so it
/// can be unit-tested directly on net8.0.
/// </summary>
public static class TerrainMath
{
    public const float MaxPassableSlopeDeg = 25f;
    public const float GunPitchMarginDeg = 0.5f;
    public const float LowerHullSampleHeightM = 0.75f;
    public const float TargetHullSampleHeightM = 1.15f;
    public const float TargetTurretSampleHeightM = 1.55f;
    public const float DuneCrestClearanceMarginM = 0.24f;
    public const float MaxWheeledLegTurnDeg = 42f; // strictly <= 45 deg after float tolerance
    public const float MinRelocationDistanceM = 14f;

    private const float RadToDeg = 180f / MathF.PI;
    private const float DegToRad = MathF.PI / 180f;

    /// <summary>
    /// Computes the local gun pitch (in degrees) required for a hull resting on
    /// <paramref name="groundNormal"/> and aimed horizontally toward <paramref name="targetXZ"/>
    /// to elevate or depress onto (<paramref name="targetXZ"/>, <paramref name="targetHeightY"/>).
    /// </summary>
    public static float ComputeRequiredGunPitchDeg(
        Vector2 posXZ,
        float groundY,
        Vector3 groundNormal,
        float gunHeightM,
        Vector2 targetXZ,
        float targetHeightY,
        out float slopeDeg,
        out float hullPitchDeg)
    {
        var normalLenSq = groundNormal.LengthSquared();
        var n = float.IsFinite(normalLenSq) && normalLenSq > 1e-6f
            ? Vector3.Normalize(groundNormal)
            : Vector3.UnitY;

        if (!float.IsFinite(n.Y) || n.Y <= 0.001f)
        {
            slopeDeg = 180f;
            hullPitchDeg = 0f;
            return float.NaN;
        }

        slopeDeg = MathF.Acos(Math.Clamp(n.Y, -1f, 1f)) * RadToDeg;

        var deltaXZ = targetXZ - posXZ;
        var horizDist = deltaXZ.Length();
        if (!float.IsFinite(horizDist) || horizDist < 0.05f)
        {
            hullPitchDeg = 0f;
            return targetHeightY >= groundY + gunHeightM ? 90f : -90f;
        }

        var dirXZ = deltaXZ / horizDist;
        // Tangent vector (dirXZ.X, slopeY, dirXZ.Y) lies on the ground plane (dot with n == 0).
        var slopeY = -(dirXZ.X * n.X + dirXZ.Y * n.Z) / n.Y;
        hullPitchDeg = MathF.Atan2(slopeY, 1f) * RadToDeg;

        var gunWorldY = groundY + gunHeightM;
        var worldAimPitchDeg = MathF.Atan2(targetHeightY - gunWorldY, horizDist) * RadToDeg;
        return worldAimPitchDeg - hullPitchDeg;
    }

    /// <summary>
    /// Returns true iff the ground slope is passable (&lt;= 25 deg) AND the required local gun pitch
    /// lies within [-maxDepressionDeg + 0.5, maxElevationDeg - 0.5] degrees.
    /// </summary>
    public static bool IsGunElevationFeasible(
        Vector2 posXZ,
        float groundY,
        Vector3 groundNormal,
        float gunHeightM,
        Vector2 targetXZ,
        float targetHeightY,
        float maxDepressionDeg,
        float maxElevationDeg)
    {
        var requiredPitch = ComputeRequiredGunPitchDeg(
            posXZ, groundY, groundNormal, gunHeightM, targetXZ, targetHeightY,
            out var slopeDeg, out _);

        if (!float.IsFinite(slopeDeg) || slopeDeg > MaxPassableSlopeDeg || !float.IsFinite(requiredPitch))
            return false;

        var dep = MathF.Max(0f, MathF.Abs(maxDepressionDeg));
        var elev = MathF.Max(0f, MathF.Abs(maxElevationDeg));
        return requiredPitch >= -dep + GunPitchMarginDeg
            && requiredPitch <= elev - GunPitchMarginDeg;
    }

    /// <summary>
    /// Generates 8 compact hull-down candidate sample points around the tank and between
    /// <paramref name="unitPosXZ"/> and <paramref name="targetPosXZ"/>, spanning +/-15..55 m
    /// fore/aft and +/-18 m, +/-36 m laterally.
    /// </summary>
    public static Vector2[] GenerateHullDownCandidates(
        Vector2 unitPosXZ,
        Vector2 targetPosXZ,
        TacticalProfile profile)
    {
        var toTarget = targetPosXZ - unitPosXZ;
        var dist = toTarget.Length();
        var fwd = dist > 0.5f ? toTarget / dist : new Vector2(0f, 1f);
        var right = new Vector2(fwd.Y, -fwd.X);

        // Keep forward offsets from overshooting past the target when already close.
        float ClampForward(float offset)
        {
            if (dist <= 25f) return -MathF.Abs(offset);
            var maxForward = MathF.Max(15f, dist - 20f);
            return MathF.Min(offset, maxForward);
        }

        // Slightly bias offsets when outside the preferred range band.
        var tooClose = dist < profile.OptimalMinRangeM;
        var nearFwd = tooClose ? -15f : ClampForward(18f);
        var midFwd = tooClose ? -28f : ClampForward(35f);
        var farFwd = tooClose ? -48f : ClampForward(52f);
        var backShort = -18f;
        var backMid = -34f;

        return new[]
        {
            unitPosXZ + fwd * nearFwd,
            unitPosXZ + fwd * farFwd,
            unitPosXZ + fwd * nearFwd + right * 18f,
            unitPosXZ + fwd * nearFwd - right * 18f,
            unitPosXZ + fwd * midFwd + right * 36f,
            unitPosXZ + fwd * midFwd - right * 36f,
            unitPosXZ + fwd * backShort + right * 18f,
            unitPosXZ + fwd * backMid - right * 18f
        };
    }

    /// <summary>
    /// Scores a candidate hull-down position. Turret LOS and gun elevation feasibility are
    /// mandatory; lower-hull defilade yields a large bonus over exposed flat ground.
    /// </summary>
    public static float ScoreHullDownSample(
        Vector2 candidateXZ,
        Vector2 unitPosXZ,
        Vector2 targetPosXZ,
        TacticalProfile profile,
        bool turretHasLos,
        bool lowerHullBlocked,
        bool gunElevationFeasible)
    {
        if (!turretHasLos || !gunElevationFeasible)
            return float.NegativeInfinity;

        var score = 100f;

        if (lowerHullBlocked)
        {
            score += 250f;
            if (profile.PreferHullDown)
                score += 50f;
        }

        var travelDist = Vector2.Distance(unitPosXZ, candidateXZ);
        score -= travelDist * 0.6f;

        var targetDist = Vector2.Distance(candidateXZ, targetPosXZ);
        var minRange = MathF.Max(0f, profile.OptimalMinRangeM);
        var maxRange = MathF.Max(minRange + 1f, profile.OptimalMaxRangeM);

        if (targetDist < minRange)
            score -= (minRange - targetDist) * 0.5f;
        else if (targetDist > maxRange)
            score -= (targetDist - maxRange) * 0.25f;
        else
            score += 25f;

        return score;
    }

    /// <summary>
    /// Generates 3 primary reverse-defilade retreat points at 16 m, 26 m, and 36 m directly
    /// away from <paramref name="targetXZ"/>.
    /// </summary>
    public static Vector2[] ComputeReverseDefiladeCandidates(Vector2 unitPosXZ, Vector2 targetXZ)
    {
        var away = unitPosXZ - targetXZ;
        var len = away.Length();
        var dir = len > 0.5f ? away / len : new Vector2(0f, -1f);

        return new[]
        {
            unitPosXZ + dir * 16f,
            unitPosXZ + dir * 26f,
            unitPosXZ + dir * 36f
        };
    }

    /// <summary>
    /// Generates +/-8 m lateral backup defilade options behind <paramref name="unitPosXZ"/>
    /// for use when the direct reverse line remains exposed.
    /// </summary>
    public static Vector2[] ComputeReverseDefiladeLateralCandidates(
        Vector2 unitPosXZ,
        Vector2 targetXZ,
        float lateralOffsetM = 8f)
    {
        var away = unitPosXZ - targetXZ;
        var len = away.Length();
        var dir = len > 0.5f ? away / len : new Vector2(0f, -1f);
        var right = new Vector2(-dir.Y, dir.X);

        return new[]
        {
            unitPosXZ + dir * 26f + right * lateralOffsetM,
            unitPosXZ + dir * 26f - right * lateralOffsetM,
            unitPosXZ + dir * 36f + right * lateralOffsetM,
            unitPosXZ + dir * 36f - right * lateralOffsetM
        };
    }

    /// <summary>
    /// Returns true when the candidate offers true defilade cover during reload:
    /// enemy cannot see our turret/gun and our lower hull is also shielded.
    /// </summary>
    public static bool IsTrueDefilade(bool turretHasLos, bool lowerHullBlocked)
        => !turretHasLos && lowerHullBlocked;

    /// <summary>
    /// Generates forward crest-clearing and lateral step-out points (always &gt;= 20 m from
    /// <paramref name="unitPosXZ"/>) for seeking line of sight or reachable gun depression.
    /// </summary>
    public static Vector2[] GenerateLosSeekCandidates(Vector2 unitPosXZ, Vector2 targetPosXZ)
    {
        var toTarget = targetPosXZ - unitPosXZ;
        var dist = toTarget.Length();
        var fwd = dist > 0.5f ? toTarget / dist : new Vector2(0f, 1f);
        var right = new Vector2(fwd.Y, -fwd.X);
        var stepFwd = dist > 50f ? 20f : (dist > 30f ? 10f : -18f);
        var crestNear = dist > 48f ? 26f : -22f;
        var crestFar = dist > 72f ? 44f : -34f;

        return new[]
        {
            unitPosXZ + fwd * crestNear,
            unitPosXZ + right * 24f + fwd * stepFwd,
            unitPosXZ - right * 24f + fwd * stepFwd,
            unitPosXZ + fwd * crestFar,
            unitPosXZ + right * 44f + fwd * stepFwd,
            unitPosXZ - right * 44f + fwd * stepFwd
        };
    }

    /// <summary>
    /// Computes flanking waypoints approaching 65-85 degrees off <paramref name="targetForwardXZ"/>
    /// on the requested <paramref name="flankSign"/> side. When <paramref name="isWheeled"/> is true,
    /// enforces a smooth forward-tangent constraint (&lt;= 45 deg turn per leg from
    /// <paramref name="unitForwardXZ"/>) so 8x8 vehicles carve wide high-speed arcs.
    /// </summary>
    public static Vector2[] ComputeFlankArcCandidates(
        Vector2 unitPosXZ,
        Vector2 unitForwardXZ,
        Vector2 targetXZ,
        Vector2 targetForwardXZ,
        int flankSign,
        float lateralOffsetM,
        bool isWheeled)
    {
        var sign = flankSign >= 0 ? 1 : -1;

        var toUnit = unitPosXZ - targetXZ;
        var distToTarget = toUnit.Length();
        var tgtFwd = NormalizeOrFallback(
            targetForwardXZ,
            distToTarget > 0.5f ? toUnit / distToTarget : new Vector2(0f, -1f));

        var unitFwd = NormalizeOrFallback(
            unitForwardXZ,
            distToTarget > 0.5f ? -toUnit / distToTarget : new Vector2(0f, 1f));

        var minRadius = isWheeled ? 60f : 45f;
        var flankRadius = MathF.Max(minRadius, MathF.Max(lateralOffsetM, MathF.Min(150f, distToTarget * 0.45f)));

        var anchor65 = targetXZ + RotateXZ(tgtFwd, sign * 65f * DegToRad) * flankRadius;
        var anchor75 = targetXZ + RotateXZ(tgtFwd, sign * 75f * DegToRad) * flankRadius;
        var anchor85 = targetXZ + RotateXZ(tgtFwd, sign * 85f * DegToRad) * flankRadius;

        if (!isWheeled)
        {
            return new[] { anchor65, anchor75, anchor85 };
        }

        // Build smooth forward-tangent arc legs capped at <= 42 deg turn per leg.
        var waypoints = new List<Vector2>(5);
        var curPos = unitPosXZ;
        var curDir = unitFwd;
        var maxTurnRad = MaxWheeledLegTurnDeg * DegToRad;

        for (var leg = 0; leg < 3; leg++)
        {
            var toAnchor = anchor75 - curPos;
            var remDist = toAnchor.Length();
            if (remDist < 12f) break;

            var desiredDir = toAnchor / remDist;
            var signedAngle = SignedAngleRad(curDir, desiredDir);
            if (MathF.Abs(signedAngle) <= maxTurnRad)
                break;

            var clampedStep = Math.Clamp(signedAngle, -maxTurnRad, maxTurnRad);
            var nextDir = RotateXZ(curDir, clampedStep);
            var legLength = Math.Clamp(remDist * 0.42f, 35f, 80f);
            var wp = curPos + nextDir * legLength;

            waypoints.Add(wp);
            curPos = wp;
            curDir = nextDir;
        }

        // Add the 75 deg or 85 deg anchor respecting the leg turn constraint if possible.
        if (SignedAngleAbsRad(curDir, anchor75 - curPos) <= maxTurnRad)
        {
            waypoints.Add(anchor75);
            curDir = NormalizeOrFallback(anchor75 - curPos, curDir);
            curPos = anchor75;
        }
        else if (waypoints.Count == 0)
        {
            // Fallback smooth step toward anchor75
            var desiredDir = NormalizeOrFallback(anchor75 - curPos, curDir);
            var clamped = Math.Clamp(SignedAngleRad(curDir, desiredDir), -maxTurnRad, maxTurnRad);
            var nextDir = RotateXZ(curDir, clamped);
            var wp = curPos + nextDir * 50f;
            waypoints.Add(wp);
            curPos = wp;
            curDir = nextDir;
        }

        if (SignedAngleAbsRad(curDir, anchor85 - curPos) <= maxTurnRad || waypoints.Count == 0)
            waypoints.Add(anchor85);

        return waypoints.ToArray();
    }

    /// <summary>
    /// Determines whether a raycast hit represents a genuine static terrain/map obstacle
    /// (ridge, bunker, rock, building) rather than a vehicle compartment, wheel, turret,
    /// equipment proxy, or boundary volume.
    /// </summary>
    public static bool IsStaticEnvironmentBlocker(
        bool isShooterHierarchy,
        bool isTargetHierarchy,
        bool hasAttachedRigidbody,
        bool isWorldBoundsCollider,
        bool isTerrainCollider,
        float hitDistance,
        float totalRayDistance)
    {
        if (isShooterHierarchy || isTargetHierarchy || isWorldBoundsCollider)
            return false;

        // Live vehicles, articulated turret/mantlet compartments, wheels, tracks, and suspended parts
        // carry an attached Rigidbody. Native GunnerAI ExecuteHitscan handles momentary friendly crossing
        // at trigger pull without cancelling AttackOrder or forcing HoldFire.
        if (hasAttachedRigidbody)
            return false;

        // Guard against non-rigidbody visual/equipment proxy colliders right at muzzle or target hull.
        if (!isTerrainCollider && (hitDistance < 1.6f || hitDistance > totalRayDistance - 2.2f))
            return false;

        return true;
    }

    /// <summary>
    /// Enforces a vertical clearance margin over shooter-side and mid-flight terrain crests
    /// (first 85% of range) so shells and ATGMs do not skim into rounded sand dunes, while
    /// still permitting shots against distant hull-down enemies peeking behind cover near them (&gt; 85%).
    /// </summary>
    public static bool IsCrestMarginTerrainBlocker(
        bool isTerrainCollider,
        float hitDistance,
        float totalRayDistance)
    {
        if (!isTerrainCollider || !float.IsFinite(hitDistance) || !float.IsFinite(totalRayDistance))
            return false;

        var maxCheckDist = MathF.Min(totalRayDistance - 3.0f, totalRayDistance * 0.85f);
        return maxCheckDist > 0.6f && hitDistance >= 0.35f && hitDistance <= maxCheckDist;
    }

    /// <summary>
    /// Allows falling back from hull-center LOS (1.15 m) to turret LOS (1.55 m) ONLY when the
    /// hull-center ray was blocked near the target (&gt; 75% of range, i.e. the enemy is hull-down).
    /// When terrain on the shooter's side or mid-map (&lt;= 75% of range) blocks center-of-mass aim,
    /// turret-only grazing is rejected because native GunLayerAI aims near center of mass and hits the dune.
    /// </summary>
    public static bool CanUseTurretOnlyAimHeight(
        float nearestHullBlockerDistance,
        float totalRayDistance,
        bool turretRayClear)
    {
        if (!turretRayClear || !float.IsFinite(totalRayDistance) || totalRayDistance <= 1f)
            return false;

        return float.IsFinite(nearestHullBlockerDistance)
            && nearestHullBlockerDistance > MathF.Max(8f, totalRayDistance * 0.75f);
    }

    private static Vector2 NormalizeOrFallback(Vector2 v, Vector2 fallback)
    {
        var lenSq = v.LengthSquared();
        if (float.IsFinite(lenSq) && lenSq > 1e-6f)
            return v / MathF.Sqrt(lenSq);
        return fallback;
    }

    private static Vector2 RotateXZ(Vector2 v, float angleRad)
    {
        var c = MathF.Cos(angleRad);
        var s = MathF.Sin(angleRad);
        return new Vector2(v.X * c - v.Y * s, v.X * s + v.Y * c);
    }

    private static float SignedAngleRad(Vector2 from, Vector2 to)
    {
        var cross = from.X * to.Y - from.Y * to.X;
        var dot = Math.Clamp(from.X * to.X + from.Y * to.Y, -1f, 1f);
        return MathF.Atan2(cross, dot);
    }

    private static float SignedAngleAbsRad(Vector2 from, Vector2 delta)
    {
        var lenSq = delta.LengthSquared();
        if (!float.IsFinite(lenSq) || lenSq < 1e-6f) return 0f;
        var dir = delta / MathF.Sqrt(lenSq);
        return MathF.Abs(SignedAngleRad(from, dir));
    }
}
