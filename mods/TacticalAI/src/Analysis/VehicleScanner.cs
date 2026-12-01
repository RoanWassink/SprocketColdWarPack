using System;
using System.Collections.Generic;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes;
using Sprocket;
using Sprocket.ArtificialIntelligence;
using Sprocket.PlateMesh;
using Sprocket.Powertrains.Engines;
using Sprocket.Powertrains.Transmissions;
using Sprocket.VehicleControl;
using Sprocket.Vehicles;
using Sprocket.Vehicles.Cannons;
using Sprocket.Vehicles.Engines;
using Sprocket.Vehicles.PlateStructures;
using Sprocket.Vehicles.Powertrains;
using Sprocket.Vehicles.Transmissions;
using Sprocket.Vehicles.Turrets;
using Sprocket.Vehicles.Weapons;
using Sprocket.Vehicles.Weapons.Cannons;
using UnityEngine;

namespace SprocketTacticalAI;

/// <summary>
/// Reads live Sprocket IL2CPP vehicle components once at spawn and builds a pure <see cref="TankSpecs"/> snapshot.
/// Every native access is guarded with <c>try/catch</c> and <c>float.IsFinite</c> fallbacks so an unreadable
/// or modded vehicle never throws.
/// </summary>
public static class VehicleScanner
{
    /// <summary>
    /// Scans a live <see cref="VehicleBehaviour"/> (plus optional <see cref="CommanderAI"/> and mod bridge flags)
    /// into a pure <see cref="TankSpecs"/> record.
    /// </summary>
    public static TankSpecs Scan(
        VehicleBehaviour tank,
        CommanderAI? commander,
        in ModBridgeSnapshot bridges)
    {
        string designName = "unknown";
        int creationYear = 1943;
        float massTons = 30f;

        Vehicle? vehicle = null;
        try
        {
            vehicle = tank?.VehicleInfo?.TryCast<Vehicle>();
        }
        catch
        {
            vehicle = null;
        }

        // 1. Design name & creation year
        try
        {
            var info = vehicle?.DesignInfo;
            if (info != null)
            {
                string? name = info.Name;
                if (!string.IsNullOrWhiteSpace(name))
                    designName = name.Trim();

                var date = info.Date;
                if (date.Valid && date.Year >= 1900 && date.Year <= 2100)
                    creationYear = date.Year;
            }
        }
        catch { }

        // 2. Mass (tons)
        massTons = ReadMassTons(tank, vehicle);

        // 3. Collect vehicle components via ObjectReader.Items
        var plates = new List<PlateStructure>();
        var cannons = new List<Cannon>();
        var layingDrives = new List<LayingDrive>();
        var engines = new List<CombustionEngine>();
        var transmissions = new List<TransmissionBlock>();
        var turretRings = new List<TurretRing>();

        CollectComponents(vehicle, plates, cannons, layingDrives, engines, transmissions, turretRings);

        // 4. Powertrain: engine HP, power-to-weight, max forward & reverse speed
        ReadMobility(
            tank,
            massTons,
            bridges.IsWheeled,
            engines,
            transmissions,
            out float powerToWeight,
            out float maxForwardKph,
            out float maxReverseKph);

        // 5. Armour estimation from PlateStructure faces + mod bridge extra armour
        ReadArmor(
            tank,
            plates,
            bridges.ExtraFrontHullArmorMm,
            bridges.ExtraFrontTurretArmorMm,
            out float frontHullEffectiveMm,
            out float frontTurretEffectiveMm,
            out float sideHullEffectiveMm,
            out bool hasFrontEraOrComposite);

        // 6. Main gun, turret ring, laying limits, reload & penetration
        ReadMainWeaponry(
            commander,
            cannons,
            layingDrives,
            turretRings,
            out bool hasTurretRing,
            out float totalAzimuthArcDeg,
            out float turretTraverseDegPerSec,
            out float gunDepressionDeg,
            out float gunElevationDeg,
            out float mainGunCaliberMm,
            out float muzzleVelocityMps,
            out float estimatedPenetrationMm,
            out float baseReloadSeconds,
            out bool hasAutoloader);

        return new TankSpecs(
            DesignName: designName,
            MassTons: massTons,
            PowerToWeightHpPerTon: powerToWeight,
            MaxForwardSpeedKph: maxForwardKph,
            MaxReverseSpeedKph: maxReverseKph,
            FrontHullEffectiveMm: frontHullEffectiveMm,
            FrontTurretEffectiveMm: frontTurretEffectiveMm,
            SideHullEffectiveMm: sideHullEffectiveMm,
            HasFrontEraOrComposite: hasFrontEraOrComposite,
            HasTurretRing: hasTurretRing,
            TotalAzimuthArcDeg: totalAzimuthArcDeg,
            TurretTraverseDegPerSec: turretTraverseDegPerSec,
            GunDepressionDeg: gunDepressionDeg,
            GunElevationDeg: gunElevationDeg,
            MainGunCaliberMm: mainGunCaliberMm,
            MainGunMuzzleVelocityMps: muzzleVelocityMps,
            EstimatedPenetrationMm: estimatedPenetrationMm,
            BaseReloadSeconds: baseReloadSeconds,
            HasAutoloader: hasAutoloader,
            IsStabilized: bridges.IsStabilized,
            IsWheeled: bridges.IsWheeled,
            HasHydropneumatic: bridges.HasHydropneumatic,
            HasAtgmLauncher: bridges.HasAtgm,
            HasMixedAmmo: bridges.HasMixedAmmo,
            HasSmokeLaunchers: bridges.HasReadySmoke,
            CreationYear: creationYear);
    }

    private static float ReadMassTons(VehicleBehaviour? tank, Vehicle? vehicle)
    {
        try
        {
            var rb = tank?.Rigidbody;
            if (rb != null)
            {
                float tons = rb.mass / 1000f;
                if (float.IsFinite(tons) && tons > 0.5f && tons < 1000f)
                    return tons;
            }
        }
        catch { }

        try
        {
            if (tank != null)
            {
                float tons = tank.Mass / 1000f;
                if (float.IsFinite(tons) && tons > 0.5f && tons < 1000f)
                    return tons;
            }
        }
        catch { }

        try
        {
            if (vehicle != null)
            {
                float tons = vehicle.Mass / 1000f;
                if (float.IsFinite(tons) && tons > 0.5f && tons < 1000f)
                    return tons;
            }
        }
        catch { }

        return 30f;
    }

    private static void CollectComponents(
        Vehicle? vehicle,
        List<PlateStructure> plates,
        List<Cannon> cannons,
        List<LayingDrive> layingDrives,
        List<CombustionEngine> engines,
        List<TransmissionBlock> transmissions,
        List<TurretRing> turretRings)
    {
        if (vehicle == null) return;
        try
        {
            var reader = vehicle.ObjectReader;
            var items = reader?.Items;
            if (reader == null || items == null) return;

            int count = reader.Count;
            for (int i = 0; i < count; i++)
            {
                VehicleObject? obj = null;
                try { obj = items[i]; } catch { continue; }
                if (obj == null) continue;

                var behaviours = obj.behaviours;
                if (behaviours == null) continue;

                int compCount = behaviours.Length;
                for (int c = 0; c < compCount; c++)
                {
                    VehicleComponent? comp = null;
                    try { comp = behaviours[c]; } catch { continue; }
                    if (comp == null) continue;

                    try
                    {
                        var plate = comp.TryCast<PlateStructure>();
                        if (plate != null) { plates.Add(plate); continue; }
                    }
                    catch { }

                    try
                    {
                        var cannon = comp.TryCast<Cannon>();
                        if (cannon != null) { cannons.Add(cannon); continue; }
                    }
                    catch { }

                    try
                    {
                        var drive = comp.TryCast<LayingDrive>();
                        if (drive != null) { layingDrives.Add(drive); continue; }
                    }
                    catch { }

                    try
                    {
                        var engine = comp.TryCast<CombustionEngine>();
                        if (engine != null) { engines.Add(engine); continue; }
                    }
                    catch { }

                    try
                    {
                        var tx = comp.TryCast<TransmissionBlock>();
                        if (tx != null) { transmissions.Add(tx); continue; }
                    }
                    catch { }

                    try
                    {
                        var ring = comp.TryCast<TurretRing>();
                        if (ring != null) { turretRings.Add(ring); }
                    }
                    catch { }
                }
            }
        }
        catch { }
    }

    private static void ReadMobility(
        VehicleBehaviour? tank,
        float massTons,
        bool isWheeled,
        List<CombustionEngine> engines,
        List<TransmissionBlock> transmissions,
        out float powerToWeight,
        out float maxForwardKph,
        out float maxReverseKph)
    {
        float totalHp = 0f;

        // Try live PowertrainBehaviour first
        PowertrainBehaviour? powertrain = null;
        try
        {
            if (tank != null && tank.TryGetModule<VehiclePowertrainBehaviourModule>(out var module) && module != null)
                powertrain = module.powertrain;
        }
        catch { }

        if (powertrain != null)
        {
            try
            {
                var ptEngine = powertrain.Engine?.TryCast<IReadOnlyPowertrainEngine>();
                if (ptEngine != null)
                {
                    float torque = ptEngine.MaxTorque;
                    float rpm = ptEngine.TargetMaxRPM > 0 ? ptEngine.TargetMaxRPM : ptEngine.MaxRPM;
                    if (float.IsFinite(torque) && float.IsFinite(rpm) && torque > 0f && rpm > 0f)
                    {
                        // Peak-to-average torque curve adjustment (~0.88)
                        float hp = (torque * rpm / 7127f) * 0.88f;
                        if (float.IsFinite(hp) && hp > 10f)
                            totalHp = hp;
                    }
                }
            }
            catch { }
        }

        // Fall back or sum from CombustionEngine blueprints if live powertrain gave nothing
        if (totalHp <= 1f && engines.Count > 0)
        {
            float sumHp = 0f;
            for (int i = 0; i < engines.Count; i++)
            {
                try
                {
                    var bp = engines[i]?.Blueprint;
                    if (bp == null) continue;

                    float torque = bp.MaxTorque;
                    float rpm = bp.MaxRPM;
                    float hp = 0f;
                    if (float.IsFinite(torque) && float.IsFinite(rpm) && torque > 0f && rpm > 0f)
                    {
                        hp = (torque * rpm / 7127f) * 0.88f;
                    }
                    else
                    {
                        float avgPower = bp.AveragePower;
                        if (float.IsFinite(avgPower) && avgPower > 1f)
                            hp = avgPower;
                    }

                    if (float.IsFinite(hp) && hp > 0f)
                        sumHp += hp;
                }
                catch { }
            }

            if (sumHp > 1f)
                totalHp = sumHp;
        }

        if (!float.IsFinite(totalHp) || totalHp <= 1f)
            totalHp = massTons * 14f;

        powerToWeight = Math.Clamp(totalHp / Math.Max(1f, massTons), 2f, 80f);

        // Inspect transmission drive & reverse gear ratios
        int driveGearCount = 0;
        int reverseGearCount = 0;
        float minDriveRatio = float.PositiveInfinity;
        float minReverseRatio = float.PositiveInfinity;

        for (int i = 0; i < transmissions.Count; i++)
        {
            try
            {
                var bp = transmissions[i]?.Blueprint;
                if (bp == null) continue;

                var dRatios = bp.GetDriveGearRatios();
                if (dRatios != null)
                {
                    for (int g = 0; g < dRatios.Length; g++)
                    {
                        float r = MathF.Abs(dRatios[g]);
                        if (float.IsFinite(r) && r > 0.05f)
                        {
                            driveGearCount++;
                            if (r < minDriveRatio) minDriveRatio = r;
                        }
                    }
                }

                var rRatios = bp.GetReverseGearRatios();
                if (rRatios != null)
                {
                    for (int g = 0; g < rRatios.Length; g++)
                    {
                        float r = MathF.Abs(rRatios[g]);
                        if (float.IsFinite(r) && r > 0.05f)
                        {
                            reverseGearCount++;
                            if (r < minReverseRatio) minReverseRatio = r;
                        }
                    }
                }
            }
            catch { }
        }

        // Also check live IReadOnlyTransmission if blueprint ratios weren't read
        if (driveGearCount == 0 && powertrain != null)
        {
            try
            {
                var liveTxs = powertrain.Transmissions;
                if (liveTxs != null)
                {
                    for (int i = 0; i < liveTxs.Length; i++)
                    {
                        var tx = liveTxs[i]?.TryCast<IReadOnlyTransmission>();
                        if (tx == null) continue;

                        int dCount = Math.Clamp(tx.DriveGearCount, 0, 32);
                        int rCount = Math.Clamp(tx.ReverseGearCount, 0, 32);
                        for (int g = 0; g < dCount; g++)
                        {
                            float r = MathF.Abs(tx.GetGearRatio(g, TransmissionMode.Drive));
                            if (float.IsFinite(r) && r > 0.05f)
                            {
                                driveGearCount++;
                                if (r < minDriveRatio) minDriveRatio = r;
                            }
                        }

                        for (int g = 0; g < rCount; g++)
                        {
                            float r = MathF.Abs(tx.GetGearRatio(g, TransmissionMode.Reverse));
                            if (float.IsFinite(r) && r > 0.05f)
                            {
                                reverseGearCount++;
                                if (r < minReverseRatio) minReverseRatio = r;
                            }
                        }
                    }
                }
            }
            catch { }
        }

        float baseTopSpeed = isWheeled
            ? Math.Clamp(28f + 2.35f * powerToWeight, 35f, 105f)
            : Math.Clamp(16f + 1.85f * powerToWeight, 18f, 75f);

        maxForwardKph = baseTopSpeed;

        if (reverseGearCount == 0 && driveGearCount > 0)
        {
            // Transmission genuinely has no reverse gear
            maxReverseKph = 0f;
        }
        else if (float.IsFinite(minDriveRatio) && float.IsFinite(minReverseRatio) && minReverseRatio > 0.05f)
        {
            float ratioScale = Math.Clamp(minDriveRatio / minReverseRatio, 0.06f, 1.0f);
            maxReverseKph = Math.Clamp(maxForwardKph * ratioScale, 3.5f, maxForwardKph);
        }
        else
        {
            maxReverseKph = Math.Clamp(maxForwardKph * (isWheeled ? 0.45f : 0.25f), 4f, 45f);
        }
    }

    private static void ReadArmor(
        VehicleBehaviour? tank,
        List<PlateStructure> plates,
        float extraFrontHullArmorMm,
        float extraFrontTurretArmorMm,
        out float frontHullEffectiveMm,
        out float frontTurretEffectiveMm,
        out float sideHullEffectiveMm,
        out bool hasFrontEraOrComposite)
    {
        var frontHullSamples = new List<float>();
        var frontTurretSamples = new List<float>();
        var sideHullSamples = new List<float>();

        Transform? hullTf = null;
        try { hullTf = tank?.transform; } catch { }

        float thicknessToMm = 1f;
        try
        {
            float unitScale = Loop.ThicknessToWorldUnits;
            if (float.IsFinite(unitScale) && unitScale > 0.00001f)
                thicknessToMm = unitScale * 1000f;
        }
        catch { thicknessToMm = 1f; }

        for (int p = 0; p < plates.Count; p++)
        {
            var plate = plates[p];
            if (plate == null) continue;

            try
            {
                if (!plate.HasMesh) continue;
                var plateMesh = plate.Mesh;
                var editMesh = plateMesh?.EditMesh;
                if (editMesh == null) continue;

                Transform? plateTf = null;
                try { plateTf = plate.transform; } catch { }

                bool isTurret = false;
                try { isTurret = FindInAncestry<TurretRing>(plateTf) != null; } catch { }

                int faceCount = Math.Min(editMesh.FaceCount, 2048);
                for (int f = 0; f < faceCount; f++)
                {
                    Face? face = null;
                    try { face = editMesh.GetFace(f); } catch { continue; }
                    if (face == null) continue;

                    Vector3 worldNormal;
                    try
                    {
                        worldNormal = plateTf != null ? plateTf.TransformDirection(face.normal) : face.normal;
                    }
                    catch
                    {
                        continue;
                    }

                    Vector3 localNormal = hullTf != null
                        ? hullTf.InverseTransformDirection(worldNormal)
                        : worldNormal;

                    float mag = localNormal.magnitude;
                    if (!float.IsFinite(mag) || mag < 0.001f) continue;
                    localNormal /= mag;

                    // Ignore roof / belly plates
                    if (MathF.Abs(localNormal.y) > 0.72f) continue;

                    float plateMm = ReadFaceThicknessMm(face, thicknessToMm);
                    if (!float.IsFinite(plateMm) || plateMm < 5f) continue;

                    if (localNormal.z >= 0.45f)
                    {
                        float los = plateMm / Math.Clamp(localNormal.z, 0.30f, 1f);
                        if (float.IsFinite(los))
                        {
                            if (isTurret)
                                frontTurretSamples.Add(los);
                            else
                                frontHullSamples.Add(los);
                        }
                    }
                    else if (!isTurret && MathF.Abs(localNormal.x) >= 0.65f)
                    {
                        float los = plateMm / Math.Clamp(MathF.Abs(localNormal.x), 0.40f, 1f);
                        if (float.IsFinite(los))
                            sideHullSamples.Add(los);
                    }
                }
            }
            catch { }
        }

        float baseFrontHull = UpperQuartileOrFallback(frontHullSamples, 45f);
        float baseFrontTurret = frontTurretSamples.Count > 0
            ? UpperQuartileOrFallback(frontTurretSamples, baseFrontHull)
            : baseFrontHull;
        float baseSideHull = UpperQuartileOrFallback(sideHullSamples, 25f);

        float extraHull = float.IsFinite(extraFrontHullArmorMm) ? Math.Max(0f, extraFrontHullArmorMm) : 0f;
        float extraTurret = float.IsFinite(extraFrontTurretArmorMm) ? Math.Max(0f, extraFrontTurretArmorMm) : 0f;

        frontHullEffectiveMm = baseFrontHull + extraHull;
        frontTurretEffectiveMm = baseFrontTurret + extraTurret;
        sideHullEffectiveMm = baseSideHull;
        hasFrontEraOrComposite = extraHull > 25f || extraTurret > 25f;
    }

    private static float ReadFaceThicknessMm(Face face, float thicknessToMm)
    {
        try
        {
            Loop? start = face.firstLoop;
            if (start == null) return 0f;

            int limit = Math.Clamp(face.vertexCount, 1, 16);
            Loop? current = start;
            float sum = 0f;
            int count = 0;

            for (int i = 0; i < limit && current != null; i++)
            {
                float t = current.thickness * thicknessToMm;
                if (float.IsFinite(t) && t > 0f)
                {
                    sum += t;
                    count++;
                }

                current = current.next;
                if (current == null || current.Pointer == start.Pointer)
                    break;
            }

            return count > 0 ? sum / count : 0f;
        }
        catch
        {
            return 0f;
        }
    }

    private static float UpperQuartileOrFallback(List<float> samples, float fallback)
    {
        if (samples.Count == 0) return fallback;
        samples.Sort();
        int idx = Math.Clamp((int)MathF.Floor(samples.Count * 0.75f), 0, samples.Count - 1);
        float val = samples[idx];
        return float.IsFinite(val) && val > 0f ? val : fallback;
    }

    private static void ReadMainWeaponry(
        CommanderAI? commander,
        List<Cannon> cannons,
        List<LayingDrive> layingDrives,
        List<TurretRing> turretRings,
        out bool hasTurretRing,
        out float totalAzimuthArcDeg,
        out float turretTraverseDegPerSec,
        out float gunDepressionDeg,
        out float gunElevationDeg,
        out float mainGunCaliberMm,
        out float muzzleVelocityMps,
        out float estimatedPenetrationMm,
        out float baseReloadSeconds,
        out bool hasAutoloader)
    {
        hasTurretRing = turretRings.Count > 0;
        totalAzimuthArcDeg = hasTurretRing ? 360f : 25f;
        turretTraverseDegPerSec = hasTurretRing ? 18f : 0f;
        gunDepressionDeg = -7f;
        gunElevationDeg = 18f;
        mainGunCaliberMm = 75f;
        muzzleVelocityMps = 750f;
        estimatedPenetrationMm = 110f;
        baseReloadSeconds = 6.5f;
        hasAutoloader = false;

        // Pick the Cannon with the largest caliber
        Cannon? mainCannon = null;
        float bestCaliber = -1f;
        for (int i = 0; i < cannons.Count; i++)
        {
            var c = cannons[i];
            if (c == null) continue;
            float cal = ReadCannonCaliberMm(c);
            if (cal > bestCaliber)
            {
                bestCaliber = cal;
                mainCannon = c;
            }
        }

        if (mainCannon != null && bestCaliber > 0f)
            mainGunCaliberMm = bestCaliber;

        // Read muzzle velocity, projectile mass & reload from main Cannon
        float projectileMassKg = 0f;
        float propellantLengthMm = 0f;
        float penetratorConst = 0f;
        if (mainCannon != null)
        {
            try
            {
                var bp = mainCannon.Blueprint;
                if (bp != null)
                {
                    float mv = bp.MuzzleVelocity;
                    if (!float.IsFinite(mv) || mv <= 10f)
                    {
                        try { mv = bp.RawFireInfo.MuzzleVelocity; } catch { }
                    }
                    if (float.IsFinite(mv) && mv > 50f)
                        muzzleVelocityMps = mv;

                    propellantLengthMm = bp.PropellantLength;
                    penetratorConst = bp.PenetratorConstant;
                }
            }
            catch { }

            try
            {
                var shell = mainCannon.ShellBlueprint;
                if (shell != null)
                {
                    if (float.IsFinite(shell.ProjectileMass) && shell.ProjectileMass > 0.01f)
                        projectileMassKg = shell.ProjectileMass;
                    if (propellantLengthMm <= 0f)
                        propellantLengthMm = shell.PropellantLength;
                }
            }
            catch { }

            ReadReload(mainCannon, commander, mainGunCaliberMm, projectileMassKg, out baseReloadSeconds, out hasAutoloader);
        }

        // Penetration estimate (De Marre / Krupp-inspired approximation in mm RHA)
        float dDm = Math.Max(10f, mainGunCaliberMm) / 100f;
        float expectedMassKg = Math.Max(0.05f, 14f * dDm * dDm * dDm);
        if (projectileMassKg <= 0f)
        {
            projectileMassKg = expectedMassKg;
        }

        // Calibrated so 30mm@960m/s ~89mm, 75mm@750m/s ~125mm, 88mm@1000m/s ~213mm, 120mm@1650m/s ~549mm
        float calTerm = MathF.Pow(Math.Max(10f, mainGunCaliberMm), 0.75f);
        float velTerm = MathF.Pow(Math.Max(100f, muzzleVelocityMps) / 1000f, 1.43f);
        float massTerm = Math.Clamp(MathF.Pow(Math.Max(0.02f, projectileMassKg) / expectedMassKg, 0.71f), 0.55f, 1.65f);
        float pen = 7.4f * calTerm * velTerm * massTerm;
        if (penetratorConst > 100f)
            pen *= Math.Clamp(penetratorConst / 100f, 0.9f, 1.35f);
        estimatedPenetrationMm = float.IsFinite(pen) ? Math.Clamp(pen, 15f, 950f) : 110f;

        // Check if mainCannon is mounted in a TurretRing
        TurretRing? mainRing = null;
        if (mainCannon != null)
        {
            try { mainRing = FindInAncestry<TurretRing>(mainCannon.transform); } catch { }
        }

        if (mainRing != null)
        {
            hasTurretRing = true;
            turretTraverseDegPerSec = ReadTurretTraverseRate(mainRing);
        }
        else if (mainCannon != null)
        {
            // If the vehicle has cannons but main cannon isn't under any TurretRing, it's hull/casemate mounted
            hasTurretRing = false;
        }
        else if (turretRings.Count > 0)
        {
            hasTurretRing = true;
            turretTraverseDegPerSec = ReadTurretTraverseRate(turretRings[0]);
        }

        // Read LayingDrive elevation/depression and azimuth limits
        LayingDrive? drive = FindRelevantLayingDrive(mainCannon, mainRing, layingDrives);
        ReadLayingLimits(
            drive,
            hasTurretRing,
            out totalAzimuthArcDeg,
            out gunDepressionDeg,
            out gunElevationDeg);
    }

    private static float ReadCannonCaliberMm(Cannon cannon)
    {
        try
        {
            var bp = cannon.Blueprint;
            if (bp != null && bp.Caliber > 0)
                return bp.Caliber;
        }
        catch { }

        try
        {
            var behav = cannon.Behaviour;
            if (behav != null && behav.Caliber > 0)
                return behav.Caliber;
        }
        catch { }

        try
        {
            var shell = cannon.ShellBlueprint;
            if (shell != null && shell.Diameter > 0)
                return shell.Diameter;
        }
        catch { }

        return 75f;
    }

    private static void ReadReload(
        Cannon mainCannon,
        CommanderAI? commander,
        float caliberMm,
        float projectileMassKg,
        out float reloadSeconds,
        out bool hasAutoloader)
    {
        reloadSeconds = 0f;
        hasAutoloader = false;

        try
        {
            var behav = mainCannon.Behaviour;
            if (behav != null)
            {
                var contributors = behav.LoadTaskContributors;
                int contribCount = contributors != null ? contributors.Length : 0;

                var loadTask = behav.loadTask?.TryCast<LoadTask>();
                if (loadTask != null)
                {
                    float fixedTime =
                        (float.IsFinite(loadTask.prepareTime) ? Math.Max(0f, loadTask.prepareTime) : 0f) +
                        (float.IsFinite(loadTask.pickupTime) ? Math.Max(0f, loadTask.pickupTime) : 0f) +
                        (float.IsFinite(loadTask.dropoffTime) ? Math.Max(0f, loadTask.dropoffTime) : 0f);

                    float dist = float.IsFinite(loadTask.totalDistance) ? Math.Max(0f, loadTask.totalDistance) : 0f;
                    float speed = float.IsFinite(loadTask.travelSpeed) && loadTask.travelSpeed > 0.05f
                        ? loadTask.travelSpeed
                        : 0f;

                    float total = fixedTime + (speed > 0f ? dist / speed : 0f);
                    if (float.IsFinite(total) && total > 0.1f && total < 120f)
                        reloadSeconds = total;

                    if (contribCount == 0 && caliberMm >= 75f)
                        hasAutoloader = true;
                }
            }
        }
        catch { }

        // Check CommanderAI gunners as secondary signal (autoloader / loader presence)
        if (commander != null && !hasAutoloader)
        {
            try
            {
                var gunners = commander.gunners;
                if (gunners != null && gunners.Length > 0)
                {
                    var gun = gunners[0]?.Gunner;
                    if (gun != null && gun.Functioning && gun.LoaderEnableFraction <= 0.01f && reloadSeconds > 0f && caliberMm >= 75f)
                        hasAutoloader = true;
                }
            }
            catch { }
        }

        if (!float.IsFinite(reloadSeconds) || reloadSeconds <= 0.05f)
        {
            if (caliberMm <= 40f)
                reloadSeconds = 0.35f;
            else if (caliberMm <= 60f)
                reloadSeconds = 1.2f;
            else
            {
                float massFactor = projectileMassKg > 0.1f ? MathF.Sqrt(projectileMassKg) : caliberMm / 25f;
                reloadSeconds = Math.Clamp(1.8f + massFactor * 1.45f, 2.5f, 35f);
            }
        }
    }

    private static float ReadTurretTraverseRate(TurretRing? ring)
    {
        if (ring == null) return 0f;

        try
        {
            var motor = ring.motor;
            if (motor != null)
            {
                if (!motor.Connected) return 0f;

                var tb = motor.Behaviour?.TryCast<TurretBehaviour>();
                if (tb != null && float.IsFinite(tb.MaxTraverseRate) && tb.MaxTraverseRate > 0.1f)
                    return tb.MaxTraverseRate;

                var bp = motor.MotorBlueprintSlot?.Blueprint;
                if (bp != null && float.IsFinite(bp.MaxTraverseRate) && bp.MaxTraverseRate > 0.1f)
                    return bp.MaxTraverseRate;
            }
        }
        catch { }

        return 16f;
    }

    private static LayingDrive? FindRelevantLayingDrive(
        Cannon? mainCannon,
        TurretRing? mainRing,
        List<LayingDrive> layingDrives)
    {
        if (layingDrives.Count == 0) return null;

        if (mainCannon != null)
        {
            try
            {
                var direct = FindInAncestry<LayingDrive>(mainCannon.transform);
                if (direct != null) return direct;
            }
            catch { }

            try
            {
                Transform? cannonTf = mainCannon.transform;
                for (int i = 0; i < layingDrives.Count; i++)
                {
                    var d = layingDrives[i];
                    if (d?.transform != null && cannonTf != null && cannonTf.IsChildOf(d.transform))
                        return d;
                }
            }
            catch { }
        }

        if (mainRing != null)
        {
            try
            {
                for (int i = 0; i < layingDrives.Count; i++)
                {
                    var d = layingDrives[i];
                    if (d != null && FindInAncestry<TurretRing>(d.transform)?.Pointer == mainRing.Pointer)
                        return d;
                }
            }
            catch { }
        }

        return layingDrives[0];
    }

    private static void ReadLayingLimits(
        LayingDrive? drive,
        bool hasTurretRing,
        out float totalAzimuthArcDeg,
        out float gunDepressionDeg,
        out float gunElevationDeg)
    {
        totalAzimuthArcDeg = hasTurretRing ? 360f : 25f;
        gunDepressionDeg = -7f;
        gunElevationDeg = 18f;

        if (drive == null) return;

        bool gotElev = false;
        bool gotAzi = false;

        try
        {
            var bp = drive.BlueprintSlot?.Blueprint;
            if (bp != null)
            {
                var elev = bp.Elevation;
                if (elev != null)
                {
                    float min = elev.Min;
                    float max = elev.Max;
                    if (float.IsFinite(min) && float.IsFinite(max) && (MathF.Abs(min) > 0.01f || MathF.Abs(max) > 0.01f))
                    {
                        float low = MathF.Min(min, max);
                        float high = MathF.Max(min, max);
                        gunDepressionDeg = low < 0f ? low : -Math.Clamp(elev.Range * 0.35f, 1f, 20f);
                        gunElevationDeg = high > 0f ? high : Math.Clamp(elev.Range * 0.65f, 2f, 85f);
                        gotElev = true;
                    }
                }

                var azi = bp.Azimuth;
                if (azi != null)
                {
                    float range = azi.Range;
                    if (!float.IsFinite(range) || range <= 0f)
                        range = MathF.Abs(azi.Max - azi.Min);

                    if (float.IsFinite(range) && range > 0.5f)
                    {
                        if (!hasTurretRing)
                        {
                            totalAzimuthArcDeg = Math.Clamp(range, 1f, 360f);
                            gotAzi = true;
                        }
                        else if (range < 359f && azi.Flags != 0)
                        {
                            totalAzimuthArcDeg = Math.Clamp(range, 1f, 360f);
                            gotAzi = true;
                        }
                    }
                }
            }
        }
        catch { }

        if (!gotElev || !gotAzi)
        {
            try
            {
                var trunnions = drive.Trunnions;
                if (trunnions != null)
                {
                    var c = trunnions.Constraints;
                    if (c.IsConstrained)
                    {
                        if (!gotElev && float.IsFinite(c.XMin) && float.IsFinite(c.XMax))
                        {
                            float low = MathF.Min(c.XMin, c.XMax);
                            float high = MathF.Max(c.XMin, c.XMax);
                            if (high - low > 0.5f)
                            {
                                gunDepressionDeg = low < 0f ? low : -1f;
                                gunElevationDeg = high > 0f ? high : 5f;
                            }
                        }

                        if (!gotAzi && !hasTurretRing && float.IsFinite(c.YMin) && float.IsFinite(c.YMax))
                        {
                            float yawRange = MathF.Abs(c.YMax - c.YMin);
                            if (yawRange > 0.5f)
                                totalAzimuthArcDeg = Math.Clamp(yawRange, 1f, 360f);
                        }
                    }
                }
            }
            catch { }
        }
    }

    private static T? FindInAncestry<T>(Transform? start) where T : Il2CppObjectBase
    {
        var current = start;
        for (int depth = 0; depth < 12 && current != null; depth++)
        {
            try
            {
                var component = current.GetComponent(Il2CppType.Of<T>());
                if (component != null)
                {
                    var found = component.TryCast<T>();
                    if (found != null) return found;
                }
            }
            catch { }

            try { current = current.parent; }
            catch { break; }
        }

        return null;
    }
}
