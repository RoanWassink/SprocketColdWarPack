using Sprocket.ArtificialIntelligence;
using Sprocket.Gameplay;
using Sprocket.Vehicles;
using UnityEngine;
using Numerics = System.Numerics;
using UObject = UnityEngine.Object;

namespace SprocketTacticalAI;

/// <summary>
/// Runtime Unity Physics and WorldBounds adapter for terrain, hull-down, defilade,
/// flank-arc, and line-of-sight probing. Amortizes optional candidate raycasts across frames via
/// <see cref="RaycastBudget"/> while keeping live combat gun-LOS checks cached and unstarved.
/// </summary>
public sealed class TerrainTacticsProbe
{
    public const float BoundsRefreshIntervalSec = 2.0f;
    public const float BoundsMarginM = 16.0f;
    public const float MinSolutionCacheSec = 1.5f;
    public const float MaxSolutionCacheSec = 2.5f;
    public const float GunLosCacheSec = 0.12f;
    private const float RayOriginLiftM = 250f;
    private const float RayMaxDropM = 500f;
    private const int MaxCachedUnits = 128;
    private const int MaxCachedLosPairs = 512;

    private readonly struct CachedUnitSolutions
    {
        public readonly TerrainSolutions Solutions;
        public readonly float ExpiresAt;
        public readonly long TargetKey;

        public CachedUnitSolutions(TerrainSolutions solutions, float expiresAt, long targetKey)
        {
            Solutions = solutions;
            ExpiresAt = expiresAt;
            TargetKey = targetKey;
        }
    }

    private readonly struct CachedGunLos
    {
        public readonly bool HasLos;
        public readonly float ExpiresAt;
        public readonly Vector3 Origin;
        public readonly Vector3 TargetPos;

        public CachedGunLos(bool hasLos, float expiresAt, Vector3 origin, Vector3 targetPos)
        {
            HasLos = hasLos;
            ExpiresAt = expiresAt;
            Origin = origin;
            TargetPos = targetPos;
        }
    }

    private readonly Dictionary<long, CachedUnitSolutions> _cache = new();
    private readonly Dictionary<(long ShooterKey, long TargetKey), CachedGunLos> _losCache = new();
    private readonly List<Transform> _shooterRoots = new(16);
    private readonly List<Transform> _targetRoots = new(16);
    private WorldBounds? _cachedBounds;
    private float _nextBoundsRefreshAt = -999f;

    public void ClearCache()
    {
        _cache.Clear();
        _losCache.Clear();
        _shooterRoots.Clear();
        _targetRoots.Clear();
        _cachedBounds = null;
        _nextBoundsRefreshAt = -999f;
    }

    /// <summary>
    /// Checks gun line of sight from <paramref name="gunWorldOrigin"/> to the target's center-of-mass (1.15 m)
    /// and hull-down turret (1.55 m) heights with a vertical dune-crest clearance margin, excluding all hull and
    /// articulated <see cref="VehicleCompartment"/> roots belonging to <paramref name="shooter"/> or <paramref name="target"/>.
    /// Never consumes or fails on <see cref="RaycastBudget"/> so units never starve into false HoldFire.
    /// </summary>
    public bool CheckGunLineOfSight(
        VehicleBehaviour shooter,
        Vector3 gunWorldOrigin,
        VehicleBehaviour target,
        Vector3 targetWorldPos,
        float now)
    {
        if (shooter == null || shooter.WasCollected || target == null || target.WasCollected)
            return false;
        if (!IsFinite(gunWorldOrigin) || !IsFinite(targetWorldPos))
            return false;

        var pairKey = (shooter.Pointer.ToInt64(), target.Pointer.ToInt64());
        if (_losCache.TryGetValue(pairKey, out var cached)
            && now < cached.ExpiresAt
            && (gunWorldOrigin - cached.Origin).sqrMagnitude <= 0.56f
            && (targetWorldPos - cached.TargetPos).sqrMagnitude <= 1.44f)
        {
            return cached.HasLos;
        }

        CollectVehicleRoots(shooter, _shooterRoots);
        CollectVehicleRoots(target, _targetRoots);

        bool hasLos = HasClearWeaponTrajectory(
            _shooterRoots,
            gunWorldOrigin,
            _targetRoots,
            targetWorldPos,
            budget: null);

        if (_losCache.Count >= MaxCachedLosPairs)
            _losCache.Clear();

        float jitter = (Math.Abs(pairKey.Item1 ^ pairKey.Item2) % 4) * 0.01f;
        _losCache[pairKey] = new CachedGunLos(hasLos, now + GunLosCacheSec + jitter, gunWorldOrigin, targetWorldPos);
        return hasLos;
    }

    /// <summary>
    /// Verifies that the shooter's live physical cannon barrel ray does not strike a sand dune or static
    /// map obstacle in front of the muzzle when horizontally aligned toward the target.
    /// </summary>
    public bool IsBarrelRayBlockedByEnvironment(
        VehicleBehaviour shooter,
        Vector3 gunWorldOrigin,
        Vector3 barrelForward,
        VehicleBehaviour target,
        float targetDistance)
    {
        if (shooter == null || shooter.WasCollected || target == null || target.WasCollected)
            return false;
        if (!IsFinite(gunWorldOrigin) || !IsFinite(barrelForward) || !float.IsFinite(targetDistance))
            return false;

        float fwdSq = barrelForward.sqrMagnitude;
        if (fwdSq < 1e-4f)
            return false;

        var dir = barrelForward / MathF.Sqrt(fwdSq);
        float maxDist = MathF.Min(MathF.Max(3.5f, targetDistance - 3.5f), 110f);
        if (maxDist <= 1.2f)
            return false;

        CollectVehicleRoots(shooter, _shooterRoots);
        CollectVehicleRoots(target, _targetRoots);

        if (!TryCheckRayClear(_shooterRoots, gunWorldOrigin, _targetRoots, dir, maxDist, budget: null, out _))
            return true;

        // Also guard against a barrel skimming within 14 cm of a sand slope right in front of the hull (<= 32 m).
        float nearDist = MathF.Min(maxDist, 32f);
        return nearDist > 1.0f && HitsCrestMarginTerrain(gunWorldOrigin - Vector3.up * 0.14f, dir, nearDist, nearDist / 0.85f, budget: null);
    }

    /// <summary>
    /// Samples the ground at <paramref name="xz"/> near <paramref name="refY"/>, verifying
    /// a <see cref="TerrainCollider"/> hit, slope &lt;= 25 deg, and containment within
    /// <see cref="WorldBounds"/> with a 16 m safety margin.
    /// Pass <paramref name="budget"/> = <c>null</c> for mandatory movement endpoint grounding.
    /// </summary>
    public bool TrySampleGround(
        Numerics.Vector2 xz,
        float refY,
        RaycastBudget? budget,
        out Vector3 groundPoint,
        out Vector3 groundNormal)
    {
        groundPoint = default;
        groundNormal = Vector3.up;

        if (!float.IsFinite(xz.X) || !float.IsFinite(xz.Y) || !float.IsFinite(refY))
            return false;

        var now = Time.unscaledTime;
        var probePos = new Vector3(xz.X, refY, xz.Y);
        EnsureWorldBounds(probePos, now);

        if (budget != null && !budget.TryConsume(1))
            return false;

        try
        {
            var origin = new Vector3(xz.X, refY + RayOriginLiftM, xz.Y);
            var hits = Physics.RaycastAll(origin, Vector3.down, RayMaxDropM, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
            if (hits == null || hits.Length == 0)
                return false;

            var bestDistance = float.PositiveInfinity;
            var foundTerrain = false;
            RaycastHit bestHit = default;

            for (var i = 0; i < hits.Length; i++)
            {
                var hit = hits[i];
                var col = hit.collider;
                if (col == null || col.TryCast<TerrainCollider>() == null)
                    continue;
                if (hit.distance < bestDistance)
                {
                    bestDistance = hit.distance;
                    bestHit = hit;
                    foundTerrain = true;
                }
            }

            if (!foundTerrain)
                return false;

            if (Vector3.Angle(bestHit.normal, Vector3.up) > TerrainMath.MaxPassableSlopeDeg)
                return false;

            if (!IsInsideWorldBounds(bestHit.point, BoundsMarginM))
                return false;

            groundPoint = bestHit.point;
            groundNormal = bestHit.normal;
            return true;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// Evaluates hull-down, defilade, flank-arc, and LOS-seek solutions for a unit,
    /// caching per <see cref="UnitTacticalState.UnitKey"/> for 1.5-2.5 seconds.
    /// </summary>
    public TerrainSolutions EvaluateUnitTerrain(
        UnitTacticalState unit,
        VehicleBehaviour shooter,
        VehicleBehaviour? primaryTarget,
        float gunHeightAboveGround,
        RaycastBudget budget,
        float now)
    {
        var targetKey = ResolveTargetKey(primaryTarget);
        var hasCached = _cache.TryGetValue(unit.UnitKey, out var cached);
        if (hasCached && now < cached.ExpiresAt && cached.TargetKey == targetKey)
            return cached.Solutions;

        // If frame raycast budget is nearly exhausted, return stale solutions rather than clearing them.
        if (hasCached && budget.RemainingRays < 3 && cached.TargetKey == targetKey)
            return cached.Solutions;

        if (shooter == null || shooter.WasCollected)
            return default;

        var shooterPos = shooter.Position;
        if (!IsFinite(shooterPos))
            return default;

        EnsureWorldBounds(shooterPos, now);

        if (primaryTarget == null || primaryTarget.WasCollected)
        {
            var empty = default(TerrainSolutions);
            StoreCache(unit.UnitKey, empty, now, targetKey);
            return empty;
        }

        var targetPos = primaryTarget.Position;
        if (!IsFinite(targetPos))
            return default;

        var shooterRoot = shooter.transform;
        var targetRoot = primaryTarget.transform;
        var gunOrigin = ResolveGunOrigin(shooter, shooterPos, gunHeightAboveGround);

        var unitXZ = new Numerics.Vector2(shooterPos.x, shooterPos.z);
        var targetXZ = new Numerics.Vector2(targetPos.x, targetPos.z);
        var unitFwdXZ = ToHorizontalNumerics(shooterRoot.forward, targetXZ - unitXZ);
        var targetFwdXZ = ToHorizontalNumerics(targetRoot.forward, unitXZ - targetXZ);

        var depDeg = unit.Profile.GunDepressionMagnitudeDeg > 0f
            ? unit.Profile.GunDepressionMagnitudeDeg
            : unit.Specs.DepressionMagnitudeDeg;
        var elevDeg = unit.Profile.GunElevationMagnitudeDeg > 0f
            ? unit.Profile.GunElevationMagnitudeDeg
            : unit.Specs.ElevationMagnitudeDeg;

        // 1. Evaluate current position turret LOS (via unstarved cached gun-LOS), gun pitch feasibility, and lower-hull defilade.
        var currentTurretLos = CheckGunLineOfSight(shooter, gunOrigin, primaryTarget, targetPos, now);
        CollectVehicleRoots(shooter, _shooterRoots);
        CollectVehicleRoots(primaryTarget, _targetRoots);

        var currentGroundY = shooterPos.y;
        var currentNormal = shooterRoot.up;
        if (budget.RemainingRays >= 1 && TrySampleGround(unitXZ, shooterPos.y, budget, out var curGp, out var curGn))
        {
            currentGroundY = curGp.y;
            currentNormal = curGn;
        }

        var currentElevationFeasible = unit.StalledAimSeconds < 2.5f && TerrainMath.IsGunElevationFeasible(
            unitXZ,
            currentGroundY,
            new Numerics.Vector3(currentNormal.x, currentNormal.y, currentNormal.z),
            gunHeightAboveGround,
            targetXZ,
            targetPos.y + TerrainMath.TargetTurretSampleHeightM,
            depDeg,
            elevDeg);

        var currentLowerHullBlocked = currentTurretLos && currentElevationFeasible && budget.RemainingRays >= 1 && IsPointBlockedFromTarget(
            _shooterRoots,
            shooterPos + Vector3.up * TerrainMath.LowerHullSampleHeightM,
            _targetRoots,
            targetPos + Vector3.up * TerrainMath.TargetHullSampleHeightM,
            budget);
        var isCurrentlyHullDown = currentTurretLos && currentLowerHullBlocked && currentElevationFeasible;

        // 2. Hull-down & relocation candidate search (relocation points must always be >= MinRelocationDistanceM away).
        var hasHullDown = false;
        var bestHullDownXZ = unitXZ;
        var bestHullDownScore = isCurrentlyHullDown
            ? TerrainMath.ScoreHullDownSample(unitXZ, unitXZ, targetXZ, unit.Profile, true, true, true)
            : float.NegativeInfinity;

        if (isCurrentlyHullDown)
            hasHullDown = true;

        var hasLosSeek = false;
        var losSeekXZ = default(Numerics.Vector2);

        var hdCandidates = TerrainMath.GenerateHullDownCandidates(unitXZ, targetXZ, unit.Profile);
        for (var i = 0; i < hdCandidates.Length; i++)
        {
            if (budget.RemainingRays < 4) break;
            var candXZ = hdCandidates[i];
            if (Numerics.Vector2.Distance(unitXZ, candXZ) < TerrainMath.MinRelocationDistanceM)
                continue;
            if (!TrySampleGround(candXZ, shooterPos.y, budget, out var gp, out var gn))
                continue;

            var feasible = TerrainMath.IsGunElevationFeasible(
                candXZ,
                gp.y,
                new Numerics.Vector3(gn.x, gn.y, gn.z),
                gunHeightAboveGround,
                targetXZ,
                targetPos.y + TerrainMath.TargetTurretSampleHeightM,
                depDeg,
                elevDeg);
            if (!feasible) continue;

            var candTurretOrigin = gp + Vector3.up * gunHeightAboveGround;
            var candTurretLos = HasClearWeaponTrajectory(
                _shooterRoots,
                candTurretOrigin,
                _targetRoots,
                targetPos,
                budget);
            if (!candTurretLos) continue;

            if (!hasLosSeek)
            {
                hasLosSeek = true;
                losSeekXZ = candXZ;
            }

            var candLowerHullBlocked = IsPointBlockedFromTarget(
                _shooterRoots,
                gp + Vector3.up * TerrainMath.LowerHullSampleHeightM,
                _targetRoots,
                targetPos + Vector3.up * TerrainMath.TargetHullSampleHeightM,
                budget);

            var score = TerrainMath.ScoreHullDownSample(
                candXZ, unitXZ, targetXZ, unit.Profile, candTurretLos, candLowerHullBlocked, feasible);
            if (score > bestHullDownScore)
            {
                bestHullDownScore = score;
                bestHullDownXZ = candXZ;
                hasHullDown = true;
            }
        }

        // 3. Reverse defilade search (16 m, 26 m, 36 m directly behind, plus +/-8 m lateral fallback).
        var hasDefilade = false;
        var defiladeXZ = default(Numerics.Vector2);
        var defCandidates = TerrainMath.ComputeReverseDefiladeCandidates(unitXZ, targetXZ);
        TryFindDefilade(defCandidates, _shooterRoots, shooterPos.y, _targetRoots, targetPos, gunHeightAboveGround, budget, ref hasDefilade, ref defiladeXZ);

        if (!hasDefilade && budget.RemainingRays >= 3)
        {
            var lateralCandidates = TerrainMath.ComputeReverseDefiladeLateralCandidates(unitXZ, targetXZ, 8f);
            TryFindDefilade(lateralCandidates, _shooterRoots, shooterPos.y, _targetRoots, targetPos, gunHeightAboveGround, budget, ref hasDefilade, ref defiladeXZ);
        }

        // 4. Flank arc waypoint validation (65-85 deg off target forward, wheeled <= 45 deg tangent).
        var hasFlank = false;
        var flankXZ = default(Numerics.Vector2);
        var flankCandidates = TerrainMath.ComputeFlankArcCandidates(
            unitXZ,
            unitFwdXZ,
            targetXZ,
            targetFwdXZ,
            unit.FlankSign,
            unit.Profile.FlankLateralOffsetM,
            unit.Specs.IsWheeled);

        for (var i = 0; i < flankCandidates.Length; i++)
        {
            if (budget.RemainingRays < 1) break;
            if (Numerics.Vector2.Distance(unitXZ, flankCandidates[i]) < TerrainMath.MinRelocationDistanceM)
                continue;
            if (TrySampleGround(flankCandidates[i], shooterPos.y, budget, out _, out _))
            {
                hasFlank = true;
                flankXZ = flankCandidates[i];
                break;
            }
        }

        // 5. Dedicated LOS / depression-seek forward & lateral step-out if a relocation firing point wasn't already found.
        if (!hasLosSeek && budget.RemainingRays >= 3)
        {
            var losCandidates = TerrainMath.GenerateLosSeekCandidates(unitXZ, targetXZ);
            for (var i = 0; i < losCandidates.Length; i++)
            {
                if (budget.RemainingRays < 3) break;
                var candXZ = losCandidates[i];
                if (Numerics.Vector2.Distance(unitXZ, candXZ) < TerrainMath.MinRelocationDistanceM)
                    continue;
                if (!TrySampleGround(candXZ, shooterPos.y, budget, out var gp, out var gn))
                    continue;

                if (!TerrainMath.IsGunElevationFeasible(
                    candXZ,
                    gp.y,
                    new Numerics.Vector3(gn.x, gn.y, gn.z),
                    gunHeightAboveGround,
                    targetXZ,
                    targetPos.y + TerrainMath.TargetTurretSampleHeightM,
                    depDeg,
                    elevDeg))
                    continue;

                if (HasClearWeaponTrajectory(
                    _shooterRoots,
                    gp + Vector3.up * gunHeightAboveGround,
                    _targetRoots,
                    targetPos,
                    budget))
                {
                    hasLosSeek = true;
                    losSeekXZ = candXZ;
                    break;
                }
            }
        }

        var result = new TerrainSolutions(
            hasHullDown,
            bestHullDownXZ,
            isCurrentlyHullDown,
            hasDefilade,
            defiladeXZ,
            hasFlank,
            flankXZ,
            hasLosSeek,
            losSeekXZ);

        StoreCache(unit.UnitKey, result, now, targetKey);
        return result;
    }

    private void TryFindDefilade(
        Numerics.Vector2[] candidates,
        List<Transform> shooterRoots,
        float refY,
        List<Transform> targetRoots,
        Vector3 targetPos,
        float gunHeightAboveGround,
        RaycastBudget budget,
        ref bool hasDefilade,
        ref Numerics.Vector2 defiladeXZ)
    {
        for (var i = 0; i < candidates.Length; i++)
        {
            if (budget.RemainingRays < 3) break;
            var candXZ = candidates[i];
            if (!TrySampleGround(candXZ, refY, budget, out var gp, out _))
                continue;

            var turretClear = HasClearRayToSingleHeight(
                shooterRoots,
                gp + Vector3.up * gunHeightAboveGround,
                targetRoots,
                targetPos + Vector3.up * TerrainMath.TargetTurretSampleHeightM,
                budget);
            if (turretClear) continue;

            var lowerHullBlocked = IsPointBlockedFromTarget(
                shooterRoots,
                gp + Vector3.up * TerrainMath.LowerHullSampleHeightM,
                targetRoots,
                targetPos + Vector3.up * TerrainMath.TargetHullSampleHeightM,
                budget);

            if (TerrainMath.IsTrueDefilade(turretClear, lowerHullBlocked))
            {
                hasDefilade = true;
                defiladeXZ = candXZ;
                return;
            }
        }
    }

    private void StoreCache(long unitKey, TerrainSolutions solutions, float now, long targetKey)
    {
        if (_cache.Count >= MaxCachedUnits)
            _cache.Clear();

        // Stagger expiry smoothly across 1.5 - 2.5 s so units do not re-probe in lockstep.
        var jitter = (Math.Abs(unitKey) % 11) * 0.1f;
        var ttl = Math.Clamp(MinSolutionCacheSec + jitter, MinSolutionCacheSec, MaxSolutionCacheSec);
        _cache[unitKey] = new CachedUnitSolutions(solutions, now + ttl, targetKey);
    }

    private void EnsureWorldBounds(Vector3 anchorWorldPos, float now)
    {
        if (now < _nextBoundsRefreshAt && _cachedBounds != null && !_cachedBounds.WasCollected)
            return;

        if (now < _nextBoundsRefreshAt && _cachedBounds == null)
            return;

        _nextBoundsRefreshAt = now + BoundsRefreshIntervalSec;
        try
        {
            var candidates = UObject.FindObjectsOfType<WorldBounds>();
            if (candidates == null || candidates.Length == 0)
            {
                _cachedBounds = null;
                return;
            }

            WorldBounds? bestContaining = null;
            var smallestContaining = float.PositiveInfinity;
            WorldBounds? fallbackAny = null;
            var smallestAny = float.PositiveInfinity;

            for (var i = 0; i < candidates.Length; i++)
            {
                var candidate = candidates[i];
                if (candidate == null || candidate.WasCollected || !candidate.gameObject.activeInHierarchy)
                    continue;

                var size = candidate.size;
                var area = Math.Abs(size.x * size.z);
                if (!float.IsFinite(area) || area <= 1f)
                    continue;

                if (area < smallestAny)
                {
                    smallestAny = area;
                    fallbackAny = candidate;
                }

                if (ContainsInBounds(candidate, anchorWorldPos, 0f) && area < smallestContaining)
                {
                    smallestContaining = area;
                    bestContaining = candidate;
                }
            }

            _cachedBounds = bestContaining ?? fallbackAny;
        }
        catch
        {
            _cachedBounds = null;
        }
    }

    private bool IsInsideWorldBounds(Vector3 worldPoint, float margin)
    {
        // Maps without an active WorldBounds object (e.g. certain Scenario/Sandbox scenes) allow terrain samples.
        if (_cachedBounds == null || _cachedBounds.WasCollected)
            return true;

        return ContainsInBounds(_cachedBounds, worldPoint, margin);
    }

    private static bool ContainsInBounds(WorldBounds bounds, Vector3 worldPoint, float margin)
    {
        try
        {
            if (!bounds.gameObject.scene.isLoaded)
                return false;

            var scale = bounds.transform.lossyScale;
            var minScale = Math.Min(Math.Abs(scale.x), Math.Abs(scale.z));
            if (!float.IsFinite(minScale) || minScale < 0.001f)
                return false;

            var local = bounds.transform.InverseTransformPoint(worldPoint);
            var localMargin = margin / minScale;
            var halfX = Math.Abs(bounds.size.x) * 0.5f - localMargin;
            var halfZ = Math.Abs(bounds.size.z) * 0.5f - localMargin;
            if (halfX <= 0f || halfZ <= 0f)
                return false;

            var dx = local.x - bounds.centre.x;
            var dz = local.z - bounds.centre.z;
            return Math.Abs(dx) <= halfX && Math.Abs(dz) <= halfZ;
        }
        catch
        {
            return false;
        }
    }

    private static void CollectVehicleRoots(VehicleBehaviour vehicle, List<Transform> roots)
    {
        roots.Clear();
        try
        {
            var tr = vehicle.transform;
            if (tr != null)
            {
                roots.Add(tr);
                var top = tr.root;
                if (top != null && top.Pointer != tr.Pointer)
                    roots.Add(top);
            }
        }
        catch { }

        try
        {
            var rbTf = vehicle.Rigidbody?.transform;
            if (rbTf != null && !ContainsTransform(roots, rbTf.Pointer))
                roots.Add(rbTf);
        }
        catch { }

        try
        {
            // Turret, oscillating cradle, and mantlet colliders live under VehicleCompartment.Root
            // rather than VehicleBehaviour.transform (verified in SprocketExpandedBallistics).
            var owner = vehicle.TryCast<IVehicleBehaviour>();
            var compartments = owner?.Compartments;
            if (compartments != null)
            {
                int count = Math.Min(BridgeReflection.ReadIl2CppCount(compartments), 64);
                for (int i = 0; i < count; i++)
                {
                    var compRoot = compartments[i]?.Root;
                    if (compRoot != null && !ContainsTransform(roots, compRoot.Pointer))
                        roots.Add(compRoot);
                }
            }
        }
        catch { }
    }

    private static bool ContainsTransform(List<Transform> roots, IntPtr ptr)
    {
        for (int i = 0; i < roots.Count; i++)
        {
            if (roots[i].Pointer == ptr) return true;
        }
        return false;
    }

    private static bool IsInTransformRoots(Transform? tr, List<Transform> roots)
    {
        if (tr == null || roots.Count == 0) return false;
        var ptr = tr.Pointer;
        for (int i = 0; i < roots.Count; i++)
        {
            var r = roots[i];
            if (r == null) continue;
            if (r.Pointer == ptr || tr.IsChildOf(r))
                return true;
        }
        return false;
    }

    private static bool HasClearWeaponTrajectory(
        List<Transform> shooterRoots,
        Vector3 origin,
        List<Transform> targetRoots,
        Vector3 targetBasePos,
        RaycastBudget? budget)
    {
        var hullPoint = targetBasePos + Vector3.up * TerrainMath.TargetHullSampleHeightM;
        var hullDelta = hullPoint - origin;
        var hullDistSq = hullDelta.sqrMagnitude;
        if (!float.IsFinite(hullDistSq))
            return false;
        if (hullDistSq < 1f)
            return true;

        var hullDist = MathF.Sqrt(hullDistSq);
        var hullDir = hullDelta / hullDist;

        if (TryCheckRayClear(shooterRoots, origin, targetRoots, hullDir, hullDist, budget, out var nearestHullBlocker))
        {
            // Center-of-mass chord is clear; also require vertical crest margin over shooter/mid-flight dunes.
            return !HitsCrestMarginTerrain(
                origin - Vector3.up * TerrainMath.DuneCrestClearanceMarginM,
                hullDir,
                hullDist,
                hullDist,
                budget);
        }

        // Center-of-mass ray was blocked. Only fall back to turret height (1.55 m) when the blocker was near
        // the target (> 75% of range, i.e. hull-down enemy), NEVER when a sand dune in front of us blocked it!
        if (!TerrainMath.CanUseTurretOnlyAimHeight(nearestHullBlocker, hullDist, turretRayClear: true))
            return false;

        var turretPoint = targetBasePos + Vector3.up * TerrainMath.TargetTurretSampleHeightM;
        var turretDelta = turretPoint - origin;
        var turretDistSq = turretDelta.sqrMagnitude;
        if (!float.IsFinite(turretDistSq) || turretDistSq < 1f)
            return false;

        var turretDist = MathF.Sqrt(turretDistSq);
        var turretDir = turretDelta / turretDist;
        if (!TryCheckRayClear(shooterRoots, origin, targetRoots, turretDir, turretDist, budget, out _))
            return false;

        return !HitsCrestMarginTerrain(
            origin - Vector3.up * TerrainMath.DuneCrestClearanceMarginM,
            turretDir,
            turretDist,
            turretDist,
            budget);
    }

    private static bool HasClearRayToSingleHeight(
        List<Transform> shooterRoots,
        Vector3 origin,
        List<Transform> targetRoots,
        Vector3 targetPoint,
        RaycastBudget? budget)
    {
        var delta = targetPoint - origin;
        var sqrMag = delta.sqrMagnitude;
        if (!float.IsFinite(sqrMag))
            return false;
        if (sqrMag < 1f)
            return true;

        var dist = MathF.Sqrt(sqrMag);
        return TryCheckRayClear(shooterRoots, origin, targetRoots, delta / dist, dist, budget, out _);
    }

    private static bool TryCheckRayClear(
        List<Transform> shooterRoots,
        Vector3 origin,
        List<Transform> targetRoots,
        Vector3 direction,
        float dist,
        RaycastBudget? budget,
        out float nearestBlockerDist)
    {
        nearestBlockerDist = float.PositiveInfinity;
        if (budget != null && !budget.TryConsume(1))
            return false;

        try
        {
            var hits = Physics.RaycastAll(origin, direction, dist, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
            if (hits == null)
                return true;

            bool blocked = false;
            for (var i = 0; i < hits.Length; i++)
            {
                var hit = hits[i];
                var col = hit.collider;
                if (col == null) continue;
                var tr = col.transform;

                bool inShooter = IsInTransformRoots(tr, shooterRoots);
                bool inTarget = !inShooter && IsInTransformRoots(tr, targetRoots);
                bool hasRb = col.attachedRigidbody != null;
                bool isTerrain = !hasRb && col.TryCast<TerrainCollider>() != null;
                bool isWorldBounds = !hasRb && !isTerrain && tr != null && tr.GetComponent<WorldBounds>() != null;

                if (TerrainMath.IsStaticEnvironmentBlocker(
                    isShooterHierarchy: inShooter,
                    isTargetHierarchy: inTarget,
                    hasAttachedRigidbody: hasRb,
                    isWorldBoundsCollider: isWorldBounds,
                    isTerrainCollider: isTerrain,
                    hitDistance: hit.distance,
                    totalRayDistance: dist))
                {
                    blocked = true;
                    if (hit.distance < nearestBlockerDist)
                        nearestBlockerDist = hit.distance;
                }
            }
            return !blocked;
        }
        catch
        {
            return false;
        }
    }

    private static bool HitsCrestMarginTerrain(
        Vector3 loweredOrigin,
        Vector3 direction,
        float rayCastLength,
        float totalTargetDistance,
        RaycastBudget? budget)
    {
        var maxCheck = MathF.Min(rayCastLength, MathF.Min(totalTargetDistance - 3.0f, totalTargetDistance * 0.85f));
        if (!float.IsFinite(maxCheck) || maxCheck <= 0.6f)
            return false;

        if (budget != null && !budget.TryConsume(1))
            return true;

        try
        {
            var hits = Physics.RaycastAll(loweredOrigin, direction, maxCheck, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
            if (hits == null)
                return false;

            for (var i = 0; i < hits.Length; i++)
            {
                var hit = hits[i];
                var col = hit.collider;
                if (col == null || col.attachedRigidbody != null) continue;
                bool isTerrain = col.TryCast<TerrainCollider>() != null;
                if (TerrainMath.IsCrestMarginTerrainBlocker(isTerrain, hit.distance, totalTargetDistance))
                    return true;
            }
            return false;
        }
        catch
        {
            return false;
        }
    }

    private static bool IsPointBlockedFromTarget(
        List<Transform> shooterRoots,
        Vector3 shooterSamplePoint,
        List<Transform> targetRoots,
        Vector3 targetSamplePoint,
        RaycastBudget? budget)
    {
        return !HasClearRayToSingleHeight(shooterRoots, shooterSamplePoint, targetRoots, targetSamplePoint, budget);
    }

    private static Vector3 ResolveGunOrigin(VehicleBehaviour shooter, Vector3 tankPos, float fallbackHeight)
    {
        try
        {
            var commander = shooter.OrderReciever?.TryCast<CommanderAI>();
            var gunners = commander?.gunners;
            if (gunners != null)
            {
                var count = Math.Min(gunners.Length, 4);
                for (var i = 0; i < count; i++)
                {
                    var gun = gunners[i]?.Gunner;
                    if (gun == null || !gun.Functioning) continue;
                    var firePos = gun.FirePosition;
                    if (!IsFinite(firePos)) continue;
                    var dx = firePos.x - tankPos.x;
                    var dz = firePos.z - tankPos.z;
                    var horiz = MathF.Sqrt(dx * dx + dz * dz);
                    var height = firePos.y - tankPos.y;
                    if (horiz <= 8f && height >= 0.3f && height <= 4.5f)
                        return firePos;
                }
            }
        }
        catch
        {
            // Fall back to geometric gun height above hull.
        }

        return tankPos + Vector3.up * Math.Max(0.8f, fallbackHeight);
    }

    private static Numerics.Vector2 ToHorizontalNumerics(Vector3 forward, Numerics.Vector2 fallbackDir)
    {
        var v = new Numerics.Vector2(forward.x, forward.z);
        var lenSq = v.LengthSquared();
        if (float.IsFinite(lenSq) && lenSq > 1e-4f)
            return v / MathF.Sqrt(lenSq);

        var fbLenSq = fallbackDir.LengthSquared();
        if (float.IsFinite(fbLenSq) && fbLenSq > 1e-4f)
            return fallbackDir / MathF.Sqrt(fbLenSq);

        return new Numerics.Vector2(0f, 1f);
    }

    private static long ResolveTargetKey(VehicleBehaviour? target)
    {
        if (target == null || target.WasCollected)
            return 0L;
        return target.Pointer.ToInt64();
    }

    private static bool IsFinite(Vector3 v)
        => float.IsFinite(v.x) && float.IsFinite(v.y) && float.IsFinite(v.z);
}
