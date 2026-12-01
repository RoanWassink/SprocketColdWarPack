namespace PlateDestructionP0;

// ================================================================================================
// 1.0.0: Whole-tank destruction toggle, EB-integrated realistic blast breach thresholds,
// localized breach radius / accumulation zones, and inward breach overpressure damage math.
// Pure managed code (no Unity / Il2Cpp types) so all managed tests can run without the game.
// ================================================================================================

/// <summary>1.0.0: Whole-tank opt-out token stored on the root StructureBlueprint.Description. Tanks are destructible by default unless [no-destruction] is present.</summary>
public static class TankDestructionFlag
{
    public const string Token="[no-destruction]";

    public static bool IsDisabled(string? description)
        =>!string.IsNullOrEmpty(description)&&description!.IndexOf(Token,StringComparison.OrdinalIgnoreCase)>=0;

    public static string? SetEnabled(string? description,bool enabled)
    {
        if(enabled)
        {
            if(!IsDisabled(description))return description;
            string s=description!;
            int idx;
            while((idx=s.IndexOf(Token,StringComparison.OrdinalIgnoreCase))>=0)
                s=s.Remove(idx,Token.Length);
            while(s.Contains("  ",StringComparison.Ordinal))s=s.Replace("  "," ");
            s=s.Trim();
            return s.Length==0?null:s;
        }
        if(IsDisabled(description))return description;
        string trimmed=(description??"").Trim();
        return trimmed.Length==0?Token:trimmed+" "+Token;
    }
}

/// <summary>1.0.0: Realistic blast breach thresholds, steep 1/(1+(d/r)^3) breach distance falloff, localized hole sizing, and 0.4 m accumulation zones.</summary>
public static class BlastBreachMath
{
    public static double EffectiveCalibreMm(int effectCalibreMm,bool ebHasData,double ebCalibreMm)
        =>ebHasData&&double.IsFinite(ebCalibreMm)&&ebCalibreMm>0?ebCalibreMm:Math.Max(0,effectCalibreMm);

    /// <summary>Plate thickness (mm RHA) this blast can realistically breach on direct contact. Uses EB telemetry directly when present (except APHE, where EB leaves breach telemetry 0), otherwise matches EB HeRules (20 mm at 100 mm HE, scaling with cal^2) and conservative HESH/APHE/HEAT rules.</summary>
    public static double EffectiveBreachMm(string? kind,double calibreMm,bool ebHasData,double ebBreachMm,double heMmAt100=20.0)
    {
        string k=(kind??"").Trim().ToLowerInvariant();
        if(k=="aphe")
        {
            if(!double.IsFinite(calibreMm)||calibreMm<=0)return 0.0;
            double ra=calibreMm/100.0;
            double apheBase=double.IsFinite(heMmAt100)&&heMmAt100>0?heMmAt100*0.50:10.0;
            return apheBase*ra*ra;
        }
        if(ebHasData&&double.IsFinite(ebBreachMm))return Math.Max(0.0,ebBreachMm);
        if(!double.IsFinite(calibreMm)||calibreMm<=0)return 0.0;
        if(k=="era"||k=="heat")return 0.0;
        double r=calibreMm/100.0;
        if(k=="hesh")return 14.0*Math.Pow(r,1.5);
        double baseMm=double.IsFinite(heMmAt100)&&heMmAt100>0?heMmAt100:20.0;
        return baseMm*r*r;
    }

    /// <summary>1.0.9: Relative TNT equivalent anchored to 100 mm HE (~40 EB power = 1.0; 155 mm ~3.7; maxed 250 mm = 12.5). APHE uses ~30% of full-HE filling equivalence when EB power telemetry is 0.</summary>
    public static double TntEquivalent(double calibreMm,bool ebHasData,double ebPower,string? kind=null)
    {
        string k=(kind??"").Trim().ToLowerInvariant();
        if(k=="aphe"&&(!ebHasData||!(ebPower>0)))
        {
            double calA=double.IsFinite(calibreMm)&&calibreMm>0?Math.Clamp(calibreMm,10.0,500.0):100.0;
            return Math.Clamp(Math.Pow(calA/100.0,3.0)*0.30,0.01,15.0);
        }
        if(ebHasData&&double.IsFinite(ebPower)&&ebPower>0)
            return Math.Clamp(ebPower/40.0,0.01,40.0);
        double cal=double.IsFinite(calibreMm)&&calibreMm>0?Math.Clamp(calibreMm,10.0,500.0):100.0;
        return Math.Clamp(Math.Pow(cal/100.0,3.0),0.01,40.0);
    }

    /// <summary>1.0.9: Progressive TNT-weighted multiplier from the DestructionFactor slider (minimal change on small 30-75 mm cannons, strong amplification on high-TNT 155-250+ mm ordnance).</summary>
    public static double DestructionScale(double destructionFactor,double tntEq)
    {
        double f=double.IsFinite(destructionFactor)?Math.Clamp(destructionFactor,0.5,3.0):1.0;
        if(Math.Abs(f-1.0)<1e-6)return 1.0;
        double tnt=double.IsFinite(tntEq)&&tntEq>0?tntEq:0.0;
        double y=Math.Clamp(Math.Log(1.0+tnt)/Math.Log(2.0),0.15,4.5);
        if(f>1.0)
            return 1.0+(f-1.0)*0.45*Math.Pow(y,1.25);
        return Math.Clamp(1.0-(1.0-f)*(0.50+0.35*y),0.20,1.0);
    }

    /// <summary>1.1.3: Gentle steel/composite RHA breach multiplier from DestructionScale so mega-HE sliders make wider holes &amp; reach without erasing 250-350 mm composite blocks in one hit.</summary>
    public static double BreachThicknessScale(double destructionFactor,double tntEq)
    {
        double ds=DestructionScale(destructionFactor,tntEq);
        if(ds>=1.0)return Math.Clamp(Math.Pow(ds,0.32),1.0,2.1);
        return Math.Clamp(Math.Pow(ds,0.65),0.30,1.0);
    }

    /// <summary>1.1.3/1.1.4: Blast hole size scaling by armour thickness: thin skirts shred wide while thicker hull/turret steel scales smoothly without tiny pinhole jumps.</summary>
    public static double ThicknessHoleScale(double localThMm)
    {
        double th=double.IsFinite(localThMm)&&localThMm>0?localThMm:20.0;
        if(th<=15.0)return 1.0;
        return Math.Clamp(Math.Pow(15.0/th,0.25),0.50,1.0);
    }

    /// <summary>1.0.9/1.1.4: Focused reach multiplier for core overpressure falloff and multi-plate blast wave propagation.</summary>
    public static double BlastReachBoost(double tntEq,double destructionFactor)
    {
        double ds=DestructionScale(destructionFactor,tntEq);
        double tntBoost=tntEq>1.0&&double.IsFinite(tntEq)?Math.Clamp(Math.Pow(tntEq,0.16),1.0,1.55):1.0;
        double sliderBoost=Math.Clamp(Math.Pow(ds,0.22),0.75,1.45);
        return Math.Clamp(tntBoost*sliderBoost,0.75,2.0);
    }

    /// <summary>Steep local overpressure falloff for actual steel breaching: 50% at rCore (~0.28 m at 100 mm, ~0.43 m at 152 mm), ~11% at 2*rCore.</summary>
    public static double BreachCapacityAtDistanceMm(double contactBreachMm,double calibreMm,double distM)
    {
        if(!double.IsFinite(contactBreachMm)||contactBreachMm<=0||!double.IsFinite(distM)||distM<0)return 0.0;
        double cal=double.IsFinite(calibreMm)&&calibreMm>0?calibreMm:100.0;
        double rCore=Math.Max(0.18,0.28*(cal/100.0));
        double u=distM/rCore;
        return contactBreachMm/(1.0+u*u*u);
    }

    /// <summary>1.0.9: Distance-attenuated breach capacity scaled by TNT reach boost and DestructionFactor.</summary>
    public static double BreachCapacityAtDistanceMm(double contactBreachMm,double calibreMm,double distM,double tntEq,double destructionFactor)
    {
        if(!double.IsFinite(contactBreachMm)||contactBreachMm<=0||!double.IsFinite(distM)||distM<0)return 0.0;
        double cal=double.IsFinite(calibreMm)&&calibreMm>0?calibreMm:100.0;
        double rCore=Math.Max(0.18,0.28*(cal/100.0)*BlastReachBoost(tntEq,destructionFactor));
        double u=distM/rCore;
        return contactBreachMm/(1.0+u*u*u);
    }

    /// <summary>True only when the plate is within 2.2x of the shell's contact breach rating (prevents tiny shells from chipping through 200 mm composite armor).</summary>
    public static bool CanAccumulateBreach(double localThMm,double contactBreachMm)
        =>double.IsFinite(localThMm)&&localThMm>0&&double.IsFinite(contactBreachMm)&&contactBreachMm>0&&localThMm<=contactBreachMm*2.2;

    /// <summary>Localized hole radius (m) proportional to calibre and breach margin (typically 0.12-0.38 m; never tears away half a turret).</summary>
    public static double BreachHoleRadiusM(double effectiveCapMm,double localThMm,double calibreMm,double maxRadiusM=0.38)
    {
        double th=Math.Max(localThMm,2.0);
        double ratio=Math.Max(1.0,effectiveCapMm/th);
        double calScale=Math.Clamp((calibreMm>0?calibreMm:100.0)/100.0,0.4,2.2);
        double r=0.08*calScale+0.09*Math.Sqrt(Math.Max(0.0,ratio-1.0))*Math.Sqrt(calScale);
        double cap=double.IsFinite(maxRadiusM)&&maxRadiusM>0.10?Math.Min(maxRadiusM,0.45):0.38;
        return Math.Clamp(r,0.09,cap);
    }

    /// <summary>1.0.9/1.1.4: TNT-, slider-, and thickness-scaled breach hole radius (smooth thickness falloff, mega-TNT boost, and calibre floor).</summary>
    public static double BreachHoleRadiusM(double effectiveCapMm,double localThMm,double calibreMm,double maxRadiusM,double tntEq,double destructionFactor)
    {
        double th=Math.Max(localThMm,2.0);
        double ratio=Math.Max(1.0,effectiveCapMm/th);
        double ds=DestructionScale(destructionFactor,tntEq);
        double calScale=Math.Clamp((calibreMm>0?calibreMm:100.0)/100.0,0.4,3.5);
        double tntCalScale=tntEq>0.05&&double.IsFinite(tntEq)?Math.Pow(tntEq,1.0/3.0):calScale;
        double effCalScale=Math.Clamp(Math.Max(calScale,tntCalScale),0.4,3.5);
        double megaBoost=tntEq>2.5&&double.IsFinite(tntEq)?Math.Clamp(1.0+0.32*Math.Log(tntEq/2.5),1.0,1.65):1.0;
        double thScale=ThicknessHoleScale(th);
        double minR=Math.Clamp(effCalScale*0.065,0.08,0.22);
        double rBase=(0.075*effCalScale+0.10*Math.Sqrt(Math.Max(0.0,ratio-1.0))*Math.Sqrt(effCalScale))*thScale*megaBoost;
        double r=rBase*Math.Clamp(Math.Pow(ds,0.34),0.70,2.0);
        double baseCap=double.IsFinite(maxRadiusM)&&maxRadiusM>0.10?Math.Clamp(maxRadiusM,0.15,1.50):0.38;
        double tntCapBoost=tntEq>1.0&&double.IsFinite(tntEq)?Math.Clamp(Math.Pow(tntEq,0.24),1.0,2.1):1.0;
        double sliderCapBoost=Math.Clamp(Math.Pow(ds,0.48),0.65,2.5);
        double capThScale=th<=18.0?1.0:Math.Clamp(Math.Pow(18.0/th,0.18),0.58,1.0);
        double dynCap=Math.Clamp(baseCap*tntCapBoost*sliderCapBoost*capThScale*Math.Sqrt(megaBoost),Math.Max(minR,Math.Min(0.18,baseCap)),Math.Max(baseCap,1.45));
        return Math.Clamp(r,minR,dynCap);
    }

    /// <summary>1.0.9/1.1.3: Residual overpressure breach capacity (mm RHA) continuing behind a freshly punched outer plate.</summary>
    public static double ResidualBreachMm(double appliedCapMm,double breachedThicknessMm)
    {
        if(!double.IsFinite(appliedCapMm)||appliedCapMm<=0)return 0.0;
        double th=double.IsFinite(breachedThicknessMm)&&breachedThicknessMm>0?breachedThicknessMm:0.0;
        return Math.Max(0.0,appliedCapMm-th*1.05);
    }

    /// <summary>Quantizes a local impact point into a 0.4 m accumulation bucket so repeated hits on the same spot weaken it without summing hits on opposite ends of the hull.</summary>
    public static (int X,int Y,int Z) ZoneKey(V3 localPt,double bucketM=0.40)
    {
        double inv=1.0/Math.Max(0.10,bucketM);
        return ((int)Math.Floor(localPt.X*inv),(int)Math.Floor(localPt.Y*inv),(int)Math.Floor(localPt.Z*inv));
    }

    /// <summary>1.0.1: Recognizes Expanded Ballistics [Solid block] composite plates whose visual mesh is a thin hollow shell.</summary>
    public static bool IsSolidBlockName(string? meshName)
        =>!string.IsNullOrEmpty(meshName)&&meshName!.IndexOf("[Solid block]",StringComparison.OrdinalIgnoreCase)>=0;

    /// <summary>1.1.2: Recognizes Expanded Ballistics composite/layered plates ([Solid block], [Layers], [FW75:...], ebCassette) whose collision depth spans the full closed volume rather than a single wall shell.</summary>
    public static bool IsCompositeBlockName(string? meshName,string? description=null)
    {
        static bool HasTag(string? s)
            =>!string.IsNullOrEmpty(s)&&(
                s!.IndexOf("[Solid block]",StringComparison.OrdinalIgnoreCase)>=0
                ||s.IndexOf("[Layers]",StringComparison.OrdinalIgnoreCase)>=0
                ||s.IndexOf("[FW75:",StringComparison.OrdinalIgnoreCase)>=0
                ||s.IndexOf("ebCassette",StringComparison.OrdinalIgnoreCase)>=0);
        return HasTag(meshName)||HasTag(description);
    }

    /// <summary>1.0.1: Realistic visual blast dent depth (mm) for non-breaching hits: thin/medium plates buckle strongly, while thick 80-350+ mm solid armor only takes realistic shallow surface pitting instead of 120 mm cave-ins.</summary>
    public static double RealisticBlastDentDepthMm(
        double rawBlastDmg,
        double localThMm,
        double blastStrengthPerMm,
        double defaultPlateStrength,
        double hullTurretBlastScale,
        double blastMaxDepthMm,
        out double effQ)
    {
        effQ=0;
        if(!double.IsFinite(rawBlastDmg)||rawBlastDmg<=0||!double.IsFinite(blastMaxDepthMm)||blastMaxDepthMm<=0)return 0;
        double th=double.IsFinite(localThMm)&&localThMm>0?localThMm:20.0;
        double boost=1.0;
        if(th>=25.0&&hullTurretBlastScale>1.0)
        {
            double taper=th<=60.0?1.0:Math.Clamp(1.0-(th-60.0)/60.0,0.0,1.0);
            boost=1.0+(hullTurretBlastScale-1.0)*taper;
        }
        double dentStr=BlastMath.Strength(blastStrengthPerMm,Math.Min(th,90.0),defaultPlateStrength)/Math.Max(0.1,boost);
        effQ=DentMath.BlastRatio(rawBlastDmg,dentStr);
        double maxCap=th<=40.0?blastMaxDepthMm:Math.Clamp(blastMaxDepthMm*Math.Pow(40.0/th,0.75),14.0,blastMaxDepthMm);
        return DentMath.BlastDepthMm(effQ,maxCap);
    }

    /// <summary>1.0.2: Blast radius (m) within which HE/HESH strips exterior ERA bricks off intact or dented armor (e.g. ~0.68 m for 152 mm HE).</summary>
    public static double EraStripRadiusM(double calibreMm,double radiusPer100Mm=0.45,double destructionScale=1.0)
    {
        if(!double.IsFinite(calibreMm)||calibreMm<50.0||!double.IsFinite(radiusPer100Mm)||radiusPer100Mm<=0)return 0.0;
        double dBoost=double.IsFinite(destructionScale)?Math.Clamp(Math.Pow(Math.Max(0.2,destructionScale),0.30),0.75,1.8):1.0;
        return Math.Clamp(radiusPer100Mm*(calibreMm/100.0)*dBoost,0.20,2.50);
    }
}

/// <summary>1.0.0/1.0.2: Realistic enclosed-compartment behind-breach overpressure &amp; fragmentation damage to exposed crew and interior modules.</summary>
public static class BreachDamageMath
{
    public static double ExcessMm(double breachCapMm,double localThMm)
    {
        if(!double.IsFinite(breachCapMm)||!double.IsFinite(localThMm))return 0.0;
        return Math.Max(0.0,breachCapMm-Math.Max(0.0,localThMm)*0.65);
    }

    /// <summary>Effective behind-armor overpressure reach (m) inside a breached compartment (~1.7 m for 75 mm HE on thin steel up to ~2.7 m for 152 mm HE).</summary>
    public static double ConeRadiusM(double calibreMm,double breachCapMm,double localThMm)
    {
        double excess=ExcessMm(breachCapMm,localThMm);
        if(excess<=1.0||!(breachCapMm>0))return 0.0;
        double energyRatio=Math.Clamp(excess/breachCapMm,0.0,1.0);
        double cal=Math.Clamp((calibreMm>0?calibreMm:100.0)/100.0,0.3,2.2);
        return Math.Clamp(0.90+1.35*cal*(0.45+0.55*Math.Sqrt(energyRatio)),0.85,3.00);
    }

    /// <summary>True if the module lies in the inward hemisphere behind the breached plate (or immediately touching the hole within nearFreeRadiusM).</summary>
    public static bool IsBehindHole(V3 holeCenter,V3 inwardNormal,V3 modulePos,double nearFreeRadiusM=0.35)
    {
        var d=VM.Sub(modulePos,holeCenter);
        double len=VM.Len(d);
        if(len<=nearFreeRadiusM)return true;
        var n=VM.Norm(inwardNormal,new V3(0,-1,0));
        return VM.Dot(d,n)/len>=-0.05;
    }

    /// <summary>Fraction (0..1) of a module/crew pool's max health removed by enclosed-compartment overpressure &amp; fragments through a fresh breach.</summary>
    public static double ModuleDamageFraction(double distM,double coneRadiusM,double calibreMm,double excessMm,double breachCapMm,bool isCrew)
    {
        if(excessMm<=1.0||!(coneRadiusM>0)||!(breachCapMm>0)||!double.IsFinite(distM)||distM<0||distM>=coneRadiusM)return 0.0;
        double energyRatio=Math.Clamp(excessMm/breachCapMm,0.0,1.0);
        double calFactor=Math.Clamp(Math.Pow(Math.Max(20.0,calibreMm)/100.0,1.35),0.30,2.2);
        double rHalf=Math.Max(0.25,coneRadiusM*0.52);
        double u=distM/rHalf;
        double taper=Math.Clamp(1.0-distM/coneRadiusM,0.0,1.0);
        double falloff=(1.0/(1.0+u*u))*Math.Sqrt(taper);
        double baseFrac=(isCrew?1.35:0.75)*calFactor*(0.45+0.55*energyRatio)*falloff;
        return Math.Clamp(baseFrac,0.0,1.0);
    }
}
