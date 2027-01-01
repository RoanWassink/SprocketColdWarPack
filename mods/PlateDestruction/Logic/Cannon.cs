namespace PlateDestructionP0;

// ================================================================================================
// 1.0.10: Pure managed cannon & mantlet detachment / collapse math (support-loss collar probing,
// heavy blast failure thresholds, and drop/blast kinematics). No Unity or Il2Cpp types.
// ================================================================================================

public enum CannonDetachCause
{
    None=0,
    MountLost=1,
    DirectBlast=2
}

/// <summary>Strength, blast attenuation, mounting-plate support probes, and drop kinematics for cannon assemblies.</summary>
public static class CannonMountMath
{
    public const double DefaultMountStrength=180.0;
    public const double SupportLossThreshold=0.40;
    public const double CollarRecedeMarginM=0.14;
    public const double InitialSupportMaxDistM=0.35;
    public const double BlastDamageFactor=0.55;
    public const int MaxCannonsPerBlast=4;

    /// <summary>Effective structural strength of a cannon mount &amp; mantlet given base strength and cannon calibre.</summary>
    public static double MountStrength(double baseStrength,double calibreMm)
    {
        double b=baseStrength>0&&!double.IsNaN(baseStrength)&&!double.IsInfinity(baseStrength)?baseStrength:DefaultMountStrength;
        double clampedBase=Math.Clamp(b,40.0,500.0);
        double cal=calibreMm>0&&!double.IsNaN(calibreMm)&&!double.IsInfinity(calibreMm)?Math.Max(20.0,calibreMm):75.0;
        double calScale=Math.Clamp(Math.Pow(cal/100.0,0.55),0.65,1.85);
        return clampedBase*calScale;
    }

    /// <summary>Effective surface distance from a blast center to a cannon mantlet/breech assembly.</summary>
    public static double EffectiveBlastDistance(double centerDistM,double mountRadiusM)
    {
        double d=centerDistM>=0&&!double.IsNaN(centerDistM)&&!double.IsInfinity(centerDistM)?centerDistM:0.0;
        double mr=mountRadiusM>0&&!double.IsNaN(mountRadiusM)&&!double.IsInfinity(mountRadiusM)?Math.Clamp(mountRadiusM,0.10,0.55):0.22;
        return Math.Max(0.0,d-mr*0.45);
    }

    /// <summary>HE blast damage against a cannon/mantlet assembly, scaled by progressive destruction factor.</summary>
    public static double CannonBlastDamage(double effBase,double blastCalMm,double effDistM,double radiusPer100mm,double minCalMm,double destrScale)
    {
        double raw=BlastMath.Damage(effBase,blastCalMm,effDistM,radiusPer100mm,minCalMm);
        if(raw<=0)return 0.0;
        double ds=destrScale>0&&!double.IsNaN(destrScale)&&!double.IsInfinity(destrScale)?destrScale:1.0;
        double scale=Math.Clamp(Math.Pow(Math.Max(0.25,ds),0.70),0.60,2.80);
        return raw*BlastDamageFactor*scale;
    }

    /// <summary>Radial collar offset around the cannon trunnion/mantlet mount for checking intact armor support.</summary>
    public static double CollarRadiusM(double mountRadiusM)
    {
        double mr=mountRadiusM>0&&!double.IsNaN(mountRadiusM)&&!double.IsInfinity(mountRadiusM)?mountRadiusM:0.22;
        return Math.Clamp(mr+0.10,0.22,0.48);
    }

    /// <summary>True when a previously supported cannon collar loses enough surrounding armor support to collapse.</summary>
    public static bool IsSupportLost(ReadOnlySpan<double> intactDistsM,ReadOnlySpan<double> survivingDistsM,out int supportedInitial,out int supportedNow)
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
            if(!double.IsNaN(d1)&&!double.IsInfinity(d1)&&d1>=0&&d1<=d0+CollarRecedeMarginM)
                supportedNow++;
        }
        return supportedInitial>=2&&(supportedNow/(double)supportedInitial)<SupportLossThreshold;
    }

    // Limit a surface blast to the struck wall. Kinetic penetrations still use the full chord.
    public static double GashDepth(double outerRadiusM,double wallM)=>Math.Min(outerRadiusM*0.85,wallM*1.6);
    public static double GashRadius(double outerRadiusM,double distanceM)
        =>outerRadiusM*(0.80-0.42*Math.Clamp((distanceM-outerRadiusM)/(2*outerRadiusM),0,1));

    // Only a new, near-contact gash spanning most of the barrel radius can sever it.
    // Nearby armour damage alone never qualifies, even at very high blast power.
    public static bool SeversBarrel(double holeRadiusM,double outerRadiusM,double distanceM,double damage,double strength)
        =>outerRadiusM>0&&holeRadiusM>=0.75*outerRadiusM&&distanceM>=0&&distanceM<=Math.Max(0.10,2*outerRadiusM)
          &&strength>0&&damage>=strength;

    /// <summary>Initial linear velocity, tumble rate, and ground-cast delay for a detached cannon assembly.</summary>
    public static (V3 Vel,double SpinDegPerS,double IgnoreFirstS) ComputeDetachKinematics(
        CannonDetachCause cause,
        V3 centroid,
        V3 blastPos,
        bool hasBlast,
        V3 barrelForward,
        double ratio,
        int seed)
    {
        double r=double.IsNaN(ratio)||double.IsInfinity(ratio)||ratio<0?0.0:ratio;
        var rng=new Random(seed);
        if(cause==CannonDetachCause.MountLost)
        {
            V3 dir;
            double speed;
            if(hasBlast)
            {
                var fromBlast=VM.Norm(VM.Sub(centroid,blastPos),new V3(0,0,1));
                float y=Math.Clamp(fromBlast.Y,-0.45f,0.12f)-0.18f;
                dir=VM.Norm(new V3(fromBlast.X,y,fromBlast.Z),new V3(0,-1,0));
                speed=Math.Clamp(0.8+0.45*Math.Min(r,3.0),0.8,2.4);
            }
            else
            {
                var fwd=VM.Norm(barrelForward,new V3(0,0,1));
                dir=VM.Norm(new V3(fwd.X,-0.35f,fwd.Z),new V3(0,-1,0));
                speed=1.1;
            }
            double spin=28.0+rng.NextDouble()*(80.0-28.0);
            return (VM.Mul(dir,speed),spin,0.06);
        }
        else
        {
            var dir=hasBlast
                ?Ballistics.Direction(blastPos,centroid,up:0.20)
                :VM.Norm(new V3(barrelForward.X,0.20f,barrelForward.Z),new V3(0,0.2f,1));
            double speed=Math.Clamp(2.0+1.5*Math.Min(r,3.5),2.2,6.5);
            double spin=45.0+rng.NextDouble()*(135.0-45.0);
            return (VM.Mul(dir,speed),spin,0.12);
        }
    }
}
