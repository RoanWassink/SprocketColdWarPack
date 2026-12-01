using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using BepInEx.Configuration;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes;
using Sprocket;
using Sprocket.ArtificialIntelligence;
using Sprocket.ContinuousTracks;
using Sprocket.Vehicles;
using Sprocket.Vehicles.Cannons;
using Sprocket.Vehicles.Control;
using Sprocket.Vehicles.PlateStructures;
using Sprocket.Vehicles.Tracks;
using Sprocket.Vehicles.Turrets;
using Sprocket.Vehicles.Weapons;
using Sprocket.WeaponFramework;
using UnityEngine;

namespace SprocketTacticalAI;

/// <summary>
/// Shared reflection helpers with one-time resolution and fail-closed exception safety.
/// </summary>
internal static class BridgeReflection
{
    internal static Type? FindType(string fullName)
    {
        try
        {
            foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
            {
                var t = asm.GetType(fullName, throwOnError: false);
                if (t != null) return t;
            }
        }
        catch { }
        return null;
    }

    internal static int ReadIl2CppCount<T>(Il2CppSystem.Collections.Generic.IReadOnlyList<T>? list)
    {
        if (list == null) return 0;
        try { return list.Cast<Il2CppSystem.Collections.Generic.IReadOnlyCollection<T>>().Count; }
        catch { return 0; }
    }
}

/// <summary>
/// Reflection bridge to <c>SprocketAIOrders</c>.
/// Checks <c>SprocketAIOrders.OrdersHost.Current.owned</c> so manual player orders (F9 / M) always win.
/// </summary>
public static class AiOrdersBridge
{
    private static bool resolved;
    private static FieldInfo? currentField;
    private static FieldInfo? stoppedField;
    private static FieldInfo? ownedField;

    private static void EnsureResolved()
    {
        if (resolved) return;
        resolved = true;
        try
        {
            var hostType = BridgeReflection.FindType("SprocketAIOrders.OrdersHost");
            if (hostType == null) return;
            const BindingFlags anyStatic = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
            const BindingFlags anyInstance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
            currentField = hostType.GetField("Current", anyStatic);
            stoppedField = hostType.GetField("Stopped", anyStatic);
            ownedField = hostType.GetField("owned", anyInstance);
        }
        catch { }
    }

    /// <summary>
    /// Returns true if <paramref name="tankPointer"/> is currently claimed by <c>SprocketAIOrders</c>.
    /// </summary>
    public static bool IsOwnedByAiOrders(IntPtr tankPointer)
    {
        if (tankPointer == IntPtr.Zero) return false;
        try
        {
            EnsureResolved();
            if (currentField == null || ownedField == null) return false;
            if (stoppedField?.GetValue(null) is bool stopped && stopped) return false;

            var host = currentField.GetValue(null);
            if (host == null) return false;

            if (ownedField.GetValue(host) is IDictionary dict)
                return dict.Contains(tankPointer);
        }
        catch { }
        return false;
    }
}

/// <summary>
/// Reflection bridge to <c>SprocketExpedition.Game</c>.
/// Coordinates session ownership, <c>CampaignEnemyHunt</c> suppression, Boss character compatibility,
/// <c>CampaignElevatedVision</c> observation, and <c>CampaignTestPool.Ledger</c> contact reporting.
/// </summary>
public static class ExpeditionBridge
{
    private static bool resolved;

    // CampaignNativeFlow
    private static PropertyInfo? ownsSessionProp;
    private static PropertyInfo? isTransferringProp;

    // CampaignEnemyHunt
    private static FieldInfo? huntFaultedField;
    private static MethodInfo? pauseForNativeMethod;
    private static MethodInfo? visionTankMethod;
    private static FieldInfo? bossPointerField;

    // CampaignBossTactics
    private static PropertyInfo? bossEnabledProp;
    private static PropertyInfo? bossTankNameProp;
    private static PropertyInfo? bossPreparedCharProp;
    private static MethodInfo? bossExactEnemyNameMethod;

    // CampaignElevatedVision
    private static MethodInfo? observePlayerMethod;
    private static PropertyInfo? elevatedVisionEnabledEntryProp;
    private static FieldInfo? elevatedVisionHeightField;
    private static MethodInfo? observerYMethod;

    // CampaignTestPool.Ledger
    private static FieldInfo? ledgerField;
    private static PropertyInfo? ledgerActiveProp;
    private static MethodInfo? ledgerClaimedMethod;
    private static MethodInfo? ledgerContactMethod;

    private static void EnsureResolved()
    {
        if (resolved) return;
        resolved = true;
        try
        {
            const BindingFlags anyStatic = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
            const BindingFlags anyInstance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

            var flowType = BridgeReflection.FindType("SprocketExpedition.Game.CampaignNativeFlow");
            if (flowType != null)
            {
                ownsSessionProp = flowType.GetProperty("OwnsSession", anyStatic);
                isTransferringProp = flowType.GetProperty("IsTransferring", anyStatic);
            }

            var huntType = BridgeReflection.FindType("SprocketExpedition.Game.CampaignEnemyHunt");
            if (huntType != null)
            {
                huntFaultedField = huntType.GetField("faulted", anyStatic);
                pauseForNativeMethod = huntType.GetMethod("PauseForNative", anyStatic, null, new[] { typeof(string) }, null);
                visionTankMethod = huntType.GetMethod("VisionTank", anyStatic, null, new[] { typeof(CommanderAI) }, null);
                bossPointerField = huntType.GetField("bossPointer", anyStatic);
            }

            var bossType = BridgeReflection.FindType("SprocketExpedition.Game.CampaignBossTactics");
            if (bossType != null)
            {
                bossEnabledProp = bossType.GetProperty("Enabled", anyStatic);
                bossTankNameProp = bossType.GetProperty("NativeTankName", anyStatic);
                bossPreparedCharProp = bossType.GetProperty("PreparedCharacter", anyStatic);
                bossExactEnemyNameMethod = bossType.GetMethod("ExactEnemyName", anyStatic, null, new[] { typeof(string), typeof(bool) }, null);
            }

            var visionType = BridgeReflection.FindType("SprocketExpedition.Game.CampaignElevatedVision");
            if (visionType != null)
            {
                observePlayerMethod = visionType.GetMethod("ObservePlayer", anyStatic, null, new[] { typeof(VehicleBehaviour) }, null);
                elevatedVisionEnabledEntryProp = visionType.GetProperty("EnabledEntry", anyStatic);
                elevatedVisionHeightField = visionType.GetField("height", anyStatic);
                var heightPolicyType = elevatedVisionHeightField?.FieldType
                    ?? BridgeReflection.FindType("SprocketExpedition.Game.CampaignVisionHeightPolicy");
                observerYMethod = heightPolicyType?.GetMethod("ObserverY", anyInstance, null, new[] { typeof(float), typeof(float) }, null);
            }

            var testPoolType = BridgeReflection.FindType("SprocketExpedition.Game.CampaignTestPool");
            if (testPoolType != null)
            {
                ledgerField = testPoolType.GetField("Ledger", anyStatic);
                var ledgerType = ledgerField?.FieldType
                    ?? BridgeReflection.FindType("SprocketExpedition.Game.CampaignTestPool+ContactLedger");
                if (ledgerType != null)
                {
                    ledgerActiveProp = ledgerType.GetProperty("Active", anyInstance);
                    ledgerClaimedMethod = ledgerType.GetMethod("Claimed", anyInstance, null, new[] { typeof(string) }, null);
                    ledgerContactMethod = ledgerType.GetMethod("Contact", anyInstance, null, new[] { typeof(string) }, null);
                }
            }
        }
        catch { }
    }

    public static bool IsExpeditionLoaded
    {
        get
        {
            EnsureResolved();
            return ownsSessionProp != null;
        }
    }

    /// <summary>
    /// Returns true when <c>SprocketExpedition.Game</c> owns the current session and is not mid-scene-transfer.
    /// </summary>
    public static bool IsInActiveExpeditionSession()
    {
        try
        {
            EnsureResolved();
            if (ownsSessionProp == null) return false;
            bool owns = ownsSessionProp.GetValue(null) is bool b && b;
            if (!owns) return false;
            if (isTransferringProp?.GetValue(null) is bool transferring && transferring) return false;
            return true;
        }
        catch { return false; }
    }

    /// <summary>
    /// Cleanly pauses Expedition's <c>CampaignEnemyHunt</c> generic order loop (calling its built-in
    /// <c>PauseForNative</c> once) when <c>SprocketTacticalAI</c> owns Expedition battles, without mutating
    /// Expedition's saved <c>.cfg</c>.
    /// </summary>
    public static bool TryPauseGenericEnemyHunt(string reason = "SprocketTacticalAI active")
    {
        try
        {
            EnsureResolved();
            if (!IsInActiveExpeditionSession() || huntFaultedField == null || pauseForNativeMethod == null)
                return false;
            if (huntFaultedField.GetValue(null) is bool alreadyPaused && alreadyPaused)
                return true;

            pauseForNativeMethod.Invoke(null, new object[] { reason });
            return true;
        }
        catch { return false; }
    }

    /// <summary>
    /// Reads the currently prepared Expedition Boss character and exact native tank design name.
    /// </summary>
    public static ExpeditionBossKind GetPreparedBoss(out string nativeTankName)
    {
        nativeTankName = string.Empty;
        try
        {
            EnsureResolved();
            if (bossEnabledProp == null || bossTankNameProp == null || bossPreparedCharProp == null)
                return ExpeditionBossKind.None;
            if (bossEnabledProp.GetValue(null) is not bool enabled || !enabled)
                return ExpeditionBossKind.None;

            nativeTankName = bossTankNameProp.GetValue(null) as string ?? string.Empty;
            var rawChar = bossPreparedCharProp.GetValue(null)?.ToString();
            return BridgePolicies.ParseBossKind(rawChar);
        }
        catch
        {
            nativeTankName = string.Empty;
            return ExpeditionBossKind.None;
        }
    }

    /// <summary>
    /// Evaluates Expedition Boss compatibility for one vehicle in battle.
    /// Matches either Expedition's resolved <c>bossPointer</c> or <c>CampaignBossTactics.ExactEnemyName</c>.
    /// </summary>
    public static BossTacticalGuidance InspectBossGuidance(VehicleBehaviour? tank, bool isFriendly)
    {
        try
        {
            EnsureResolved();
            if (tank == null || tank.WasCollected || isFriendly || !IsInActiveExpeditionSession())
                return BridgePolicies.EvaluateBossPolicy(ExpeditionBossKind.None, false, false);

            var preparedKind = GetPreparedBoss(out _);
            if (preparedKind == ExpeditionBossKind.None)
                return BridgePolicies.EvaluateBossPolicy(ExpeditionBossKind.None, false, false);

            bool isBossUnit = false;
            if (bossPointerField?.GetValue(null) is IntPtr resolvedPtr && resolvedPtr != IntPtr.Zero)
            {
                isBossUnit = resolvedPtr == tank.Pointer;
            }
            else if (bossExactEnemyNameMethod != null)
            {
                string? designName = null;
                try { designName = tank.VehicleInfo?.TryCast<Vehicle>()?.DesignInfo?.Name; } catch { }
                if (!string.IsNullOrWhiteSpace(designName))
                    isBossUnit = bossExactEnemyNameMethod.Invoke(null, new object?[] { designName, true }) is bool m && m;
            }

            return BridgePolicies.EvaluateBossPolicy(preparedKind, isBossUnit, isBossEscort: !isBossUnit);
        }
        catch
        {
            return BridgePolicies.EvaluateBossPolicy(ExpeditionBossKind.None, false, false);
        }
    }

    /// <summary>
    /// Keeps Expedition's third-person camera height sampler fed with the current player hull when TacticalAI owns the battle.
    /// </summary>
    public static void ObservePlayerForElevatedVision(VehicleBehaviour? controlledPlayer)
    {
        if (controlledPlayer == null) return;
        try
        {
            EnsureResolved();
            if (!IsInActiveExpeditionSession()) return;
            observePlayerMethod?.Invoke(null, new object?[] { controlledPlayer });
        }
        catch { }
    }

    /// <summary>
    /// Computes the elevated observer Y coordinate from Expedition's <c>CampaignElevatedVision</c> policy
    /// so AI commanders retain third-person camera spotting height even when <c>CampaignEnemyHunt</c> is paused.
    /// </summary>
    public static bool TryGetElevatedObserverY(float nativeEyeY, float hullY, out float observerY)
    {
        observerY = nativeEyeY;
        try
        {
            EnsureResolved();
            if (!IsInActiveExpeditionSession()) return false;
            if (elevatedVisionEnabledEntryProp?.GetValue(null) is ConfigEntry<bool> entry && !entry.Value)
                return false;

            var heightObj = elevatedVisionHeightField?.GetValue(null);
            if (heightObj == null || observerYMethod == null) return false;

            if (observerYMethod.Invoke(heightObj, new object[] { nativeEyeY, hullY }) is float computed
                && BridgePolicies.ShouldSubstituteElevatedObserverY(nativeEyeY, computed))
            {
                observerY = computed;
                return true;
            }
        }
        catch { }
        return false;
    }

    /// <summary>
    /// Returns true if Expedition's own <c>CampaignEnemyHunt.VisionTank</c> still recognizes <paramref name="commander"/>.
    /// </summary>
    public static bool IsExpeditionVisionTank(CommanderAI? commander)
    {
        if (commander == null) return false;
        try
        {
            EnsureResolved();
            return visionTankMethod?.Invoke(null, new object?[] { commander }) != null;
        }
        catch { return false; }
    }

    /// <summary>
    /// Reports claimed enemy designs to Expedition's <c>CampaignTestPool.Ledger</c> when test-pool mode is active.
    /// </summary>
    public static void NotifyTestPoolClaimed(string? designName)
    {
        if (string.IsNullOrWhiteSpace(designName)) return;
        try
        {
            EnsureResolved();
            var ledger = ledgerField?.GetValue(null);
            if (ledger == null) return;
            if (ledgerActiveProp?.GetValue(ledger) is not bool active || !active) return;
            ledgerClaimedMethod?.Invoke(ledger, new object?[] { designName });
        }
        catch { }
    }

    /// <summary>
    /// Reports engaged enemy designs to Expedition's <c>CampaignTestPool.Ledger</c> when test-pool mode is active.
    /// </summary>
    public static void NotifyTestPoolContact(string? designName)
    {
        if (string.IsNullOrWhiteSpace(designName)) return;
        try
        {
            EnsureResolved();
            var ledger = ledgerField?.GetValue(null);
            if (ledger == null) return;
            if (ledgerActiveProp?.GetValue(ledger) is not bool active || !active) return;
            ledgerContactMethod?.Invoke(ledger, new object?[] { designName });
        }
        catch { }
    }
}

/// <summary>
/// Reflection bridge to <c>SprocketExpandedBallistics</c>:
/// inspects ATGMs, mixed ammo, composite/ERA extra armor, active missiles in flight,
/// and steers next-load shell preference via <c>RuntimeAmmoLoadout.Switched</c>.
/// </summary>
public static class BallisticsBridge
{
    private static bool resolved;

    // BallisticsAmmoApi & BallisticsAmmoState
    private static MethodInfo? tryGetStateMethod;
    private static PropertyInfo? stateHasCarriedMixProp;
    private static PropertyInfo? stateNextProfileIdProp;
    private static PropertyInfo? stateRoundsProp;
    private static PropertyInfo? stateFrozenProp;
    private static PropertyInfo? roundProfileIdProp;
    private static PropertyInfo? roundCodeProp;
    private static PropertyInfo? roundLabelProp;
    private static PropertyInfo? roundCountProp;

    // RuntimeAmmoLoadout & AmmoLoadoutApi (AI mix inspection, steering & blueprint-error healing)
    private static FieldInfo? switchedField;
    private static FieldInfo? loadoutsField;
    private static FieldInfo? distributionsField;
    private static FieldInfo? waitedField;
    private static MethodInfo? waitedRemoveMethod;
    private static FieldInfo? failedConsumptionsField;
    private static Type? loadoutEntryType;
    private static ConstructorInfo? loadoutEntryCtor;
    private static PropertyInfo? loadoutEntryProfileProp;
    private static PropertyInfo? loadoutEntryCountProp;
    private static FieldInfo? distFrozenField;
    private static FieldInfo? distFailureReasonField;
    private static FieldInfo? distStoresField;
    private static MethodInfo? allowedMixProfileMethod;
    private static MethodInfo? carouselCapMethod;
    private static MethodInfo? scanRacksMethod;
    private static PropertyInfo? rackInfoRackProp;
    private static MethodInfo? conservativeRackCapMethod;
    private static MethodInfo? holdsRoundMethod;
    private static MethodInfo? rollbackStoresMethod;
    private static MethodInfo? prepareRequestMethod;

    // RuntimeAtgmLauncher & RuntimeAtgm & RuntimeShellSelection
    private static MethodInfo? isLauncherMethod;
    private static FieldInfo? flightsField;
    private static FieldInfo? flightVehicleField;
    private static MethodInfo? cannonProfileMethod;
    private static PropertyInfo? profilesCatalogProp;
    private static FieldInfo? selectionsField;
    private static MethodInfo? setDesignSelectionMethod;
    private static PropertyInfo? profileIdProp;
    private static PropertyInfo? profileLabelProp;
    private static PropertyInfo? profileBehaviorProp;
    private static PropertyInfo? profileArchivedProp;

    // Session-scoped backups so Designer blueprints are never permanently altered
    private static readonly Dictionary<IntPtr, object?> savedBlueprintLoadouts = new();
    private static readonly Dictionary<IntPtr, (bool Existed, object? Value)> savedShellSelections = new();
    private static readonly HashSet<(IntPtr Vehicle, int Vuid)> retriedFrozenCannons = new();
    private static readonly HashSet<(IntPtr Vehicle, int Vuid)> loggedRepairs = new();

    // Armour / Composite / ERA inspection
    private static MethodInfo? isCompositePlateMethod;
    private static MethodInfo? placedEraIsSpentMethod;
    private static PropertyInfo? snapshotProp;
    private static PropertyInfo? snapshotBindingsProp;
    private static MethodInfo? bindingsTryGetCassetteMethod;
    private static FieldInfo? compositeDepthMmField;
    private static PropertyInfo? compositeCurrentProp;
    private static MethodInfo? compositeEquivMmMethod;

    private static void EnsureResolved()
    {
        if (resolved) return;
        resolved = true;
        try
        {
            const BindingFlags anyStatic = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
            const BindingFlags anyInstance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

            var apiType = BridgeReflection.FindType("SprocketExpandedBallistics.BallisticsAmmoApi");
            var stateType = BridgeReflection.FindType("SprocketExpandedBallistics.BallisticsAmmoState");
            var roundType = BridgeReflection.FindType("SprocketExpandedBallistics.BallisticsAmmoRound");
            if (apiType != null && stateType != null && roundType != null)
            {
                tryGetStateMethod = apiType.GetMethod("TryGetState", anyStatic, null, new[] { typeof(Cannon), stateType.MakeByRefType() }, null);
                stateHasCarriedMixProp = stateType.GetProperty("HasCarriedMix", anyInstance);
                stateNextProfileIdProp = stateType.GetProperty("NextProfileId", anyInstance);
                stateRoundsProp = stateType.GetProperty("Rounds", anyInstance);
                stateFrozenProp = stateType.GetProperty("Frozen", anyInstance);
                roundProfileIdProp = roundType.GetProperty("ProfileId", anyInstance);
                roundCodeProp = roundType.GetProperty("Code", anyInstance);
                roundLabelProp = roundType.GetProperty("Label", anyInstance);
                roundCountProp = roundType.GetProperty("Rounds", anyInstance);
            }

            var loadoutType = BridgeReflection.FindType("SprocketExpandedBallistics.RuntimeAmmoLoadout");
            if (loadoutType != null)
            {
                switchedField = loadoutType.GetField("Switched", anyStatic);
                loadoutsField = loadoutType.GetField("Loadouts", anyStatic);
                distributionsField = loadoutType.GetField("Distributions", anyStatic);
                waitedField = loadoutType.GetField("Waited", anyStatic);
                waitedRemoveMethod = waitedField?.FieldType.GetMethod("Remove", anyInstance, null, new[] { typeof((IntPtr, int)) }, null);
                failedConsumptionsField = loadoutType.GetField("FailedConsumptions", anyStatic);
                allowedMixProfileMethod = loadoutType.GetMethod("Allowed", anyStatic, null, new[] { typeof(Cannon), typeof(string) }, null);
                carouselCapMethod = loadoutType.GetMethod("CarouselCapacity", anyStatic, null, new[] { typeof(Cannon) }, null);
                scanRacksMethod = loadoutType.GetMethod("ScanRacks", anyStatic, null, new[] { typeof(Cannon), typeof(bool) }, null);
                conservativeRackCapMethod = loadoutType.GetMethod("ConservativeRackCapacity", anyStatic);
                holdsRoundMethod = loadoutType.GetMethod("HoldsRound", anyStatic);
                rollbackStoresMethod = loadoutType.GetMethod("RollbackStores", anyStatic);

                var distType = loadoutType.GetNestedType("Distribution", BindingFlags.NonPublic | BindingFlags.Public);
                if (distType != null)
                {
                    distFrozenField = distType.GetField("Frozen", anyInstance);
                    distFailureReasonField = distType.GetField("FailureReason", anyInstance);
                    distStoresField = distType.GetField("Stores", anyInstance);
                }

                var rackInfoType = loadoutType.GetNestedType("RackInfo", BindingFlags.NonPublic | BindingFlags.Public);
                rackInfoRackProp = rackInfoType?.GetProperty("Rack", anyInstance);
            }

            loadoutEntryType = BridgeReflection.FindType("SprocketExpandedBallistics.AmmoLoadoutEntry");
            if (loadoutEntryType != null)
            {
                loadoutEntryCtor = loadoutEntryType.GetConstructor(anyInstance, null, new[] { typeof(string), typeof(int) }, null);
                loadoutEntryProfileProp = loadoutEntryType.GetProperty("ProfileId", anyInstance);
                loadoutEntryCountProp = loadoutEntryType.GetProperty("Count", anyInstance);
            }

            var loadoutApiType = BridgeReflection.FindType("SprocketExpandedBallistics.AmmoLoadoutApi");
            prepareRequestMethod = loadoutApiType?.GetMethod("PrepareRequest", anyStatic, null, new[] { typeof(LoadTask) }, null);

            var launcherType = BridgeReflection.FindType("SprocketExpandedBallistics.RuntimeAtgmLauncher");
            isLauncherMethod = launcherType?.GetMethod("IsLauncher", anyStatic, null, new[] { typeof(Cannon) }, null);

            var atgmType = BridgeReflection.FindType("SprocketExpandedBallistics.RuntimeAtgm");
            if (atgmType != null)
            {
                flightsField = atgmType.GetField("Flights", anyStatic);
                var flightType = atgmType.GetNestedType("Flight", BindingFlags.NonPublic | BindingFlags.Public);
                flightVehicleField = flightType?.GetField("Vehicle", anyInstance);
            }

            var shellSelType = BridgeReflection.FindType("SprocketExpandedBallistics.RuntimeShellSelection");
            if (shellSelType != null)
            {
                cannonProfileMethod = shellSelType.GetMethod("CannonProfile", anyStatic, null, new[] { typeof(Cannon) }, null);
                profilesCatalogProp = shellSelType.GetProperty("Profiles", anyStatic);
                selectionsField = shellSelType.GetField("Selections", anyStatic);
                setDesignSelectionMethod = shellSelType.GetMethod("SetDesignSelection", anyStatic);
            }
            var profileType = BridgeReflection.FindType("SprocketExpandedBallistics.ShellProfile");
            if (profileType != null)
            {
                profileIdProp = profileType.GetProperty("Id", anyInstance);
                profileLabelProp = profileType.GetProperty("Label", anyInstance);
                profileBehaviorProp = profileType.GetProperty("Behavior", anyInstance);
                profileArchivedProp = profileType.GetProperty("Archived", anyInstance);
            }

            var compPlateType = BridgeReflection.FindType("SprocketExpandedBallistics.RuntimeCompositePlate");
            isCompositePlateMethod = compPlateType?.GetMethod("Is", anyStatic, null, new[] { typeof(PlateStructure) }, null);

            var placedEraType = BridgeReflection.FindType("SprocketExpandedBallistics.PlacedEra");
            placedEraIsSpentMethod = placedEraType?.GetMethod("IsSpent", anyStatic, null, new[] { typeof(IntPtr), typeof(int) }, null);

            var respType = BridgeReflection.FindType("SprocketExpandedBallistics.RuntimeArmourResponses");
            snapshotProp = respType?.GetProperty("Snapshot", anyStatic);
            if (snapshotProp != null)
            {
                snapshotBindingsProp = snapshotProp.PropertyType.GetProperty("Bindings", anyInstance);
                if (snapshotBindingsProp != null)
                    bindingsTryGetCassetteMethod = snapshotBindingsProp.PropertyType.GetMethod("TryGetCassette", anyInstance);
            }

            var compModType = BridgeReflection.FindType("SprocketExpandedBallistics.CompositeModule");
            if (compModType != null)
            {
                compositeDepthMmField = compModType.GetField("DepthMm", anyStatic);
                compositeCurrentProp = compModType.GetProperty("Current", anyStatic);
                compositeEquivMmMethod = compositeCurrentProp?.PropertyType.GetMethod("EquivalentMm", anyInstance, null, new[] { typeof(bool) }, null);
            }
        }
        catch { }
    }

    public static void InspectVehicle(
        VehicleBehaviour? tank,
        Cannon? mainCannon,
        out bool hasAtgm,
        out bool hasMixedAmmo,
        out float extraHullMm,
        out float extraTurretMm)
    {
        hasAtgm = false;
        hasMixedAmmo = false;
        extraHullMm = 0f;
        extraTurretMm = 0f;

        if (tank == null || tank.WasCollected) return;

        try
        {
            EnsureResolved();

            if (mainCannon != null)
            {
                if (isLauncherMethod?.Invoke(null, new object?[] { mainCannon }) is bool isLauncher && isLauncher)
                    hasAtgm = true;

                if (!hasAtgm && cannonProfileMethod != null && profileBehaviorProp != null)
                {
                    var profile = cannonProfileMethod.Invoke(null, new object?[] { mainCannon });
                    var behavior = profile != null ? profileBehaviorProp.GetValue(profile) as string : null;
                    if (!string.IsNullOrEmpty(behavior) &&
                        (behavior.Equals("atgm", StringComparison.OrdinalIgnoreCase) ||
                         behavior.Equals("atgm_gun", StringComparison.OrdinalIgnoreCase)))
                        hasAtgm = true;
                }

                if (TryReadAmmoState(mainCannon, out _, out var carried))
                {
                    int stockedTypes = 0;
                    for (int i = 0; i < carried.Count; i++)
                    {
                        if (carried[i].Rounds <= 0) continue;
                        stockedTypes++;
                        if (BridgePolicies.ClassifyAmmo(carried[i].ProfileId, carried[i].Code, carried[i].Label) == TacticalAmmoKind.Atgm)
                            hasAtgm = true;
                    }
                    hasMixedAmmo = stockedTypes > 1;
                }
            }

            InspectExtraArmour(tank, out extraHullMm, out extraTurretMm);
        }
        catch { }
    }

    private static void InspectExtraArmour(VehicleBehaviour tank, out float extraHullMm, out float extraTurretMm)
    {
        extraHullMm = 0f;
        extraTurretMm = 0f;

        var vehicle = tank.VehicleInfo?.TryCast<Vehicle>();
        var items = vehicle?.ObjectReader?.Items;
        if (items == null) return;

        object? bindings = null;
        try
        {
            var snapshot = snapshotProp?.GetValue(null);
            bindings = snapshot != null ? snapshotBindingsProp?.GetValue(snapshot) : null;
        }
        catch { }

        var forward = tank.transform.forward;
        forward.y = 0f;
        if (forward.sqrMagnitude < 0.01f) forward = Vector3.forward;
        forward.Normalize();

        float hullCompositeMm = 0f, turretCompositeMm = 0f;
        float hullEraMm = 0f, turretEraMm = 0f;

        int itemCount = BridgeReflection.ReadIl2CppCount(items);
        for (int i = 0; i < itemCount; i++)
        {
            var obj = items[i];
            if (obj == null || obj.Released) continue;

            var comps = obj.Components;
            int compCount = BridgeReflection.ReadIl2CppCount(comps);
            for (int j = 0; j < compCount; j++)
            {
                var comp = comps[j];
                if (comp == null) continue;

                // 1. Composite plates (ebCassette_... or Composite armour plate).
                var plate = comp.TryCast<PlateStructure>();
                if (plate != null)
                {
                    bool isComposite = false;
                    string? techId = null;
                    try { techId = plate.armourTechID; } catch { }
                    if (!string.IsNullOrEmpty(techId) && techId.StartsWith("ebCassette_", StringComparison.Ordinal))
                        isComposite = true;
                    else if (isCompositePlateMethod != null)
                    {
                        try { isComposite = isCompositePlateMethod.Invoke(null, new object?[] { plate }) is bool b && b; }
                        catch { }
                    }

                    if (!isComposite) continue;

                    // Ignore plates clearly mounted on the rear half of the hull/turret for frontal RHA estimation.
                    if (!IsFrontalPlacement(plate.transform, tank.Position, forward)) continue;

                    bool onTurret = HasTurretAncestor(plate.transform);
                    const float compositeEstimateMm = 120f;
                    if (onTurret) turretCompositeMm = MathF.Min(450f, turretCompositeMm + compositeEstimateMm);
                    else hullCompositeMm = MathF.Min(450f, hullCompositeMm + compositeEstimateMm);
                    continue;
                }

                // 2. Placed ERA cassettes & Challenger 2 TES composite side modules.
                var model = comp.TryCast<VehicleObjectModel>();
                if (model == null) continue;
                var compId = model.ComponentID;
                if (string.IsNullOrEmpty(compId)) continue;

                if (string.Equals(compId, "compositeSideModule", StringComparison.Ordinal))
                {
                    if (!IsFrontalPlacement(model.transform, tank.Position, forward)) continue;
                    float modMm = 140f;
                    try
                    {
                        var preset = compositeCurrentProp?.GetValue(null);
                        if (preset != null && compositeEquivMmMethod?.Invoke(preset, new object[] { false }) is double eq && double.IsFinite(eq) && eq > 0)
                            modMm = (float)eq;
                    }
                    catch { }
                    if (HasTurretAncestor(model.transform)) turretCompositeMm = MathF.Max(turretCompositeMm, modMm);
                    else hullCompositeMm = MathF.Max(hullCompositeMm, modMm);
                    continue;
                }

                if (bindings != null && bindingsTryGetCassetteMethod != null)
                {
                    var args = new object?[] { compId, null };
                    if (bindingsTryGetCassetteMethod.Invoke(bindings, args) is bool found && found && args[1] != null)
                    {
                        // Check if this placed ERA block is spent.
                        try
                        {
                            var rootPtr = model.VehicleRoot?.Pointer ?? IntPtr.Zero;
                            if (rootPtr != IntPtr.Zero && placedEraIsSpentMethod != null &&
                                placedEraIsSpentMethod.Invoke(null, new object[] { rootPtr, model.VUID.Value }) is bool spent && spent)
                                continue;
                        }
                        catch { }

                        if (!IsFrontalPlacement(model.transform, tank.Position, forward)) continue;
                        var kindProp = args[1]!.GetType().GetProperty("Kind");
                        var kind = kindProp?.GetValue(args[1]) as string;
                        float eraBonus = string.Equals(kind, "heavyEra", StringComparison.OrdinalIgnoreCase) ? 120f : 55f;
                        if (HasTurretAncestor(model.transform)) turretEraMm = MathF.Max(turretEraMm, eraBonus);
                        else hullEraMm = MathF.Max(hullEraMm, eraBonus);
                    }
                }
            }
        }

        extraHullMm = hullCompositeMm + hullEraMm;
        extraTurretMm = turretCompositeMm + turretEraMm;
    }

    private static bool IsFrontalPlacement(Transform? tf, Vector3 tankPos, Vector3 tankForwardXZ)
    {
        if (tf == null) return true;
        try
        {
            var delta = tf.position - tankPos;
            delta.y = 0f;
            if (delta.sqrMagnitude < 0.04f) return true;
            return Vector3.Dot(delta.normalized, tankForwardXZ) >= -0.15f;
        }
        catch { return true; }
    }

    private static bool HasTurretAncestor(Transform? start)
    {
        var current = start;
        for (int depth = 0; depth < 10 && current != null; depth++)
        {
            try
            {
                if (current.GetComponent(Il2CppType.Of<TurretRing>()) != null)
                    return true;
                current = current.parent;
            }
            catch { break; }
        }
        return false;
    }

    /// <summary>
    /// Returns true if an Expanded Ballistics ATGM launched by <paramref name="vehiclePointer"/> is currently in flight.
    /// </summary>
    public static bool HasMissileInFlightFrom(IntPtr vehiclePointer)
    {
        if (vehiclePointer == IntPtr.Zero) return false;
        try
        {
            EnsureResolved();
            if (flightsField == null || flightVehicleField == null) return false;
            if (flightsField.GetValue(null) is not IDictionary flights) return false;

            foreach (var flight in flights.Values)
            {
                if (flight == null) continue;
                if (flightVehicleField.GetValue(flight) is IntPtr owner && owner == vehiclePointer)
                    return true;
            }
        }
        catch { }
        return false;
    }

    /// <summary>
    /// Steers <c>RuntimeAmmoLoadout.Switched[(tank.Pointer, cannon.VUID.Value)]</c> toward
    /// <paramref name="preferred"/> when a carried mixed ammo loadout is active and the desired type has rounds.
    /// </summary>
    public static bool TrySteerNextAmmo(
        VehicleBehaviour? tank,
        Cannon? cannon,
        TacticalAmmoKind preferred,
        Action<string>? detailLog = null)
    {
        if (tank == null || cannon == null || tank.WasCollected || preferred == TacticalAmmoKind.Unknown)
            return false;

        try
        {
            EnsureResolved();
            if (switchedField == null) return false;
            if (!TryReadAmmoState(cannon, out var currentNextId, out var carried)) return false;

            var chosen = BridgePolicies.SelectNextAmmo(carried, currentNextId, preferred);
            if (string.IsNullOrEmpty(chosen) || string.Equals(chosen, currentNextId, StringComparison.Ordinal))
                return false;

            if (switchedField.GetValue(null) is IDictionary<(IntPtr Vehicle, int Vuid), string> switchedMap)
            {
                switchedMap[(tank.Pointer, cannon.VUID.Value)] = chosen;
                detailLog?.Invoke($"SmartAmmo: cannon={cannon.VUID.Value} preferred={preferred} next={currentNextId ?? "none"} -> {chosen}");
                return true;
            }
        }
        catch { }
        return false;
    }

    private static bool TryReadAmmoState(
        Cannon cannon,
        out string? nextProfileId,
        out List<(string ProfileId, string Code, string Label, int Rounds)> carried)
    {
        nextProfileId = null;
        carried = new List<(string ProfileId, string Code, string Label, int Rounds)>();

        if (tryGetStateMethod == null || stateHasCarriedMixProp == null || stateRoundsProp == null)
            return false;

        var args = new object?[] { cannon, null };
        if (tryGetStateMethod.Invoke(null, args) is not bool ok || !ok || args[1] == null)
            return false;

        var state = args[1]!;
        if (stateHasCarriedMixProp.GetValue(state) is not bool hasMix || !hasMix) return false;
        if (stateFrozenProp?.GetValue(state) is bool frozen && frozen) return false;

        nextProfileId = stateNextProfileIdProp?.GetValue(state) as string;
        if (stateRoundsProp.GetValue(state) is not IEnumerable rounds) return false;

        foreach (var item in rounds)
        {
            if (item == null) continue;
            var id = roundProfileIdProp?.GetValue(item) as string ?? string.Empty;
            var code = roundCodeProp?.GetValue(item) as string ?? string.Empty;
            var label = roundLabelProp?.GetValue(item) as string ?? string.Empty;
            var count = roundCountProp?.GetValue(item) is int r ? r : 0;
            if (!string.IsNullOrEmpty(id))
                carried.Add((id, code, label, count));
        }

        return carried.Count > 0;
    }

    /// <summary>
    /// Ensures every cannon on an AI vehicle (<c>ControlType != Player</c>) is playable regardless of
    /// blueprint mistakes (over-capacity ammo mixes like 40/33 or 36/33, disallowed/missing shell IDs,
    /// frozen mixes blocking bustle/carousel supply, or date-gated/zero-capacity autoloaders).
    /// Returns <c>true</c> when all cannons on the vehicle have settled live racks; <c>false</c> if racks are still initializing.
    /// </summary>
    public static bool EnsureAiVehiclePlayable(
        VehicleBehaviour? tank,
        VehicleBehaviour? playerTank,
        Action<string>? infoLog = null)
    {
        if (tank == null || tank.WasCollected || tank.ControlType == ControlType.Player)
            return true;
        if (!(TacticalAiConfig.ForgiveAiBlueprintIssues?.Value ?? true))
            return true;

        bool allSettled = true;
        try
        {
            EnsureResolved();
            var vehicle = tank.VehicleInfo?.TryCast<Vehicle>();
            var items = vehicle?.ObjectReader?.Items;
            if (items == null) return false;

            string designName = vehicle?.DesignInfo?.Name?.Trim() ?? "AI Tank";
            int itemCount = BridgeReflection.ReadIl2CppCount(items);
            for (int i = 0; i < itemCount; i++)
            {
                var comps = items[i]?.Components;
                int compCount = BridgeReflection.ReadIl2CppCount(comps);
                for (int j = 0; j < compCount; j++)
                {
                    var cannon = comps![j]?.TryCast<Cannon>();
                    if (cannon == null || cannon.WasCollected || cannon.Blueprint == null)
                        continue;

                    if (!EnsureAiCannonPlayable(tank, cannon, playerTank, designName, infoLog))
                        allSettled = false;
                }
            }
        }
        catch { }

        return allSettled;
    }

    /// <summary>
    /// Restores any session-scoped in-memory blueprint ammo loadouts or shell selections when leaving battle,
    /// guaranteeing Designer blueprints are never altered.
    /// </summary>
    public static void RestoreSessionOverrides()
    {
        retriedFrozenCannons.Clear();
        loggedRepairs.Clear();

        try
        {
            if (savedBlueprintLoadouts.Count > 0 && loadoutsField?.GetValue(null) is IDictionary loadoutsDict)
            {
                foreach (var kv in savedBlueprintLoadouts)
                {
                    if (kv.Value == null) loadoutsDict.Remove(kv.Key);
                    else loadoutsDict[kv.Key] = kv.Value;
                }
            }
        }
        catch { }
        finally { savedBlueprintLoadouts.Clear(); }

        try
        {
            if (savedShellSelections.Count > 0 && selectionsField?.GetValue(null) is IDictionary selDict)
            {
                foreach (var kv in savedShellSelections)
                {
                    if (!kv.Value.Existed || kv.Value.Value == null) selDict.Remove(kv.Key);
                    else selDict[kv.Key] = kv.Value.Value;
                }
            }
        }
        catch { }
        finally { savedShellSelections.Clear(); }
    }

    private static bool EnsureAiCannonPlayable(
        VehicleBehaviour tank,
        Cannon cannon,
        VehicleBehaviour? playerTank,
        string designName,
        Action<string>? infoLog)
    {
        LoadTask? loadTask = null;
        try { loadTask = cannon.Behaviour?.LoadTask?.TryCast<LoadTask>(); } catch { }

        // 1. Unlock date-gated or zero-capacity AI autoloaders first so rack capacity queries see live loaders.
        AutoloaderBridge.EnsureAiCannonPlayable(cannon, loadTask, designName, infoLog);

        if (loadoutsField == null || distributionsField == null || loadoutEntryType == null || loadoutEntryCtor == null)
            return true;
        if (loadoutsField.GetValue(null) is not IDictionary loadoutsDict ||
            distributionsField.GetValue(null) is not IDictionary distDict)
            return true;

        IntPtr bpPtr = cannon.Blueprint.Pointer;
        var key = (tank.Pointer, cannon.VUID.Value);
        bool playerActiveOnBp = HasActivePlayerMixOnBlueprint(bpPtr, playerTank, distDict);
        bool isLauncher = isLauncherMethod?.Invoke(null, new object?[] { cannon }) is bool l && l;

        // 2. Single-shell AI ATGM launcher fallback when saved missile profile is missing or date-locked.
        if (isLauncher && !playerActiveOnBp && cannonProfileMethod != null && setDesignSelectionMethod != null)
        {
            var resolvedAtgm = cannonProfileMethod.Invoke(null, new object?[] { cannon });
            if (resolvedAtgm == null)
            {
                var fallbackAtgmId = FindFirstAllowedAtgmProfileId(cannon);
                if (!string.IsNullOrEmpty(fallbackAtgmId))
                {
                    SaveOriginalSelectionOnce(bpPtr);
                    setDesignSelectionMethod.Invoke(null, new object?[] { cannon.Blueprint, fallbackAtgmId });
                    if (loggedRepairs.Add(key))
                        infoLog?.Invoke($"[TacticalAI] Assigned era-valid ATGM '{fallbackAtgmId}' on AI '{designName}'.");
                }
            }
            return true;
        }

        var entries = ReadLoadoutEntries(loadoutsDict, bpPtr);

        // 3. Sanitize missing or date-disallowed shell profiles inside AI mixed loadouts.
        if (entries.Count > 0 && !playerActiveOnBp && allowedMixProfileMethod != null)
        {
            bool anyDisallowed = false;
            for (int i = 0; i < entries.Count; i++)
            {
                if (entries[i].Count > 0 && !IsProfileAllowedOnCannon(cannon, entries[i].ProfileId))
                {
                    anyDisallowed = true;
                    break;
                }
            }

            if (anyDisallowed)
            {
                var catalog = BuildAllowedCatalog(cannon, isLauncher: false);
                var sanitized = BridgePolicies.SanitizeAmmoMixProfiles(
                    entries,
                    id => IsProfileAllowedOnCannon(cannon, id),
                    catalog,
                    out bool changed);

                if (changed)
                {
                    SaveOriginalLoadoutOnce(loadoutsDict, bpPtr);
                    WriteLoadoutEntries(loadoutsDict, bpPtr, sanitized);
                    entries = sanitized;

                    if (distDict.Contains(key))
                    {
                        var existing = distDict[key];
                        if (existing != null && !IsFrozen(existing) && HasAllocatedStores(existing))
                            rollbackStoresMethod?.Invoke(null, new[] { existing });
                        ClearCannonMixState(key, loadTask, distDict);
                    }

                    if (loggedRepairs.Add(key))
                        infoLog?.Invoke($"[TacticalAI] Replaced unavailable shell type(s) in AI ammo mix on '{designName}'.");
                }
            }
        }

        // 4. Measure live conservative storage capacity using Expanded Ballistics' exact rack & carousel queries.
        if (!TryComputeConservativeCapacity(cannon, loadTask, out int storageSlots, out int maxMixTotal))
            return false; // Live rack behaviours still spawning; re-check on next tick.

        int totalCarried = 0;
        for (int i = 0; i < entries.Count; i++)
            totalCarried += Math.Max(0, entries[i].Count);

        // 5. Proportionally clamp over-capacity AI ammo mixes (e.g. Leopard 2a6-AMAP 40->33, STRV-122A 36->33).
        if (totalCarried > 0 && storageSlots > 0 && totalCarried > maxMixTotal && !playerActiveOnBp)
        {
            int before = totalCarried;
            var clamped = BridgePolicies.ClampAmmoMixToCapacity(entries, maxMixTotal);
            SaveOriginalLoadoutOnce(loadoutsDict, bpPtr);
            WriteLoadoutEntries(loadoutsDict, bpPtr, clamped);
            ClearCannonMixState(key, loadTask, distDict);
            entries = clamped;
            totalCarried = 0;
            for (int i = 0; i < entries.Count; i++)
                totalCarried += Math.Max(0, entries[i].Count);

            if (loggedRepairs.Add(key))
                infoLog?.Invoke($"[TacticalAI] Repaired over-capacity AI ammo mix on '{designName}' ({before} -> {totalCarried} rounds to fit racks).");
        }

        // 6. Unfreeze sibling clones sharing the repaired blueprint, or bypass unrecoverable frozen mixes to native racks.
        var dist = distDict.Contains(key) ? distDict[key] : null;
        if (dist != null && IsFrozen(dist))
        {
            if (totalCarried > 0 && storageSlots > 0 && totalCarried <= maxMixTotal && retriedFrozenCannons.Add(key))
            {
                ClearCannonMixState(key, loadTask, distDict);
                if (loadTask != null)
                {
                    prepareRequestMethod?.Invoke(null, new object[] { loadTask });
                    AutoloaderBridge.TrySelectSupply(loadTask);
                }
                dist = distDict.Contains(key) ? distDict[key] : null;
                if (dist != null && !IsFrozen(dist) && loggedRepairs.Add(key))
                    infoLog?.Invoke($"[TacticalAI] Restocked AI ammo mix on '{designName}' ({totalCarried} rounds).");
            }

            if (dist != null && IsFrozen(dist))
            {
                string reason = distFailureReasonField?.GetValue(dist) as string ?? "incompatible mix";
                if (!playerActiveOnBp)
                {
                    SaveOriginalLoadoutOnce(loadoutsDict, bpPtr);
                    WriteLoadoutEntries(loadoutsDict, bpPtr, Array.Empty<(string ProfileId, int Count)>());
                    totalCarried = 0;
                }
                ClearCannonMixState(key, loadTask, distDict);
                if (loadTask != null)
                    AutoloaderBridge.TrySelectSupply(loadTask);
                if (loggedRepairs.Add(key))
                    infoLog?.Invoke($"[TacticalAI] Bypassed invalid AI ammo mix on '{designName}' ({reason}); using standard rack ammunition.");
            }
        }
        else if (dist == null && totalCarried > 0 && storageSlots <= 0 && !playerActiveOnBp)
        {
            SaveOriginalLoadoutOnce(loadoutsDict, bpPtr);
            WriteLoadoutEntries(loadoutsDict, bpPtr, Array.Empty<(string ProfileId, int Count)>());
            ClearCannonMixState(key, loadTask, distDict);
            if (loadTask != null)
                AutoloaderBridge.TrySelectSupply(loadTask);
            if (loggedRepairs.Add(key))
                infoLog?.Invoke($"[TacticalAI] Bypassed zero-slot AI ammo mix on '{designName}'; using standard rack ammunition.");
        }
        else if (loadTask != null && loadTask.State == LoadState.NeverLoaded)
        {
            if (totalCarried > 0)
                prepareRequestMethod?.Invoke(null, new object[] { loadTask });
            AutoloaderBridge.TrySelectSupply(loadTask);
        }

        return true;
    }

    private static bool HasActivePlayerMixOnBlueprint(IntPtr bpPtr, VehicleBehaviour? playerTank, IDictionary distDict)
    {
        if (bpPtr == IntPtr.Zero || playerTank == null || playerTank.WasCollected) return false;
        try
        {
            var items = playerTank.VehicleInfo?.TryCast<Vehicle>()?.ObjectReader?.Items;
            if (items == null) return false;
            int itemCount = BridgeReflection.ReadIl2CppCount(items);
            for (int i = 0; i < itemCount; i++)
            {
                var comps = items[i]?.Components;
                int compCount = BridgeReflection.ReadIl2CppCount(comps);
                for (int j = 0; j < compCount; j++)
                {
                    var c = comps![j]?.TryCast<Cannon>();
                    if (c?.Blueprint == null || c.Blueprint.Pointer != bpPtr) continue;
                    var pKey = (playerTank.Pointer, c.VUID.Value);
                    if (!distDict.Contains(pKey)) continue;
                    var pDist = distDict[pKey];
                    if (pDist != null && !IsFrozen(pDist) && HasAllocatedStores(pDist))
                        return true;
                }
            }
        }
        catch { }
        return false;
    }

    private static bool IsFrozen(object dist) =>
        distFrozenField?.GetValue(dist) is bool f && f;

    private static bool HasAllocatedStores(object dist) =>
        distStoresField?.GetValue(dist) is ICollection stores && stores.Count > 0;

    private static bool IsProfileAllowedOnCannon(Cannon cannon, string profileId)
    {
        if (string.Equals(profileId, "vanilla", StringComparison.Ordinal)) return true;
        if (allowedMixProfileMethod == null) return true;
        try { return allowedMixProfileMethod.Invoke(null, new object[] { cannon, profileId }) is bool ok && ok; }
        catch { return true; }
    }

    private static List<(string ProfileId, string Behavior, string Label)> BuildAllowedCatalog(Cannon cannon, bool isLauncher)
    {
        var list = new List<(string ProfileId, string Behavior, string Label)>();
        try
        {
            if (profilesCatalogProp?.GetValue(null) is not IEnumerable profiles) return list;
            foreach (var p in profiles)
            {
                if (p == null) continue;
                if (profileArchivedProp?.GetValue(p) is bool arch && arch) continue;
                var id = profileIdProp?.GetValue(p) as string ?? string.Empty;
                var beh = profileBehaviorProp?.GetValue(p) as string ?? string.Empty;
                var lbl = profileLabelProp?.GetValue(p) as string ?? id;
                if (string.IsNullOrWhiteSpace(id)) continue;
                if (!isLauncher && string.Equals(beh, "atgm", StringComparison.OrdinalIgnoreCase)) continue;
                if (isLauncher && !string.Equals(beh, "atgm", StringComparison.OrdinalIgnoreCase)) continue;
                if (IsProfileAllowedOnCannon(cannon, id))
                    list.Add((id, beh, lbl));
            }
        }
        catch { }
        return list;
    }

    private static string? FindFirstAllowedAtgmProfileId(Cannon cannon)
    {
        var catalog = BuildAllowedCatalog(cannon, isLauncher: true);
        return catalog.Count > 0 ? catalog[0].ProfileId : null;
    }

    private static bool TryComputeConservativeCapacity(Cannon cannon, LoadTask? loadTask, out int storageSlots, out int maxMixTotal)
    {
        storageSlots = 0;
        maxMixTotal = 0;
        if (scanRacksMethod == null || conservativeRackCapMethod == null) return true;

        var designRacks = scanRacksMethod.Invoke(null, new object[] { cannon, false }) as ICollection;
        var liveRacks = scanRacksMethod.Invoke(null, new object[] { cannon, true }) as IList;
        if (designRacks != null && liveRacks != null && liveRacks.Count < designRacks.Count)
            return false;

        int total = 0;
        if (carouselCapMethod?.Invoke(null, new object[] { cannon }) is int cCap && cCap > 0)
            total += cCap;

        if (liveRacks != null && rackInfoRackProp != null)
        {
            for (int i = 0; i < liveRacks.Count; i++)
            {
                var info = liveRacks[i];
                var rack = info != null ? rackInfoRackProp.GetValue(info) : null;
                if (rack != null && conservativeRackCapMethod.Invoke(null, new[] { (object)cannon, rack }) is int rCap && rCap > 0)
                    total += rCap;
            }
        }

        bool chamberHeld = loadTask != null &&
            holdsRoundMethod?.Invoke(null, new object[] { loadTask }) is bool held && held;

        storageSlots = total;
        maxMixTotal = total + (chamberHeld ? 1 : 0);
        return true;
    }

    private static List<(string ProfileId, int Count)> ReadLoadoutEntries(IDictionary loadoutsDict, IntPtr bpPtr)
    {
        var result = new List<(string ProfileId, int Count)>();
        if (!loadoutsDict.Contains(bpPtr) || loadoutsDict[bpPtr] is not IEnumerable raw)
            return result;
        foreach (var item in raw)
        {
            if (item == null) continue;
            var id = loadoutEntryProfileProp?.GetValue(item) as string ?? string.Empty;
            var cnt = loadoutEntryCountProp?.GetValue(item) is int c ? c : 0;
            if (!string.IsNullOrEmpty(id))
                result.Add((id, cnt));
        }
        return result;
    }

    private static void SaveOriginalLoadoutOnce(IDictionary loadoutsDict, IntPtr bpPtr)
    {
        if (savedBlueprintLoadouts.ContainsKey(bpPtr)) return;
        if (!loadoutsDict.Contains(bpPtr) || loadoutsDict[bpPtr] is not IEnumerable existing)
        {
            savedBlueprintLoadouts[bpPtr] = null;
            return;
        }
        var cloneList = CreateLoadoutList(ReadLoadoutEntries(loadoutsDict, bpPtr));
        savedBlueprintLoadouts[bpPtr] = cloneList;
    }

    private static void SaveOriginalSelectionOnce(IntPtr bpPtr)
    {
        if (savedShellSelections.ContainsKey(bpPtr)) return;
        if (selectionsField?.GetValue(null) is not IDictionary selDict || !selDict.Contains(bpPtr))
        {
            savedShellSelections[bpPtr] = (false, null);
            return;
        }
        savedShellSelections[bpPtr] = (true, selDict[bpPtr]);
    }

    private static object? CreateLoadoutList(IReadOnlyList<(string ProfileId, int Count)> entries)
    {
        if (loadoutEntryType == null || loadoutEntryCtor == null) return null;
        var listType = typeof(List<>).MakeGenericType(loadoutEntryType);
        if (Activator.CreateInstance(listType) is not IList list) return null;
        for (int i = 0; i < entries.Count; i++)
        {
            var item = loadoutEntryCtor.Invoke(new object[] { entries[i].ProfileId, entries[i].Count });
            list.Add(item);
        }
        return list;
    }

    private static void WriteLoadoutEntries(IDictionary loadoutsDict, IntPtr bpPtr, IReadOnlyList<(string ProfileId, int Count)> entries)
    {
        var list = CreateLoadoutList(entries);
        if (list != null)
            loadoutsDict[bpPtr] = list;
    }

    private static void ClearCannonMixState((IntPtr Vehicle, int Vuid) key, LoadTask? loadTask, IDictionary distDict)
    {
        distDict.Remove(key);
        try
        {
            var waitedObj = waitedField?.GetValue(null);
            if (waitedObj != null)
                waitedRemoveMethod?.Invoke(waitedObj, new object[] { key });
        }
        catch { }

        if (loadTask != null)
        {
            try
            {
                if (failedConsumptionsField?.GetValue(null) is IDictionary failedDict)
                    failedDict.Remove(loadTask.Pointer);
            }
            catch { }
        }
    }
}

/// <summary>
/// Reflection bridge to <c>SprocketCarouselAutoloader</c>:
/// unblocks date-gated or zero-capacity AI autoloaders and triggers initial supply selection
/// after <see cref="BallisticsBridge"/> repairs an AI vehicle's ammunition mix.
/// </summary>
public static class AutoloaderBridge
{
    private static bool resolved;

    // CarouselRuntime
    private static MethodInfo? selectSupplyMethod;
    private static MethodInfo? attachNativeLoaderMethod;
    private static MethodInfo? basketsMethod;
    private static MethodInfo? basketStateMethod;
    private static MethodInfo? basketAllowedMethod;
    private static MethodInfo? basketCalculateMethod;
    private static PropertyInfo? carouselSizeCapProp;
    private static FieldInfo? basketEnabledField;
    private static FieldInfo? basketCannonIdField;
    private static FieldInfo? basketDateAllowedField;

    // BustleRuntime
    private static MethodInfo? bustleRacksMethod;
    private static MethodInfo? bustleAllowedMethod;
    private static MethodInfo? bustleCapacityMethod;
    private static FieldInfo? bustleRackField;
    private static FieldInfo? bustleEnabledField;
    private static FieldInfo? bustleCannonIdField;
    private static FieldInfo? bustleDateAllowedField;

    private static void EnsureResolved()
    {
        if (resolved) return;
        resolved = true;
        try
        {
            const BindingFlags anyStatic = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
            const BindingFlags anyInstance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

            var carouselType = BridgeReflection.FindType("SprocketCarouselAutoloader.CarouselRuntime");
            var basketStateType = BridgeReflection.FindType("SprocketCarouselAutoloader.BasketState");
            var carouselSizeType = BridgeReflection.FindType("SprocketCarouselAutoloader.CarouselSize");
            if (carouselType != null)
            {
                selectSupplyMethod = carouselType.GetMethod("SelectSupply", anyStatic, null, new[] { typeof(LoadTask) }, null);
                attachNativeLoaderMethod = carouselType.GetMethod("AttachNativeLoader", anyStatic, null, new[] { typeof(Cannon) }, null);
                basketsMethod = carouselType.GetMethod("Baskets", anyStatic, null, new[] { typeof(Cannon) }, null);
                basketStateMethod = carouselType.GetMethod("State", anyStatic, null, new[] { typeof(TurretBasket) }, null);
                if (basketStateType != null)
                {
                    basketAllowedMethod = carouselType.GetMethod("Allowed", anyStatic, null, new[] { basketStateType }, null);
                    basketEnabledField = basketStateType.GetField("Enabled", anyInstance);
                    basketCannonIdField = basketStateType.GetField("CannonId", anyInstance);
                    basketDateAllowedField = basketStateType.GetField("DateAllowed", anyInstance);
                }

                foreach (var m in carouselType.GetMethods(anyStatic))
                {
                    if (m.Name == "Calculate" && m.GetParameters().Length == 3)
                    {
                        basketCalculateMethod = m;
                        break;
                    }
                }
                carouselSizeCapProp = carouselSizeType?.GetProperty("Capacity", anyInstance);
            }

            var bustleType = BridgeReflection.FindType("SprocketCarouselAutoloader.BustleRuntime");
            var bustleStateType = BridgeReflection.FindType("SprocketCarouselAutoloader.BustleState");
            if (bustleType != null && bustleStateType != null)
            {
                bustleRacksMethod = bustleType.GetMethod("Racks", anyStatic, null, new[] { typeof(Cannon) }, null);
                bustleAllowedMethod = bustleType.GetMethod("Allowed", anyStatic, null, new[] { bustleStateType }, null);
                bustleCapacityMethod = bustleType.GetMethod("Capacity", anyStatic, null, new[] { bustleStateType, typeof(Cannon) }, null);
                bustleRackField = bustleStateType.GetField("Rack", anyInstance);
                bustleEnabledField = bustleStateType.GetField("Enabled", anyInstance);
                bustleCannonIdField = bustleStateType.GetField("CannonId", anyInstance);
                bustleDateAllowedField = bustleStateType.GetField("DateAllowed", anyInstance);
            }
        }
        catch { }
    }

    internal static void EnsureAiCannonPlayable(
        Cannon cannon,
        LoadTask? loadTask,
        string designName,
        Action<string>? infoLog)
    {
        try
        {
            EnsureResolved();
            int cannonVuid = cannon.VUID.Value;
            bool unlockedAny = false;

            if (bustleRacksMethod != null && bustleRackField != null && bustleEnabledField != null && bustleCannonIdField != null)
            {
                if (bustleRacksMethod.Invoke(null, new object[] { cannon }) is IEnumerable bustles)
                {
                    foreach (var state in bustles)
                    {
                        if (state == null) continue;
                        if (bustleEnabledField.GetValue(state) is not bool en || !en) continue;
                        if (bustleCannonIdField.GetValue(state) is not int cid || cid != cannonVuid) continue;
                        if (bustleRackField.GetValue(state) is not VehicleComponent rackComp || !rackComp.IsInstalled || rackComp.HealthFraction <= 0f)
                            continue;

                        if (bustleAllowedMethod != null && bustleDateAllowedField != null &&
                            bustleAllowedMethod.Invoke(null, new[] { state }) is bool dateOk && !dateOk)
                        {
                            bustleDateAllowedField.SetValue(state, true);
                            unlockedAny = true;
                            infoLog?.Invoke($"[TacticalAI] Unlocked date-gated AI bustle/revolver autoloader on '{designName}'.");
                        }

                        if (bustleCapacityMethod != null &&
                            bustleCapacityMethod.Invoke(null, new[] { state, (object)cannon }) is int cap && cap <= 0)
                        {
                            bustleEnabledField.SetValue(state, false);
                            infoLog?.Invoke($"[TacticalAI] Disabled zero-capacity AI autoloader assignment on '{designName}' so fallback loading can proceed.");
                        }
                    }
                }
            }

            if (basketsMethod != null && basketStateMethod != null && basketEnabledField != null && basketCannonIdField != null)
            {
                if (basketsMethod.Invoke(null, new object[] { cannon }) is IEnumerable baskets)
                {
                    foreach (var basketObj in baskets)
                    {
                        if (basketObj is not TurretBasket basket || !basket.IsInstalled || basket.HealthFraction <= 0f)
                            continue;
                        var state = basketStateMethod.Invoke(null, new object[] { basket });
                        if (state == null) continue;
                        if (basketEnabledField.GetValue(state) is not bool en || !en) continue;
                        if (basketCannonIdField.GetValue(state) is not int cid || cid != cannonVuid) continue;

                        if (basketAllowedMethod != null && basketDateAllowedField != null &&
                            basketAllowedMethod.Invoke(null, new[] { state }) is bool dateOk && !dateOk)
                        {
                            basketDateAllowedField.SetValue(state, true);
                            unlockedAny = true;
                            infoLog?.Invoke($"[TacticalAI] Unlocked date-gated AI carousel autoloader on '{designName}'.");
                        }

                        if (basketCalculateMethod != null && carouselSizeCapProp != null)
                        {
                            var sizeObj = basketCalculateMethod.Invoke(null, new object?[] { basket, cannon, null });
                            if (sizeObj != null && carouselSizeCapProp.GetValue(sizeObj) is int cap && cap <= 0)
                            {
                                basketEnabledField.SetValue(state, false);
                                infoLog?.Invoke($"[TacticalAI] Disabled zero-capacity AI carousel assignment on '{designName}' so fallback loading can proceed.");
                            }
                        }
                    }
                }
            }

            if (unlockedAny)
                attachNativeLoaderMethod?.Invoke(null, new object[] { cannon });

            if (loadTask != null && loadTask.State == LoadState.NeverLoaded)
                selectSupplyMethod?.Invoke(null, new object[] { loadTask });
        }
        catch { }
    }

    internal static void TrySelectSupply(LoadTask? loadTask)
    {
        if (loadTask == null) return;
        try
        {
            EnsureResolved();
            selectSupplyMethod?.Invoke(null, new object[] { loadTask });
        }
        catch { }
    }
}

/// <summary>
/// Reflection bridge to <c>SprocketSmokeLaunchers</c>.
/// Replicates <c>Runtime.Input</c>'s exact 3-tube volley logic for any AI vehicle's <c>Rigidbody.GetInstanceID()</c>,
/// spending <c>SessionAmmo</c>, spawning <c>CloudPool</c> clouds, and playing <c>LaunchAudio</c>.
/// </summary>
public static class SmokeBridge
{
    private static bool resolved;
    private static FieldInfo? pluginEnabledField;

    // Runtime
    private static FieldInfo? banksField;
    private static FieldInfo? sessionField;
    private static MethodInfo? dateAllowedMethod;

    // Bank fields
    private static FieldInfo? bankObjectField;
    private static FieldInfo? bankModelField;
    private static FieldInfo? bankAmmoField;
    private static FieldInfo? bankNativeLoadedField;
    private static FieldInfo? bankVoiceField;

    // SessionLedger / SessionAmmo
    private static PropertyInfo? sessionActiveProp;
    private static MethodInfo? ammoIsSpentMethod;
    private static MethodInfo? ammoTrySpendMethod;

    // CloudPool / SmokeRules / TriLauncherGeometry / LaunchAudio
    private static PropertyInfo? cloudReadyProp;
    private static PropertyInfo? cloudFreeProp;
    private static MethodInfo? cloudLaunchMethod;
    private static FieldInfo? rulesTubesField;
    private static FieldInfo? rulesSpeedField;
    private static MethodInfo? rulesCanVolleyMethod;
    private static MethodInfo? geomMuzzleMethod;
    private static MethodInfo? geomDirectionMethod;
    private static MethodInfo? audioPlayMethod;

    private static void EnsureResolved()
    {
        if (resolved) return;
        resolved = true;
        try
        {
            const BindingFlags anyStatic = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
            const BindingFlags anyInstance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

            var pluginType = BridgeReflection.FindType("SprocketSmokeLaunchers.Plugin");
            pluginEnabledField = pluginType?.GetField("Enabled", anyStatic);

            var runtimeType = BridgeReflection.FindType("SprocketSmokeLaunchers.Runtime");
            if (runtimeType != null)
            {
                banksField = runtimeType.GetField("Banks", anyStatic);
                sessionField = runtimeType.GetField("Session", anyStatic);

                var bankType = runtimeType.GetNestedType("Bank", BindingFlags.NonPublic | BindingFlags.Public);
                if (bankType != null)
                {
                    dateAllowedMethod = runtimeType.GetMethod("DateAllowed", anyStatic, null, new[] { bankType }, null);
                    bankObjectField = bankType.GetField("Object", anyInstance);
                    bankModelField = bankType.GetField("Model", anyInstance);
                    bankAmmoField = bankType.GetField("Ammo", anyInstance);
                    bankNativeLoadedField = bankType.GetField("NativeLoaded", anyInstance);
                    bankVoiceField = bankType.GetField("Voice", anyInstance);
                }
            }

            var ledgerType = BridgeReflection.FindType("SprocketSmokeLaunchers.SessionLedger");
            sessionActiveProp = ledgerType?.GetProperty("Active", anyInstance);

            var sessionAmmoType = BridgeReflection.FindType("SprocketSmokeLaunchers.SessionAmmo");
            if (sessionAmmoType != null && ledgerType != null)
            {
                ammoIsSpentMethod = sessionAmmoType.GetMethod("IsSpent", anyInstance, null, new[] { ledgerType }, null);
                ammoTrySpendMethod = sessionAmmoType.GetMethod("TrySpend", anyInstance, null, new[] { ledgerType }, null);
            }

            var cloudType = BridgeReflection.FindType("SprocketSmokeLaunchers.CloudPool");
            if (cloudType != null)
            {
                cloudReadyProp = cloudType.GetProperty("Ready", anyStatic);
                cloudFreeProp = cloudType.GetProperty("Free", anyStatic);
                cloudLaunchMethod = cloudType.GetMethod("Launch", anyStatic, null, new[] { typeof(Vector3), typeof(Vector3) }, null);
            }

            var rulesType = BridgeReflection.FindType("SprocketSmokeLaunchers.SmokeRules");
            if (rulesType != null)
            {
                rulesTubesField = rulesType.GetField("Tubes", anyStatic);
                rulesSpeedField = rulesType.GetField("Speed", anyStatic);
                rulesCanVolleyMethod = rulesType.GetMethod("CanVolley", anyStatic, null, new[] { typeof(int), typeof(int) }, null);
            }

            var geomType = BridgeReflection.FindType("SprocketSmokeLaunchers.TriLauncherGeometry");
            if (geomType != null)
            {
                geomMuzzleMethod = geomType.GetMethod("Muzzle", anyStatic, null, new[] { typeof(int) }, null);
                geomDirectionMethod = geomType.GetMethod("Direction", anyStatic, null, new[] { typeof(int) }, null);
            }

            var audioType = BridgeReflection.FindType("SprocketSmokeLaunchers.LaunchAudio");
            if (audioType != null)
            {
                var voiceType = audioType.GetNestedType("Voice", BindingFlags.NonPublic | BindingFlags.Public);
                if (voiceType != null)
                    audioPlayMethod = audioType.GetMethod("Play", anyStatic, null, new[] { voiceType, typeof(Vector3) }, null);
            }
        }
        catch { }
    }

    private static bool IsSmokeModReady(out object? session, out IDictionary? banks)
    {
        session = null;
        banks = null;
        EnsureResolved();
        if (banksField == null || sessionField == null || sessionActiveProp == null) return false;
        if (pluginEnabledField?.GetValue(null) is ConfigEntry<bool> cfg && !cfg.Value) return false;

        session = sessionField.GetValue(null);
        if (session == null || sessionActiveProp.GetValue(session) is not bool active || !active)
            return false;

        banks = banksField.GetValue(null) as IDictionary;
        return banks != null;
    }

    private static List<object> CollectReadyBanks(VehicleBehaviour tank, object session, IDictionary banks)
    {
        var ready = new List<object>();
        var rb = tank.Rigidbody;
        if (rb == null) return ready;
        int bodyId = rb.GetInstanceID();

        foreach (var bank in banks.Values)
        {
            if (bank == null) continue;
            var obj = bankObjectField?.GetValue(bank) as VehicleObject;
            var model = bankModelField?.GetValue(bank) as VehicleObjectModel;
            var ammo = bankAmmoField?.GetValue(bank);
            bool nativeLoaded = bankNativeLoadedField?.GetValue(bank) is bool nl && nl;

            if (obj == null || obj.Released || obj.markedForDestroy || !obj.PhysicsEnabled ||
                model == null || !model.HasModel || !nativeLoaded ||
                (obj.Flags & VehicleObjectFlags.Installed) == 0 || model.HealthFraction <= 0f || ammo == null)
                continue;

            if (ammoIsSpentMethod?.Invoke(ammo, new[] { session }) is not bool spent || spent)
                continue;

            var owner = obj.Vehicle?.Behaviour?.TryCast<VehicleBehaviour>();
            if (owner?.Rigidbody == null || owner.Rigidbody.GetInstanceID() != bodyId)
                continue;

            if (dateAllowedMethod != null &&
                dateAllowedMethod.Invoke(null, new[] { bank }) is bool allowed && !allowed)
                continue;

            ready.Add(bank);
        }

        return ready;
    }

    /// <summary>
    /// Returns true when <paramref name="tank"/> carries at least one installed, undamaged, unspent smoke bank.
    /// </summary>
    public static bool HasLoadedSmokeBanks(VehicleBehaviour? tank)
    {
        if (tank == null || tank.WasCollected || tank.Rigidbody == null) return false;
        try
        {
            if (!IsSmokeModReady(out var session, out var banks)) return false;
            return CollectReadyBanks(tank, session!, banks!).Count > 0;
        }
        catch { return false; }
    }

    /// <summary>
    /// Fires a defensive smoke salvo from all ready launcher banks on an AI <paramref name="tank"/>,
    /// matching <c>SprocketSmokeLaunchers.Runtime.Input</c>'s exact volley reservation, tube geometry, and audio.
    /// </summary>
    public static bool TryFireAiSmokeSalvo(VehicleBehaviour? tank, Action<string>? detailLog = null)
    {
        if (tank == null || tank.WasCollected || tank.Rigidbody == null || (tank.Flags & VehicleFlags.Enabled) == 0)
            return false;

        try
        {
            if (!IsSmokeModReady(out var session, out var banks)) return false;
            if (cloudReadyProp == null || cloudFreeProp == null || cloudLaunchMethod == null ||
                rulesCanVolleyMethod == null || geomMuzzleMethod == null || geomDirectionMethod == null ||
                ammoTrySpendMethod == null)
                return false;

            var volley = CollectReadyBanks(tank, session!, banks!);
            if (volley.Count == 0) return false;

            bool poolReady = cloudReadyProp.GetValue(null) is bool r && r;
            int freeClouds = cloudFreeProp.GetValue(null) is int f ? f : 0;
            if (!poolReady || rulesCanVolleyMethod.Invoke(null, new object[] { volley.Count, freeClouds }) is not bool canVolley || !canVolley)
                return false;

            int tubes = rulesTubesField?.GetValue(null) is int t && t > 0 ? t : 3;
            float speed = rulesSpeedField?.GetValue(null) is float s && float.IsFinite(s) && s > 0f ? s : 15f;
            var bodyVel = Vector3.ClampMagnitude(tank.Rigidbody.linearVelocity, 30f);

            int firedBanks = 0;
            for (int b = 0; b < volley.Count; b++)
            {
                var bank = volley[b];
                var ammo = bankAmmoField!.GetValue(bank);
                if (ammo == null || ammoTrySpendMethod.Invoke(ammo, new[] { session! }) is not bool spent || !spent)
                    continue;

                var model = bankModelField!.GetValue(bank) as VehicleObjectModel;
                if (model == null) continue;

                firedBanks++;
                var scale = model.GetModelScale();
                var soundPos = Vector3.zero;

                for (int i = 0; i < tubes; i++)
                {
                    if (geomMuzzleMethod.Invoke(null, new object[] { i }) is not System.Numerics.Vector3 mouth ||
                        geomDirectionMethod.Invoke(null, new object[] { i }) is not System.Numerics.Vector3 axis)
                        continue;

                    var origin = model.ModelPosition + model.ModelRotation * Vector3.Scale(new Vector3(mouth.X, mouth.Y, mouth.Z), scale);
                    var velocity = (model.ModelRotation * Vector3.Scale(new Vector3(axis.X, axis.Y, axis.Z), scale)).normalized * speed;
                    velocity += bodyVel;
                    soundPos += origin;
                    cloudLaunchMethod.Invoke(null, new object[] { origin, velocity });
                }

                if (audioPlayMethod != null)
                {
                    var voice = bankVoiceField?.GetValue(bank);
                    audioPlayMethod.Invoke(null, new object?[] { voice, soundPos / tubes });
                }
            }

            if (firedBanks > 0)
                detailLog?.Invoke($"SmokeBridge: AI fired {firedBanks} bank(s) ({firedBanks * tubes} grenades)");
            return firedBanks > 0;
        }
        catch { return false; }
    }
}

/// <summary>
/// Reflection bridge for mobility &amp; gunnery mods:
/// <c>SprocketWheeledVehicles</c>, <c>SprocketStabilization</c>, and <c>SprocketHydropneumatic</c>,
/// plus aggregated <see cref="InspectAll"/> snapshot builder.
/// </summary>
public static class VehicleModBridge
{
    private const string WheeledPartGuid = "9a4e7c12-3b8f-4e51-a219-6c8d3f0e5b41";
    private const string HydroPartGuid = "75f3d8e2-6c19-4b27-9f50-481c6a8d02b4";

    private static bool resolved;

    // Wheeled
    private static MethodInfo? isBoundWheeledTrackMethod;

    // Hydropneumatic
    private static FieldInfo? hydroTracksField;

    // Stabilization
    private static PropertyInfo? stabMasterEnabledProp;
    private static MethodInfo? stabTechEnabledMethod;
    private static MethodInfo? stabBlueprintOfMethod;
    private static MethodInfo? stabGetBlueprintFlagMethod;
    private static MethodInfo? stabKeyOfMethod;
    private static MethodInfo? stabGetFlagMethod;

    private static void EnsureResolved()
    {
        if (resolved) return;
        resolved = true;
        try
        {
            const BindingFlags anyStatic = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

            var wheeledType = BridgeReflection.FindType("SprocketWheeledVehicles.RuntimeWheeled");
            isBoundWheeledTrackMethod = wheeledType?.GetMethod("IsBoundWheeledTrack", anyStatic, null, new[] { typeof(IntPtr) }, null);

            var hydroType = BridgeReflection.FindType("SprocketHydropneumatic.RuntimeHydro");
            hydroTracksField = hydroType?.GetField("Tracks", anyStatic);

            var stabType = BridgeReflection.FindType("SprocketStabilization.StabilizerState");
            if (stabType != null)
            {
                stabMasterEnabledProp = stabType.GetProperty("MasterEnabled", anyStatic);
                stabTechEnabledMethod = stabType.GetMethod("TechEnabled", anyStatic, null, new[] { typeof(VehicleComponent) }, null);
                stabBlueprintOfMethod = stabType.GetMethod("BlueprintOf", anyStatic, null, new[] { typeof(TraverseMotor) }, null);
                stabGetBlueprintFlagMethod = stabType.GetMethod("GetBlueprintFlag", anyStatic, null, new[] { typeof(Il2CppObjectBase) }, null);
                stabKeyOfMethod = stabType.GetMethod("KeyOf", anyStatic, null, new[] { typeof(VehicleComponent) }, null);
                var keyType = stabKeyOfMethod?.ReturnType;
                if (keyType != null)
                    stabGetFlagMethod = stabType.GetMethod("GetFlag", anyStatic, null, new[] { keyType }, null);
            }
        }
        catch { }
    }

    public static bool IsWheeled(VehicleBehaviour? tank)
    {
        if (tank == null || tank.WasCollected) return false;
        try
        {
            EnsureResolved();
            if (isBoundWheeledTrackMethod != null)
            {
                var tracks = tank.GetComponentsInChildren<TrackBehaviour>();
                if (tracks != null)
                {
                    for (int i = 0; i < tracks.Length; i++)
                    {
                        var tr = tracks[i];
                        if (tr != null && !tr.WasCollected &&
                            isBoundWheeledTrackMethod.Invoke(null, new object[] { tr.Pointer }) is bool bound && bound)
                            return true;
                    }
                }
            }

            return HasTrackMountGuid(tank, WheeledPartGuid);
        }
        catch { return false; }
    }

    public static bool HasHydropneumatic(VehicleBehaviour? tank)
    {
        if (tank == null || tank.WasCollected) return false;
        try
        {
            EnsureResolved();
            if (hydroTracksField?.GetValue(null) is IDictionary hydroTracks && hydroTracks.Count > 0)
            {
                var tracks = tank.GetComponentsInChildren<TrackBehaviour>();
                if (tracks != null)
                {
                    for (int i = 0; i < tracks.Length; i++)
                    {
                        var tr = tracks[i];
                        if (tr != null && !tr.WasCollected && hydroTracks.Contains(tr.Pointer))
                            return true;
                    }
                }
            }

            return HasTrackMountGuid(tank, HydroPartGuid);
        }
        catch { return false; }
    }

    private static bool HasTrackMountGuid(VehicleBehaviour tank, string targetGuid)
    {
        var vehicle = tank.VehicleInfo?.TryCast<Vehicle>();
        var items = vehicle?.ObjectReader?.Items;
        if (items == null) return false;

        int itemCount = BridgeReflection.ReadIl2CppCount(items);
        for (int i = 0; i < itemCount; i++)
        {
            var comps = items[i]?.Components;
            int compCount = BridgeReflection.ReadIl2CppCount(comps);
            for (int j = 0; j < compCount; j++)
            {
                var ta = comps![j]?.TryCast<TrackAssembly>();
                if (ta == null) continue;
                string? guid = null;
                try { guid = ta.Suspensions?.SharedMountBlueprint?.Blueprint?.partGuid; } catch { }
                if (string.Equals(guid, targetGuid, StringComparison.OrdinalIgnoreCase))
                    return true;
            }
        }
        return false;
    }

    public static bool IsStabilized(VehicleBehaviour? tank)
    {
        if (tank == null || tank.WasCollected) return false;
        try
        {
            EnsureResolved();
            if (stabMasterEnabledProp == null) return false;
            if (stabMasterEnabledProp.GetValue(null) is bool master && !master) return false;

            var vehicle = tank.VehicleInfo?.TryCast<Vehicle>();
            var items = vehicle?.ObjectReader?.Items;
            if (items == null) return false;

            int itemCount = BridgeReflection.ReadIl2CppCount(items);
            for (int i = 0; i < itemCount; i++)
            {
                var comps = items[i]?.Components;
                int compCount = BridgeReflection.ReadIl2CppCount(comps);
                for (int j = 0; j < compCount; j++)
                {
                    var motor = comps![j]?.TryCast<TraverseMotor>();
                    if (motor == null) continue;
                    try { if (!motor.Connected) continue; } catch { continue; }

                    if (stabTechEnabledMethod != null &&
                        stabTechEnabledMethod.Invoke(null, new object?[] { motor }) is bool techOk && !techOk)
                        continue;

                    if (stabBlueprintOfMethod != null && stabGetBlueprintFlagMethod != null)
                    {
                        var bp = stabBlueprintOfMethod.Invoke(null, new object?[] { motor });
                        if (bp != null &&
                            stabGetBlueprintFlagMethod.Invoke(null, new object?[] { bp }) is bool bpFlag && bpFlag)
                            return true;
                    }

                    if (stabKeyOfMethod != null && stabGetFlagMethod != null)
                    {
                        var key = stabKeyOfMethod.Invoke(null, new object?[] { motor });
                        if (key != null &&
                            stabGetFlagMethod.Invoke(null, new object?[] { key }) is bool legacyFlag && legacyFlag)
                            return true;
                    }
                }
            }
        }
        catch { }
        return false;
    }

    /// <summary>
    /// Aggregates all optional mod capabilities on a single live vehicle into a <see cref="ModBridgeSnapshot"/>.
    /// </summary>
    public static ModBridgeSnapshot InspectAll(VehicleBehaviour? tank, Cannon? mainCannon)
    {
        if (tank == null || tank.WasCollected)
        {
            return new ModBridgeSnapshot(false, false, false, false, false, false, 0f, 0f);
        }

        bool isWheeled = IsWheeled(tank);
        bool isStabilized = IsStabilized(tank);
        bool hasHydro = HasHydropneumatic(tank);
        BallisticsBridge.InspectVehicle(tank, mainCannon, out var hasAtgm, out var hasMixedAmmo, out var extraHullMm, out var extraTurretMm);
        bool hasSmoke = SmokeBridge.HasLoadedSmokeBanks(tank);

        return new ModBridgeSnapshot(
            IsWheeled: isWheeled,
            IsStabilized: isStabilized,
            HasHydropneumatic: hasHydro,
            HasAtgm: hasAtgm,
            HasMixedAmmo: hasMixedAmmo,
            HasReadySmoke: hasSmoke,
            ExtraFrontHullArmorMm: extraHullMm,
            ExtraFrontTurretArmorMm: extraTurretMm);
    }
}
