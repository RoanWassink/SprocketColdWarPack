namespace PlateDestructionP0;

// ================================================================================================
// 1.0.7: Pure managed running-gear (roadwheels, sprockets, idlers, return rollers, suspension arms)
// damage & strength calculations. No Unity or Il2Cpp types so Logic tests run standalone.
// ================================================================================================

public enum RunningGearRole
{
    Roadwheel,
    Sprocket,
    Idler,
    Roller
}

/// <summary>Strength, blast attenuation, kinetic hit damage, and track-snap rules for running-gear components.</summary>
public static class RunningGearMath
{
    public const int MaxWheelsPerBlast=10;
    public const int RoadwheelsForTrackBreak=2;
    public const double WheelBlastRadiusFactor=0.68;

    public static double RoleStrengthMultiplier(RunningGearRole role)=>role switch
    {
        RunningGearRole.Roller=>0.55,
        RunningGearRole.Roadwheel=>1.00,
        RunningGearRole.Idler=>1.15,
        RunningGearRole.Sprocket=>1.30,
        _=>1.00
    };

    /// <summary>Blast/kinetic failure threshold of one wheel unit given base roadwheel strength, role, and wheel radius.</summary>
    public static double WheelStrength(double baseStrength,RunningGearRole role,double radiusM)
    {
        double b=baseStrength>0&&!double.IsNaN(baseStrength)&&!double.IsInfinity(baseStrength)?baseStrength:80.0;
        double sizeFactor=radiusM>0&&!double.IsNaN(radiusM)&&!double.IsInfinity(radiusM)
            ?Math.Clamp(Math.Sqrt(radiusM/0.35),0.75,1.35)
            :1.0;
        return Math.Clamp(b*RoleStrengthMultiplier(role)*sizeFactor,15.0,500.0);
    }

    /// <summary>Accumulated damage needed to also shear off the external suspension arm / bogie housing.</summary>
    public static double ArmShearStrength(double wheelStrength)=>wheelStrength*1.45;

    /// <summary>Effective surface distance from a blast center to a wheel hub of radius wheelRadiusM.</summary>
    public static double EffectiveBlastDistance(double centerDistM,double wheelRadiusM)
    {
        double r=wheelRadiusM>0&&!double.IsNaN(wheelRadiusM)&&!double.IsInfinity(wheelRadiusM)
            ?Math.Clamp(wheelRadiusM,0.08,0.85)*0.45
            :0.14;
        return Math.Max(0.0,centerDistM-r);
    }

    /// <summary>Blast damage against a heavy steel running-gear unit (tighter falloff radius than thin sheet-metal skirts).</summary>
    public static double WheelBlastDamage(double effBase,double calibreMm,double effDistM,double blastRadiusPer100mm,double minCalibreMm)
        =>BlastMath.Damage(effBase,calibreMm,effDistM,blastRadiusPer100mm*WheelBlastRadiusFactor,minCalibreMm);

    /// <summary>Damage dealt to a wheel/sprocket/idler unit by a direct kinetic projectile hit.</summary>
    public static double KineticWheelDamage(double energyMJ,int calibreMm)
    {
        double e=energyMJ>0&&!double.IsNaN(energyMJ)&&!double.IsInfinity(energyMJ)?energyMJ:0.0;
        int c=calibreMm>0?calibreMm:0;
        if(c<20&&e<0.15)return 0.0;
        double eDmg=e*16.0;
        double cDmg=c>=45?(c-30.0)*1.25:c*0.45;
        return Math.Max(eDmg,cDmg);
    }

    /// <summary>Blast failure threshold of one track belt assembly given base roadwheel strength.</summary>
    public static double TrackStrength(double baseStrength)
    {
        double b=baseStrength>0&&!double.IsNaN(baseStrength)&&!double.IsInfinity(baseStrength)?baseStrength:80.0;
        return Math.Clamp(b*1.65,30.0,700.0);
    }

    /// <summary>True when losing the sprocket, idler, at least two roadwheels, or sufficient direct track blast damage snaps the track.</summary>
    public static bool ShouldBreakTrack(bool sprocketLost,bool idlerLost,int roadwheelsLost)
        =>ShouldBreakTrack(sprocketLost,idlerLost,roadwheelsLost,0.0,double.PositiveInfinity);

    /// <summary>True when losing the sprocket, idler, at least two roadwheels, or sufficient direct track blast damage snaps the track.</summary>
    public static bool ShouldBreakTrack(bool sprocketLost,bool idlerLost,int roadwheelsLost,double trackBlastDamage,double trackStrength)
        =>sprocketLost||idlerLost||roadwheelsLost>=RoadwheelsForTrackBreak||(trackStrength>0&&trackBlastDamage>=trackStrength);

    /// <summary>Shifts a track ground-support rest height upward toward the hull bottom when a supporting roadwheel is blown off, preserving sign convention.</summary>
    public static float ShiftBeltRestHeight(float origRestHeight,float wheelBottomLocalY,float liftM)
    {
        _ = wheelBottomLocalY;
        float lift=Math.Clamp(liftM,0.05f,0.50f);
        if(origRestHeight<0f)
            return Math.Min(origRestHeight+lift,-0.02f);
        return Math.Max(origRestHeight-lift,0.02f);
    }
}
