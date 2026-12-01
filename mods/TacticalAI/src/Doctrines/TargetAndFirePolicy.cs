using System;
using System.Collections.Generic;
using System.Numerics;

namespace SprocketTacticalAI;

/// <summary>
/// Pure target selection, aspect/penetration math, ammo choice, and fire-vs-manoeuvre policy.
/// Standing gameplay rule: HoldFire is NEVER set for low penetration when physical gun LOS is clear;
/// tanks fire suppressing / component-damaging shots whenever LOS exists, while manoeuvring for a better angle.
/// </summary>
public static class TargetAndFirePolicy
{
    private const float RadToDeg = 180f / MathF.PI;

    /// <summary>
    /// Computes the horizontal aspect angle (0..180 deg) between the target's forward hull/facing
    /// and the vector pointing from the target back toward the shooter.
    /// 0 deg = dead-on frontal aspect; 90 deg = broadside; 180 deg = dead rear.
    /// </summary>
    public static float ComputeAspectAngleDeg(Vector2 shooterPosXZ, in TargetCandidate target)
    {
        float fwdLenSq = target.ForwardXZ.LengthSquared();
        if (fwdLenSq < 1e-6f)
            return 0f;

        Vector2 targetToShooter = shooterPosXZ - target.PositionXZ;
        float distSq = targetToShooter.LengthSquared();
        if (distSq < 1e-6f)
            return 0f;

        Vector2 fwd = target.ForwardXZ / MathF.Sqrt(fwdLenSq);
        Vector2 incoming = targetToShooter / MathF.Sqrt(distSq);
        float dot = Math.Clamp(Vector2.Dot(fwd, incoming), -1f, 1f);
        return MathF.Acos(dot) * RadToDeg;
    }

    /// <summary>
    /// True when the incoming shot hits within <paramref name="frontArcHalfAngleDeg"/> of the target's front.
    /// </summary>
    public static bool IsFrontAspect(Vector2 shooterPosXZ, in TargetCandidate target, float frontArcHalfAngleDeg = 45f)
    {
        return ComputeAspectAngleDeg(shooterPosXZ, in target) < frontArcHalfAngleDeg;
    }

    /// <summary>
    /// Returns the armour thickness presented to the shooter based on aspect angle (&lt; 45 deg = front, &gt;= 45 deg = side/rear).
    /// </summary>
    public static float GetPresentedArmourMm(Vector2 shooterPosXZ, in TargetCandidate target)
    {
        return IsFrontAspect(shooterPosXZ, in target, 45f)
            ? target.FrontEffectiveMm
            : target.SideEffectiveMm;
    }

    /// <summary>
    /// Computes estimated penetration divided by presented effective armour (clamped to >= 15 mm).
    /// </summary>
    public static float ComputePenetrationRatio(in TankSpecs shooterSpecs, Vector2 shooterPosXZ, in TargetCandidate target)
    {
        float presentedArmourMm = GetPresentedArmourMm(shooterPosXZ, in target);
        return shooterSpecs.EstimatedPenetrationMm / MathF.Max(15f, presentedArmourMm);
    }

    /// <summary>
    /// Scores a visible target candidate for priority selection.
    /// </summary>
    public static float ScoreTarget(UnitTacticalState state, in TargetCandidate candidate, float now)
    {
        float score = 0f;

        // Strong preference for immediately shootable targets.
        score += candidate.HasGunLos ? 300f : -200f;
        score += candidate.GunDepressionReachable ? 90f : -120f;

        // Penetration priority: soft targets and exposed flanks strongly outscore impenetrable fronts,
        // while an impenetrable front still remains selectable if it is the only visible enemy.
        float penRatio = ComputePenetrationRatio(in state.Specs, state.PositionXZ, in candidate);
        if (penRatio >= 0.90f)
        {
            score += 220f + Math.Clamp((penRatio - 0.90f) * 80f, 0f, 80f);
        }
        else if (penRatio >= 0.65f)
        {
            score += 65f + (penRatio - 0.65f) * 320f;
        }
        else
        {
            score -= 80f;
        }

        // Range preference: closer threats and targets within optimal engagement band score higher.
        score -= Math.Clamp(candidate.DistanceM * 0.08f, 0f, 160f);
        if (candidate.DistanceM >= state.Profile.OptimalMinRangeM &&
            candidate.DistanceM <= state.Profile.OptimalMaxRangeM)
        {
            score += 25f;
        }

        // Spread fire across multiple enemies instead of over-focusing one vehicle.
        score -= Math.Max(0, candidate.FriendlyAttackersAssigned) * 35f;

        // Self-defense bonus when an enemy is actively aiming/shooting at us.
        if (candidate.IsTargetingMe)
        {
            score += 55f;
            if (candidate.DistanceM < 250f)
                score += 30f;
        }

        // Commitment hysteresis: hold current target for at least 3.0s unless LOS is lost
        // or a far more penetrable target becomes available.
        if (state.CurrentTargetKey != 0 && candidate.TargetKey == state.CurrentTargetKey)
        {
            float committedElapsed = now - state.TargetCommittedAt;
            if (committedElapsed >= 0f && committedElapsed < 3.0f && candidate.HasGunLos && candidate.GunDepressionReachable)
                score += 110f;
            else if (candidate.HasGunLos)
                score += 20f;
        }

        return score;
    }

    /// <summary>
    /// Selects the highest-scoring visible target, or null when no targets are visible.
    /// </summary>
    public static TargetCandidate? SelectTarget(
        UnitTacticalState state,
        IReadOnlyList<TargetCandidate>? visibleTargets,
        float now)
    {
        if (visibleTargets == null || visibleTargets.Count == 0)
            return null;

        int bestIndex = 0;
        float bestScore = float.NegativeInfinity;

        for (int i = 0; i < visibleTargets.Count; i++)
        {
            TargetCandidate candidate = visibleTargets[i];
            float score = ScoreTarget(state, in candidate, now);
            if (score > bestScore)
            {
                bestScore = score;
                bestIndex = i;
            }
        }

        return visibleTargets[bestIndex];
    }

    /// <summary>
    /// Returns true when the unit should manoeuvre for a flank, hull-down, or better angle
    /// rather than sitting stationary exchanging ineffective frontal shots.
    /// After at most 1-2 opportunistic/suppressing shots (or >= 2 consecutive non-penetrations),
    /// the unit repositions while keeping HoldFire = false.
    /// </summary>
    public static bool ShouldManoeuvreForBetterAngle(
        UnitTacticalState state,
        in TargetCandidate target,
        out float penRatio)
    {
        penRatio = ComputePenetrationRatio(in state.Specs, state.PositionXZ, in target);

        if (!state.Mobile)
            return false;

        if (state.ConsecutiveNonPenShots >= 2)
            return true;

        if (penRatio < 0.72f)
        {
            // Allow up to 1 opportunistic/suppressing shot from the current spot before manoeuvring.
            if (state.ConsecutiveNonPenShots >= 1)
                return true;
            if (!state.GunLoaded && state.TotalShotsFired > 0)
                return true;
        }

        return false;
    }

    /// <summary>
    /// Chooses the preferred shell family for the next loaded round against <paramref name="target"/>.
    /// </summary>
    public static TacticalAmmoKind ChoosePreferredAmmo(
        in TankSpecs shooterSpecs,
        Vector2 shooterPosXZ,
        in TargetCandidate target)
    {
        if (shooterSpecs.HasAtgmLauncher && !shooterSpecs.IsAutocannonOrRapidFire && target.DistanceM >= 130f)
            return TacticalAmmoKind.Atgm;

        if (shooterSpecs.HasAtgmLauncher && target.DistanceM >= 420f && target.FrontEffectiveMm >= 80f)
            return TacticalAmmoKind.Atgm;

        float presentedArmourMm = GetPresentedArmourMm(shooterPosXZ, in target);
        if (presentedArmourMm <= 45f)
        {
            if (presentedArmourMm >= 35f && shooterSpecs.MainGunCaliberMm >= 50f)
                return TacticalAmmoKind.ChemicalHeat;

            return TacticalAmmoKind.HighExplosive;
        }

        return TacticalAmmoKind.Kinetic;
    }

    /// <summary>
    /// Pure firing-pause policy determining whether a moving unit with clear gun LOS should briefly
    /// brake to let its gun settle and fire:
    /// - Stationary intents always hold.
    /// - Unstabilized (<paramref name="stopToFireRequested"/>) units with a loaded round halt up to 4.5s
    ///   (followed by a 3.5s forced movement stride if no shot went off, preventing permanent stalls).
    /// - Stabilized (<paramref name="fireOnMoveAllowed"/>) units fire on the move, taking a short 2.2s
    ///   snapshot brake if a loaded round has gone unfired for >= 3.8s over bumpy terrain.
    /// </summary>
    public static bool ShouldHaltToShoot(
        bool hasMoveWaypoint,
        bool stopToFireRequested,
        bool fireOnMoveAllowed,
        bool gunLoaded,
        float haltElapsedSec,
        bool inForcedStrideWindow,
        float loadedUnfiredSec,
        bool inSnapshotWindow,
        bool canStartSnapshot)
    {
        if (!hasMoveWaypoint)
            return true;

        if (!gunLoaded)
            return false;

        if (stopToFireRequested)
            return !inForcedStrideWindow && haltElapsedSec < 4.5f;

        if (fireOnMoveAllowed)
            return inSnapshotWindow || (canStartSnapshot && loadedUnfiredSec >= 3.8f);

        return false;
    }
}
