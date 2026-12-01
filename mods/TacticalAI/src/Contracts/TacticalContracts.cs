using System.Numerics;

namespace SprocketTacticalAI;

/// <summary>
/// Six distinct combat archetypes derived automatically from a tank's physical design.
/// </summary>
public enum TacticalArchetype
{
    HeavyBrawler = 0,
    HullDownMbt = 1,
    LightFlanker = 2,
    IfvSupport = 3,
    CasemateSniper = 4,
    PeekABoom = 5
}

/// <summary>
/// High-level tactical action commanded by the pure DoctrineEngine on a 4 Hz tick.
/// </summary>
public enum TacticalIntentKind
{
    AdvanceToContact = 0,
    HoldAndEngage = 1,
    SeekHullDown = 2,
    ReverseIntoDefilade = 3,
    CreepOutToPeek = 4,
    FlankArc = 5,
    AngleHullDuringReload = 6,
    HoldForAtgmGuidance = 7,
    RetreatToOverwatch = 8,
    SeekLineOfSight = 9,
    SearchLastKnown = 10
}

/// <summary>
/// Broad shell category used for smart next-round selection when Expanded Ballistics is active.
/// </summary>
public enum TacticalAmmoKind
{
    Unknown = 0,
    Kinetic = 1,      // AP, APCBC, APCR, APDS, APFSDS
    ChemicalHeat = 2, // HEAT, HEAT-FS, Tandem HEAT
    HighExplosive = 3,// HE, HESH, Frag
    Atgm = 4
}

/// <summary>
/// Raw capabilities measured once when a vehicle spawns in battle.
/// Pure value type with no Unity/Il2Cpp references so all classifiers and doctrines are 100% unit-testable.
/// </summary>
public readonly record struct TankSpecs(
    string DesignName,
    float MassTons,
    float PowerToWeightHpPerTon,
    float MaxForwardSpeedKph,
    float MaxReverseSpeedKph,
    float FrontHullEffectiveMm,
    float FrontTurretEffectiveMm,
    float SideHullEffectiveMm,
    bool HasFrontEraOrComposite,
    bool HasTurretRing,
    float TotalAzimuthArcDeg,
    float TurretTraverseDegPerSec,
    float GunDepressionDeg,       // positive magnitude or negative? Convention: negative or positive handled via MathF.Abs, store as negative e.g. -8f (or magnitude: see NormalizedDepressionDeg)
    float GunElevationDeg,        // positive degrees upward, e.g. +18f
    float MainGunCaliberMm,
    float MainGunMuzzleVelocityMps,
    float EstimatedPenetrationMm,
    float BaseReloadSeconds,
    bool HasAutoloader,
    bool IsStabilized,
    bool IsWheeled,
    bool HasHydropneumatic,
    bool HasAtgmLauncher,
    bool HasMixedAmmo,
    bool HasSmokeLaunchers,
    int CreationYear)
{
    /// <summary>Always returns downward depression capacity as a positive angle in degrees (e.g. 10f for -10 deg).</summary>
    public float DepressionMagnitudeDeg => Math.Clamp(MathF.Abs(GunDepressionDeg), 1f, 35f);

    /// <summary>Always returns upward elevation capacity as a positive angle in degrees (e.g. 18f).</summary>
    public float ElevationMagnitudeDeg => Math.Clamp(MathF.Abs(GunElevationDeg), 2f, 85f);

    /// <summary>True when reverse gear is fast enough (>= 11.5 km/h) for tactical shoot-and-scoot / turret-peek manoeuvres.</summary>
    public bool CanReverseTactically => MaxReverseSpeedKph >= 11.5f;

    /// <summary>True when the main weapon is a fixed or narrow-arc casemate (&lt; 60 deg total traverse).</summary>
    public bool IsCasemate => !HasTurretRing || TotalAzimuthArcDeg < 60f;

    /// <summary>True when primary gun fires rapidly (autocannon / fast revolver &lt;= 60 mm or reload &lt;= 1.8 s).</summary>
    public bool IsAutocannonOrRapidFire => (MainGunCaliberMm > 0f && MainGunCaliberMm <= 60f) || (BaseReloadSeconds > 0f && BaseReloadSeconds <= 1.8f);
}

/// <summary>
/// Derived tactical profile computed once at spawn from <see cref="TankSpecs"/> (plus optional user role override).
/// </summary>
public readonly record struct TacticalProfile(
    TacticalArchetype Archetype,
    float OptimalMinRangeM,
    float OptimalMaxRangeM,
    float TooCloseRetreatRangeM,
    float PreferredHullAngleDeg,
    bool CanAngleDuringReload,
    bool UseShootAndScoot,
    bool FireOnTheMoveAllowed,
    bool PreferHullDown,
    bool PreferWideFlank,
    float FlankLateralOffsetM,
    float GunDepressionMagnitudeDeg,
    float GunElevationMagnitudeDeg);

/// <summary>
/// Snapshot of optional mod capabilities on one live vehicle.
/// </summary>
public readonly record struct ModBridgeSnapshot(
    bool IsWheeled,
    bool IsStabilized,
    bool HasHydropneumatic,
    bool HasAtgm,
    bool HasMixedAmmo,
    bool HasReadySmoke,
    float ExtraFrontHullArmorMm,
    float ExtraFrontTurretArmorMm);

/// <summary>
/// Observed visible enemy candidate passed into target &amp; doctrine evaluation.
/// </summary>
public readonly record struct TargetCandidate(
    long TargetKey,
    Vector2 PositionXZ,
    float HeightY,
    Vector2 ForwardXZ,
    float DistanceM,
    bool HasGunLos,
    bool GunDepressionReachable,
    float FrontEffectiveMm,
    float SideEffectiveMm,
    float MainGunCaliberMm,
    int FriendlyAttackersAssigned,
    bool IsTargetingMe);

/// <summary>
/// Terrain query solutions cached around a unit so the 4 Hz loop stays cheap.
/// </summary>
public readonly record struct TerrainSolutions(
    bool HasHullDownPoint,
    Vector2 HullDownXZ,
    bool IsCurrentlyHullDown,
    bool HasDefiladePoint,
    Vector2 DefiladeXZ,
    bool HasFlankPoint,
    Vector2 FlankXZ,
    bool HasLosSeekPoint,
    Vector2 LosSeekXZ);

/// <summary>
/// Live per-unit state passed into <see cref="DoctrineEngine"/> on each 4 Hz tick.
/// </summary>
public sealed class UnitTacticalState
{
    public long UnitKey;
    public int Slot;
    public bool Friendly;
    public TankSpecs Specs;
    public TacticalProfile Profile;

    public Vector2 PositionXZ;
    public float HeightY;
    public Vector2 ForwardXZ;
    public float CurrentSpeedMps;
    public bool Mobile = true;
    public bool ImmobilizedByHit;

    // Weapon & reload status
    public bool GunLoaded = true;
    public float ReloadFraction = 1f;
    public int TotalShotsFired;
    public int ConsecutiveNonPenShots;
    public float LastShotAt = -999f;
    public float AtgmGuidanceHoldUntil = -999f;

    // Threat & damage awareness
    public int RecentHitsTaken;
    public int RecentPenetrationsTaken;
    public float LastHitAt = -999f;
    public float LastSmokeFiredAt = -999f;

    // Commitment & manoeuvre timers
    public long CurrentTargetKey;
    public float TargetCommittedAt = -999f;
    public TacticalIntentKind ActiveIntent = TacticalIntentKind.AdvanceToContact;
    public TacticalIntentKind CommittedIntent = TacticalIntentKind.AdvanceToContact;
    public Vector2 ActiveWaypointXZ;
    public Vector2 ManoeuvreAnchorXZ;
    public float IntentStartedAt = -999f;
    public float IntentHoldUntil = -999f;
    public float StationarySince = -999f;
    public float StalledAimSeconds;
    public int FlankSign = 1;
    public float LastContactAt = -999f;
}

/// <summary>
/// Concrete output produced by the DoctrineEngine for one unit on one 4 Hz tick.
/// Note the standing gameplay rule: <see cref="HoldFire"/> is ONLY true when physical gun LOS is blocked!
/// Suppressing fire and component/track/ERA damage shots remain enabled whenever a clear LOS exists.
/// </summary>
public readonly record struct TacticalDecision(
    TacticalIntentKind Intent,
    long SelectedTargetKey,
    Vector2 WaypointXZ,
    Vector2 DesiredFacingXZ,
    bool HasMoveWaypoint,
    bool StopToFire,
    bool FireOnTheMove,
    bool HoldFire,
    bool ForceReverseMove,
    bool TriggerSmokeSalvo,
    TacticalAmmoKind PreferredNextAmmo,
    string DiagnosticReason);
