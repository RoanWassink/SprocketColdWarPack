using System;
using System.Collections.Generic;
using System.Numerics;

namespace SprocketTacticalAI;

/// <summary>
/// Pure 4 Hz tactical state machine producing a <see cref="TacticalDecision"/> for each of the 6 archetypes.
/// Contains zero Unity or Il2Cpp references.
/// Standing gameplay rule: HoldFire is ONLY true when terrain blocks gun LOS (!target.HasGunLos) or
/// mechanical elevation/depression cannot reach (!target.GunDepressionReachable); thick enemy armour never blocks firing.
/// </summary>
public static class DoctrineEngine
{
    private const float DegToRad = MathF.PI / 180f;

    public static TacticalDecision Decide(
        UnitTacticalState state,
        IReadOnlyList<TargetCandidate> visibleTargets,
        in TerrainSolutions terrain,
        Vector2 teamObjectiveXZ,
        bool hasCoverFromAllies,
        float now)
    {
        bool baseSmokeTrigger = ShouldTriggerBaseSmoke(state, now);

        // 1. ATGM Guidance Hold: keep wire/SACLOS guided missiles steady until impact.
        if (now < state.AtgmGuidanceHoldUntil && visibleTargets != null && visibleTargets.Count > 0)
        {
            TargetCandidate? guidedTarget = FindTargetByKey(visibleTargets, state.CurrentTargetKey)
                ?? TargetAndFirePolicy.SelectTarget(state, visibleTargets, now);

            if (guidedTarget.HasValue && guidedTarget.Value.HasGunLos && guidedTarget.Value.GunDepressionReachable)
            {
                TargetCandidate t = guidedTarget.Value;
                Vector2 dir = SafeNormalize(t.PositionXZ - state.PositionXZ, state.ForwardXZ);
                return new TacticalDecision(
                    Intent: TacticalIntentKind.HoldForAtgmGuidance,
                    SelectedTargetKey: t.TargetKey,
                    WaypointXZ: state.PositionXZ,
                    DesiredFacingXZ: dir,
                    HasMoveWaypoint: false,
                    StopToFire: true,
                    FireOnTheMove: false,
                    HoldFire: false,
                    ForceReverseMove: false,
                    TriggerSmokeSalvo: baseSmokeTrigger,
                    PreferredNextAmmo: TacticalAmmoKind.Atgm,
                    DiagnosticReason: "ATGM guidance hold until impact");
            }
        }

        // 2. Select best visible target.
        TargetCandidate? selected = TargetAndFirePolicy.SelectTarget(state, visibleTargets, now);

        // 3. No visible targets: advance/flank/hull-down toward objective or search near objective.
        if (!selected.HasValue)
        {
            return DecideNoTargets(state, in terrain, teamObjectiveXZ, hasCoverFromAllies, baseSmokeTrigger, now);
        }

        TargetCandidate target = selected.Value;
        Vector2 dirToTarget = SafeNormalize(target.PositionXZ - state.PositionXZ, state.ForwardXZ);
        TacticalAmmoKind preferredAmmo = TargetAndFirePolicy.ChoosePreferredAmmo(in state.Specs, state.PositionXZ, in target);

        // 4. Honor active committed reposition leg so units never ping-pong every 0.25s before moving.
        if (TryContinueCommittedManoeuvre(state, in target, dirToTarget, preferredAmmo, baseSmokeTrigger, now, out var committed))
        {
            return committed;
        }

        // 5. Visible target, blocked gun LOS or unreachable gun depression.
        // HoldFire is ONLY true when !target.HasGunLos (barrel blocked by terrain).
        if (!target.HasGunLos || !target.GunDepressionReachable)
        {
            return DecideBlockedLosOrDepression(state, in target, in terrain, dirToTarget, preferredAmmo, baseSmokeTrigger, now);
        }

        // 6. Fire-stall watchdog: if stationary with a loaded gun and clear LOS but unable to get a shot off
        //    (e.g. subtle sand dune lip or turret traverse limit), force a committed flank/LOS displacement leg!
        float stallThreshold = state.Profile.Archetype == TacticalArchetype.CasemateSniper ? 6.5f : 4.5f;
        if (state.Mobile && state.GunLoaded && state.StalledAimSeconds >= stallThreshold)
        {
            Vector2 stallWp = SelectRelocationWaypoint(state, ComputeFlankWaypoint(state, target.PositionXZ, in terrain), true, in target, in terrain);
            bool fotm = state.Profile.FireOnTheMoveAllowed || state.Specs.IsAutocannonOrRapidFire;
            return CommitManoeuvre(
                state,
                new TacticalDecision(
                    Intent: TacticalIntentKind.FlankArc,
                    SelectedTargetKey: target.TargetKey,
                    WaypointXZ: stallWp,
                    DesiredFacingXZ: SafeNormalize(stallWp - state.PositionXZ, dirToTarget),
                    HasMoveWaypoint: true,
                    StopToFire: false,
                    FireOnTheMove: fotm,
                    HoldFire: false,
                    ForceReverseMove: false,
                    TriggerSmokeSalvo: baseSmokeTrigger,
                    PreferredNextAmmo: preferredAmmo,
                    DiagnosticReason: "Fire stall watchdog: displacing to clear subtle terrain/aim obstruction"),
                now,
                holdSeconds: 4.5f);
        }

        // 7. Clear Gun LOS & Depression Reachable: HoldFire MUST ALWAYS BE false here!
        bool shouldManoeuvre = TargetAndFirePolicy.ShouldManoeuvreForBetterAngle(state, in target, out _);

        return state.Profile.Archetype switch
        {
            TacticalArchetype.HeavyBrawler => DecideHeavyBrawler(
                state, in target, in terrain, dirToTarget, preferredAmmo, shouldManoeuvre, baseSmokeTrigger, now),
            TacticalArchetype.HullDownMbt => DecideHullDownMbt(
                state, in target, in terrain, dirToTarget, preferredAmmo, shouldManoeuvre, baseSmokeTrigger, now),
            TacticalArchetype.LightFlanker => DecideLightFlanker(
                state, in target, in terrain, dirToTarget, preferredAmmo, shouldManoeuvre, baseSmokeTrigger, now),
            TacticalArchetype.IfvSupport => DecideIfvSupport(
                state, in target, in terrain, dirToTarget, preferredAmmo, shouldManoeuvre, baseSmokeTrigger, now),
            TacticalArchetype.CasemateSniper => DecideCasemateSniper(
                state, in target, in terrain, dirToTarget, preferredAmmo, shouldManoeuvre, baseSmokeTrigger, now),
            TacticalArchetype.PeekABoom => DecidePeekABoom(
                state, in target, in terrain, dirToTarget, preferredAmmo, shouldManoeuvre, baseSmokeTrigger, now),
            _ => DecideHeavyBrawler(
                state, in target, in terrain, dirToTarget, preferredAmmo, shouldManoeuvre, baseSmokeTrigger, now)
        };
    }

    private static TacticalDecision DecideNoTargets(
        UnitTacticalState state,
        in TerrainSolutions terrain,
        Vector2 teamObjectiveXZ,
        bool hasCoverFromAllies,
        bool baseSmokeTrigger,
        float now)
    {
        float distToObj = Vector2.Distance(state.PositionXZ, teamObjectiveXZ);
        Vector2 dirToObj = SafeNormalize(teamObjectiveXZ - state.PositionXZ, state.ForwardXZ);

        if (distToObj <= 22f)
        {
            return new TacticalDecision(
                Intent: TacticalIntentKind.SearchLastKnown,
                SelectedTargetKey: 0,
                WaypointXZ: state.PositionXZ,
                DesiredFacingXZ: dirToObj,
                HasMoveWaypoint: false,
                StopToFire: false,
                FireOnTheMove: state.Profile.FireOnTheMoveAllowed,
                HoldFire: false,
                ForceReverseMove: false,
                TriggerSmokeSalvo: baseSmokeTrigger,
                PreferredNextAmmo: TacticalAmmoKind.Kinetic,
                DiagnosticReason: "Searching objective area (no visible targets)");
        }

        if (state.Profile.Archetype == TacticalArchetype.CasemateSniper)
        {
            bool recentContact = state.LastContactAt > -900f && (now - state.LastContactAt) < 45f;
            if (recentContact || (hasCoverFromAllies && distToObj < 420f))
            {
                return new TacticalDecision(
                    Intent: TacticalIntentKind.HoldAndEngage,
                    SelectedTargetKey: 0,
                    WaypointXZ: state.PositionXZ,
                    DesiredFacingXZ: dirToObj,
                    HasMoveWaypoint: false,
                    StopToFire: true,
                    FireOnTheMove: false,
                    HoldFire: false,
                    ForceReverseMove: false,
                    TriggerSmokeSalvo: baseSmokeTrigger,
                    PreferredNextAmmo: TacticalAmmoKind.Kinetic,
                    DiagnosticReason: "Casemate overwatch hold between contacts");
            }

            Vector2 creepWp = terrain.HasHullDownPoint ? terrain.HullDownXZ : teamObjectiveXZ;
            return new TacticalDecision(
                Intent: TacticalIntentKind.AdvanceToContact,
                SelectedTargetKey: 0,
                WaypointXZ: creepWp,
                DesiredFacingXZ: SafeNormalize(creepWp - state.PositionXZ, dirToObj),
                HasMoveWaypoint: state.Mobile,
                StopToFire: true,
                FireOnTheMove: false,
                HoldFire: false,
                ForceReverseMove: false,
                TriggerSmokeSalvo: baseSmokeTrigger,
                PreferredNextAmmo: TacticalAmmoKind.Kinetic,
                DiagnosticReason: "Casemate slow creep toward overwatch");
        }

        if (state.Profile.Archetype == TacticalArchetype.HullDownMbt && terrain.HasHullDownPoint && !terrain.IsCurrentlyHullDown)
        {
            return new TacticalDecision(
                Intent: TacticalIntentKind.SeekHullDown,
                SelectedTargetKey: 0,
                WaypointXZ: terrain.HullDownXZ,
                DesiredFacingXZ: dirToObj,
                HasMoveWaypoint: state.Mobile,
                StopToFire: false,
                FireOnTheMove: state.Profile.FireOnTheMoveAllowed,
                HoldFire: false,
                ForceReverseMove: false,
                TriggerSmokeSalvo: baseSmokeTrigger,
                PreferredNextAmmo: TacticalAmmoKind.Kinetic,
                DiagnosticReason: "Hull-down MBT advancing to ridge cover");
        }

        Vector2 advanceWp = teamObjectiveXZ;
        string reason = "Advancing toward team objective";
        if (state.Profile.PreferWideFlank)
        {
            if (terrain.HasFlankPoint)
            {
                advanceWp = terrain.FlankXZ;
            }
            else
            {
                Vector2 perp = new Vector2(-dirToObj.Y, dirToObj.X) * (state.FlankSign >= 0 ? 1f : -1f);
                float lat = Math.Clamp(state.Profile.FlankLateralOffsetM, 45f, 160f);
                advanceWp = teamObjectiveXZ + perp * lat;
            }
            reason = "Advancing along wide flank lane";
        }

        return new TacticalDecision(
            Intent: TacticalIntentKind.AdvanceToContact,
            SelectedTargetKey: 0,
            WaypointXZ: advanceWp,
            DesiredFacingXZ: SafeNormalize(advanceWp - state.PositionXZ, dirToObj),
            HasMoveWaypoint: state.Mobile,
            StopToFire: false,
            FireOnTheMove: state.Profile.FireOnTheMoveAllowed,
            HoldFire: false,
            ForceReverseMove: false,
            TriggerSmokeSalvo: baseSmokeTrigger,
            PreferredNextAmmo: TacticalAmmoKind.Kinetic,
            DiagnosticReason: reason);
    }

    private static TacticalDecision DecideBlockedLosOrDepression(
        UnitTacticalState state,
        in TargetCandidate target,
        in TerrainSolutions terrain,
        Vector2 dirToTarget,
        TacticalAmmoKind preferredAmmo,
        bool baseSmokeTrigger,
        float now)
    {
        bool holdFire = !target.HasGunLos || !target.GunDepressionReachable;

        // Preserve shoot-and-scoot / peek-a-boom reload discipline when in cover behind ridge.
        bool isTurretPeekMbt = state.Profile.Archetype == TacticalArchetype.HullDownMbt
            && state.Profile.UseShootAndScoot
            && state.Specs.BaseReloadSeconds >= 5.5f
            && terrain.HasDefiladePoint;

        if ((state.Profile.Archetype == TacticalArchetype.PeekABoom || isTurretPeekMbt) && state.Mobile)
        {
            float peekThreshold = state.Profile.Archetype == TacticalArchetype.PeekABoom ? 0.85f : 0.80f;
            if (IsActivelyReloadingAfterShot(state) && state.ReloadFraction < peekThreshold && terrain.HasDefiladePoint)
            {
                return new TacticalDecision(
                    Intent: TacticalIntentKind.ReverseIntoDefilade,
                    SelectedTargetKey: target.TargetKey,
                    WaypointXZ: terrain.DefiladeXZ,
                    DesiredFacingXZ: dirToTarget,
                    HasMoveWaypoint: true,
                    StopToFire: false,
                    FireOnTheMove: false,
                    HoldFire: holdFire,
                    ForceReverseMove: state.Specs.CanReverseTactically,
                    TriggerSmokeSalvo: baseSmokeTrigger || CanRetreatSmoke(state, in target, now),
                    PreferredNextAmmo: preferredAmmo,
                    DiagnosticReason: "Reloading safely in defilade");
            }

            if (state.ReloadFraction >= 0.85f)
            {
                bool preferHullDownWp = terrain.HasHullDownPoint
                    && Vector2.Distance(state.PositionXZ, terrain.HullDownXZ) >= TerrainMath.MinRelocationDistanceM;
                Vector2 peekWp = SelectRelocationWaypoint(
                    state,
                    preferHullDownWp ? terrain.HullDownXZ : terrain.LosSeekXZ,
                    preferHullDownWp || terrain.HasLosSeekPoint,
                    in target,
                    in terrain);
                return CommitManoeuvre(
                    state,
                    new TacticalDecision(
                        Intent: TacticalIntentKind.CreepOutToPeek,
                        SelectedTargetKey: target.TargetKey,
                        WaypointXZ: peekWp,
                        DesiredFacingXZ: dirToTarget,
                        HasMoveWaypoint: true,
                        StopToFire: false,
                        FireOnTheMove: false,
                        HoldFire: holdFire,
                        ForceReverseMove: false,
                        TriggerSmokeSalvo: baseSmokeTrigger,
                        PreferredNextAmmo: preferredAmmo,
                        DiagnosticReason: "Reload nearly complete, creeping out to peek"),
                    now,
                    holdSeconds: 3.5f);
            }
        }

        // Casemate sniper holds prepared ambush for up to 2.5s before repositioning for LOS.
        if (state.Profile.Archetype == TacticalArchetype.CasemateSniper)
        {
            float stalledSince = Math.Max(state.TargetCommittedAt, state.LastShotAt);
            bool stalledTooLong = state.ActiveIntent == TacticalIntentKind.SeekLineOfSight
                || (stalledSince > -900f && (now - stalledSince) > 2.5f);

            if (!stalledTooLong)
            {
                return new TacticalDecision(
                    Intent: TacticalIntentKind.HoldAndEngage,
                    SelectedTargetKey: target.TargetKey,
                    WaypointXZ: state.PositionXZ,
                    DesiredFacingXZ: dirToTarget,
                    HasMoveWaypoint: false,
                    StopToFire: true,
                    FireOnTheMove: false,
                    HoldFire: holdFire,
                    ForceReverseMove: false,
                    TriggerSmokeSalvo: baseSmokeTrigger,
                    PreferredNextAmmo: preferredAmmo,
                    DiagnosticReason: holdFire ? "Casemate holding ambush (LOS blocked)" : "Casemate holding ambush");
            }
        }

        TacticalIntentKind seekIntent;
        Vector2 seekWp;
        if (terrain.HasLosSeekPoint && Vector2.Distance(state.PositionXZ, terrain.LosSeekXZ) >= TerrainMath.MinRelocationDistanceM)
        {
            seekIntent = TacticalIntentKind.SeekLineOfSight;
            seekWp = terrain.LosSeekXZ;
        }
        else if (state.Profile.PreferHullDown && terrain.HasHullDownPoint
            && Vector2.Distance(state.PositionXZ, terrain.HullDownXZ) >= TerrainMath.MinRelocationDistanceM)
        {
            seekIntent = TacticalIntentKind.SeekHullDown;
            seekWp = terrain.HullDownXZ;
        }
        else if (terrain.HasFlankPoint && Vector2.Distance(state.PositionXZ, terrain.FlankXZ) >= TerrainMath.MinRelocationDistanceM)
        {
            seekIntent = TacticalIntentKind.FlankArc;
            seekWp = terrain.FlankXZ;
        }
        else
        {
            seekIntent = TacticalIntentKind.SeekLineOfSight;
            seekWp = SelectRelocationWaypoint(state, default, false, in target, in terrain);
        }

        var seekDecision = new TacticalDecision(
            Intent: seekIntent,
            SelectedTargetKey: target.TargetKey,
            WaypointXZ: seekWp,
            DesiredFacingXZ: dirToTarget,
            HasMoveWaypoint: state.Mobile,
            StopToFire: false,
            FireOnTheMove: state.Profile.FireOnTheMoveAllowed && target.HasGunLos,
            HoldFire: holdFire,
            ForceReverseMove: false,
            TriggerSmokeSalvo: baseSmokeTrigger,
            PreferredNextAmmo: preferredAmmo,
            DiagnosticReason: holdFire ? "Gun LOS blocked; seeking firing position (HoldFire)" : "Depression unreachable; repositioning");

        return state.Mobile ? CommitManoeuvre(state, seekDecision, now, holdSeconds: 3.8f) : seekDecision;
    }

    private static TacticalDecision DecideHeavyBrawler(
        UnitTacticalState state,
        in TargetCandidate target,
        in TerrainSolutions terrain,
        Vector2 dirToTarget,
        TacticalAmmoKind preferredAmmo,
        bool shouldManoeuvre,
        bool baseSmokeTrigger,
        float now)
    {
        bool reloadingAngleWindow = IsActivelyReloadingAfterShot(state)
            && state.ReloadFraction < 0.82f
            && state.Profile.CanAngleDuringReload;

        float angleDeg = state.Profile.PreferredHullAngleDeg > 1f
            ? state.Profile.PreferredHullAngleDeg
            : 20f;
        float signedAngle = (state.FlankSign >= 0 ? 1f : -1f) * angleDeg;
        Vector2 angledFacing = RotateXZ(dirToTarget, signedAngle);

        if (shouldManoeuvre && state.Mobile)
        {
            Vector2 flankWp = SelectRelocationWaypoint(state, ComputeFlankWaypoint(state, target.PositionXZ, in terrain), true, in target, in terrain);
            bool fotm = state.Profile.FireOnTheMoveAllowed || state.Specs.IsAutocannonOrRapidFire;
            return CommitManoeuvre(
                state,
                new TacticalDecision(
                    Intent: TacticalIntentKind.FlankArc,
                    SelectedTargetKey: target.TargetKey,
                    WaypointXZ: flankWp,
                    DesiredFacingXZ: reloadingAngleWindow ? angledFacing : dirToTarget,
                    HasMoveWaypoint: true,
                    StopToFire: false,
                    FireOnTheMove: fotm,
                    HoldFire: false,
                    ForceReverseMove: false,
                    TriggerSmokeSalvo: baseSmokeTrigger,
                    PreferredNextAmmo: preferredAmmo,
                    DiagnosticReason: "Ineffective frontal shots; angling and pushing flank bound while suppressing"),
                now,
                holdSeconds: 3.8f);
        }

        if (reloadingAngleWindow)
        {
            return new TacticalDecision(
                Intent: TacticalIntentKind.AngleHullDuringReload,
                SelectedTargetKey: target.TargetKey,
                WaypointXZ: state.PositionXZ,
                DesiredFacingXZ: angledFacing,
                HasMoveWaypoint: false,
                StopToFire: false,
                FireOnTheMove: state.Profile.FireOnTheMoveAllowed,
                HoldFire: false,
                ForceReverseMove: false,
                TriggerSmokeSalvo: baseSmokeTrigger,
                PreferredNextAmmo: preferredAmmo,
                DiagnosticReason: "Diamond-angling hull during reload");
        }

        if (target.DistanceM > state.Profile.OptimalMaxRangeM && state.Mobile)
        {
            bool fotm = state.Profile.FireOnTheMoveAllowed;
            return new TacticalDecision(
                Intent: TacticalIntentKind.AdvanceToContact,
                SelectedTargetKey: target.TargetKey,
                WaypointXZ: target.PositionXZ,
                DesiredFacingXZ: dirToTarget,
                HasMoveWaypoint: true,
                StopToFire: !fotm && state.GunLoaded,
                FireOnTheMove: fotm,
                HoldFire: false,
                ForceReverseMove: false,
                TriggerSmokeSalvo: baseSmokeTrigger,
                PreferredNextAmmo: preferredAmmo,
                DiagnosticReason: "Heavy brawler closing to optimal range");
        }

        return new TacticalDecision(
            Intent: TacticalIntentKind.HoldAndEngage,
            SelectedTargetKey: target.TargetKey,
            WaypointXZ: state.PositionXZ,
            DesiredFacingXZ: dirToTarget,
            HasMoveWaypoint: false,
            StopToFire: !state.Profile.FireOnTheMoveAllowed,
            FireOnTheMove: state.Profile.FireOnTheMoveAllowed,
            HoldFire: false,
            ForceReverseMove: false,
            TriggerSmokeSalvo: baseSmokeTrigger,
            PreferredNextAmmo: preferredAmmo,
            DiagnosticReason: "Heavy brawler squaring hull to engage");
    }

    private static TacticalDecision DecideHullDownMbt(
        UnitTacticalState state,
        in TargetCandidate target,
        in TerrainSolutions terrain,
        Vector2 dirToTarget,
        TacticalAmmoKind preferredAmmo,
        bool shouldManoeuvre,
        bool baseSmokeTrigger,
        float now)
    {
        bool canShootAndScoot = state.Profile.UseShootAndScoot
            && state.Specs.BaseReloadSeconds >= 5.5f
            && terrain.HasDefiladePoint
            && state.Mobile;

        bool validHullDownReloc = terrain.HasHullDownPoint
            && Vector2.Distance(state.PositionXZ, terrain.HullDownXZ) >= TerrainMath.MinRelocationDistanceM;

        bool engagedInPeekCycle = terrain.IsCurrentlyHullDown
            || target.IsTargetingMe
            || state.ActiveIntent == TacticalIntentKind.CreepOutToPeek
            || state.ActiveIntent == TacticalIntentKind.ReverseIntoDefilade;

        if (canShootAndScoot && engagedInPeekCycle)
        {
            if (IsActivelyReloadingAfterShot(state) && state.ReloadFraction < 0.80f)
            {
                return new TacticalDecision(
                    Intent: TacticalIntentKind.ReverseIntoDefilade,
                    SelectedTargetKey: target.TargetKey,
                    WaypointXZ: terrain.DefiladeXZ,
                    DesiredFacingXZ: dirToTarget,
                    HasMoveWaypoint: true,
                    StopToFire: false,
                    FireOnTheMove: false,
                    HoldFire: false,
                    ForceReverseMove: true,
                    TriggerSmokeSalvo: baseSmokeTrigger,
                    PreferredNextAmmo: preferredAmmo,
                    DiagnosticReason: "Turret-peek shoot-and-scoot: reversing into defilade during reload");
            }

            if (state.ReloadFraction >= 0.85f && !terrain.IsCurrentlyHullDown && validHullDownReloc)
            {
                return new TacticalDecision(
                    Intent: TacticalIntentKind.CreepOutToPeek,
                    SelectedTargetKey: target.TargetKey,
                    WaypointXZ: terrain.HullDownXZ,
                    DesiredFacingXZ: dirToTarget,
                    HasMoveWaypoint: true,
                    StopToFire: false,
                    FireOnTheMove: state.Profile.FireOnTheMoveAllowed,
                    HoldFire: false,
                    ForceReverseMove: false,
                    TriggerSmokeSalvo: baseSmokeTrigger,
                    PreferredNextAmmo: preferredAmmo,
                    DiagnosticReason: "Reload nearly ready: creeping out to hull-down crest");
            }
        }

        if (!terrain.IsCurrentlyHullDown && validHullDownReloc && state.Mobile && !shouldManoeuvre)
        {
            return CommitManoeuvre(
                state,
                new TacticalDecision(
                    Intent: TacticalIntentKind.SeekHullDown,
                    SelectedTargetKey: target.TargetKey,
                    WaypointXZ: terrain.HullDownXZ,
                    DesiredFacingXZ: dirToTarget,
                    HasMoveWaypoint: true,
                    StopToFire: false,
                    FireOnTheMove: state.Profile.FireOnTheMoveAllowed,
                    HoldFire: false,
                    ForceReverseMove: false,
                    TriggerSmokeSalvo: baseSmokeTrigger,
                    PreferredNextAmmo: preferredAmmo,
                    DiagnosticReason: "Moving to hull-down firing position"),
                now,
                holdSeconds: 3.5f);
        }

        if (shouldManoeuvre && state.Mobile)
        {
            Vector2 wp = SelectRelocationWaypoint(state, ComputeFlankWaypoint(state, target.PositionXZ, in terrain), true, in target, in terrain);
            return CommitManoeuvre(
                state,
                new TacticalDecision(
                    Intent: TacticalIntentKind.FlankArc,
                    SelectedTargetKey: target.TargetKey,
                    WaypointXZ: wp,
                    DesiredFacingXZ: dirToTarget,
                    HasMoveWaypoint: true,
                    StopToFire: false,
                    FireOnTheMove: state.Profile.FireOnTheMoveAllowed,
                    HoldFire: false,
                    ForceReverseMove: false,
                    TriggerSmokeSalvo: baseSmokeTrigger,
                    PreferredNextAmmo: preferredAmmo,
                    DiagnosticReason: "Non-penetrations on enemy front; shifting flank angle while firing"),
                now,
                holdSeconds: 3.8f);
        }

        if (target.DistanceM > state.Profile.OptimalMaxRangeM && state.Mobile && !terrain.IsCurrentlyHullDown)
        {
            return new TacticalDecision(
                Intent: TacticalIntentKind.AdvanceToContact,
                SelectedTargetKey: target.TargetKey,
                WaypointXZ: target.PositionXZ,
                DesiredFacingXZ: dirToTarget,
                HasMoveWaypoint: true,
                StopToFire: !state.Profile.FireOnTheMoveAllowed && state.GunLoaded,
                FireOnTheMove: state.Profile.FireOnTheMoveAllowed,
                HoldFire: false,
                ForceReverseMove: false,
                TriggerSmokeSalvo: baseSmokeTrigger,
                PreferredNextAmmo: preferredAmmo,
                DiagnosticReason: "Closing to optimal MBT engagement range");
        }

        return new TacticalDecision(
            Intent: TacticalIntentKind.HoldAndEngage,
            SelectedTargetKey: target.TargetKey,
            WaypointXZ: state.PositionXZ,
            DesiredFacingXZ: dirToTarget,
            HasMoveWaypoint: false,
            StopToFire: !state.Profile.FireOnTheMoveAllowed,
            FireOnTheMove: state.Profile.FireOnTheMoveAllowed,
            HoldFire: false,
            ForceReverseMove: false,
            TriggerSmokeSalvo: baseSmokeTrigger,
            PreferredNextAmmo: preferredAmmo,
            DiagnosticReason: terrain.IsCurrentlyHullDown ? "Engaging from hull-down" : "Holding forward and engaging");
    }

    private static TacticalDecision DecideLightFlanker(
        UnitTacticalState state,
        in TargetCandidate target,
        in TerrainSolutions terrain,
        Vector2 dirToTarget,
        TacticalAmmoKind preferredAmmo,
        bool shouldManoeuvre,
        bool baseSmokeTrigger,
        float now)
    {
        bool frontAspect = TargetAndFirePolicy.IsFrontAspect(state.PositionXZ, in target, 50f);
        bool stationaryTooLong = state.StationarySince > -900f
            && (now - state.StationarySince) > 4.0f;
        bool fotm = state.Profile.FireOnTheMoveAllowed || state.Specs.IsAutocannonOrRapidFire;
        bool mustDisplace = frontAspect || shouldManoeuvre || stationaryTooLong || IsActivelyReloadingAfterShot(state);

        if (state.Mobile && (mustDisplace || target.DistanceM > state.Profile.OptimalMaxRangeM))
        {
            Vector2 flankWp = SelectRelocationWaypoint(state, ComputeFlankWaypoint(state, target.PositionXZ, in terrain), true, in target, in terrain);
            var flankDec = new TacticalDecision(
                Intent: TacticalIntentKind.FlankArc,
                SelectedTargetKey: target.TargetKey,
                WaypointXZ: flankWp,
                DesiredFacingXZ: SafeNormalize(flankWp - state.PositionXZ, dirToTarget),
                HasMoveWaypoint: true,
                StopToFire: !fotm && state.GunLoaded && !mustDisplace,
                FireOnTheMove: fotm,
                HoldFire: false,
                ForceReverseMove: false,
                TriggerSmokeSalvo: baseSmokeTrigger,
                PreferredNextAmmo: preferredAmmo,
                DiagnosticReason: frontAspect
                    ? "Light flanker circling off enemy front arc"
                    : "Light flanker displacing on flank arc");

            return mustDisplace ? CommitManoeuvre(state, flankDec, now, holdSeconds: 3.8f) : flankDec;
        }

        return new TacticalDecision(
            Intent: TacticalIntentKind.HoldAndEngage,
            SelectedTargetKey: target.TargetKey,
            WaypointXZ: state.PositionXZ,
            DesiredFacingXZ: dirToTarget,
            HasMoveWaypoint: false,
            StopToFire: !fotm,
            FireOnTheMove: fotm,
            HoldFire: false,
            ForceReverseMove: false,
            TriggerSmokeSalvo: baseSmokeTrigger,
            PreferredNextAmmo: preferredAmmo,
            DiagnosticReason: "Light flanker snapshot from enemy flank");
    }

    private static TacticalDecision DecideIfvSupport(
        UnitTacticalState state,
        in TargetCandidate target,
        in TerrainSolutions terrain,
        Vector2 dirToTarget,
        TacticalAmmoKind preferredAmmo,
        bool shouldManoeuvre,
        bool baseSmokeTrigger,
        float now)
    {
        // High-caliber enemy aiming at us -> reverse into defilade and pop smoke.
        if (target.IsTargetingMe && target.MainGunCaliberMm >= 75f && terrain.HasDefiladePoint && state.Mobile)
        {
            bool smoke = baseSmokeTrigger || CanRetreatSmoke(state, in target, now);
            return new TacticalDecision(
                Intent: TacticalIntentKind.ReverseIntoDefilade,
                SelectedTargetKey: target.TargetKey,
                WaypointXZ: terrain.DefiladeXZ,
                DesiredFacingXZ: dirToTarget,
                HasMoveWaypoint: true,
                StopToFire: false,
                FireOnTheMove: true,
                HoldFire: false,
                ForceReverseMove: state.Specs.CanReverseTactically,
                TriggerSmokeSalvo: smoke,
                PreferredNextAmmo: preferredAmmo,
                DiagnosticReason: "IFV targeted by heavy gun: reversing into defilade with suppressing fire");
        }

        // Dedicated ATGM carrier (loaded at >= 130m) or IFV long-range ATGM (>= 420m) launch posture.
        bool dedicatedAtgmReady = state.Specs.HasAtgmLauncher
            && !state.Specs.IsAutocannonOrRapidFire
            && state.GunLoaded
            && target.DistanceM >= 130f;
        if (dedicatedAtgmReady || (state.Specs.HasAtgmLauncher && target.DistanceM >= 420f))
        {
            TacticalAmmoKind atgmOrPref = (dedicatedAtgmReady || target.FrontEffectiveMm >= 80f)
                ? TacticalAmmoKind.Atgm
                : preferredAmmo;
            return new TacticalDecision(
                Intent: TacticalIntentKind.HoldAndEngage,
                SelectedTargetKey: target.TargetKey,
                WaypointXZ: state.PositionXZ,
                DesiredFacingXZ: dirToTarget,
                HasMoveWaypoint: false,
                StopToFire: true,
                FireOnTheMove: false,
                HoldFire: false,
                ForceReverseMove: false,
                TriggerSmokeSalvo: baseSmokeTrigger,
                PreferredNextAmmo: atgmOrPref,
                DiagnosticReason: dedicatedAtgmReady
                    ? "ATGM carrier halting to launch guided missile"
                    : "IFV halting to launch long-range ATGM");
        }

        // Support / flank bursts with autocannon (HoldFire = false to rake tracks/barrels/optics).
        bool fotm = state.Profile.FireOnTheMoveAllowed || state.Specs.IsAutocannonOrRapidFire;
        if (state.Mobile && (shouldManoeuvre || target.DistanceM > state.Profile.OptimalMaxRangeM || target.DistanceM < state.Profile.OptimalMinRangeM))
        {
            Vector2 wp = target.DistanceM < state.Profile.OptimalMinRangeM
                ? ComputeRetreatWaypoint(state, target.PositionXZ, in terrain)
                : ComputeFlankWaypoint(state, target.PositionXZ, in terrain);
            return new TacticalDecision(
                Intent: TacticalIntentKind.FlankArc,
                SelectedTargetKey: target.TargetKey,
                WaypointXZ: wp,
                DesiredFacingXZ: dirToTarget,
                HasMoveWaypoint: true,
                StopToFire: !fotm && state.GunLoaded,
                FireOnTheMove: fotm,
                HoldFire: false,
                ForceReverseMove: false,
                TriggerSmokeSalvo: baseSmokeTrigger,
                PreferredNextAmmo: preferredAmmo,
                DiagnosticReason: "IFV manoeuvring while delivering suppressing autocannon fire");
        }

        return new TacticalDecision(
            Intent: TacticalIntentKind.HoldAndEngage,
            SelectedTargetKey: target.TargetKey,
            WaypointXZ: state.PositionXZ,
            DesiredFacingXZ: dirToTarget,
            HasMoveWaypoint: false,
            StopToFire: !fotm,
            FireOnTheMove: fotm,
            HoldFire: false,
            ForceReverseMove: false,
            TriggerSmokeSalvo: baseSmokeTrigger,
            PreferredNextAmmo: preferredAmmo,
            DiagnosticReason: "IFV firing support bursts");
    }

    private static TacticalDecision DecideCasemateSniper(
        UnitTacticalState state,
        in TargetCandidate target,
        in TerrainSolutions terrain,
        Vector2 dirToTarget,
        TacticalAmmoKind preferredAmmo,
        bool shouldManoeuvre,
        bool baseSmokeTrigger,
        float now)
    {
        if (target.DistanceM < state.Profile.TooCloseRetreatRangeM && state.Mobile)
        {
            bool smoke = baseSmokeTrigger || CanRetreatSmoke(state, in target, now);
            Vector2 retreatWp = ComputeRetreatWaypoint(state, target.PositionXZ, in terrain);
            return new TacticalDecision(
                Intent: TacticalIntentKind.RetreatToOverwatch,
                SelectedTargetKey: target.TargetKey,
                WaypointXZ: retreatWp,
                DesiredFacingXZ: dirToTarget,
                HasMoveWaypoint: true,
                StopToFire: false,
                FireOnTheMove: false,
                HoldFire: false,
                ForceReverseMove: state.Specs.CanReverseTactically,
                TriggerSmokeSalvo: smoke,
                PreferredNextAmmo: preferredAmmo,
                DiagnosticReason: "Enemy too close; casemate retreating to overwatch");
        }

        if (shouldManoeuvre && state.Mobile)
        {
            Vector2 flankWp = SelectRelocationWaypoint(state, ComputeFlankWaypoint(state, target.PositionXZ, in terrain), true, in target, in terrain);
            return CommitManoeuvre(
                state,
                new TacticalDecision(
                    Intent: TacticalIntentKind.FlankArc,
                    SelectedTargetKey: target.TargetKey,
                    WaypointXZ: flankWp,
                    DesiredFacingXZ: dirToTarget,
                    HasMoveWaypoint: true,
                    StopToFire: false,
                    FireOnTheMove: false,
                    HoldFire: false,
                    ForceReverseMove: false,
                    TriggerSmokeSalvo: baseSmokeTrigger,
                    PreferredNextAmmo: preferredAmmo,
                    DiagnosticReason: "Casemate relocating after ineffective frontal hits"),
                now,
                holdSeconds: 4.0f);
        }

        return new TacticalDecision(
            Intent: TacticalIntentKind.HoldAndEngage,
            SelectedTargetKey: target.TargetKey,
            WaypointXZ: state.PositionXZ,
            DesiredFacingXZ: dirToTarget,
            HasMoveWaypoint: false,
            StopToFire: true,
            FireOnTheMove: false,
            HoldFire: false,
            ForceReverseMove: false,
            TriggerSmokeSalvo: baseSmokeTrigger,
            PreferredNextAmmo: preferredAmmo,
            DiagnosticReason: "Casemate holding overwatch and engaging");
    }

    private static TacticalDecision DecidePeekABoom(
        UnitTacticalState state,
        in TargetCandidate target,
        in TerrainSolutions terrain,
        Vector2 dirToTarget,
        TacticalAmmoKind preferredAmmo,
        bool shouldManoeuvre,
        bool baseSmokeTrigger,
        float now)
    {
        if (IsActivelyReloadingAfterShot(state) && state.ReloadFraction < 0.85f)
        {
            if (terrain.HasDefiladePoint && state.Mobile)
            {
                return new TacticalDecision(
                    Intent: TacticalIntentKind.ReverseIntoDefilade,
                    SelectedTargetKey: target.TargetKey,
                    WaypointXZ: terrain.DefiladeXZ,
                    DesiredFacingXZ: dirToTarget,
                    HasMoveWaypoint: true,
                    StopToFire: false,
                    FireOnTheMove: false,
                    HoldFire: false,
                    ForceReverseMove: state.Specs.CanReverseTactically,
                    TriggerSmokeSalvo: baseSmokeTrigger || CanRetreatSmoke(state, in target, now),
                    PreferredNextAmmo: preferredAmmo,
                    DiagnosticReason: "Peek-a-boom pulling back into defilade during long reload");
            }

            if (shouldManoeuvre && state.Mobile)
            {
                Vector2 flankWp = ComputeFlankWaypoint(state, target.PositionXZ, in terrain);
                return new TacticalDecision(
                    Intent: TacticalIntentKind.FlankArc,
                    SelectedTargetKey: target.TargetKey,
                    WaypointXZ: flankWp,
                    DesiredFacingXZ: dirToTarget,
                    HasMoveWaypoint: true,
                    StopToFire: false,
                    FireOnTheMove: false,
                    HoldFire: false,
                    ForceReverseMove: false,
                    TriggerSmokeSalvo: baseSmokeTrigger,
                    PreferredNextAmmo: preferredAmmo,
                    DiagnosticReason: "Peek-a-boom repositioning during reload");
            }
        }

        if (shouldManoeuvre && state.Mobile && state.ConsecutiveNonPenShots >= 2)
        {
            Vector2 flankWp = SelectRelocationWaypoint(state, ComputeFlankWaypoint(state, target.PositionXZ, in terrain), true, in target, in terrain);
            return CommitManoeuvre(
                state,
                new TacticalDecision(
                    Intent: TacticalIntentKind.FlankArc,
                    SelectedTargetKey: target.TargetKey,
                    WaypointXZ: flankWp,
                    DesiredFacingXZ: dirToTarget,
                    HasMoveWaypoint: true,
                    StopToFire: false,
                    FireOnTheMove: false,
                    HoldFire: false,
                    ForceReverseMove: false,
                    TriggerSmokeSalvo: baseSmokeTrigger,
                    PreferredNextAmmo: preferredAmmo,
                    DiagnosticReason: "Peek-a-boom shifting angle after non-penetrating shots"),
                now,
                holdSeconds: 3.8f);
        }

        // Only creep out to a separate hull-down crest when not already hull-down and a real >= 14m crest point exists.
        if (!state.GunLoaded && state.ReloadFraction >= 0.85f && state.Mobile
            && !terrain.IsCurrentlyHullDown && terrain.HasHullDownPoint
            && Vector2.Distance(state.PositionXZ, terrain.HullDownXZ) >= TerrainMath.MinRelocationDistanceM)
        {
            return new TacticalDecision(
                Intent: TacticalIntentKind.CreepOutToPeek,
                SelectedTargetKey: target.TargetKey,
                WaypointXZ: terrain.HullDownXZ,
                DesiredFacingXZ: dirToTarget,
                HasMoveWaypoint: true,
                StopToFire: false,
                FireOnTheMove: false,
                HoldFire: false,
                ForceReverseMove: false,
                TriggerSmokeSalvo: baseSmokeTrigger,
                PreferredNextAmmo: preferredAmmo,
                DiagnosticReason: "Peek-a-boom creeping out to hull-down crest for next shot");
        }

        return new TacticalDecision(
            Intent: TacticalIntentKind.HoldAndEngage,
            SelectedTargetKey: target.TargetKey,
            WaypointXZ: state.PositionXZ,
            DesiredFacingXZ: dirToTarget,
            HasMoveWaypoint: false,
            StopToFire: true,
            FireOnTheMove: false,
            HoldFire: false,
            ForceReverseMove: false,
            TriggerSmokeSalvo: baseSmokeTrigger,
            PreferredNextAmmo: preferredAmmo,
            DiagnosticReason: "Peek-a-boom halting to fire heavy round");
    }

    private static bool TryContinueCommittedManoeuvre(
        UnitTacticalState state,
        in TargetCandidate target,
        Vector2 dirToTarget,
        TacticalAmmoKind preferredAmmo,
        bool baseSmokeTrigger,
        float now,
        out TacticalDecision decision)
    {
        decision = default;
        if (!state.Mobile || now >= state.IntentHoldUntil)
            return false;

        var kind = state.CommittedIntent;
        if (kind is not (TacticalIntentKind.FlankArc
            or TacticalIntentKind.SeekLineOfSight
            or TacticalIntentKind.SeekHullDown
            or TacticalIntentKind.CreepOutToPeek))
        {
            return false;
        }

        float moved = Vector2.Distance(state.PositionXZ, state.ManoeuvreAnchorXZ);
        float remaining = Vector2.Distance(state.PositionXZ, state.ActiveWaypointXZ);
        if (moved >= 15f || remaining <= 10f)
            return false;

        // If creeping out or seeking LOS already achieved a valid firing solution, let weapon fire immediately!
        if (kind == TacticalIntentKind.CreepOutToPeek
            && state.GunLoaded && target.HasGunLos && target.GunDepressionReachable)
        {
            return false;
        }

        if (kind == TacticalIntentKind.SeekLineOfSight
            && target.HasGunLos && target.GunDepressionReachable && moved >= 6f)
        {
            return false;
        }

        bool canShootCleanly = target.HasGunLos && target.GunDepressionReachable;
        bool holdFire = !canShootCleanly;
        bool fotm = (state.Profile.FireOnTheMoveAllowed || state.Specs.IsAutocannonOrRapidFire) && canShootCleanly;
        Vector2 facing = kind == TacticalIntentKind.FlankArc
            ? SafeNormalize(state.ActiveWaypointXZ - state.PositionXZ, dirToTarget)
            : dirToTarget;

        decision = new TacticalDecision(
            Intent: kind,
            SelectedTargetKey: target.TargetKey,
            WaypointXZ: state.ActiveWaypointXZ,
            DesiredFacingXZ: facing,
            HasMoveWaypoint: true,
            StopToFire: false,
            FireOnTheMove: fotm,
            HoldFire: holdFire,
            ForceReverseMove: false,
            TriggerSmokeSalvo: baseSmokeTrigger,
            PreferredNextAmmo: preferredAmmo,
            DiagnosticReason: "Continuing committed tactical manoeuvre leg");
        return true;
    }

    private static TacticalDecision CommitManoeuvre(
        UnitTacticalState state,
        TacticalDecision decision,
        float now,
        float holdSeconds)
    {
        state.CommittedIntent = decision.Intent;
        state.ManoeuvreAnchorXZ = state.PositionXZ;
        state.ActiveWaypointXZ = decision.WaypointXZ;
        state.IntentHoldUntil = now + holdSeconds;
        return decision;
    }

    private static Vector2 SelectRelocationWaypoint(
        UnitTacticalState state,
        Vector2 preferredXZ,
        bool hasPreferred,
        in TargetCandidate target,
        in TerrainSolutions terrain)
    {
        if (hasPreferred && Vector2.Distance(state.PositionXZ, preferredXZ) >= TerrainMath.MinRelocationDistanceM)
            return preferredXZ;

        if (terrain.HasLosSeekPoint && Vector2.Distance(state.PositionXZ, terrain.LosSeekXZ) >= TerrainMath.MinRelocationDistanceM)
            return terrain.LosSeekXZ;

        if (terrain.HasHullDownPoint && Vector2.Distance(state.PositionXZ, terrain.HullDownXZ) >= TerrainMath.MinRelocationDistanceM)
            return terrain.HullDownXZ;

        if (terrain.HasFlankPoint && Vector2.Distance(state.PositionXZ, terrain.FlankXZ) >= TerrainMath.MinRelocationDistanceM)
            return terrain.FlankXZ;

        return ComputeFlankWaypoint(state, target.PositionXZ, in terrain);
    }

    /// <summary>
    /// Distinguishes an actual reload cycle (after firing at least one shot, or with reload progress &gt; 2%)
    /// from an initial spawn NeverLoaded breech (TotalShotsFired == 0 and ReloadFraction == 0), preventing
    /// tanks from reversing into defilade at t=0 before loading their first shell.
    /// </summary>
    private static bool IsActivelyReloadingAfterShot(UnitTacticalState state)
        => !state.GunLoaded && (state.TotalShotsFired > 0 || state.ReloadFraction > 0.02f);

    private static bool ShouldTriggerBaseSmoke(UnitTacticalState state, float now)
    {
        if (!state.Specs.HasSmokeLaunchers)
            return false;

        if ((now - state.LastSmokeFiredAt) < 45f)
            return false;

        if (state.RecentPenetrationsTaken > 0 || state.ImmobilizedByHit)
            return true;

        if (state.Specs.FrontHullEffectiveMm < 80f && state.RecentHitsTaken > 0)
            return true;

        return false;
    }

    private static bool CanRetreatSmoke(UnitTacticalState state, in TargetCandidate target, float now)
    {
        if (!state.Specs.HasSmokeLaunchers || (now - state.LastSmokeFiredAt) < 45f)
            return false;

        float threatRange = Math.Max(220f, state.Profile.TooCloseRetreatRangeM + 60f);
        return target.MainGunCaliberMm >= 75f && target.DistanceM <= threatRange;
    }

    private static TargetCandidate? FindTargetByKey(IReadOnlyList<TargetCandidate> targets, long key)
    {
        if (key == 0)
            return null;

        for (int i = 0; i < targets.Count; i++)
        {
            if (targets[i].TargetKey == key)
                return targets[i];
        }

        return null;
    }

    private static Vector2 ComputeFlankWaypoint(UnitTacticalState state, Vector2 targetPosXZ, in TerrainSolutions terrain)
    {
        if (terrain.HasFlankPoint)
            return terrain.FlankXZ;

        Vector2 toTarget = SafeNormalize(targetPosXZ - state.PositionXZ, state.ForwardXZ);
        Vector2 perp = new Vector2(-toTarget.Y, toTarget.X) * (state.FlankSign >= 0 ? 1f : -1f);
        float lat = Math.Clamp(state.Profile.FlankLateralOffsetM, 45f, 160f);
        float dist = Vector2.Distance(state.PositionXZ, targetPosXZ);
        float forwardPush = dist > state.Profile.OptimalMaxRangeM ? 70f : 25f;
        return state.PositionXZ + perp * lat + toTarget * forwardPush;
    }

    private static Vector2 ComputeRetreatWaypoint(UnitTacticalState state, Vector2 threatPosXZ, in TerrainSolutions terrain)
    {
        if (terrain.HasDefiladePoint)
            return terrain.DefiladeXZ;

        Vector2 away = SafeNormalize(state.PositionXZ - threatPosXZ, -state.ForwardXZ);
        return state.PositionXZ + away * 95f;
    }

    private static Vector2 SafeNormalize(Vector2 v, Vector2 fallback)
    {
        float lenSq = v.LengthSquared();
        if (lenSq > 1e-6f)
            return v / MathF.Sqrt(lenSq);

        float fbSq = fallback.LengthSquared();
        if (fbSq > 1e-6f)
            return fallback / MathF.Sqrt(fbSq);

        return new Vector2(0f, 1f);
    }

    private static Vector2 RotateXZ(Vector2 v, float degrees)
    {
        Vector2 n = SafeNormalize(v, new Vector2(0f, 1f));
        float rad = degrees * DegToRad;
        float cos = MathF.Cos(rad);
        float sin = MathF.Sin(rad);
        return new Vector2(n.X * cos - n.Y * sin, n.X * sin + n.Y * cos);
    }
}
