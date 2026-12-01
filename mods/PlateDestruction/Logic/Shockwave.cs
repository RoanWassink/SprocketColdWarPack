namespace PlateDestructionP0;

// ================================================================================================
// 1.1.4: Blast shockwave timing, physical tank hull impulse, buckling halo sizing,
// and unsupported addon/composite plate detachment rules. Pure managed code (zero Unity/Il2Cpp).
// ================================================================================================

public static class BlastShockwaveMath
{
    /// <summary>Staggered shockwave arrival delay (s) for secondary plates/components outward from the detonation point.</summary>
    public static double WaveDelaySeconds(double distM,double tntEq)
    {
        if(!double.IsFinite(distM)||distM<=0.35)return 0.0;
        double tnt=double.IsFinite(tntEq)&&tntEq>0?tntEq:0.0;
        double speed=Math.Clamp(22.0+4.0*Math.Log(1.0+tnt),22.0,36.0);
        return Math.Clamp((distM-0.30)/speed,0.015,0.20);
    }

    /// <summary>Radius (m) of the surrounding shockwave buckling ring punched/warped around a breached hole.</summary>
    public static double ShockwaveBuckleRadiusM(double holeRadiusM,double tntEq)
    {
        double hr=double.IsFinite(holeRadiusM)&&holeRadiusM>0?Math.Max(0.12,holeRadiusM):0.12;
        double tnt=double.IsFinite(tntEq)&&tntEq>0?tntEq:0.0;
        return Math.Clamp(hr*(2.1+0.25*Math.Log(1.0+tnt)),0.35,1.90);
    }

    /// <summary>Computes a realistic physical rigidbody shockwave impulse (N*s) and clamped lever-arm point on the target tank.</summary>
    public static bool ComputeTankImpulse(
        V3 blastPos,
        V3 tankCom,
        V3 hitPos,
        double massKg,
        double calibreMm,
        double tntEq,
        double destructionScale,
        double impulseScale,
        bool isHeat,
        out V3 impulseNs,
        out V3 applyPos,
        out double deltaVMps)
    {
        impulseNs=default;
        applyPos=tankCom;
        deltaVMps=0.0;

        if(isHeat||!(impulseScale>0)||!(massKg>500.0)||!(calibreMm>=50.0)||!double.IsFinite(massKg))
            return false;

        double tnt=Math.Clamp(double.IsFinite(tntEq)&&tntEq>0?tntEq:Math.Pow(calibreMm/100.0,3.0),0.05,40.0);
        double ds=Math.Clamp(double.IsFinite(destructionScale)&&destructionScale>0?destructionScale:1.0,0.25,4.0);
        double d=VM.Len(VM.Sub(hitPos,blastPos));
        double rWave=Math.Clamp(0.85*Math.Max(calibreMm/100.0,Math.Pow(tnt,1.0/3.0))*Math.Pow(ds,0.20),0.60,4.5);
        if(!double.IsFinite(d)||d>rWave*3.5)return false;

        double falloff=1.0/(1.0+(d/rWave)*(d/rWave));
        double magNs=9500.0*Math.Pow(tnt,0.78)*Math.Pow(ds,0.55)*Math.Clamp(impulseScale,0.0,2.5)*falloff;
        magNs=Math.Min(magNs,massKg*3.2);
        if(magNs<massKg*0.04)return false;

        var raw=VM.Sub(tankCom,blastPos);
        var dir=VM.Norm(raw,new V3(0,1,0));
        float y=(float)Math.Clamp(dir.Y+0.10,-0.25,0.28);
        var pushDir=VM.Norm(new V3(dir.X,y,dir.Z),new V3(0,1,0));

        double dv=magNs/massKg;
        if(pushDir.Y*dv>0.55)
        {
            double capY=0.55/dv;
            double horizLen=Math.Sqrt((double)pushDir.X*pushDir.X+(double)pushDir.Z*pushDir.Z);
            double horizScale=horizLen>1e-6?Math.Sqrt(Math.Max(0.0,1.0-capY*capY))/horizLen:0.0;
            pushDir=VM.Norm(new V3((float)(pushDir.X*horizScale),(float)capY,(float)(pushDir.Z*horizScale)),new V3(0,1,0));
        }

        impulseNs=VM.Mul(pushDir,magNs);
        deltaVMps=dv;

        var mid=new V3(0.5f*(hitPos.X+tankCom.X),tankCom.Y+0.25f*(hitPos.Y-tankCom.Y),0.5f*(hitPos.Z+tankCom.Z));
        var offset=VM.Sub(mid,tankCom);
        double offLen=VM.Len(offset);
        if(offLen>1.5)offset=VM.Mul(offset,1.5/offLen);
        applyPos=VM.Add(tankCom,offset);
        return true;
    }
}

public static class AddonPlateMath
{
    /// <summary>True when an addon/composite plate mounted on a parent plate has lost its structural backing support.</summary>
    public static bool IsAddonSupportLost(ReadOnlySpan<double> intactDistM,ReadOnlySpan<double> survivingDistM,out int supportedInit,out int supportedNow)
    {
        supportedInit=0;
        supportedNow=0;
        int n=Math.Min(intactDistM.Length,survivingDistM.Length);
        for(int i=0;i<n;i++)
        {
            if(!double.IsFinite(intactDistM[i])||intactDistM[i]>0.30)continue;
            supportedInit++;
            if(double.IsFinite(survivingDistM[i])&&survivingDistM[i]<=0.32)supportedNow++;
        }
        if(supportedInit==1)return supportedNow==0;
        return supportedInit>=2&&(double)supportedNow/supportedInit<0.38;
    }
}
