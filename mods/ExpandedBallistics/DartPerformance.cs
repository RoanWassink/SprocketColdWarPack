namespace SprocketExpandedBallistics;

// Missing options mean the original, unchanged APFSDS model.
internal sealed record DartOptions(string Response,double SabotMassPercent);

internal static class DartBacking
{
    internal const string Stop="Stopped by backing plate";

    // Conservative game thresholds, not a penetration formula. Only resolve a
    // native deflection after a confirmed perforation on this same straight ray.
    internal static bool Exhausted(double initial,double residual,double diameter,double plate,double angle)=>
        double.IsFinite(initial)&&double.IsFinite(diameter)&&double.IsFinite(plate)&&
        initial>0&&residual>0&&residual<=initial*.05&&residual<=diameter&&
        plate>=2*residual&&angle is >=0 and <70;
}

// These are bounded game estimates. Native remains authoritative for speed,
// direction, ricochets and spall. Only the extra resistance caused by damage
// is added here. The existing plate charge already accounts for erosion.
internal readonly record struct DartWear(double InitialMm,double InitialLengthMm,double Slenderness,
    string Response,double Erosion=0,double Yaw=0,double Bend=0,double Cracking=0)
{
    internal double LengthMm=>InitialLengthMm*Math.Max(0,1-Erosion);
    internal bool Broken=>Cracking>=1;
    internal string Condition=>Broken?"fractured":Cracking>=.65?"cracked":Bend>=.3?"bent":Yaw>.15?"tilted":Erosion>0?"worn":"intact";
    internal string Summary=>FormattableString.Invariant($"The dart was {Condition}. Estimated length fell from {InitialLengthMm:0} to {LengthMm:0} mm with {Yaw*10:0.0}° of tilt.");
    internal static DartWear Start(DartOptions options,double entryMm,double lengthM,double diameterM)=>
        new(entryMm,lengthM*1000,Math.Clamp(lengthM/diameterM/30,.5,1.5),options.Response);

    // Accumulate exposure by confirmed resistance, never by collider count.
    // Integrate the extra cost across the crossing. Splitting a uniform sheet
    // therefore leaves the same state and loss as one uninterrupted crossing.
    internal DartWear Cross(double resistance,double obliqueMm,out double extra)
    {
        extra=0;
        if(!(InitialMm>0&&resistance>0&&double.IsFinite(resistance)&&double.IsFinite(obliqueMm)))return this;
        double load=resistance/InitialMm,side=Math.Clamp(obliqueMm,0,resistance)/InitialMm*Slenderness;
        double bendRate=Response=="tough"?1.1:Response=="brittle"?.55:.8;
        double crackRate=Response=="tough"?.7:Response=="brittle"?1.65:1.15;
        double yaw=Yaw+side*.65,bend=Bend+side*bendRate,cracks=Cracking+side*crackRate;
        double fractured=Cracking>=1?1:cracks<=1?0:(cracks-1)/(cracks-Cracking);
        // Length is a diagnostic of paid work, not a second speed multiplier.
        // Side loading is deliberately absent at normal incidence.
        extra=resistance*(.045*(Yaw+yaw)+.035*(Bend+bend)+.18*fractured);
        return this with {Erosion=Math.Min(1,Erosion+.70*load+.06*side+.12*load*fractured),
            Yaw=yaw,Bend=bend,Cracking=cracks};
    }

    internal DartWear Travel(double available,double resistance,double obliqueMm,out double extra)
    {
        var full=Cross(resistance,obliqueMm,out extra);
        if(resistance+extra<=available)return full;
        // A stopped projectile cannot have worn through the untraversed tail.
        double low=0,high=1;
        for(int i=0;i<20;i++)
        {
            double f=(low+high)*.5;
            Cross(f*resistance,f*obliqueMm,out double loss);
            if(f*resistance+loss<=available)low=f;else high=f;
        }
        return Cross(low*resistance,low*obliqueMm,out _);
    }
}

internal readonly record struct DartRange(double Speed,double EnergyMj,double PenetrationMm);

// Approximate the published DM53 120 mm velocity drop (about 110 m/s in
// 2 km from 1720 m/s). Use the flying dart only, never the sabot or bore.
// The game's own Mach curve and fixed-step integration remain in charge.
internal static class DartDrag
{
    internal const double ReferenceSpeed=1720;
    private static readonly double ReferenceLoss=Math.Log(ReferenceSpeed/1610)/2000;
    internal static double LossPerMetre(double diameterM,double massKg)
    {
        if(!double.IsFinite(diameterM)||!double.IsFinite(massKg)||diameterM<=0||massKg<=0)return 0;
        var size=diameterM/.026;
        return Math.Min(.00025,ReferenceLoss*size*size*5/massKg);
    }

    internal static double Speed(double launch,double distance,double diameterM,double massKg)=>
        launch*Math.Exp(-LossPerMetre(diameterM,massKg)*Math.Max(0,distance));

    internal static float? Calibrate(float original,float force,double diameterM,double massKg)
    {
        if(!float.IsFinite(original)||original<=0||!float.IsFinite(force)||force<=0)return null;
        double target=LossPerMetre(diameterM,massKg)*massKg*ReferenceSpeed*ReferenceSpeed;
        double ratio=target/force;
        if(!double.IsFinite(ratio)||ratio<=0||ratio>1000)return null;
        if(Math.Abs(ratio-1)<.00001)return original;
        var corrected=(float)(original*ratio);
        return float.IsFinite(corrected)&&corrected>0?corrected:null;
    }
}
internal readonly record struct DartTrial(double ResistanceMm,double RemainingMm,DartWear? Wear);
internal sealed record DartPerformance(ShellProfile Profile,DartBallistics Body,double LaunchKg,
    ShellStorageDimensions Package,bool Limited,double LimitMm)
{
    internal double Ratio=>Body.Length/Body.Diameter;
    internal static bool Supported(ShellProfile p)=>p.Behavior=="apfsds"&&!p.Settings.HasCarrier&&
        !ShellBalance.Powered(p)&&ShellBalance.Carrier(p)=="sabot";
    internal static DartPerformance Create(ShellProfile p,ShellPreviewCannon c)
    {
        var d=ShellBalance.Calculate(c.CalibreMm,c.MuzzleVelocity,c.PenetratorConstant,p);
        var raw=ShellBallistics.Calculate(c.CalibreMm,c.MuzzleVelocity,c.PenetratorConstant,p.Settings,p.Dart?.SabotMassPercent??0);
        var limit=LongRodPenetration.EnvelopeMm(d.Length,p.Settings.Density,d.Velocity);
        return new(p,d,d.Mass*(1+(p.Dart?.SabotMassPercent??0)/100),
            ShellStorageGeometry.Calculate(c.CalibreMm,c.PropellantLengthMm,p.Settings),raw.PenetratorConstant!=d.PenetratorConstant,limit);
    }
    internal DartRange At(double metres)
    {
        double speed=DartDrag.Speed(Body.Velocity,metres,Body.FlightDiameter,Body.FlightMass);
        return new(speed,.5*Body.Mass*speed*speed/1e6,LongRodPenetration.NativeBudgetMm(Body,speed));
    }
    internal DartTrial Against(ProtectionFactorTable table,double degrees,double metres,bool adaptive)
    {
        var impact=At(metres);
        var rod=adaptive?RodImpact.Capture(Body.Mass,Body.Diameter,impact.Speed,impact.PenetrationMm):default;
        double cost=ProtectionFactorTable.PathMm(table.DepthMm,degrees)*table.ImpactFactor(ProtectionThreat.LongRod,degrees,rod);
        DartWear? wear=null;
        if(rod.Valid&&Profile.Dart is {} settings)
        {
            wear=DartWear.Start(settings,impact.PenetrationMm,Body.Length,Body.Diameter)
                .Travel(impact.PenetrationMm,cost,cost*Math.Sin(degrees*Math.PI/180),out var extra);
            cost+=extra;
        }
        double left=rod.Valid?Math.Max(0,impact.PenetrationMm-cost):CassetteImpactPath.NativePassive(impact.PenetrationMm,cost);
        return new(cost,left,wear);
    }
}
