using Il2CppInterop.Runtime.Attributes;
using Sprocket;
using Sprocket.ArtificialIntelligence;
using Sprocket.GameControl;
using Sprocket.Orders;
using Sprocket.VehicleControl;
using Sprocket.VehicleDesigner;
using Sprocket.Vehicles;
using Sprocket.Vehicles.Cannons;
using Sprocket.Vehicles.Control;
using Sprocket.Vehicles.CrewSystems;
using Sprocket.Vehicles.Spawning;
using UnityEngine;
using Numerics = System.Numerics;
using UObject = UnityEngine.Object;

namespace SprocketTacticalAI;

internal static class TacticalAiController
{
    private const float MinimumOrderInterval = 1.6f;
    private const float WaypointRefreshSq = 196f; // 14 m shift
    private const float UnstuckCheckSeconds = 8.5f;
    private const float SummaryLogInterval = 15f;

    private sealed class ManagedUnit
    {
        internal VehicleBehaviour Tank = null!;
        internal CommanderAI Commander = null!;
        internal Cannon? MainCannon;
        internal UnitTacticalState State = null!;
        internal BossTacticalGuidance BossGuidance;
        internal readonly List<int> FireHeads = new();
        internal float BaselineRecPen;
        internal float BaselineRecBlock;
        internal Vector3 LastMoveGoal;
        internal float LastOrderAt = -999f;
        internal long LastAttackTargetKey;
        internal byte LastAttackTeamByte = 255;
        internal bool LastStopToFire;
        internal bool LastFireOnMove;
        internal bool LastReverseMove;
        internal MoveToPositionTask? ActiveMoveTask;
        internal MoveToPositionTask? RecoveryTask;
        internal HaltTask? HoldTask;
        internal FaceTargetTask? AngleOrFaceTask;
        internal GameObject? AngleAnchorObj;
        internal readonly List<(GunLayerAI Layer, AimAtDirectionTask Task)> PreAims = new();
        internal bool PreAimFailed;
        internal Vector3 ProgressAnchor;
        internal float ProgressAt;
        internal float RecoverUntil;
        internal int StuckCount;
        internal bool YieldedToManual;
        internal float GunHeightAboveGround = 1.65f;
        internal bool ContactReportedToLedger;
        internal long TrackedShotTargetKey;
        internal float TargetBaselineBlocks;
        internal float TargetBaselinePens;
        internal int UnconfirmedNonPenShots;
        internal bool NativeGunHasTarget;
        internal bool NativeGunUnreachable;
        internal float GunUnreachableSince = -999f;
        internal Numerics.Vector2 UnreachableAnchorXZ;
        internal float LastAimReachableAt = -999f;
        internal float LastStepAt = -999f;
        internal Numerics.Vector2 StallAnchorXZ;
        internal float OriginalFieldOfVision = -1f;
        internal bool SteeredViewController;
        internal float HaltToShootStartedAt = -999f;
        internal float ForceStrideUntil = -999f;
        internal float LoadedClearLosSince = -999f;
        internal float SnapshotHaltUntil = -999f;
        internal float NextSnapshotAllowedAt = -999f;
        internal bool AmmoPlayableSettled;
        internal float LastAmmoSanitizeAt = -999f;
        internal float SpawnedAt;
        internal readonly Dictionary<IntPtr, GunnerAITask> SuspendedGunnerTasks = new();
        internal float BarrelBlockedSince = -999f;
    }

    private static readonly Dictionary<IntPtr, ManagedUnit> unitsByTank = new();
    private static readonly Dictionary<IntPtr, ManagedUnit> unitsByCommander = new();
    private static readonly Dictionary<IntPtr, ManagedUnit> unitsByDriver = new();
    private static readonly Dictionary<IntPtr, Cannon?> cannonsByTank = new();
    private static readonly HashSet<IntPtr> manualCommanders = new();
    private static readonly Dictionary<IntPtr, GameObject> elevatedObserverProbes = new();

    private static readonly List<VehicleBehaviour> scratchVehicles = new();
    private static readonly List<TargetCandidate> scratchCandidates = new();
    private static readonly TerrainTacticsProbe terrainProbe = new();
    private static readonly RaycastBudget frameBudget = new(48);

    private static IntPtr activeModePtr = IntPtr.Zero;
    private static IntPtr issuingOrderPtr = IntPtr.Zero;
    private static IntPtr issuingCommanderPtr = IntPtr.Zero;
    private static float nextScanAt;
    private static float nextSummaryAt;
    private static bool faulted;

    internal static void ResetFrameBudget()
    {
        var maxRays = Math.Clamp(TacticalAiConfig.MaxTerrainRaysPerFrame?.Value ?? 48, 12, 128);
        frameBudget.Reset(maxRays);
    }

    internal static void Tick()
    {
        if (faulted || !(TacticalAiConfig.Enabled?.Value ?? true))
        {
            if (unitsByTank.Count > 0) ReleaseAllUnits();
            return;
        }

        if (Time.timeScale <= 0f) return;

        var now = Time.time;
        var interval = Math.Clamp(TacticalAiConfig.ScanIntervalSeconds?.Value ?? 0.25f, 0.10f, 1.00f);
        if (now < nextScanAt) return;
        nextScanAt = now + interval;

        try
        {
            if (!TryResolveActiveCombat(out var modePtr, out var isExpedition, out var friendlyTeam, out var playerTank))
            {
                if (activeModePtr != IntPtr.Zero || unitsByTank.Count > 0)
                    ResetSession();
                return;
            }

            if (modePtr != activeModePtr)
            {
                ResetSession();
                activeModePtr = modePtr;
                Plugin.Info($"[TacticalAI] Active in {(isExpedition ? "Expedition" : "Custom/Scenario")} battle.");
            }

            if (isExpedition)
            {
                if (!(TacticalAiConfig.EnableInExpedition?.Value ?? true))
                {
                    if (unitsByTank.Count > 0) ReleaseAllUnits();
                    return;
                }
                ExpeditionBridge.TryPauseGenericEnemyHunt("SprocketTacticalAI active");
                ExpeditionBridge.ObservePlayerForElevatedVision(playerTank);
            }
            else if (!(TacticalAiConfig.EnableInCustomBattles?.Value ?? true))
            {
                if (unitsByTank.Count > 0) ReleaseAllUnits();
                return;
            }

            SyncCombatRoster(friendlyTeam, isExpedition, playerTank, now);
            ComputeTeamObjectives(friendlyTeam, playerTank, out var friendlyObjXZ, out var enemyObjXZ);

            foreach (var unit in unitsByTank.Values)
            {
                if (unit.YieldedToManual) continue;
                StepUnit(unit, friendlyTeam, isExpedition, playerTank, unit.State.Friendly ? friendlyObjXZ : enemyObjXZ, now);
            }

            if (TacticalAiConfig.IsDetailedLogging && now >= nextSummaryAt)
            {
                nextSummaryAt = now + SummaryLogInterval;
                LogBattleSummary();
            }
        }
        catch (Exception ex)
        {
            faulted = true;
            ReleaseAllUnits();
            Plugin.Warn("[TacticalAI] Paused for safety after unexpected error; native AI restored: " + ex);
        }
    }

    internal static void Shutdown()
    {
        ResetSession();
        faulted = false;
    }

    internal static bool ControlsCommander(CommanderAI? commander)
    {
        if (faulted || commander == null || !(TacticalAiConfig.Enabled?.Value ?? true)) return false;
        try
        {
            if (commander.WasCollected) return false;
            if (!unitsByCommander.TryGetValue(commander.Pointer, out var unit)) return false;
            if (unit.YieldedToManual || unit.BossGuidance.DeferToExpeditionNative) return false;
            return IsTankUsable(unit.Tank) && unit.Tank.ControlType != ControlType.Player
                && !AiOrdersBridge.IsOwnedByAiOrders(unit.Tank.Pointer);
        }
        catch { return false; }
    }

    internal static bool OnCommanderOrderPrefix(CommanderAI commander, Order? order)
    {
        if (commander == null || !ControlsCommander(commander)) return true;
        if (issuingCommanderPtr == commander.Pointer || (order != null && issuingOrderPtr != IntPtr.Zero && order.Pointer == issuingOrderPtr))
            return true;

        if (unitsByCommander.TryGetValue(commander.Pointer, out var unit) && unit.State.Friendly && manualCommanders.Contains(commander.Pointer))
        {
            YieldUnitToManual(unit, "native player order");
            return true;
        }

        // Suppress conflicting automatic vanilla map orders while Tactical AI owns this unit.
        return false;
    }

    internal static void ObservePlayerCommandIngress(IVehicleBehaviour? sender, Il2CppSystem.Collections.Generic.List<IOrderReceiver>? receivers)
    {
        if (sender == null || receivers == null) return;
        var player = sender.TryCast<VehicleBehaviour>();
        if (player == null || player.ControlType != ControlType.Player) return;
        int count = Math.Min(receivers.Count, 64);
        for (int i = 0; i < count; i++)
        {
            var cmd = receivers[i]?.TryCast<CommanderAI>();
            if (cmd == null) continue;
            manualCommanders.Add(cmd.Pointer);
            if (unitsByCommander.TryGetValue(cmd.Pointer, out var unit) && unit.State.Friendly && !unit.YieldedToManual)
                YieldUnitToManual(unit, "player manual order selection");
        }
    }

    internal static bool TryOverrideDriverReverse(DriverAI driver, DriverUpdateFlags flags, out bool desiredReverseAllowed)
    {
        desiredReverseAllowed = true;
        if (faulted || driver == null || (flags & DriverUpdateFlags.ForceReverse) != 0) return false;
        if (!unitsByDriver.TryGetValue(driver.Pointer, out var unit) || unit.YieldedToManual || !ControlsCommander(unit.Commander))
            return false;

        if (unit.LastReverseMove)
        {
            desiredReverseAllowed = true;
            return true;
        }

        var dist = Vector3.Distance(unit.Tank.Position, unit.LastMoveGoal);
        if (dist > 20f && unit.State.ActiveIntent is TacticalIntentKind.AdvanceToContact or TacticalIntentKind.FlankArc or TacticalIntentKind.SeekHullDown or TacticalIntentKind.SeekLineOfSight)
        {
            desiredReverseAllowed = false;
            return true;
        }

        return false;
    }

    internal static Transform? TrySubstituteElevatedObserver(CommanderAI commander)
    {
        if (faulted || commander == null || !ControlsCommander(commander)) return null;
        if (!ExpeditionBridge.IsInActiveExpeditionSession() || ExpeditionBridge.IsExpeditionVisionTank(commander)) return null;
        if (!unitsByCommander.TryGetValue(commander.Pointer, out var unit)) return null;

        var original = commander.observerTransform;
        if (original == null) return null;
        var pos = original.position;
        if (!ExpeditionBridge.TryGetElevatedObserverY(pos.y, unit.Tank.Position.y, out var elevatedY)) return null;
        if (!BridgePolicies.ShouldSubstituteElevatedObserverY(pos.y, elevatedY)) return null;

        if (!elevatedObserverProbes.TryGetValue(commander.Pointer, out var probe) || probe == null)
        {
            probe = new GameObject("TacticalAI Elevated Observer") { hideFlags = HideFlags.HideAndDontSave };
            elevatedObserverProbes[commander.Pointer] = probe;
        }
        pos.y = elevatedY;
        probe.transform.position = pos;
        probe.transform.rotation = original.rotation;
        commander.observerTransform = probe.transform;
        return original;
    }

    private static bool TryResolveActiveCombat(out IntPtr modePtr, out bool isExpedition, out TeamID friendlyTeam, out VehicleBehaviour? playerTank)
    {
        modePtr = IntPtr.Zero;
        isExpedition = false;
        friendlyTeam = default;
        playerTank = null;

        var deathmatch = UObject.FindObjectOfType<DeathmatchGameMode>();
        if (deathmatch != null && !deathmatch.WasCollected && deathmatch.gameObject.scene.isLoaded && deathmatch.gameState == DeathmatchGameMode.ModeState.Running)
        {
            modePtr = deathmatch.Pointer;
            isExpedition = ExpeditionBridge.IsInActiveExpeditionSession();
            friendlyTeam = deathmatch.playerTeamID;
            playerTank = deathmatch.vehicleControlState?.TryCast<VehicleControlPlayerState>()?.vehicleController?.ControlledVehicle?.TryCast<VehicleBehaviour>();
            if (playerTank != null && IsTankUsable(playerTank))
                friendlyTeam = playerTank.ID.TeamID;
            else
                playerTank = FindFirstPlayerVehicle(deathmatch, ref friendlyTeam);
            return true;
        }

        var controller = UObject.FindObjectOfType<GameController>();
        var scenario = controller?.gamemode?.TryCast<ScenarioGameMode>();
        if (scenario != null && !scenario.WasCollected && scenario.State == GameModeState.Running
            && scenario.activeState != null && scenario.mission != null
            && scenario.activeState.Pointer == scenario.mission.Pointer && scenario.activeState.Active
            && IsCombatScenarioMode(scenario))
        {
            modePtr = scenario.Pointer;
            isExpedition = false;
            var allTanks = UObject.FindObjectsOfType<VehicleBehaviour>();
            if (allTanks != null)
            {
                for (int i = 0; i < allTanks.Length; i++)
                {
                    var t = allTanks[i];
                    if (IsTankUsable(t) && t.ControlType == ControlType.Player)
                    {
                        playerTank = t;
                        friendlyTeam = t.ID.TeamID;
                        break;
                    }
                }
            }
            return true;
        }

        return false;
    }

    private static bool IsCombatScenarioMode(ScenarioGameMode scenario)
    {
        try
        {
            var scene = scenario.gameObject.scene;
            if (!scene.isLoaded) return false;

            int modeVal = (int)scenario.Mode;
            int? setupModeVal = null;
            try
            {
                var setup = scenario.context?.SetupContext;
                if (setup != null) setupModeVal = (int)setup.Mode;
            }
            catch { }

            bool inExpedition = ExpeditionBridge.IsInActiveExpeditionSession();
            bool hasDesigner = UObject.FindObjectOfType<VehicleDesignerCore>() != null;

            return BridgePolicies.IsCombatScenario(
                scenarioModeValue: modeVal,
                setupContextModeValue: setupModeVal,
                isExpeditionSession: inExpedition,
                hasDesignerCore: hasDesigner,
                sceneName: scene.name,
                scenePath: scene.path);
        }
        catch
        {
            return false;
        }
    }

    private static VehicleBehaviour? FindFirstPlayerVehicle(DeathmatchGameMode dm, ref TeamID friendlyTeam)
    {
        var spawns = dm.vehicleSpawns;
        if (spawns == null) return null;
        for (int i = 0; i < spawns.Count; i++)
        {
            var gateway = spawns[i]?.Vehicle?.TryCast<IVehicleGateway>();
            var t = gateway?.Behaviour?.TryCast<VehicleBehaviour>() ?? gateway?.transform?.GetComponentInChildren<VehicleBehaviour>();
            if (IsTankUsable(t) && t!.ControlType == ControlType.Player)
            {
                friendlyTeam = t.ID.TeamID;
                return t;
            }
        }
        return null;
    }

    private static void SyncCombatRoster(TeamID friendlyTeam, bool isExpedition, VehicleBehaviour? playerTank, float now)
    {
        scratchVehicles.Clear();
        unitsByDriver.Clear();

        // Collect all live usable vehicles via AIRegister + active scene spawns.
        var dm = UObject.FindObjectOfType<DeathmatchGameMode>();
        if (dm?.vehicleSpawns != null)
        {
            for (int i = 0; i < dm.vehicleSpawns.Count; i++)
            {
                var gw = dm.vehicleSpawns[i]?.Vehicle?.TryCast<IVehicleGateway>();
                var t = gw?.Behaviour?.TryCast<VehicleBehaviour>() ?? gw?.transform?.GetComponentInChildren<VehicleBehaviour>();
                if (IsTankUsable(t) && !scratchVehicles.Any(v => v.Pointer == t!.Pointer))
                    scratchVehicles.Add(t!);
            }
        }
        else
        {
            var sceneTanks = UObject.FindObjectsOfType<VehicleBehaviour>();
            if (sceneTanks != null)
            {
                for (int i = 0; i < sceneTanks.Length; i++)
                {
                    var t = sceneTanks[i];
                    if (IsTankUsable(t) && !scratchVehicles.Any(v => v.Pointer == t.Pointer))
                        scratchVehicles.Add(t);
                }
            }
        }

        // Prune dead, player-controlled, or disabled-team units.
        foreach (var ptr in unitsByTank.Keys.ToArray())
        {
            var u = unitsByTank[ptr];
            if (!IsTankUsable(u.Tank) || u.Commander.WasCollected)
            {
                CleanupUnitTasks(u, restoreFireMode: false);
                unitsByCommander.Remove(u.Commander.Pointer);
                unitsByTank.Remove(ptr);
                continue;
            }

            if (u.Tank.ControlType == ControlType.Player)
            {
                CleanupUnitTasks(u, restoreFireMode: true);
                unitsByCommander.Remove(u.Commander.Pointer);
                unitsByTank.Remove(ptr);
                continue;
            }

            bool teamAllowed = u.State.Friendly
                ? (TacticalAiConfig.ControlFriendlyAi?.Value ?? true)
                : (TacticalAiConfig.ControlEnemyAi?.Value ?? true);
            if (!teamAllowed)
            {
                CleanupUnitTasks(u, restoreFireMode: true);
                unitsByCommander.Remove(u.Commander.Pointer);
                unitsByTank.Remove(ptr);
                continue;
            }

            if (u.State.Friendly && AiOrdersBridge.IsOwnedByAiOrders(u.Tank.Pointer))
            {
                if (!u.YieldedToManual) YieldUnitToManual(u, "AI Orders (F9/M)");
            }
            else if (u.YieldedToManual && !manualCommanders.Contains(u.Commander.Pointer) && !AiOrdersBridge.IsOwnedByAiOrders(u.Tank.Pointer))
            {
                // Player clicked "Release to AI" in AI Orders -> resume Tactical AI!
                u.YieldedToManual = false;
                u.LastOrderAt = -999f;
                Plugin.Detail($"[TacticalAI] Resumed tactical control of '{u.State.Specs.DesignName}'.");
            }
        }

        // Register newly spawned AI vehicles.
        int nextFriendlySlot = unitsByTank.Values.Count(u => u.State.Friendly);
        int nextEnemySlot = unitsByTank.Values.Count(u => !u.State.Friendly);

        for (int i = 0; i < scratchVehicles.Count; i++)
        {
            var tank = scratchVehicles[i];
            if (tank.ControlType == ControlType.Player || unitsByTank.ContainsKey(tank.Pointer))
                continue;

            var commander = tank.OrderReciever?.TryCast<CommanderAI>();
            if (commander == null || commander.WasCollected) continue;

            bool isFriendly = tank.ID.TeamID.Equals(friendlyTeam);
            bool teamAllowed = isFriendly
                ? (TacticalAiConfig.ControlFriendlyAi?.Value ?? true)
                : (TacticalAiConfig.ControlEnemyAi?.Value ?? true);
            if (!teamAllowed) continue;

            bool ammoSettled = BallisticsBridge.EnsureAiVehiclePlayable(tank, playerTank, Plugin.Info);
            var mainCannon = FindMainCannon(tank);
            var bridges = VehicleModBridge.InspectAll(tank, mainCannon);
            var specs = VehicleScanner.Scan(tank, commander, in bridges);

            TacticalArchetype? overrideArch = null;
            if (ArchetypeClassifier.TryParseArchetypeOverride(TacticalAiConfig.ArchetypeOverrides?.Value, specs.DesignName, out var parsedOverride))
                overrideArch = parsedOverride;

            var profile = ArchetypeClassifier.Classify(in specs, overrideArch);
            int slot = isFriendly ? nextFriendlySlot++ : nextEnemySlot++;

            var state = new UnitTacticalState
            {
                UnitKey = tank.Pointer.ToInt64(),
                Slot = slot,
                Friendly = isFriendly,
                Specs = specs,
                Profile = profile,
                PositionXZ = ToXZ(tank.Position),
                HeightY = tank.Position.y,
                ForwardXZ = ToForwardXZ(tank.transform.forward),
                FlankSign = slot % 2 == 0 ? 1 : -1,
                IntentStartedAt = now,
                LastContactAt = now
            };

            var managed = new ManagedUnit
            {
                Tank = tank,
                Commander = commander,
                MainCannon = mainCannon,
                State = state,
                BossGuidance = isExpedition
                    ? ExpeditionBridge.InspectBossGuidance(tank, isFriendly)
                    : BridgePolicies.EvaluateBossPolicy(ExpeditionBossKind.None, false, false),
                GunHeightAboveGround = EstimateGunHeight(tank, commander),
                ProgressAnchor = tank.Position,
                ProgressAt = now,
                AmmoPlayableSettled = ammoSettled,
                LastAmmoSanitizeAt = now,
                SpawnedAt = now,
                YieldedToManual = isFriendly && (manualCommanders.Contains(commander.Pointer) || AiOrdersBridge.IsOwnedByAiOrders(tank.Pointer))
            };

            if (!isFriendly && isExpedition)
                ExpeditionBridge.NotifyTestPoolClaimed(specs.DesignName);

            unitsByTank[tank.Pointer] = managed;
            unitsByCommander[commander.Pointer] = managed;

            Plugin.Info($"[TacticalAI] {(isFriendly ? "Ally" : "Enemy")} #{slot + 1} '{specs.DesignName}' -> {profile.Archetype} "
                + $"(mass={specs.MassTons:0.0}t, hp/t={specs.PowerToWeightHpPerTon:0.0}, rev={specs.MaxReverseSpeedKph:0}km/h, "
                + $"armor H/T/S={specs.FrontHullEffectiveMm:0}/{specs.FrontTurretEffectiveMm:0}/{specs.SideHullEffectiveMm:0}mm, "
                + $"gun={specs.MainGunCaliberMm:0}mm pen={specs.EstimatedPenetrationMm:0}mm reload={specs.BaseReloadSeconds:0.0}s dep=-{specs.DepressionMagnitudeDeg:0.0}deg, "
                + $"stab={specs.IsStabilized}, wheeled={specs.IsWheeled}, atgm={specs.HasAtgmLauncher}, mix={specs.HasMixedAmmo}, smoke={specs.HasSmokeLaunchers})");
        }

        foreach (var u in unitsByTank.Values)
        {
            if (!u.YieldedToManual && u.Commander.driver is { WasCollected: false } drv)
                unitsByDriver[drv.Pointer] = u;
        }
    }

    private static void ComputeTeamObjectives(TeamID friendlyTeam, VehicleBehaviour? playerTank, out Numerics.Vector2 friendlyObjXZ, out Numerics.Vector2 enemyObjXZ)
    {
        var friendlySum = Numerics.Vector2.Zero;
        int friendlyCount = 0;
        var enemySum = Numerics.Vector2.Zero;
        int enemyCount = 0;

        for (int i = 0; i < scratchVehicles.Count; i++)
        {
            var v = scratchVehicles[i];
            var xz = ToXZ(v.Position);
            if (v.ID.TeamID.Equals(friendlyTeam))
            {
                friendlySum += xz;
                friendlyCount++;
            }
            else
            {
                enemySum += xz;
                enemyCount++;
            }
        }

        var friendlyCenter = friendlyCount > 0 ? friendlySum / friendlyCount : Numerics.Vector2.Zero;
        var enemyCenter = enemyCount > 0 ? enemySum / enemyCount : Numerics.Vector2.Zero;

        // Each team advances toward the opposing force's center (or known sighting).
        friendlyObjXZ = enemyCount > 0 ? enemyCenter : friendlyCenter;
        enemyObjXZ = playerTank != null ? ToXZ(playerTank.Position) : (friendlyCount > 0 ? friendlyCenter : enemyCenter);
    }

    private static void StepUnit(
        ManagedUnit unit,
        TeamID friendlyTeam,
        bool isExpedition,
        VehicleBehaviour? playerTank,
        Numerics.Vector2 teamObjXZ,
        float now)
    {
        var tank = unit.Tank;
        var cmd = unit.Commander;
        var state = unit.State;

        if (isExpedition && !state.Friendly)
        {
            unit.BossGuidance = ExpeditionBridge.InspectBossGuidance(tank, false);
            if (unit.BossGuidance.HuntPlayerWithEscorts && playerTank != null)
                teamObjXZ = ToXZ(playerTank.Position);
        }

        // Update live telemetry on UnitTacticalState.
        float dt = unit.LastStepAt > 0f ? Math.Clamp(now - unit.LastStepAt, 0.05f, 1.0f) : 0.25f;
        unit.LastStepAt = now;

        var pos = tank.Position;
        state.PositionXZ = ToXZ(pos);
        state.HeightY = pos.y;
        state.ForwardXZ = ToForwardXZ(tank.transform.forward);
        state.Mobile = (tank.Flags & VehicleFlags.Mobile) != 0 && !(cmd.driver?.Immobilized ?? false);
        state.ImmobilizedByHit = !state.Mobile;
        state.CurrentSpeedMps = ReadHorizontalSpeed(cmd);

        if (MathF.Abs(state.CurrentSpeedMps) < 1.0f)
        {
            if (state.StationarySince < 0f) state.StationarySince = now;
        }
        else if (MathF.Abs(state.CurrentSpeedMps) >= 1.5f)
        {
            state.StationarySince = -999f;
        }

        SampleWeaponAndCombatState(unit, out int newShotsFired, now);

        // Re-verify AI ammo/loader playability if rack behaviours were still spawning or cannon hasn't loaded round #1 yet.
        if (!unit.AmmoPlayableSettled || (!state.GunLoaded && state.TotalShotsFired == 0 && (now - unit.SpawnedAt) <= 10f && (now - unit.LastAmmoSanitizeAt) >= 1.0f))
        {
            unit.LastAmmoSanitizeAt = now;
            unit.AmmoPlayableSettled = BallisticsBridge.EnsureAiVehiclePlayable(tank, playerTank, Plugin.Info);
            BallisticsBridge.InspectVehicle(tank, unit.MainCannon, out bool hasAtgm, out bool hasMixed, out _, out _);
            if (hasAtgm != state.Specs.HasAtgmLauncher || hasMixed != state.Specs.HasMixedAmmo)
                state.Specs = state.Specs with { HasAtgmLauncher = hasAtgm, HasMixedAmmo = hasMixed };
        }

        // Build visible enemy TargetCandidates strictly from CommanderAI.visibleTargets (no wallhack!).
        scratchCandidates.Clear();

        for (int i = 0; i < scratchVehicles.Count; i++)
        {
            var other = scratchVehicles[i];
            if (other.Pointer == tank.Pointer) continue;
            bool otherFriendly = other.ID.TeamID.Equals(friendlyTeam);
            if (otherFriendly == state.Friendly) continue;
            if (!SeesTarget(cmd, other.ID)) continue;

            float dist = Vector2Distance(state.PositionXZ, ToXZ(other.Position));
            var gunOrigin = ResolveGunWorldOrigin(unit, pos);
            bool hasLos = terrainProbe.CheckGunLineOfSight(tank, gunOrigin, other, other.Position, now);

            long otherKey = other.Pointer.ToInt64();
            bool depOk;
            if (otherKey == state.CurrentTargetKey)
            {
                // Rely on latched live mechanism TargetAchievable feedback rather than momentary suspension bounce.
                depOk = !(unit.NativeGunUnreachable
                    && unit.GunUnreachableSince >= 0f
                    && (now - unit.GunUnreachableSince) >= 1.1f);

                if (hasLos && IsAlignedBarrelHittingTerrain(unit, other))
                {
                    if (unit.BarrelBlockedSince < 0f)
                        unit.BarrelBlockedSince = now;
                    else if ((now - unit.BarrelBlockedSince) >= 0.70f)
                        hasLos = false;
                }
                else
                {
                    unit.BarrelBlockedSince = -999f;
                }
            }
            else
            {
                var sampleNormal = MathF.Abs(state.CurrentSpeedMps) > 0.6f
                    ? Numerics.Vector3.UnitY
                    : new Numerics.Vector3(tank.transform.up.x, tank.transform.up.y, tank.transform.up.z);
                depOk = TerrainMath.IsGunElevationFeasible(
                    state.PositionXZ,
                    pos.y,
                    sampleNormal,
                    unit.GunHeightAboveGround,
                    ToXZ(other.Position),
                    other.Position.y + TerrainMath.TargetHullSampleHeightM,
                    state.Profile.GunDepressionMagnitudeDeg + 8f,
                    state.Profile.GunElevationMagnitudeDeg + 10f);
            }

            GetTargetArmorEstimate(other, out float frontMm, out float sideMm, out float gunCalMm);
            int assigned = CountFriendlyAttackersOn(state.Friendly, unit, other.Pointer.ToInt64());
            bool targetingMe = IsEnemyAimingAt(other, tank);

            scratchCandidates.Add(new TargetCandidate(
                TargetKey: other.Pointer.ToInt64(),
                PositionXZ: ToXZ(other.Position),
                HeightY: other.Position.y,
                ForwardXZ: ToForwardXZ(other.transform.forward),
                DistanceM: dist,
                HasGunLos: hasLos,
                GunDepressionReachable: depOk,
                FrontEffectiveMm: frontMm,
                SideEffectiveMm: sideMm,
                MainGunCaliberMm: gunCalMm,
                FriendlyAttackersAssigned: assigned,
                IsTargetingMe: targetingMe));
        }

        // Resolve primary tactical target BEFORE terrain evaluation so flanking threats get immediate terrain/LOS probes!
        var preSelected = TargetAndFirePolicy.SelectTarget(state, scratchCandidates, now);
        VehicleBehaviour? primaryTargetVehicle = preSelected.HasValue
            ? scratchVehicles.FirstOrDefault(v => v.Pointer.ToInt64() == preSelected.Value.TargetKey)
            : null;

        // Track stationary aim stalls (loaded gun + clear LOS + stationary + 0 shots fired) so units never freeze on dune lips.
        bool turningHull = unit.AngleOrFaceTask is { WasCollected: false, Finished: false, CancellationRequested: false };
        if (preSelected is { HasGunLos: true }
            && state.GunLoaded
            && newShotsFired == 0
            && MathF.Abs(state.CurrentSpeedMps) < 1.1f
            && !turningHull
            && Vector2Distance(state.PositionXZ, unit.StallAnchorXZ) < 8f)
        {
            state.StalledAimSeconds += dt;
        }
        else
        {
            state.StalledAimSeconds = 0f;
            unit.StallAnchorXZ = state.PositionXZ;
        }

        if (scratchCandidates.Count > 0)
        {
            state.LastContactAt = now;
            if (!state.Friendly && isExpedition && !unit.ContactReportedToLedger)
            {
                unit.ContactReportedToLedger = true;
                ExpeditionBridge.NotifyTestPoolContact(state.Specs.DesignName);
            }
        }

        // Query cached / budget-capped terrain solutions (hull-down, defilade, flank arc, LOS seek).
        TerrainSolutions terrain = default;
        if (TacticalAiConfig.EnableHullDownSeeking?.Value ?? true)
        {
            terrain = terrainProbe.EvaluateUnitTerrain(state, tank, primaryTargetVehicle, unit.GunHeightAboveGround, frameBudget, now);
        }
        else if (primaryTargetVehicle != null)
        {
            // Even when hull-down seeking is off, still compute basic flank / LOS points cheaply.
            terrain = terrainProbe.EvaluateUnitTerrain(state, tank, primaryTargetVehicle, unit.GunHeightAboveGround, frameBudget, now);
            terrain = terrain with { HasHullDownPoint = false, IsCurrentlyHullDown = false };
        }

        // Update non-penetrating shot counter safely via reference CombatStrategy counters (never LongtermTargetBuffer.TryGet!).
        UpdateTargetNonPenCounter(unit, primaryTargetVehicle, newShotsFired);

        bool hasAlliedCover = HasStationaryAlliedCover(unit);

        float stallBeforeDecide = state.StalledAimSeconds;
        var decision = DoctrineEngine.Decide(state, scratchCandidates, in terrain, teamObjXZ, hasAlliedCover, now);
        if (stallBeforeDecide >= 4.5f && decision.HasMoveWaypoint)
        {
            state.StalledAimSeconds = 0f;
            unit.StallAnchorXZ = state.PositionXZ;
            state.FlankSign = -state.FlankSign; // Alternate flank side on each stall break.
        }

        // Apply Expedition Boss overrides cleanly when applicable (Fortress holds dug-in; Battery keeps range).
        decision = ApplyBossAdjustments(unit, decision, scratchCandidates);

        ExecuteDecision(unit, decision, teamObjXZ, now);
    }

    private static TacticalDecision ApplyBossAdjustments(ManagedUnit unit, TacticalDecision decision, List<TargetCandidate> visible)
    {
        var bg = unit.BossGuidance;
        if (bg.BossKind == ExpeditionBossKind.None || !bg.IsBossUnit) return decision;

        if (bg.HoldDugInPosition)
        {
            return decision with
            {
                Intent = TacticalIntentKind.HoldAndEngage,
                HasMoveWaypoint = false,
                StopToFire = true,
                FireOnTheMove = false
            };
        }

        if (bg.KeepMaxRangeAndRetreat && decision.SelectedTargetKey != 0)
        {
            var tgt = visible.FirstOrDefault(c => c.TargetKey == decision.SelectedTargetKey);
            if (tgt.TargetKey != 0 && tgt.DistanceM < bg.PreferredMinRangeM && unit.State.Mobile)
            {
                var away = SafeNorm(unit.State.PositionXZ - tgt.PositionXZ, -unit.State.ForwardXZ);
                return decision with
                {
                    Intent = TacticalIntentKind.RetreatToOverwatch,
                    WaypointXZ = unit.State.PositionXZ + away * 40f,
                    HasMoveWaypoint = true,
                    StopToFire = false,
                    ForceReverseMove = unit.State.Specs.CanReverseTactically
                };
            }
        }

        return decision;
    }

    private static void ExecuteDecision(ManagedUnit unit, in TacticalDecision decision, Numerics.Vector2 fallbackAimXZ, float now)
    {
        var state = unit.State;
        var cmd = unit.Commander;
        var tank = unit.Tank;

        if (decision.SelectedTargetKey != 0 && decision.SelectedTargetKey != state.CurrentTargetKey)
        {
            state.CurrentTargetKey = decision.SelectedTargetKey;
            state.TargetCommittedAt = now;
        }
        else if (decision.SelectedTargetKey == 0)
        {
            state.CurrentTargetKey = 0;
        }

        if (decision.Intent != state.ActiveIntent)
        {
            state.ActiveIntent = decision.Intent;
            state.IntentStartedAt = now;
            Plugin.Detail($"[TacticalAI] '{state.Specs.DesignName}' ({state.Profile.Archetype}) -> {decision.Intent}: {decision.DiagnosticReason}");
        }

        // 1. Defensive Smoke Salvo (Smoke Launchers soft bridge).
        if (decision.TriggerSmokeSalvo && (TacticalAiConfig.EnableDefensiveSmoke?.Value ?? true))
        {
            if (SmokeBridge.TryFireAiSmokeSalvo(tank, Plugin.Detail))
            {
                state.LastSmokeFiredAt = now;
                state.RecentHitsTaken = 0;
                state.RecentPenetrationsTaken = 0;
                Plugin.Info($"[TacticalAI] '{state.Specs.DesignName}' deployed defensive smoke salvo ({decision.Intent}).");
            }
        }

        // 2. Smart Mixed-Ammo Selection (Expanded Ballistics soft bridge).
        if (decision.SelectedTargetKey != 0 && state.Specs.HasMixedAmmo && unit.MainCannon != null
            && (TacticalAiConfig.EnableSmartAmmoSwitch?.Value ?? true))
        {
            BallisticsBridge.TrySteerNextAmmo(tank, unit.MainCannon, decision.PreferredNextAmmo, Plugin.Detail);
        }

        long selectedKey = decision.SelectedTargetKey;
        var targetVehicle = selectedKey != 0
            ? scratchVehicles.FirstOrDefault(v => v.Pointer.ToInt64() == selectedKey)
            : null;

        // 3. Fire Control & Physical Trigger Gate:
        //    CommanderAI.FireMode only sets CombatStrategy.fireMode and is ignored by FireWhenAimedGunnerAITask!
        //    Therefore, whenever terrain blocks gun LOS, live barrel ray hits sand/obstacles, gun elevation/depression
        //    cannot reach, or target is momentarily unseen, we also park GunnerAI.currentTask while keeping
        //    FindAndAimAtTargetGunLayerTask alive so turrets stay pre-aimed without ever firing into terrain!
        //    (VehicleWeaponLoadController loads rounds independently of FireMode and GunnerAI.)
        bool liveBarrelOrStopBlocked = targetVehicle != null
            && (unit.NativeGunUnreachable || IsAlignedBarrelHittingTerrain(unit, targetVehicle));
        bool suppressTrigger = targetVehicle == null || decision.HoldFire || liveBarrelOrStopBlocked;
        SetFireModeSafe(cmd, suppressTrigger ? FireMode.HoldFire : FireMode.FireAtWill);

        // 4. Unstuck recovery check when actively driving (stopping to shoot is never counted as stuck).
        if (now < unit.RecoverUntil)
        {
            if (suppressTrigger)
                ApplyGunnerTriggerGate(unit, suppressTrigger: true);
            return;
        }
        ReleaseRecoveryTask(unit);

        bool mustHaltToShoot = false;
        if (targetVehicle != null && !suppressTrigger)
        {
            if (state.GunLoaded && unit.LastAttackTargetKey == selectedKey)
            {
                if (unit.LoadedClearLosSince < 0f) unit.LoadedClearLosSince = now;
            }
            else
            {
                unit.LoadedClearLosSince = state.GunLoaded ? now : -999f;
            }

            if (!decision.StopToFire || !state.GunLoaded || now < unit.ForceStrideUntil)
            {
                unit.HaltToShootStartedAt = -999f;
            }
            else if (decision.HasMoveWaypoint && decision.StopToFire)
            {
                if (unit.HaltToShootStartedAt < 0f)
                {
                    unit.HaltToShootStartedAt = now;
                }
                else if (now - unit.HaltToShootStartedAt >= 4.5f)
                {
                    unit.ForceStrideUntil = now + 3.5f;
                    unit.HaltToShootStartedAt = -999f;
                }
            }

            float haltElapsed = unit.HaltToShootStartedAt >= 0f ? (now - unit.HaltToShootStartedAt) : 0f;
            float loadedUnfiredSec = unit.LoadedClearLosSince >= 0f ? (now - unit.LoadedClearLosSince) : 0f;
            bool inSnapshot = now < unit.SnapshotHaltUntil;
            bool canStartSnapshot = !inSnapshot && now >= unit.NextSnapshotAllowedAt;

            mustHaltToShoot = TargetAndFirePolicy.ShouldHaltToShoot(
                hasMoveWaypoint: decision.HasMoveWaypoint,
                stopToFireRequested: decision.StopToFire && state.GunLoaded,
                fireOnMoveAllowed: decision.FireOnTheMove,
                gunLoaded: state.GunLoaded,
                haltElapsedSec: haltElapsed,
                inForcedStrideWindow: now < unit.ForceStrideUntil,
                loadedUnfiredSec: loadedUnfiredSec,
                inSnapshotWindow: inSnapshot,
                canStartSnapshot: canStartSnapshot);

            if (mustHaltToShoot && !inSnapshot && decision.HasMoveWaypoint && decision.FireOnTheMove && !decision.StopToFire)
            {
                unit.SnapshotHaltUntil = now + 2.2f;
                unit.NextSnapshotAllowedAt = now + 6.5f;
            }
        }
        else
        {
            unit.LoadedClearLosSince = -999f;
            unit.HaltToShootStartedAt = -999f;
            unit.SnapshotHaltUntil = -999f;
        }

        if (mustHaltToShoot || !decision.HasMoveWaypoint)
        {
            unit.ProgressAnchor = tank.Position;
            unit.ProgressAt = now;
        }
        else if (decision.HasMoveWaypoint && state.Mobile && TryRunUnstuckRecovery(unit, now))
        {
            return;
        }

        // 5. Commander Sight Cone & Continuous Combat Engagement Channel:
        //    Keep AttackOrder(OrderCancellationType.Explicit) alive across movement, halts, and terrain manoeuvres
        //    so FindAndAimAtTargetGunLayerTask keeps turrets pre-aimed & locked, while ApplyGunnerTriggerGate
        //    strictly prevents FireWhenAimedGunnerAITask from pulling the trigger into terrain!
        if (targetVehicle != null)
        {
            SteerCommanderAttention(unit, targetVehicle, clearGunLos: !suppressTrigger);
            ReleasePreAims(unit);
            if (!suppressTrigger)
                ApplyGunnerTriggerGate(unit, suppressTrigger: false);

            bool effectiveStopToFire = !decision.HasMoveWaypoint || mustHaltToShoot;
            bool effectiveFireOnMove = !effectiveStopToFire && decision.FireOnTheMove;
            bool attackActive = cmd.attackOrderCts is { WasCollected: false, IsCancellationRequested: false };
            byte enemyTeamByte = (byte)targetVehicle.ID.TeamID;

            if (!attackActive || unit.LastAttackTeamByte != enemyTeamByte || (!suppressTrigger && HasAnyEmptyGunnerTask(cmd)))
            {
                IssueAttackOrder(unit, targetVehicle, effectiveStopToFire, effectiveFireOnMove, now);
            }
            else if (unit.LastAttackTargetKey != selectedKey)
            {
                Plugin.Detail($"[TacticalAI] '{state.Specs.DesignName}' engaging '{ReadTargetName(targetVehicle)}' at {Vector3.Distance(tank.Position, targetVehicle.Position):0}m (stop={effectiveStopToFire}, fotm={effectiveFireOnMove}).");
                unit.LastAttackTargetKey = selectedKey;
                unit.LastStopToFire = effectiveStopToFire;
                unit.LastFireOnMove = effectiveFireOnMove;
            }

            if (suppressTrigger)
                ApplyGunnerTriggerGate(unit, suppressTrigger: true);
        }
        else if (now - state.LastContactAt <= 2.5f && cmd.attackOrderCts is { WasCollected: false, IsCancellationRequested: false })
        {
            // Brief 2.5s sight-flicker grace (smoke/dust/crest): preserve gun-layer turret tracking,
            // while gating GunnerAI so unseen enemies behind dunes are never fired at blindly!
            ApplyGunnerTriggerGate(unit, suppressTrigger: true);
        }
        else
        {
            RestoreCommanderAttention(unit);
            CancelAttackIfActive(unit);
            var lookPoint = new Vector3(fallbackAimXZ.X, tank.Position.y, fallbackAimXZ.Y);
            UpdatePreAims(unit, lookPoint);
        }

        // 6. Driver Movement vs Stationary Hull Posture — driven purely via DriverAI tasks so attackOrderCts is NEVER cancelled!
        if (decision.HasMoveWaypoint && state.Mobile && !mustHaltToShoot)
        {
            ReleaseStationaryTasks(unit);
            IssueTacticalMove(unit, decision.WaypointXZ, decision.ForceReverseMove, now);
        }
        else
        {
            unit.LastReverseMove = false;
            ReleaseMoveTask(unit);
            var stationaryFacing = (mustHaltToShoot && decision.Intent != TacticalIntentKind.AngleHullDuringReload && targetVehicle != null)
                ? ToForwardXZ(targetVehicle.Position - tank.Position)
                : decision.DesiredFacingXZ;
            MaintainStationaryPosture(unit, decision.Intent, stationaryFacing, targetVehicle, quickShotPause: decision.HasMoveWaypoint && mustHaltToShoot);
        }
    }

    private static void IssueAttackOrder(ManagedUnit unit, VehicleBehaviour enemy, bool stopToFire, bool fireOnMove, float now)
    {
        // CRITICAL: OrderCancellationType.Explicit keeps cmd.attackOrderCts (0xA0) completely decoupled from
        // cmd.oneOffMoveOrderCts (0xC8), and Passive + FireOnTheMove lets our DriverAI tasks own hull movement
        // while GunnerAI fires immediately whether moving or halted!
        var info = new AttackOrderInfo(enemy.ID, AttackApproachType.Passive, AttackEngageMode.FireOnTheMove, 1f);
        var order = new AttackOrder(ref info, Order.HighestPriority, OrderCancellationType.Explicit);
        if (SendOrder(unit, order))
        {
            if (unit.LastAttackTargetKey != enemy.Pointer.ToInt64())
                Plugin.Detail($"[TacticalAI] '{unit.State.Specs.DesignName}' engaging '{ReadTargetName(enemy)}' at {Vector3.Distance(unit.Tank.Position, enemy.Position):0}m (stop={stopToFire}, fotm={fireOnMove}).");
            unit.LastAttackTargetKey = enemy.Pointer.ToInt64();
            unit.LastAttackTeamByte = (byte)enemy.ID.TeamID;
            unit.LastStopToFire = stopToFire;
            unit.LastFireOnMove = fireOnMove;
            unit.LastOrderAt = now;
        }
    }

    private static void IssueTacticalMove(
        ManagedUnit unit,
        Numerics.Vector2 goalXZ,
        bool forceReverse,
        float now)
    {
        var driver = unit.Commander.driver;
        if (driver == null || driver.WasCollected) return;

        if (!terrainProbe.TrySampleGround(goalXZ, unit.Tank.Position.y, budget: null, out var groundPt, out _))
        {
            // Fallback: clamp partway toward goal if terrain sample was outside bounds/steep.
            var midXZ = Numerics.Vector2.Lerp(unit.State.PositionXZ, goalXZ, 0.5f);
            if (!terrainProbe.TrySampleGround(midXZ, unit.Tank.Position.y, budget: null, out groundPt, out _))
                return;
        }

        float goalShiftSq = (groundPt - unit.LastMoveGoal).sqrMagnitude;
        bool moveActive = unit.ActiveMoveTask is { WasCollected: false, Finished: false, CancellationRequested: false }
            && driver.CurrentTask != null && driver.CurrentTask.Pointer == unit.ActiveMoveTask.Pointer;
        if (moveActive && goalShiftSq < WaypointRefreshSq && unit.LastReverseMove == forceReverse && (now - unit.LastOrderAt) < 6f)
            return;
        if (moveActive && now - unit.LastOrderAt < MinimumOrderInterval && goalShiftSq < WaypointRefreshSq * 2f)
            return;

        ReleaseMoveTask(unit);
        CancelMoveChannel(unit.Commander);
        driver.ClearPath();

        unit.LastMoveGoal = groundPt;
        unit.LastReverseMove = forceReverse;

        float radius = forceReverse ? 5f : 8f;
        var posTarget = new PositionTarget(groundPt, radius, 0f);
        var moveTask = new MoveToPositionTask(ref posTarget)
        {
            ForceReverse = forceReverse,
            Priority = AITask.TopPriority
        };
        unit.ActiveMoveTask = moveTask;
        driver.AddTask(moveTask);
        unit.LastOrderAt = now;
        unit.ProgressAnchor = unit.Tank.Position;
        unit.ProgressAt = now;
    }

    private static void MaintainStationaryPosture(
        ManagedUnit unit,
        TacticalIntentKind intent,
        Numerics.Vector2 desiredFacingXZ,
        VehicleBehaviour? targetVehicle,
        bool quickShotPause)
    {
        var driver = unit.Commander.driver;
        if (driver == null || driver.WasCollected) return;

        var hullFwd = unit.Tank.transform.forward;
        hullFwd.y = 0f;
        var wantDir = new Vector3(desiredFacingXZ.X, 0f, desiredFacingXZ.Y);
        if (wantDir.sqrMagnitude < 0.01f && targetVehicle != null)
        {
            wantDir = targetVehicle.Position - unit.Tank.Position;
            wantDir.y = 0f;
        }

        float angleOff = (hullFwd.sqrMagnitude > 0.01f && wantDir.sqrMagnitude > 0.01f)
            ? Vector3.Angle(hullFwd, wantDir)
            : 0f;

        // Wheeled vehicles with 360-deg turrets cannot pivot in place; brake straight instead of 3-point turning!
        bool canPivotHull = unit.State.Specs.IsCasemate || !unit.State.Specs.IsWheeled;
        bool shouldAlignTurretedHull = !quickShotPause
            && unit.State.Profile.Archetype is TacticalArchetype.HeavyBrawler or TacticalArchetype.HullDownMbt;

        bool needTurn = canPivotHull && (intent == TacticalIntentKind.AngleHullDuringReload
            ? angleOff > 6f
            : unit.State.Specs.IsCasemate
                ? angleOff > 7f
                : (shouldAlignTurretedHull && angleOff > 22f));

        bool currentlyTurning = unit.AngleOrFaceTask is { WasCollected: false, Finished: false, CancellationRequested: false };
        if (needTurn || (currentlyTurning && angleOff > 4f))
        {
            if (unit.HoldTask is { WasCollected: false }) unit.HoldTask.Finished = true;
            unit.HoldTask = null;

            unit.AngleAnchorObj ??= new GameObject("TacticalAI Facing Anchor") { hideFlags = HideFlags.HideAndDontSave };
            unit.AngleAnchorObj.transform.position = unit.Tank.Position + wantDir.normalized * 50f;

            if (!currentlyTurning)
            {
                driver.ClearPath();
                unit.AngleOrFaceTask = new FaceTargetTask(unit.AngleAnchorObj.transform, 4f, FaceTargetTask.CompletionMode.Finish)
                {
                    Priority = AITask.TopPriority
                };
                driver.AddTask(unit.AngleOrFaceTask);
            }
            return;
        }

        if (currentlyTurning && unit.AngleOrFaceTask != null)
            unit.AngleOrFaceTask.Finished = true;
        unit.AngleOrFaceTask = null;

        if (unit.HoldTask is { WasCollected: false, Finished: false, CancellationRequested: false })
            return;

        driver.ClearPath();
        unit.HoldTask = new HaltTask(1200f) { Priority = AITask.TopPriority };
        driver.AddTask(unit.HoldTask);
    }

    private static bool TryRunUnstuckRecovery(ManagedUnit unit, float now)
    {
        var pos = unit.Tank.Position;
        float moved = Vector2Distance(ToXZ(pos), ToXZ(unit.ProgressAnchor));
        if (moved > 3.5f)
        {
            if (moved > 12f) unit.StuckCount = 0;
            unit.ProgressAnchor = pos;
            unit.ProgressAt = now;
            return false;
        }

        if (now - unit.ProgressAt < UnstuckCheckSeconds)
            return false;

        unit.StuckCount++;
        unit.State.FlankSign = -unit.State.FlankSign; // flip flank side when blocked!
        var fwd = unit.Tank.transform.forward; fwd.y = 0f; fwd.Normalize();
        var right = Vector3.Cross(Vector3.up, fwd);
        var backPt = pos - fwd * 14f + right * ((unit.StuckCount % 2 == 0 ? 1f : -1f) * 8f);

        if (unit.Commander.driver is { WasCollected: false } drv)
        {
            ReleaseMoveTask(unit);
            ReleaseStationaryTasks(unit);
            ReleaseRecoveryTask(unit);
            drv.ClearPath();
            var target = new PositionTarget(backPt, 4f, 0f);
            var task = new MoveToPositionTask(ref target) { ForceReverse = true, Priority = AITask.TopPriority };
            unit.RecoveryTask = task;
            drv.AddTask(task);
        }

        unit.RecoverUntil = now + 4.5f;
        unit.ProgressAnchor = pos;
        unit.ProgressAt = now + 4.5f;
        Plugin.Detail($"[TacticalAI] Unstuck reverse manoeuvre #{unit.StuckCount} for '{unit.State.Specs.DesignName}'.");
        return true;
    }

    private static void SampleWeaponAndCombatState(ManagedUnit unit, out int newShots, float now)
    {
        var state = unit.State;
        var cmd = unit.Commander;

        // 1. Gun reload & shots fired.
        newShots = 0;
        bool anyLoaded = false;
        float bestReload = 0f;
        bool hasAimTarget = false;
        bool aimUnreachable = false;
        try
        {
            var gunners = cmd.gunners;
            if (gunners == null || gunners.Length == 0)
            {
                anyLoaded = true;
                bestReload = 1f;
            }
            else
            {
                while (unit.FireHeads.Count < gunners.Length) unit.FireHeads.Add(-1);
                for (int i = 0; i < Math.Min(gunners.Length, 16); i++)
                {
                    var gAi = gunners[i];
                    var g = gAi?.Gunner;
                    if (g == null) continue;
                    int head = gAi!.fireBufferHead;
                    int prev = unit.FireHeads[i];
                    if (prev >= 0 && head != prev) newShots++;
                    unit.FireHeads[i] = head;

                    float rf = g.ReloadFraction;
                    if (float.IsFinite(rf))
                    {
                        if (i == 0 || rf > bestReload) bestReload = Math.Clamp(rf, 0f, 1f);
                        if (rf >= 0.99f) anyLoaded = true;
                    }

                    if (i == 0)
                    {
                        try
                        {
                            var aim = g.AimingMechanisms;
                            int aimCount = BridgeReflection.ReadIl2CppCount(aim);
                            for (int j = 0; j < Math.Min(aimCount, 4); j++)
                            {
                                var axis = aim![j];
                                if (axis == null) continue;
                                if (axis.HasTarget)
                                {
                                    hasAimTarget = true;
                                    if (!axis.TargetAchievable) aimUnreachable = true;
                                }
                            }
                        }
                        catch { }
                    }
                }
            }
        }
        catch
        {
            anyLoaded = true;
            bestReload = 1f;
        }

        unit.NativeGunHasTarget = hasAimTarget;
        bool turningHull = unit.AngleOrFaceTask is { WasCollected: false, Finished: false, CancellationRequested: false };
        if (aimUnreachable && !turningHull)
        {
            if (!unit.NativeGunUnreachable)
            {
                unit.NativeGunUnreachable = true;
                unit.GunUnreachableSince = now;
                unit.UnreachableAnchorXZ = state.PositionXZ;
            }
            unit.LastAimReachableAt = -999f;
        }
        else if (unit.NativeGunUnreachable)
        {
            bool movedAway = Vector2Distance(state.PositionXZ, unit.UnreachableAnchorXZ) >= 8f;
            if (newShots > 0 || movedAway)
            {
                unit.NativeGunUnreachable = false;
                unit.GunUnreachableSince = -999f;
                unit.LastAimReachableAt = -999f;
            }
            else
            {
                if (unit.LastAimReachableAt < 0f) unit.LastAimReachableAt = now;
                if (now - unit.LastAimReachableAt >= 2.0f)
                {
                    unit.NativeGunUnreachable = false;
                    unit.GunUnreachableSince = -999f;
                    unit.LastAimReachableAt = -999f;
                }
            }
        }

        state.GunLoaded = anyLoaded;
        state.ReloadFraction = bestReload;
        if (newShots > 0)
        {
            state.TotalShotsFired += newShots;
            state.LastShotAt = now;
            unit.HaltToShootStartedAt = -999f;
            unit.LoadedClearLosSince = -999f;
            unit.SnapshotHaltUntil = -999f;
            if (state.Specs.HasAtgmLauncher)
                state.AtgmGuidanceHoldUntil = MathF.Max(state.AtgmGuidanceHoldUntil, now + 3.8f);
        }

        // Extend ATGM guidance hold whenever Expanded Ballistics reports a live missile in flight from this hull!
        if (state.Specs.HasAtgmLauncher && BallisticsBridge.HasMissileInFlightFrom(unit.Tank.Pointer))
            state.AtgmGuidanceHoldUntil = MathF.Max(state.AtgmGuidanceHoldUntil, now + 0.6f);

        // 2. Hits & penetrations received (directly from native CombatStrategy — 0 hooks needed!).
        try
        {
            var combat = cmd.combat;
            if (combat != null)
            {
                float recPen = combat.ReceivedPenetrations;
                float recBlk = combat.ReceivedBlocks;
                if (recPen > unit.BaselineRecPen + 0.05f)
                {
                    state.RecentPenetrationsTaken++;
                    state.RecentHitsTaken++;
                    state.LastHitAt = now;
                }
                else if (recBlk > unit.BaselineRecBlock + 0.05f)
                {
                    state.RecentHitsTaken++;
                    state.LastHitAt = now;
                }
                unit.BaselineRecPen = recPen;
                unit.BaselineRecBlock = recBlk;
            }
        }
        catch { }

        if (state.LastHitAt > -900f && now - state.LastHitAt > 10f)
        {
            state.RecentHitsTaken = 0;
            state.RecentPenetrationsTaken = 0;
        }
    }

    private static void UpdateTargetNonPenCounter(ManagedUnit unit, VehicleBehaviour? targetVehicle, int newShotsFired)
    {
        var state = unit.State;
        if (targetVehicle == null || targetVehicle.WasCollected)
        {
            unit.TrackedShotTargetKey = 0;
            unit.UnconfirmedNonPenShots = 0;
            state.ConsecutiveNonPenShots = 0;
            return;
        }

        long key = targetVehicle.Pointer.ToInt64();
        try
        {
            var targetCmd = targetVehicle.OrderReciever?.TryCast<CommanderAI>();
            var targetCombat = targetCmd is { WasCollected: false } ? targetCmd.combat : null;

            if (key != unit.TrackedShotTargetKey)
            {
                unit.TrackedShotTargetKey = key;
                unit.UnconfirmedNonPenShots = 0;
                state.ConsecutiveNonPenShots = 0;
                unit.TargetBaselineBlocks = targetCombat != null ? targetCombat.ReceivedBlocks : 0f;
                unit.TargetBaselinePens = targetCombat != null ? targetCombat.ReceivedPenetrations : 0f;
                return;
            }

            if (targetCombat != null)
            {
                float blocks = targetCombat.ReceivedBlocks;
                float pens = targetCombat.ReceivedPenetrations;
                if (pens > unit.TargetBaselinePens + 0.05f)
                {
                    state.ConsecutiveNonPenShots = 0;
                    unit.UnconfirmedNonPenShots = 0;
                }
                else if (blocks > unit.TargetBaselineBlocks + 0.05f)
                {
                    state.ConsecutiveNonPenShots = Math.Min(12, state.ConsecutiveNonPenShots + 1);
                }
                unit.TargetBaselinePens = pens;
                unit.TargetBaselineBlocks = blocks;
                return;
            }

            // Fallback when target has no active CommanderAI.combat (e.g. direct player hull):
            if (newShotsFired > 0)
            {
                GetTargetArmorEstimate(targetVehicle, out float frontMm, out _, out _);
                bool likelyNonPen = state.Specs.EstimatedPenetrationMm < frontMm * 0.90f
                    && (targetVehicle.Flags & VehicleFlags.Mobile) != 0;
                if (likelyNonPen)
                {
                    unit.UnconfirmedNonPenShots = Math.Min(12, unit.UnconfirmedNonPenShots + newShotsFired);
                    state.ConsecutiveNonPenShots = unit.UnconfirmedNonPenShots;
                }
                else
                {
                    unit.UnconfirmedNonPenShots = 0;
                    state.ConsecutiveNonPenShots = 0;
                }
            }
        }
        catch
        {
            state.ConsecutiveNonPenShots = 0;
        }
    }

    private static bool HasStationaryAlliedCover(ManagedUnit self)
    {
        foreach (var other in unitsByTank.Values)
        {
            if (other == self || other.State.Friendly != self.State.Friendly || other.YieldedToManual)
                continue;
            if (other.State.CurrentTargetKey != 0 && MathF.Abs(other.State.CurrentSpeedMps) <= 1.5f)
                return true;
        }
        return false;
    }

    private static int CountFriendlyAttackersOn(bool friendly, ManagedUnit self, long targetKey)
    {
        int count = 0;
        foreach (var other in unitsByTank.Values)
        {
            if (other != self && other.State.Friendly == friendly && other.State.CurrentTargetKey == targetKey)
                count++;
        }
        return count;
    }

    private static bool IsEnemyAimingAt(VehicleBehaviour enemy, VehicleBehaviour self)
    {
        try
        {
            if (unitsByTank.TryGetValue(enemy.Pointer, out var enemyManaged) && enemyManaged.State.CurrentTargetKey == self.Pointer.ToInt64())
                return true;

            var toSelf = self.Position - enemy.Position;
            toSelf.y = 0f;
            if (toSelf.sqrMagnitude <= 1f) return false;

            // Check live main cannon barrel direction first (handles Player rotating turret 90 deg off hull!).
            var cannon = GetMainCannonCached(enemy);
            if (cannon != null && !cannon.WasCollected)
            {
                var barrelDir = cannon.transform.forward;
                barrelDir.y = 0f;
                if (barrelDir.sqrMagnitude > 0.01f && Vector3.Angle(barrelDir, toSelf) <= 16f)
                    return true;
            }

            var cmd = enemy.OrderReciever?.TryCast<CommanderAI>();
            var viewDir = cmd?.ViewDirection ?? enemy.transform.forward;
            viewDir.y = 0f;
            return viewDir.sqrMagnitude > 0.01f && Vector3.Angle(viewDir, toSelf) <= 14f;
        }
        catch { return false; }
    }

    private static Cannon? GetMainCannonCached(VehicleBehaviour tank)
    {
        if (unitsByTank.TryGetValue(tank.Pointer, out var managed))
            return managed.MainCannon;
        if (cannonsByTank.TryGetValue(tank.Pointer, out var cached))
            return cached != null && !cached.WasCollected ? cached : null;
        var found = FindMainCannon(tank);
        cannonsByTank[tank.Pointer] = found;
        return found;
    }

    private static void SteerCommanderAttention(ManagedUnit unit, VehicleBehaviour targetVehicle, bool clearGunLos)
    {
        try
        {
            var cmd = unit.Commander;
            if (cmd.WasCollected) return;

            var fovBuf = cmd.fieldOfVisionTargets;
            if (fovBuf != null && !fovBuf.WasCollected && unit.OriginalFieldOfVision < 0f)
            {
                float orig = fovBuf.FieldOfVision;
                unit.OriginalFieldOfVision = (float.IsFinite(orig) && orig > 5f) ? orig : 90f;
            }

            var obsPos = cmd.observerTransform != null ? cmd.observerTransform.position : unit.Tank.Position + Vector3.up * 2.0f;
            var toTarget = (targetVehicle.Position + Vector3.up * 1.35f) - obsPos;
            if (toTarget.sqrMagnitude <= 0.25f) return;
            var dir = toTarget.normalized;

            bool alreadyAcquired = false;
            bool competingWrongTarget = false;
            if (cmd.gunLayers is { Length: > 0 } layers)
            {
                var findTask = layers[0]?.CurrentTask?.TryCast<FindAndAimAtTargetGunLayerTask>();
                if (findTask != null && !findTask.WasCollected)
                {
                    var acq = findTask.aquiredTarget;
                    if (acq.Valid)
                    {
                        if (EntityID.FilterMatch(acq, targetVehicle.ID))
                            alreadyAcquired = true;
                        else if (clearGunLos)
                            competingWrongTarget = true;
                    }
                }
            }

            // Steer ViewDirectionController onto our selected target while not yet acquired; once native GunLayerAI
            // locks onto targetVehicle.ID, hand smoothly back to native State.Targeting so 60 Hz tracking runs freely!
            var vdc = cmd.viewDirectionController;
            if (vdc != null && !vdc.WasCollected)
            {
                vdc.PrimaryTarget = targetVehicle.ID;
                vdc.lookDirection = dir;
                if (!alreadyAcquired)
                {
                    vdc.currentState = ViewDirectionController.State.Idle;
                    unit.SteeredViewController = true;
                }
                else if (vdc.currentState == ViewDirectionController.State.Idle)
                {
                    vdc.SetState(ViewDirectionController.State.Targeting);
                    unit.SteeredViewController = false;
                }
            }

            if (fovBuf != null && !fovBuf.WasCollected && unit.OriginalFieldOfVision > 0f)
            {
                // Narrow spotlight when a closer hill-blocked enemy inside the cone competes for prioritizedTargets[0].
                float desiredFov = competingWrongTarget ? 18f : unit.OriginalFieldOfVision;
                if (MathF.Abs(fovBuf.FieldOfVision - desiredFov) > 0.5f)
                    fovBuf.FieldOfVision = desiredFov;
            }
        }
        catch { }
    }

    private static void RestoreCommanderAttention(ManagedUnit unit)
    {
        try
        {
            var cmd = unit.Commander;
            if (cmd.WasCollected) return;

            var fovBuf = cmd.fieldOfVisionTargets;
            if (fovBuf != null && !fovBuf.WasCollected && unit.OriginalFieldOfVision > 0f
                && MathF.Abs(fovBuf.FieldOfVision - unit.OriginalFieldOfVision) > 0.5f)
            {
                fovBuf.FieldOfVision = unit.OriginalFieldOfVision;
            }

            if (unit.SteeredViewController)
            {
                unit.SteeredViewController = false;
                var vdc = cmd.viewDirectionController;
                if (vdc != null && !vdc.WasCollected && vdc.currentState == ViewDirectionController.State.Idle)
                    vdc.SetState(ViewDirectionController.State.Scanning);
            }
        }
        catch { }
    }

    private static void GetTargetArmorEstimate(VehicleBehaviour target, out float frontMm, out float sideMm, out float gunCalMm)
    {
        if (unitsByTank.TryGetValue(target.Pointer, out var known))
        {
            frontMm = MathF.Max(known.State.Specs.FrontHullEffectiveMm, known.State.Specs.FrontTurretEffectiveMm * 0.85f);
            sideMm = known.State.Specs.SideHullEffectiveMm;
            gunCalMm = known.State.Specs.MainGunCaliberMm;
            return;
        }

        // Player vehicle: cache-free quick estimate from mass, or scan once.
        float tons = 30f;
        try { if (target.Rigidbody != null) tons = Math.Clamp(target.Rigidbody.mass / 1000f, 3f, 200f); } catch { }
        frontMm = Math.Clamp(tons * 2.8f, 20f, 350f);
        sideMm = Math.Clamp(tons * 1.1f, 15f, 120f);
        gunCalMm = Math.Clamp(tons * 2.2f, 20f, 130f);
    }

    private static Cannon? FindMainCannon(VehicleBehaviour tank)
    {
        Cannon? best = null;
        float bestCal = 0f;
        try
        {
            var items = tank.VehicleInfo?.TryCast<Vehicle>()?.ObjectReader?.Items;
            if (items == null) return null;
            int count = BridgeReflection.ReadIl2CppCount(items);
            for (int i = 0; i < count; i++)
            {
                var comps = items[i]?.Components;
                int cc = BridgeReflection.ReadIl2CppCount(comps);
                for (int j = 0; j < cc; j++)
                {
                    var c = comps![j]?.TryCast<Cannon>();
                    if (c?.Blueprint == null) continue;
                    float cal = c.Blueprint.Caliber;
                    if (cal > bestCal) { bestCal = cal; best = c; }
                }
            }
        }
        catch { }
        return best;
    }

    private static float EstimateGunHeight(VehicleBehaviour tank, CommanderAI cmd)
    {
        try
        {
            var g = cmd.gunners != null && cmd.gunners.Length > 0 ? cmd.gunners[0]?.Gunner : null;
            if (g != null && g.Functioning)
            {
                float h = g.FirePosition.y - tank.Position.y;
                if (float.IsFinite(h) && h >= 0.45f && h <= 3.8f) return h;
            }
        }
        catch { }
        return 1.65f;
    }

    private static Vector3 ResolveGunWorldOrigin(ManagedUnit unit, Vector3 tankPos)
    {
        try
        {
            var g = unit.Commander.gunners != null && unit.Commander.gunners.Length > 0 ? unit.Commander.gunners[0]?.Gunner : null;
            if (g != null && g.Functioning)
            {
                var fp = g.FirePosition;
                if (float.IsFinite(fp.x) && float.IsFinite(fp.y) && float.IsFinite(fp.z)
                    && fp.y - tankPos.y >= 0.35f && fp.y - tankPos.y <= 4.2f)
                    return fp;
            }
        }
        catch { }
        return tankPos + Vector3.up * unit.GunHeightAboveGround;
    }

    private static void UpdatePreAims(ManagedUnit unit, Vector3 worldTarget)
    {
        if (unit.PreAimFailed || unit.YieldedToManual) return;
        try
        {
            var dir = worldTarget - unit.Tank.Position;
            dir.y = 0f;
            if (dir.sqrMagnitude < 1f) return;
            dir.Normalize();

            for (int i = unit.PreAims.Count - 1; i >= 0; i--)
            {
                var (layer, task) = unit.PreAims[i];
                if (layer.WasCollected || task.WasCollected || task.Finished || task.CancellationRequested
                    || (layer.CurrentTask != null && layer.CurrentTask.Pointer != task.Pointer))
                {
                    if (!task.WasCollected) task.Finished = true;
                    unit.PreAims.RemoveAt(i);
                }
                else task.AimDirection = dir;
            }

            var layers = unit.Commander.gunLayers;
            if (layers == null) return;
            for (int i = 0; i < layers.Length; i++)
            {
                var layer = layers[i];
                if (layer == null || layer.WasCollected || layer.CurrentTask != null
                    || unit.PreAims.Any(p => p.Layer.Pointer == layer.Pointer))
                    continue;
                var task = new AimAtDirectionTask(dir, 0f) { Priority = AITask.NeutralPriority };
                unit.PreAims.Add((layer, task));
                layer.PushTask(task);
            }
        }
        catch
        {
            ReleasePreAims(unit);
            unit.PreAimFailed = true;
        }
    }

    private static void ReleasePreAims(ManagedUnit unit)
    {
        for (int i = 0; i < unit.PreAims.Count; i++)
        {
            try
            {
                var (layer, task) = unit.PreAims[i];
                if (!task.WasCollected) task.Finished = true;
                if (!layer.WasCollected) layer.taskStack?.ClearEndedTasks();
            }
            catch { }
        }
        unit.PreAims.Clear();
    }

    private static void ReleaseMoveTask(ManagedUnit unit)
    {
        try
        {
            if (unit.ActiveMoveTask is { WasCollected: false })
                unit.ActiveMoveTask.Finished = true;
        }
        catch { }
        unit.ActiveMoveTask = null;
    }

    private static void ReleaseRecoveryTask(ManagedUnit unit)
    {
        try
        {
            if (unit.RecoveryTask is { WasCollected: false })
                unit.RecoveryTask.Finished = true;
        }
        catch { }
        unit.RecoveryTask = null;
    }

    private static void ReleaseStationaryTasks(ManagedUnit unit)
    {
        try
        {
            if (unit.HoldTask is { WasCollected: false }) unit.HoldTask.Finished = true;
            if (unit.AngleOrFaceTask is { WasCollected: false }) unit.AngleOrFaceTask.Finished = true;
        }
        catch { }
        unit.HoldTask = null;
        unit.AngleOrFaceTask = null;
    }

    private static bool IsAlignedBarrelHittingTerrain(ManagedUnit unit, VehicleBehaviour targetVehicle)
    {
        try
        {
            Vector3 barrelFwd = default;
            bool hasBarrelFwd = false;

            var gunners = unit.Commander.gunners;
            if (gunners is { Length: > 0 })
            {
                var wgo = gunners[0]?.Gunner?.WeaponGameObject;
                if (wgo != null && !wgo.WasCollected)
                {
                    barrelFwd = wgo.transform.forward;
                    hasBarrelFwd = true;
                }
            }

            if (!hasBarrelFwd && unit.MainCannon != null && !unit.MainCannon.WasCollected)
            {
                barrelFwd = unit.MainCannon.transform.forward;
                hasBarrelFwd = true;
            }

            if (!hasBarrelFwd)
                return false;

            var tankPos = unit.Tank.Position;
            var targetPos = targetVehicle.Position;
            var toTargetXZ = new Vector3(targetPos.x - tankPos.x, 0f, targetPos.z - tankPos.z);
            var barrelXZ = new Vector3(barrelFwd.x, 0f, barrelFwd.z);
            if (toTargetXZ.sqrMagnitude < 4f || barrelXZ.sqrMagnitude < 1e-4f)
                return false;

            // Only evaluate live barrel clearance once the turret is horizontally pointed near the target (<= 14 deg),
            // so traversing away from an adjacent hill never causes a false block before alignment.
            if (Vector3.Angle(barrelXZ, toTargetXZ) > 14f)
                return false;

            var gunOrigin = ResolveGunWorldOrigin(unit, tankPos);
            float dist = Vector3.Distance(gunOrigin, targetPos);
            return terrainProbe.IsBarrelRayBlockedByEnvironment(unit.Tank, gunOrigin, barrelFwd, targetVehicle, dist);
        }
        catch
        {
            return false;
        }
    }

    private static void ApplyGunnerTriggerGate(ManagedUnit unit, bool suppressTrigger)
    {
        try
        {
            var gunners = unit.Commander.gunners;
            if (gunners == null) return;
            int count = Math.Min(gunners.Length, 16);

            if (suppressTrigger)
            {
                for (int i = 0; i < count; i++)
                {
                    var gAi = gunners[i];
                    if (gAi == null || gAi.WasCollected) continue;

                    var cur = gAi.currentTask;
                    if (cur != null && !cur.WasCollected)
                    {
                        unit.SuspendedGunnerTasks[gAi.Pointer] = cur;
                        gAi.ClearTask();
                    }

                    var gunnerCtrl = gAi.Gunner;
                    if (gunnerCtrl != null && gunnerCtrl.Firing)
                        gunnerCtrl.Firing = false;
                }
            }
            else
            {
                for (int i = 0; i < count; i++)
                {
                    var gAi = gunners[i];
                    if (gAi == null || gAi.WasCollected) continue;

                    if (unit.SuspendedGunnerTasks.TryGetValue(gAi.Pointer, out var saved))
                    {
                        unit.SuspendedGunnerTasks.Remove(gAi.Pointer);
                        if (gAi.currentTask == null
                            && saved is { WasCollected: false, Finished: false, CancellationRequested: false })
                        {
                            gAi.currentTask = saved;
                        }
                    }
                }
            }
        }
        catch { }
    }

    private static bool HasAnyEmptyGunnerTask(CommanderAI cmd)
    {
        try
        {
            var gunners = cmd.gunners;
            if (gunners == null || gunners.Length == 0) return false;
            int count = Math.Min(gunners.Length, 16);
            for (int i = 0; i < count; i++)
            {
                var gAi = gunners[i];
                if (gAi == null || gAi.WasCollected) continue;
                var ctrl = gAi.Gunner;
                if (ctrl != null && ctrl.Functioning && gAi.currentTask == null)
                    return true;
            }
            return false;
        }
        catch
        {
            return false;
        }
    }

    private static void ClearActiveGunnerTasks(CommanderAI cmd)
    {
        try
        {
            var gunners = cmd.gunners;
            if (gunners == null) return;
            int count = Math.Min(gunners.Length, 16);
            for (int i = 0; i < count; i++)
            {
                var gAi = gunners[i];
                if (gAi == null || gAi.WasCollected) continue;
                gAi.ClearTask();
                var ctrl = gAi.Gunner;
                if (ctrl != null && ctrl.Firing)
                    ctrl.Firing = false;
            }
        }
        catch { }
    }

    private static void CancelAttackIfActive(ManagedUnit unit)
    {
        try
        {
            var cts = unit.Commander.attackOrderCts;
            if (cts is { WasCollected: false, IsCancellationRequested: false }) cts.Cancel();
        }
        catch { }
        unit.SuspendedGunnerTasks.Clear();
        ClearActiveGunnerTasks(unit.Commander);
        unit.LastAttackTargetKey = 0;
        unit.LastAttackTeamByte = 255;
    }

    private static void CancelMoveChannel(CommanderAI cmd)
    {
        try
        {
            var cts = cmd.oneOffMoveOrderCts;
            if (cts is { WasCollected: false, IsCancellationRequested: false }) cts.Cancel();
        }
        catch { }
    }

    private static bool SendOrder(ManagedUnit unit, Order order)
    {
        if (unit.YieldedToManual || unit.Tank.ControlType == ControlType.Player) return false;
        var receiver = unit.Tank.OrderReciever;
        if (receiver == null || !receiver.CanReceiveOrder) return false;

        issuingCommanderPtr = unit.Commander.Pointer;
        issuingOrderPtr = order.Pointer;
        try
        {
            receiver.Order(order);
            return true;
        }
        catch (Exception ex)
        {
            Plugin.Detail($"[TacticalAI] Order skipped for '{unit.State.Specs.DesignName}': {ex.Message}");
            return false;
        }
        finally
        {
            issuingCommanderPtr = IntPtr.Zero;
            issuingOrderPtr = IntPtr.Zero;
        }
    }

    private static void YieldUnitToManual(ManagedUnit unit, string reason)
    {
        CleanupUnitTasks(unit, restoreFireMode: true);
        unit.YieldedToManual = true;
        unitsByDriver.Clear();
        Plugin.Info($"[TacticalAI] Friendly '{unit.State.Specs.DesignName}' yielded to {reason}.");
    }

    private static void CleanupUnitTasks(ManagedUnit unit, bool restoreFireMode)
    {
        if (restoreFireMode)
            ApplyGunnerTriggerGate(unit, suppressTrigger: false);
        unit.SuspendedGunnerTasks.Clear();
        RestoreCommanderAttention(unit);
        ReleasePreAims(unit);
        ReleaseMoveTask(unit);
        ReleaseRecoveryTask(unit);
        ReleaseStationaryTasks(unit);
        if (unit.AngleAnchorObj != null)
        {
            UObject.Destroy(unit.AngleAnchorObj);
            unit.AngleAnchorObj = null;
        }
        if (restoreFireMode)
            SetFireModeSafe(unit.Commander, FireMode.FireAtWill);
    }

    private static void ReleaseAllUnits()
    {
        foreach (var u in unitsByTank.Values)
            CleanupUnitTasks(u, restoreFireMode: true);
        unitsByTank.Clear();
        unitsByCommander.Clear();
        unitsByDriver.Clear();
    }

    private static void ResetSession()
    {
        ReleaseAllUnits();
        BallisticsBridge.RestoreSessionOverrides();
        cannonsByTank.Clear();
        manualCommanders.Clear();
        terrainProbe.ClearCache();
        foreach (var probe in elevatedObserverProbes.Values)
            if (probe != null) UObject.Destroy(probe);
        elevatedObserverProbes.Clear();
        activeModePtr = IntPtr.Zero;
    }

    private static void LogBattleSummary()
    {
        int allies = unitsByTank.Values.Count(u => u.State.Friendly && !u.YieldedToManual);
        int enemies = unitsByTank.Values.Count(u => !u.State.Friendly);
        int manual = unitsByTank.Values.Count(u => u.YieldedToManual);
        int engaging = unitsByTank.Values.Count(u => !u.YieldedToManual && u.LastAttackTargetKey != 0);
        int shots = unitsByTank.Values.Sum(u => u.State.TotalShotsFired);
        Plugin.Detail($"[TacticalAI] Summary: enemies={enemies}, allies={allies}, manual={manual}, engaging={engaging}, shotsFired={shots}.");
    }

    private static string ReadTargetName(VehicleBehaviour target)
    {
        if (unitsByTank.TryGetValue(target.Pointer, out var known))
            return known.State.Specs.DesignName;
        try
        {
            var name = target.VehicleInfo?.TryCast<Vehicle>()?.DesignInfo?.Name;
            if (!string.IsNullOrWhiteSpace(name)) return name.Trim();
        }
        catch { }
        return target.ControlType == ControlType.Player ? "Player" : "Target";
    }

    private static void SetFireModeSafe(CommanderAI cmd, FireMode desired)
    {
        try
        {
            if (!cmd.WasCollected && cmd.FireMode != desired)
                cmd.FireMode = desired;
        }
        catch { }
    }

    private static float ReadHorizontalSpeed(CommanderAI cmd)
    {
        try
        {
            var vel = cmd.driver?.body?.linearVelocity;
            if (vel == null) return 0f;
            return MathF.Sqrt(vel.Value.x * vel.Value.x + vel.Value.z * vel.Value.z);
        }
        catch { return 0f; }
    }

    private static bool SeesTarget(CommanderAI cmd, EntityID targetId)
    {
        try
        {
            var buf = cmd.visibleTargets;
            var arr = buf?.visible;
            if (buf == null || arr == null) return false;
            int count = Math.Min(buf.visibleCount, arr.Length);
            for (int i = 0; i < count; i++)
            {
                var item = arr[i];
                if (item != null && item.Valid && EntityID.FilterMatch(item.EntityID, targetId))
                    return true;
            }
        }
        catch { }
        return false;
    }

    private static bool IsTankUsable(VehicleBehaviour? tank)
    {
        if (tank == null || tank.Pointer == IntPtr.Zero || tank.WasCollected) return false;
        try
        {
            if (!tank.gameObject.activeInHierarchy || !tank.enabled) return false;
            var flags = tank.Flags;
            if ((flags & VehicleFlags.Enabled) == 0 || (flags & (VehicleFlags.Mobile | VehicleFlags.Armed)) == 0)
                return false;
            if (!tank.TryGetModule<VehicleCrewWorkspaceModule>(out var crewMod) || crewMod?.operators == null)
                return true;
            bool readable = crewMod.operators.Count > 0;
            for (int i = 0; i < crewMod.operators.Count; i++)
            {
                var op = crewMod.operators[i]?.internalOperator;
                if (op == null) { readable = false; continue; }
                float h = op.HealthFraction;
                if (!float.IsFinite(h)) { readable = false; continue; }
                if (h > 0f) return true;
            }
            return !readable;
        }
        catch { return true; }
    }

    private static Numerics.Vector2 ToXZ(Vector3 v) => new(v.x, v.z);

    private static Numerics.Vector2 ToForwardXZ(Vector3 fwd)
    {
        var xz = new Numerics.Vector2(fwd.x, fwd.z);
        float lenSq = xz.LengthSquared();
        return lenSq > 1e-4f ? xz / MathF.Sqrt(lenSq) : new Numerics.Vector2(0f, 1f);
    }

    private static Numerics.Vector2 SafeNorm(Numerics.Vector2 v, Numerics.Vector2 fallback)
    {
        float sq = v.LengthSquared();
        return sq > 1e-4f ? v / MathF.Sqrt(sq) : fallback;
    }

    private static float Vector2Distance(Numerics.Vector2 a, Numerics.Vector2 b) => Numerics.Vector2.Distance(a, b);
}

public sealed class TacticalAiHost : MonoBehaviour
{
    public TacticalAiHost(IntPtr pointer) : base(pointer) { }

    public void Update()
    {
        TacticalAiController.ResetFrameBudget();
        TacticalAiController.Tick();
    }
}
