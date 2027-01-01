namespace PlateDestructionP0;

// ================================================================================================
// 1.1.0: Pure managed whole-vehicle module & turret destruction math (engine, transmission,
// driveshafts, fuel tanks, ammo racks, crew/interior systems, exterior fittings, and turret rings).
// No Unity or Il2Cpp types so Logic tests run standalone.
// ================================================================================================

public enum ModuleCategory
{
    None=0,
    Exterior=1,
    Fuel=2,
    Ammo=3,
    Interior=4,
    Powertrain=5
}

public enum ModuleDetachCause
{
    None=0,
    MountLost=1,
    DirectBlast=2,
    Kinetic=3
}

/// <summary>Classification, strength, blast attenuation, support-loss probes, and debris kinematics for vehicle modules &amp; turrets.</summary>
public static class ModuleDestructionMath
{
    public const double DefaultPowertrainStrength=175.0;
    public const double DefaultTurretDetachStrength=320.0;
    public const double SupportRecedeMarginM=0.14;
    public const double InitialSupportMaxDistM=0.35;
    public const double TurretSupportLossThreshold=0.40;
    public const int MaxModulesPerBlast=10;

    public static ModuleCategory ClassifyComponent(string? typeName,string? componentId,string? goName,bool includeOptics)
    {
        if(string.IsNullOrEmpty(typeName))return ModuleCategory.None;
        if(PartFilter.IsEraComponent(typeName,componentId,goName))return ModuleCategory.None;

        switch(typeName)
        {
            // Excluded or already handled by dedicated systems (plates, cannons/mantlets, running gear, tracks, colliders, decouplers).
            case "PlateStructure":
            case "Cannon":
            case "CannonBreech":
            case "CannonBarrelSegment":
            case "CannonBarrelObject":
            case "Mantlet":
            case "LayingDrive":
            case "PartDecoupler":
            // The basket owns the turret hierarchy and may carry Carousel's native ammo pool.
            case "TurretBasket":
            case "TurretRing":
            case "TrackAssembly":
            case "TrackBelt":
            case "TrackBeltSegmentArray":
            case "WheelMount":
            case "WheelMountArray":
            case "WheelArray":
            case "Axle":
            case "AxleBogie":
            case "AxleRod":
            case "Suspension":
            case "SuspensionArm":
            case "SuspensionSpring":
            case "TorsionBar":
            case "Decal":
            case "ProjectorScaler":
            case "RotationRangeArea":
            case "VehicleComponentDamageCollider":
            case "VehicleComponentDamageBoxCollider":
            case "VehicleComponentDamageMeshCollider":
            case "VehicleHingeJoint":
            case "VehiclePowertrain":
            case "ClutchBrakingPowertrain":
            case "TwinTransmissionPowertrain":
            case "PowertrainComponent":
                return ModuleCategory.None;

            case "CombustionEngine":
            case "TransmissionBlock":
            case "DriveshaftBuilder":
            case "PowertrainSteeringControls":
                return ModuleCategory.Powertrain;

            case "FuelTank":
            case "FuelReserve":
                return ModuleCategory.Fuel;

            case "AmmoRack":
            case "AmmoRackModel":
                return ModuleCategory.Ammo;

            case "CrewSeat":
            case "Radio":
            case "TraverseMotor":
            case "TraverseMotorModelComponent":
                return ModuleCategory.Interior;

            case "VehicleLight":
            case "Antenna":
            case "EngineExhaust":
            case "EngineVent":
            case "FuelPort":
            case "Stowage":
            case "SpareWheel":
                return ModuleCategory.Exterior;

            case "GunnerSight":
            case "Viewport":
            case "CommanderCupola":
            case "Hatch":
                return includeOptics?ModuleCategory.Exterior:ModuleCategory.None;

            case "VehicleObjectModel":
                if(PartFilter.IsCoreComponent(typeName,componentId))return ModuleCategory.None;
                if(!includeOptics&&PartFilter.IsOpticsOrHatch(typeName,componentId,goName))return ModuleCategory.None;
                return ModuleCategory.Exterior;

            default:
                return ModuleCategory.None;
        }
    }

    public static bool IsInternalByDefault(ModuleCategory cat)
        =>cat is ModuleCategory.Powertrain or ModuleCategory.Ammo or ModuleCategory.Interior;

    public static double ModuleStrength(ModuleCategory cat,double basePowertrainStrength,double baseExteriorStrength,double sizeM)
    {
        double pt=basePowertrainStrength>0&&!double.IsNaN(basePowertrainStrength)&&!double.IsInfinity(basePowertrainStrength)
            ?basePowertrainStrength:DefaultPowertrainStrength;
        double ext=baseExteriorStrength>0&&!double.IsNaN(baseExteriorStrength)&&!double.IsInfinity(baseExteriorStrength)
            ?baseExteriorStrength:35.0;
        double sz=sizeM>0&&!double.IsNaN(sizeM)&&!double.IsInfinity(sizeM)?sizeM:0.55;
        double sizeFactor=Math.Clamp(sz/0.55,0.55,2.0);
        return cat switch
        {
            ModuleCategory.Exterior=>Math.Clamp(ext*Math.Clamp(sz/0.35,0.5,2.2),15.0,140.0),
            ModuleCategory.Fuel=>Math.Clamp(ext*1.65*sizeFactor,40.0,140.0),
            ModuleCategory.Ammo=>Math.Clamp(pt*0.50*sizeFactor,55.0,160.0),
            ModuleCategory.Interior=>Math.Clamp(pt*0.55*sizeFactor,50.0,170.0),
            ModuleCategory.Powertrain=>Math.Clamp(pt*sizeFactor,90.0,420.0),
            _=>100.0
        };
    }

    public static double EffectiveBlastDistance(double centerDistM,double halfSizeM)
    {
        double d=centerDistM>=0&&!double.IsNaN(centerDistM)&&!double.IsInfinity(centerDistM)?centerDistM:0.0;
        double hs=halfSizeM>0&&!double.IsNaN(halfSizeM)&&!double.IsInfinity(halfSizeM)?Math.Clamp(halfSizeM,0.05,0.85):0.15;
        return Math.Max(0.0,d-hs*0.50);
    }

    public static double ModuleBlastDamage(ModuleCategory cat,double effBase,double blastCalMm,double effDistM,double radiusPer100mm,double minCalMm,double destrScale)
    {
        double raw=BlastMath.Damage(effBase,blastCalMm,effDistM,radiusPer100mm,minCalMm);
        if(raw<=0)return 0.0;
        double catFactor=cat switch
        {
            ModuleCategory.Exterior=>1.0,
            ModuleCategory.Fuel=>0.85,
            ModuleCategory.Ammo=>0.80,
            ModuleCategory.Interior=>0.85,
            ModuleCategory.Powertrain=>0.60,
            _=>0.0
        };
        if(catFactor<=0)return 0.0;
        double ds=destrScale>0&&!double.IsNaN(destrScale)&&!double.IsInfinity(destrScale)?destrScale:1.0;
        double scale=Math.Clamp(Math.Pow(Math.Max(0.25,ds),0.65),0.65,2.80);
        return raw*catFactor*scale;
    }

    public static double TurretDetachStrength(double baseTurretStrength,double ringRadiusM)
    {
        double b=baseTurretStrength>0&&!double.IsNaN(baseTurretStrength)&&!double.IsInfinity(baseTurretStrength)
            ?baseTurretStrength:DefaultTurretDetachStrength;
        double rr=ringRadiusM>0&&!double.IsNaN(ringRadiusM)&&!double.IsInfinity(ringRadiusM)
            ?Math.Clamp(ringRadiusM,0.30,1.50):0.70;
        return Math.Clamp(b,100.0,800.0)*Math.Clamp(Math.Sqrt(rr/0.70),0.70,1.65);
    }

    public static double TurretBlastDamage(double effBase,double blastCalMm,double effDistM,double radiusPer100mm,double minCalMm,double destrScale)
    {
        double raw=BlastMath.Damage(effBase,blastCalMm,effDistM,radiusPer100mm,minCalMm);
        if(raw<=0)return 0.0;
        double ds=destrScale>0&&!double.IsNaN(destrScale)&&!double.IsInfinity(destrScale)?destrScale:1.0;
        double scale=Math.Clamp(Math.Pow(Math.Max(0.25,ds),0.75),0.60,3.00);
        return raw*0.50*scale;
    }

    public static bool IsModuleSupportLost(double intactDistM,double survivingDistM)
    {
        if(double.IsNaN(intactDistM)||double.IsInfinity(intactDistM)||intactDistM<0||intactDistM>InitialSupportMaxDistM)
            return false;
        return double.IsNaN(survivingDistM)||double.IsInfinity(survivingDistM)||survivingDistM>intactDistM+SupportRecedeMarginM;
    }

    public static bool IsTurretSupportLost(ReadOnlySpan<double> intactDistsM,ReadOnlySpan<double> survivingDistsM,out int supportedInitial,out int supportedNow)
    {
        supportedInitial=0;
        supportedNow=0;
        int n=Math.Min(intactDistsM.Length,survivingDistsM.Length);
        for(int i=0;i<n;i++)
        {
            double d0=intactDistsM[i];
            if(double.IsNaN(d0)||double.IsInfinity(d0)||d0<0||d0>InitialSupportMaxDistM)continue;
            supportedInitial++;
            double d1=survivingDistsM[i];
            if(!double.IsNaN(d1)&&!double.IsInfinity(d1)&&d1>=0&&d1<=d0+SupportRecedeMarginM)
                supportedNow++;
        }
        return supportedInitial>=2&&(supportedNow/(double)supportedInitial)<TurretSupportLossThreshold;
    }

    public static double TurretDecoupleAccel(CannonDetachCause cause,double nativeBlowAccel,double ratio)
    {
        double baseAcc=nativeBlowAccel>1.0&&nativeBlowAccel<200.0&&!double.IsNaN(nativeBlowAccel)&&!double.IsInfinity(nativeBlowAccel)
            ?nativeBlowAccel:12.0;
        double r=double.IsNaN(ratio)||double.IsInfinity(ratio)||ratio<0?0.0:ratio;
        if(cause==CannonDetachCause.MountLost)
            return baseAcc*Math.Clamp(0.22+0.12*Math.Min(r,2.5),0.22,0.52);
        return baseAcc*Math.Clamp(0.55+0.25*Math.Min(r,3.0),0.55,1.25);
    }

    public static (V3 Vel,double SpinDegPerS,double IgnoreFirstS) ComputeModuleDebrisKinematics(
        ModuleCategory cat,
        ModuleDetachCause cause,
        V3 centroid,
        V3 blastPos,
        bool hasBlast,
        double ratio,
        int seed)
    {
        double r=double.IsNaN(ratio)||double.IsInfinity(ratio)||ratio<0?0.0:ratio;
        var rng=new Random(seed);
        bool mountLost=cause==ModuleDetachCause.MountLost;

        V3 DirDrop(V3 fallback)
        {
            if(!hasBlast)return VM.Norm(fallback,new V3(0,-1,0));
            var fromBlast=VM.Norm(VM.Sub(centroid,blastPos),new V3(0,0,1));
            float y=Math.Clamp(fromBlast.Y,-0.45f,0.08f)-0.22f;
            return VM.Norm(new V3(fromBlast.X,y,fromBlast.Z),new V3(0,-1,0));
        }

        if(cat==ModuleCategory.Powertrain)
        {
            if(mountLost)
            {
                var dir=DirDrop(new V3(0,-1,0.1f));
                double spd=Math.Clamp(0.6+0.4*Math.Min(r,3.0),0.6,1.8);
                double spin=20.0+rng.NextDouble()*(65.0-20.0);
                return (VM.Mul(dir,spd),spin,0.06);
            }
            var bdir=hasBlast?Ballistics.Direction(blastPos,centroid,up:0.20):new V3(0,0.2f,1);
            double bspd=Math.Clamp(1.8+1.1*Math.Min(r,3.0),1.8,5.2);
            double bspin=35.0+rng.NextDouble()*(110.0-35.0);
            return (VM.Mul(bdir,bspd),bspin,0.10);
        }

        if(cat is ModuleCategory.Fuel or ModuleCategory.Ammo or ModuleCategory.Interior)
        {
            if(mountLost)
            {
                var dir=DirDrop(new V3(0,-1,0.15f));
                double spd=Math.Clamp(0.8+0.45*Math.Min(r,3.0),0.8,2.2);
                double spin=35.0+rng.NextDouble()*(110.0-35.0);
                return (VM.Mul(dir,spd),spin,0.06);
            }
            var bdir=hasBlast?Ballistics.Direction(blastPos,centroid,up:0.28):new V3(0,0.28f,1);
            double bspd=Math.Clamp(2.5+1.6*Math.Min(r,3.0),2.5,7.5);
            double bspin=60.0+rng.NextDouble()*(190.0-60.0);
            return (VM.Mul(bdir,bspd),bspin,0.12);
        }

        // Exterior fittings (lights, optics, antennas, exhausts, stowage, hatches, spare wheels)
        if(mountLost)
        {
            var dir=DirDrop(new V3(0.1f,-1,0.1f));
            double spd=Math.Clamp(1.0+0.6*Math.Min(r,3.0),1.0,2.8);
            double spin=55.0+rng.NextDouble()*(170.0-55.0);
            return (VM.Mul(dir,spd),spin,0.06);
        }
        var edir=hasBlast?Ballistics.Direction(blastPos,centroid,up:0.30):new V3(0,0.30f,1);
        double espd=Math.Clamp(3.0+2.4*Math.Min(r,3.0),3.0,10.5);
        double espin=90.0+rng.NextDouble()*(280.0-90.0);
        return (VM.Mul(edir,espd),espin,0.12);
    }
}
