namespace PlateDestructionP0;

// Gameplay calibration for the appearance of an outer skin. Never a material resistance multiplier.
internal static class BlastSkin
{
    // Perforation can refer to the skin alone. Only intact geometry behind it provides support.
    internal static bool IsSurfaceBlast(string kind)
        =>string.Equals(kind,"he",StringComparison.OrdinalIgnoreCase)||
          string.Equals(kind,"hesh",StringComparison.OrdinalIgnoreCase);

    internal static bool CanSupport(string kind,double thicknessMm)
        =>thicknessMm is >=2.5 and <=60 &&
          (IsSurfaceBlast(kind)||string.Equals(kind,"heat",StringComparison.OrdinalIgnoreCase));

    // Thickness plus a small tolerance for tessellation. Radial blast size must not set
    // how far the punch cuts through other walls of a single folded hull mesh.
    internal static double WallReach(double thicknessMm,double scale)
        =>thicknessMm>0&&scale>0?(thicknessMm+5)/1000/scale:double.PositiveInfinity;

    // Visual limits only. The jet channel already supplies the primary HEAT damage.
    internal static double HeatRadius(double radiusM,double calibreMm)=>Math.Min(radiusM,Math.Clamp(calibreMm,20,200)/1000);

    // Missing simulation callbacks are possible on closed composite meshes.
    // Require actual surface contact, never a neighbouring plate in the blast radius.
    internal static bool HeatContact(string kind,bool snapped,bool direct,bool embedded,bool solid,double distanceM)
        =>string.Equals(kind,"heat",StringComparison.OrdinalIgnoreCase)&&
          (snapped?direct&&embedded:solid&&distanceM is >=0 and <=0.012);

    internal static (double DepthMm,double RadiusM) HeatDent(double depthMm,double radiusM,double calibreMm,double support)
    {
        double diameter=Math.Clamp(calibreMm,20,200);
        return (Math.Min(depthMm,diameter*0.064)*DeflectionScale(support),HeatRadius(radiusM,diameter));
    }

    // The game can place a penetration mark on the skin or on a deeper layer. Use
    // the original effect position, before the projector is snapped to a dent.
    internal static bool MatchesHeMark(V3 delta,V3 direction,int markCalibre,int projectileCalibre,int nominalCalibre)
    {
        if(markCalibre<=0||(markCalibre!=projectileCalibre&&markCalibre!=nominalCalibre))return false;
        double along=VM.Dot(delta,direction);
        double radius=Math.Clamp(nominalCalibre/1000.0,0.06,0.18);
        return along>=-radius&&along<=1.0&&VM.Len(VM.Sub(delta,VM.Mul(direction,along)))<=radius;
    }

    internal static double TearRadius(double radius,double support)
        =>radius*(1-0.70*support);

    internal static double DeflectionScale(double support)=>1-0.8*support;

    internal readonly record struct SurfaceArea(double Total,double Remaining)
    {
        // Keep the 78% failure threshold for free skins. Fully backed remnants can hold until 95% loss.
        // Small thick panels are eligible, but a large thick hull must never fall off as one piece.
        internal bool Collapses(double thicknessMm,double support)
            =>Total>0 && (thicknessMm<=25 || Total<=0.5) && Remaining<Total*(0.22-0.17*support);
    }

    // Use undeformed world area. Subdividing or folding a face must not change its weight.
    internal static SurfaceArea Surface(SubdivMesh mesh,PlateSide side,IReadOnlySet<int> broken,Mat4 toWorld)
    {
        var v=mesh.FlatBasis;
        var tris=mesh.FlatTris;
        double total=0,remaining=0;
        for(int i=0;i+2<tris.Length;i+=3)
        {
            int ti=i/3;
            if(side!=PlateSide.Whole && mesh.FlatTriSide is {} sides && sides[ti]!=(byte)side)continue;
            int a=tris[i],b=tris[i+1],c=tris[i+2];
            if((uint)a>=v.Length||(uint)b>=v.Length||(uint)c>=v.Length)continue;
            var ab=toWorld.Dir(VM.Sub(v[b],v[a]));
            var ac=toWorld.Dir(VM.Sub(v[c],v[a]));
            double area=0.5*VM.Len(VM.Cross(ab,ac));
            total+=area;
            if(mesh.FlatTriCell==null||!broken.Contains(mesh.FlatTriCell[ti]))remaining+=area;
        }
        return new(total,remaining);
    }
}

// Five rays in the local impact patch. Adjacent cassettes can jointly cover the patch,
// but a nearby edge cannot support a hit that misses the backing at the centre.
public sealed class BackingSamples
{
    private readonly V3[] origins;
    private readonly V3 inward;
    private readonly V3 axisU,axisV;
    private readonly Mat4 skinToWorld;
    private readonly double sampleRadius;
    private readonly double depth;
    private readonly double[] coverage=new double[5];
    internal const double DiagnosticRange=1.0;
    private double nearestFace=double.PositiveInfinity;
    private bool fullyCovered;
    internal double CassetteMm {get;set;}
    internal double CenterGapMm{get;private set;}=double.PositiveInfinity;

    internal BackingSamples(V3 center,V3 inward,double depth,double radius,Mat4? skinToWorld=null)
    {
        this.inward=inward;
        this.depth=depth;
        this.skinToWorld=skinToWorld??Mat4.Identity();
        var axis=Math.Abs(inward.Y)<0.9?new V3(0,1,0):new V3(1,0,0);
        sampleRadius=Math.Max(0.001,radius*0.55);
        axisU=VM.Norm(VM.Cross(inward,axis),default);
        axisV=VM.Cross(inward,axisU);
        var u=VM.Mul(axisU,sampleRadius);
        var v=VM.Mul(axisV,sampleRadius);
        origins=new[]{center,VM.Add(center,u),VM.Sub(center,u),VM.Add(center,v),VM.Sub(center,v)};
    }

    internal double Support=>Math.Min(coverage[0],0.5*coverage[0]+0.125*(coverage[1]+coverage[2]+coverage[3]+coverage[4]));
    // The local breach estimate only gates the visual effect. A cassette too thin
    // to arrest this blast must not leave a closed face over a through-hole.
    internal bool HoldsSkin(double breachMm)
        =>CassetteMm>breachMm&&fullyCovered;
    // Freeze the edge decision on the event so lower LODs replay the same cut.
    internal bool LipOnly {get;private set;}
    internal void SetBreach(double breachMm)
        =>LipOnly=!fullyCovered&&coverage[0]>0&&CassetteMm>breachMm;
    internal bool HasBacking=>coverage.Any(w=>w>0);

    // Interpolate the existing five samples in the impact plane. A missing sample at
    // the nose leaves that edge free, without weakening every point above the cassette.
    private double WeightAt(V3 localPoint)
    {
        var d=VM.Sub(skinToWorld.Point(localPoint),origins[0]);
        double u=VM.Dot(d,axisU),v=VM.Dot(d,axisV),r2=u*u+v*v;
        if(r2<1e-12)return coverage[0];
        double edge=(coverage[u>=0?1:2]*u*u+coverage[v>=0?3:4]*v*v)/r2;
        return coverage[0]+(edge-coverage[0])*Math.Min(1,Math.Sqrt(r2)/sampleRadius);
    }

    // Ease the reduction so a thin skin just above a cassette can still retain a lip.
    private static double TearWeight(double weight)=>weight*(2-weight);
    internal double MaxTear(double radius)=>LipOnly?radius*0.60:BlastSkin.TearRadius(radius,TearWeight(coverage.Min()));
    internal double MinTear(double radius)=>LipOnly?0:BlastSkin.TearRadius(radius,TearWeight(coverage.Max()));
    internal double LocalTear(double radius,V3 point)
    {
        double w=WeightAt(point);
        if(!LipOnly)return BlastSkin.TearRadius(radius,TearWeight(w));
        // Estimate the cassette edge halfway between supported and missing probes.
        // Relative coverage keeps a 27 mm clearance from turning into an open centre.
        double free=Math.Clamp(1-w/coverage[0],0,1);
        return free<=0.5?0:MaxTear(radius)*free;
    }

    internal V3 LimitInward(V3 point,V3 previous,V3 next)
    {
        double weight=WeightAt(point);
        if(weight<=0)return next;
        double before=VM.Dot(skinToWorld.Dir(previous),inward);
        double after=VM.Dot(skinToWorld.Dir(next),inward);
        // Allow 15 mm at contact and 10 mm beyond gaps of 5 mm or more. Ease out over the last
        // 2.5 mm of the support range. Never pull an earlier dent back out.
        double limit=Math.Max(before,0.010+0.030-0.025*weight);
        // Keep a continuous outer surface in front of the nearest sampled cassette,
        // even for a 5 mm sheet or repeated blasts close to the spacing threshold.
        bool held=fullyCovered||(LipOnly&&weight>=coverage[0]*0.5);
        if(held)limit=Math.Max(before,Math.Min(limit,nearestFace-0.002));
        if(after<=limit)return next;
        double blend=(held?1:Math.Min(1,weight*10))*(after-limit)/(after-before);
        return VM.Add(next,VM.Mul(VM.Sub(previous,next),blend));
    }

    internal void Sample(Mat4 toLocal,TriAccel accel,V3[] verts,int[] tris,int version,Func<int,bool>? alive)
    {
        var dir=toLocal.Dir(inward);
        double units=VM.Len(dir);
        if(!(units>1e-8))return;
        for(int i=0;i<origins.Length;i++)
        {
            if(i!=0&&coverage[i]>=1)continue;
            // Start at the outside face, allowing overlap anywhere within the skin thickness.
            double range=i==0?DiagnosticRange:0.030;
            if(!accel.RayFirst(verts,tris,version,toLocal.Point(origins[i]),dir,(depth+range)*units,
                alive,out double hit,out var normal,out _))continue;
            if(Math.Abs(VM.Dot(normal,dir))<0.5*units)continue; // reject grazing side walls
            double gap=hit/units-depth;
            if(i==0)CenterGapMm=Math.Min(CenterGapMm,gap*1000);
            // Round away single-precision noise at the 30 mm boundary.
            double weight=Math.Clamp((0.030-Math.Round(gap,6))/0.025,0,1);
            if(weight>0)nearestFace=Math.Min(nearestFace,hit/units);
            coverage[i]=Math.Max(coverage[i],weight);
        }
        fullyCovered=coverage.All(w=>w>0);
    }
}
