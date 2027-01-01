using System.Numerics;
namespace SprocketVisualEffects;

// 0.3.0 lit flipbook puffs (smoke + ground dust). Pure, closed-form and Unity-free:
// the same code drives the runtime (PuffRenderer), the editor proof (VfxProof,
// copied into the Unity project by prepare-project.py) and checks/EffectMathChecks.
// Parameters follow RESEARCH-EPIC-SMOKE.md section 5 (B/C), 120-125 mm = scale ~1.
internal struct Puff
{
    internal bool Dust;
    internal byte Style;           // 0 smoke, 1 dust, 2 explosion soot, 3 dirt plume, 4 armour scorch, 5 cookoff soot
    internal int Slice;            // Texture2DArray slice (0-2 smoke, 3-4 dust)
    internal float Born, Life;     // absolute spawn time and lifetime (s)
    internal Vector3 Origin, Dir;  // spawn point and initial direction (unit)
    internal float V0, Drag;       // initial speed (m/s) and exponential drag (1/s)
    internal float S0, S1;         // visible size start -> end (m)
    internal float Quad;           // quad size (m): S1 / final visible diameter fraction
    internal float Peak, Rot, Spin, Lift, Seed;
    internal float HeatPeak, HeatSeconds, RiseIn;
}

// 0.3.1 user sliders (config). 1 = the "modern smokeless 120/125 mm gun" defaults.
internal readonly struct PuffTuning
{
    internal readonly float SmokeAmount,SmokeSize,SmokeLifetime,SmokeBrightness,DustAmount;
    internal PuffTuning(float amount,float size,float life,float brightness,float dust)
    {
        static float C(float v,float lo,float hi)=>float.IsFinite(v)?Math.Clamp(v,lo,hi):1f;
        SmokeAmount=C(amount,0,2);SmokeSize=C(size,.5f,2);SmokeLifetime=C(life,.5f,2);SmokeBrightness=C(brightness,.3f,1.5f);DustAmount=C(dust,0,2);
    }
    internal static PuffTuning Default=>new(1,1,1,1,1);
}

internal readonly struct PuffState
{
    internal readonly Vector3 Center;     // quad centre (world)
    internal readonly float Quad, Rotation, Frame, Alpha, Heat, Dissolve;
    internal PuffState(Vector3 c,float q,float r,float f,float a,float h,float d){Center=c;Quad=q;Rotation=r;Frame=f;Alpha=a;Heat=h;Dissolve=d;}
}

internal static class PuffMath
{
    // 0.3.1 "modern smokeless tank gun" defaults (0.3.0 in brackets): a short, fast,
    // see-through grey gas cloud mostly gone in 1.5-3 s; the lasting volume is ground dust.
    internal const float SmokeDrag=3.5f,DustDrag=4f,GrowTau=.8f,LiftSeconds=1f,SpawnWindow=.25f;      // [3, 4, 1.5, 2, .35]
    internal const float SmokeLifeMin=2f,SmokeLifeMax=4f,DustLifeMin=3f,DustLifeMax=6f;               // [6-10, 4-7]
    internal const float SmokeV0Min=22f,SmokeV0Max=48f,ConeDegrees=8f;                                // [25-60, 9]
    internal const float SmokeS0Min=1f,SmokeS0Max=2f,SmokeS1Min=4f,SmokeS1Max=7f;                     // [1.5-3 -> 8-14]
    internal const float DustS0Min=2f,DustS0Max=4f,DustS1Min=6f,DustS1Max=10f;                        // [6-9]
    internal const float DustRingMin=7f,DustRingMax=11f,DustRingSeconds=.6f;                          // [6-10]
    internal const float SmokePeakMin=.12f,SmokePeakMax=.2f,DustPeak=.5f;                             // [.22-.34, .42]
    internal const float SmokeFadeStart=.12f,DustFadeStart=.5f,SmokeHeatSeconds=.1f;                  // [.3L, .2L, .15]
    internal const float MaxShearHeight=5f,ShearPerMetre=.12f;

    static float Smooth(float e0,float e1,float x){var t=Math.Clamp((x-e0)/(e1-e0),0,1);return t*t*(3-2*t);}
    static float Range(Random r,float a,float b)=>a+(float)r.NextDouble()*(b-a);

    // About half of 0.3.0 (33 in game at 120 mm): ~16 smoke puffs; dust ~18 (0.3.0: 12-20). Sliders scale the count.
    internal static int SmokeCount(float scale,float amount=1)=>amount<=0?0:Math.Clamp((int)MathF.Round(16*MathF.Sqrt(Math.Max(scale,0))*amount),2,40);
    internal static int DustCount(float scale,float amount=1)=>amount<=0?0:Math.Clamp((int)MathF.Round(18*MathF.Sqrt(Math.Max(scale,0))*amount),2,44);

    // Visible diameter (fraction of the quad) and frame lookup from the baked tables.
    internal static float FrameFor(int slice,float visibleFraction)
    {
        var d=FlipbookTables.Diameter[slice];
        if(visibleFraction<=d[0])return 0;
        for(var i=1;i<d.Length;i++)
            if(d[i]>=visibleFraction){var span=d[i]-d[i-1];return i-1+(span>1e-5f?(visibleFraction-d[i-1])/span:0);}
        return d.Length-1;
    }

    // One shot of smoke puffs out of the muzzle along `forward`.
    internal static void SpawnSmoke(Random r,Vector3 muzzle,Vector3 forward,Vector3 up,float scale,float now,Span<Puff> into,out int count)
        =>SpawnSmoke(r,muzzle,forward,up,scale,now,PuffTuning.Default,into,out count);
    internal static void SpawnSmoke(Random r,Vector3 muzzle,Vector3 forward,Vector3 up,float scale,float now,in PuffTuning t,Span<Puff> into,out int count)
    {
        count=Math.Min(SmokeCount(scale,t.SmokeAmount),into.Length);
        var side=Vector3.Normalize(Vector3.Cross(up,forward));if(!float.IsFinite(side.X))side=Vector3.UnitX;
        var cone=MathF.Tan(ConeDegrees*MathF.PI/180);
        var sq=MathF.Sqrt(Math.Clamp(scale,.35f,2.5f));
        for(var i=0;i<count;i++)
        {
            var a=Range(r,0,MathF.PI*2);var k=MathF.Sqrt((float)r.NextDouble())*cone;
            var dir=Vector3.Normalize(forward+side*(MathF.Cos(a)*k)+up*(MathF.Sin(a)*k));
            var slice=r.Next(FlipbookTables.SmokeSlices);var s1=Range(r,SmokeS1Min,SmokeS1Max)*sq*t.SmokeSize;
            // Interleave the fast jet, rolling shoulder and lingering vent so
            // even a reduced particle budget leaves gas at the barrel.
            int band=i%4;
            bool vent=band==1;
            float delay=vent?Range(r,.06f,SpawnWindow):band==2?Range(r,.02f,.11f):Range(r,0,.045f);
            into[i]=new Puff{Dust=false,Slice=slice,Born=now+delay,Life=Range(r,SmokeLifeMin,SmokeLifeMax)*t.SmokeLifetime,
                Origin=muzzle,Dir=dir,V0=Range(r,vent?22:band==2?26:34,vent?26:band==2?34:48)*sq,
                Drag=vent?Range(r,16,30):band==2?Range(r,6,9):SmokeDrag,
                S0=Range(r,SmokeS0Min,SmokeS0Max)*sq*t.SmokeSize,S1=s1,Quad=s1/FlipbookTables.Diameter[slice][^1],
                Peak=Range(r,.16f,SmokePeakMax),Rot=Range(r,0,MathF.PI*2),Spin=Range(r,-.22f,.22f),
                HeatPeak=vent?.15f:1f,RiseIn=vent?.09f:.028f,
                Lift=Range(r,vent?.8f:.5f,1f),Seed=Range(r,0,97)};
        }
    }

    // A short unlit ejection plume with a fast leading edge and slower wake.
    // Interleaving preserves both origins when the renderer drops distant puffs.
    internal static void SpawnLauncher(Random r,Vector3 rear,Vector3 front,Vector3 backward,Vector3 up,
        float scale,float now,in PuffTuning t,Span<Puff> into,out int count)
    {
        count=Math.Min(into.Length,SmokeCount(scale,t.SmokeAmount*1.5f));
        var side=Vector3.Cross(up,backward);
        var size=MathF.Sqrt(Math.Clamp(scale,.35f,2.5f));
        for(int i=0;i<count;i++)
        {
            bool exit=i%8==1;
            // Keep the leading puff and near-tube wake even at minimum LOD.
            float phase=(i%8) switch {0=>0f,2=>1f,3=>.5f,4=>.17f,5=>.67f,6=>.33f,_=>.83f};
            var axis=exit?-backward:backward;
            // A fast, narrow rear jet gives way to slower rolling exhaust near
            // the tube. Keep the much smaller forward puff separate.
            float spread=exit?.12f:.08f+.34f*phase;
            var dir=Vector3.Normalize(axis+side*Range(r,-spread,spread)+up*Range(r,-spread*.6f,spread));
            var slice=r.Next(FlipbookTables.SmokeSlices);
            var width=size*t.SmokeSize*(exit?.47f:1f);
            var end=Range(r,3.0f,4.7f)*width;
            into[i]=new Puff{Slice=slice,Origin=exit?front:rear,Dir=dir,
                Born=now+(exit?0:phase*.032f),Life=Range(r,2.4f,3.9f)*t.SmokeLifetime*(exit?.48f:1),
                V0=(exit?8f:(63-57*phase)*Range(r,.94f,1.06f))*size,Drag=exit?5f:8f,
                S0=(exit?.40f:.95f)*width,S1=end,RiseIn=exit?.03f:.012f,
                Quad=end/FlipbookTables.Diameter[slice][^1],Peak=exit?.21f:.48f,
                Rot=Range(r,0,MathF.PI*2),Spin=Range(r,-.3f,.3f),Lift=Range(r,.34f,.78f),
                HeatPeak=.001f,HeatSeconds=.01f,Seed=Range(r,0,97)};
        }
    }

    // The smoke mod sends outlet + 2.2 m and each grenade's simulation age.
    // Logarithmic spacing keeps the centimetre-wide jet attached to the outlet
    // while resolving metre-scale billows at its head.
    private static readonly float[] JetHeights={.002f,.009f,.018f,.03f,.046f,.069f,.102f,.15f,.23f,.35f,.54f,.84f,1.31f,2.04f,3.15f};
    internal const int ScreenSlots=48, ScreenLayers=32;
    internal static PuffState ScreenState(Vector3 center,float age,int slot,int layer,Vector3 wind,out int slice)
    {
        float seed=(slot+1)*1.75488f+layer*2.399963f;
        slice=(layer+slot)%FlipbookTables.SmokeSlices;
        var source=center-Vector3.UnitY*2.2f;
        float fade=Math.Clamp((25-age)/5,0,1);
        float blend=Smooth(.54f,1.98f,age);
        float frame,diameter,rotation,alpha,dissolve;
        Vector3 pos;
        if(layer<JetHeights.Length)
        {
            // Pin one puff to the vent. The others climb from sample to
            // sample, fading to zero at both ends before they wrap around.
            float step=layer==0 ? 0 : (layer-1+5.2f*age)%(JetHeights.Length-1);
            int i=(int)step;
            float h=JetHeights[i]+(JetHeights[i+1]-JetHeights[i])*(step-i);
            float flow=layer==0 ? 1 : Smooth(0,.8f,step)*(1-Smooth(JetHeights.Length-2,JetHeights.Length-1,step));
            float phase=h*4.2f-age*11+slot*3.1f;
            h*=1+.07f*MathF.Sin(phase);
            float head=age*3.45f;
            float radius=.006f+.13f*h+.21f*h*Math.Clamp(h*4,0,1)+.79f*Math.Clamp(age-.29f,0,1)*Math.Min(1,h*.86f);
            float lean=.44f*h/(1+1.2f*h);
            pos=source+new Vector3(lean*MathF.Cos(slot*2.4f)+.086f*h*MathF.Sin(phase),
                                   h,lean*MathF.Sin(slot*2.4f)+.09f*h*MathF.Cos(phase*.82f));
            diameter=radius*(2.85f+.18f*MathF.Cos(phase));
            frame=26+7*MathF.Sin(phase+seed);
            rotation=.31f*MathF.Sin(phase*.7f+seed);
            alpha=flow*Smooth(0,.01f,age)*Smooth(.57f*h,h+.002f,head)*(1-.68f*blend)*fade*fade;
            dissolve=0;
        }
        else
        {
            int k=layer-JetHeights.Length;
            bool upper=k>=9,fringe=k>=14;
            float wave=MathF.Sin(seed*4.13f), phase=age*(.53f+.13f*wave)+seed;
            float spread=.21f+3.46f*(1-MathF.Exp(-age*1.6f))+.064f*age;
            float top=.42f+4.75f*(1-MathF.Exp(-age*1.58f))+.15f*age;
            float reach=Math.Min(spread,1.1f+Math.Max(0,age-.54f)*4.7f);
            float angle=slot*1.75f+(k<2?k*MathF.PI:k<9?(k-2)*MathF.Tau/7:
                k<14?(k-9)*MathF.Tau/5+.45f:(k-14)*MathF.Tau/3+.9f)+.16f*MathF.Sin(phase);
            float radius=reach*(k<2?.11f:fringe?.78f:upper?.37f:.51f)*(.95f+.1f*wave);
            float lift=upper ? top*((fringe?.69f:.57f)+.08f*wave) : (k==0?.62f:k==1?1.88f:1.04f+.52f*wave);
            lift=Math.Min(lift,reach*1.06f)+.18f*MathF.Sin(phase*1.6f);
            var drift=wind/Math.Max(1f,wind.Length()/3f)*((upper?.049f:.014f)*age);
            pos=source+new Vector3(MathF.Cos(angle)*radius,lift,MathF.Sin(angle)*radius)+drift;
            diameter=reach*(fringe?.95f:upper?1.34f:1.63f)*(1+.09f*MathF.Cos(phase));
            frame=(fringe?51:44)+5*MathF.Sin(phase*.82f);
            rotation=seed+.26f*MathF.Sin(phase);
            alpha=(fringe?.50f:upper?.82f:.94f)*Math.Min(1,blend*2.05f)*fade*fade;
            dissolve=(fringe?.14f:0)+.2f*(1-fade);
        }
        // Interpolate the atlas footprint as the shader blends adjacent frames.
        int f=(int)frame;
        var widths=FlipbookTables.Diameter[slice];
        float quad=diameter/(widths[f]+(widths[f+1]-widths[f])*(frame-f));
        var centers=FlipbookTables.CenterY[slice];
        pos.Y+=(centers[f]+(centers[f+1]-centers[f])*(frame-f)-.5f)*quad;
        return new PuffState(pos,quad,rotation,frame,alpha,0,dissolve);
    }

    // Ground dust ring around the ground point below the muzzle (forward-biased).
    internal static void SpawnDust(Random r,Vector3 ground,Vector3 forward,float scale,float now,Span<Puff> into,out int count)
        =>SpawnDust(r,ground,forward,scale,now,PuffTuning.Default,into,out count);
    internal static void SpawnDust(Random r,Vector3 ground,Vector3 forward,float scale,float now,in PuffTuning t,Span<Puff> into,out int count)
    {
        count=Math.Min(DustCount(scale,t.DustAmount),into.Length);
        var flat=new Vector3(forward.X,0,forward.Z);flat=flat.LengthSquared()>1e-4f?Vector3.Normalize(flat):Vector3.UnitZ;
        var sq=MathF.Sqrt(Math.Clamp(scale,.35f,2.5f));
        var reach=(1-MathF.Exp(-DustDrag*DustRingSeconds))/DustDrag;   // distance per unit v0 after 0.6 s
        for(var i=0;i<count;i++)
        {
            var a=Range(r,-MathF.PI,MathF.PI)*.7f+(i%6==0?MathF.PI:0);       // most puffs ahead/beside, a few behind
            var dir=Vector3.Normalize(new Vector3(flat.X*MathF.Cos(a)-flat.Z*MathF.Sin(a),0,flat.X*MathF.Sin(a)+flat.Z*MathF.Cos(a)));
            var slice=FlipbookTables.DustFirstSlice+r.Next(FlipbookTables.DustSlices);var s1=Range(r,DustS1Min,DustS1Max)*sq;
            into[i]=new Puff{Dust=true,Style=1,Slice=slice,Born=now+Range(r,.025f,.115f),Life=Range(r,DustLifeMin,DustLifeMax),
                Origin=ground,Dir=dir,V0=Range(r,DustRingMin,DustRingMax)*sq/reach,Drag=DustDrag,
                S0=Range(r,DustS0Min,DustS0Max)*sq,S1=s1,Quad=s1/FlipbookTables.Diameter[slice][^1],
                Peak=Range(r,.37f,.59f),Rot=Range(r,-.25f,.25f),Spin=Range(r,-.08f,.08f),Lift=Range(r,.12f,.3f),Seed=Range(r,0,97)};
        }
    }

    internal const float DustGrowTau=1.5f;
    internal static float VisibleSize(in Puff p,float age)=>p.S0+(p.S1-p.S0)*(1-MathF.Exp(-Math.Max(age,0)/(p.Dust?DustGrowTau:GrowTau)));
    internal static float Travel(in Puff p,float age)=>p.V0/p.Drag*(1-MathF.Exp(-p.Drag*Math.Max(age,0)));
    internal static float Alpha(in Puff p,float age)
    {
        if(age<=0||age>=p.Life)return 0;
        if(p.Dust)return p.Peak*Smooth(0,.08f,age)*(1-Smooth(DustFadeStart*p.Life,p.Life,age));
        var fadeStart=p.Style switch{2=>.22f,3=>.40f,4=>.25f,5=>.38f,_=>SmokeFadeStart};
        var riseIn=p.RiseIn>0?p.RiseIn:p.Style==0?.06f:.04f;
        return p.Peak*Smooth(0,riseIn,age)*(1-Smooth(fadeStart*p.Life,p.Life,age));
    }
    internal static float Rise(in Puff p,float age)
    {
        if(p.Dust)return p.Lift*Math.Max(0,age-.4f);
        if(p.Style is 2)return p.Lift*Math.Min(Math.Max(age,0),1.6f);
        if(p.Style is 5)return p.Lift*Math.Min(Math.Max(age,0),4.5f);
        if(p.Style is 3)return p.Lift*Math.Min(Math.Max(age,0),1.8f);
        return p.Lift*Math.Min(Math.Max(age,0),LiftSeconds);
    }

    // Closed-form state at absolute time `now`; null when not alive.
    internal static PuffState? State(in Puff p,float now,Vector3 wind,Vector3 up)
    {
        var age=now-p.Born;
        if(!float.IsFinite(age)||age<=0||age>=p.Life)return null;
        var rise=Rise(p,age);
        var shear=1+ShearPerMetre*Math.Min(rise,MaxShearHeight);           // more wind higher up
        var dustWindLag=p.Dust?Smooth(0,1.2f,age):1;                         // dust first follows the blast
        var visibleCentre=p.Origin+p.Dir*Travel(p,age)+up*rise+wind*(age*shear*dustWindLag);
        var size=VisibleSize(p,age);
        var frame=FrameFor(p.Slice,size/p.Quad);
        var cy=FlipbookTables.CenterY[p.Slice][Math.Clamp((int)frame,0,FlipbookTables.Frames-1)];
        var centre=visibleCentre+up*((cy-.5f)*p.Quad);                       // keep the visible cloud on its path
        var heatSec=p.HeatSeconds>0f?p.HeatSeconds:SmokeHeatSeconds;
        var heatPeak=p.HeatPeak>0f?p.HeatPeak:1f;
        var heat=p.Dust?0f:heatPeak*(1-Smooth(0,heatSec,age));
        var dissStart=p.Style switch{1=>.55f,2=>.35f,3=>.50f,5=>.52f,_=>.35f};
        var dissolve=.7f*Smooth(dissStart*p.Life,p.Life,age);
        return new PuffState(centre,p.Quad,p.Rot+p.Spin*age,frame,Alpha(p,age),heat,dissolve);
    }

    private static Vector3 SafeNorm(Vector3 v,Vector3 fallback)
    {
        var l=v.LengthSquared();
        return l>1e-6f&&float.IsFinite(l)?v/MathF.Sqrt(l):fallback;
    }

    private static void OrthoBasis(Vector3 axis,out Vector3 t1,out Vector3 t2)
    {
        axis=SafeNorm(axis,Vector3.UnitY);
        var r=MathF.Abs(axis.Y)<.9f?Vector3.UnitY:Vector3.UnitX;
        t1=SafeNorm(Vector3.Cross(r,axis),Vector3.UnitX);
        t2=SafeNorm(Vector3.Cross(axis,t1),Vector3.UnitZ);
    }

    private static Vector3 ConeDir(Random r,Vector3 axis,Vector3 t1,Vector3 t2,float minDeg,float maxDeg)
    {
        var ang=Range(r,Math.Clamp(minDeg,.1f,89f),Math.Clamp(maxDeg,.2f,89.5f))*MathF.PI/180f;
        var s=MathF.Sin(ang);var c=MathF.Cos(ang);var phi=Range(r,0f,MathF.PI*2f);
        return SafeNorm(axis*c+(t1*MathF.Cos(phi)+t2*MathF.Sin(phi))*s,axis);
    }

    // 0.5.0: Explosive fireball soot billows (dark charcoal smoke with incandescent early fire core) + radial shock dust.
    internal static void SpawnExplosionPuffs(Random r,Vector3 pos,Vector3 normal,float scale,float now,float fireMul,Span<Puff> into,out int count)
    {
        var s=Math.Clamp(scale,.25f,3.5f);
        var sq=MathF.Sqrt(s);
        var fire=Math.Clamp(float.IsFinite(fireMul)?fireMul:1.3f,0f,3f);
        var target=Math.Clamp((int)MathF.Round(18f*sq),8,28);
        count=Math.Min(target,into.Length);
        var plumeUp=SafeNorm(normal*.35f+Vector3.UnitY*.85f,Vector3.UnitY);
        OrthoBasis(plumeUp,out var t1,out var t2);
        var ringSplit=count*3/5;
        for(var i=0;i<count;i++)
        {
            if(i<ringSplit)
            {
                var slice=r.Next(FlipbookTables.SmokeSlices);
                var a=Range(r,0,MathF.PI*2f);
                var elev=Range(r,.2f,.95f);
                var dir=SafeNorm(plumeUp*elev+(t1*MathF.Cos(a)+t2*MathF.Sin(a))*(1.15f-elev*.4f),plumeUp);
                var s1=Range(r,3.2f,6.0f)*sq;
                into[i]=new Puff{
                    Dust=false,Style=2,Slice=slice,Born=now+Range(r,0f,.035f),Life=Range(r,1.3f,2.3f),
                    Origin=pos+plumeUp*.2f,Dir=dir,V0=Range(r,14f,30f)*sq,Drag=3.2f,
                    S0=Range(r,1.3f,2.4f)*sq,S1=s1,Quad=s1/FlipbookTables.Diameter[slice][^1],
                    Peak=Range(r,.46f,.68f),Rot=Range(r,0f,MathF.PI*2f),Spin=Range(r,-.25f,.25f),
                    Lift=Range(r,.35f,.78f),Seed=Range(r,0f,97f),
                    HeatPeak=Range(r,.65f,1.05f)*fire,HeatSeconds=Range(r,.12f,.22f)
                };
            }
            else
            {
                var slice=FlipbookTables.DustFirstSlice+r.Next(FlipbookTables.DustSlices);
                var a=Range(r,0,MathF.PI*2f);
                var dir=SafeNorm(t1*MathF.Cos(a)+t2*MathF.Sin(a)+Vector3.UnitY*.08f,Vector3.UnitX);
                var s1=Range(r,4.5f,7.2f)*sq;
                into[i]=new Puff{
                    Dust=true,Style=1,Slice=slice,Born=now+Range(r,0f,.03f),Life=Range(r,1.8f,3.0f),
                    Origin=pos,Dir=dir,V0=Range(r,18f,36f)*sq,Drag=3.8f,
                    S0=Range(r,1.5f,2.6f)*sq,S1=s1,Quad=s1/FlipbookTables.Diameter[slice][^1],
                    Peak=.48f,Rot=Range(r,-.3f,.3f),Spin=0f,Lift=Range(r,.10f,.25f),Seed=Range(r,0f,97f)
                };
            }
        }
    }

    // 0.5.0: Ground impact V-cone dirt/dust geyser + low shock-dust skirt.
    internal static void SpawnGroundImpactPuffs(Random r,Vector3 pos,Vector3 normal,float scale,float now,Span<Puff> into,out int count)
    {
        var s=Math.Clamp(scale,.25f,3.5f);
        var sq=MathF.Sqrt(s);
        var target=Math.Clamp((int)MathF.Round(18f*sq),6,28);
        count=Math.Min(target,into.Length);
        var upAxis=SafeNorm(normal*.5f+Vector3.UnitY*.8f,Vector3.UnitY);
        OrthoBasis(upAxis,out var t1,out var t2);
        var coneSplit=count*2/3;
        for(var i=0;i<count;i++)
        {
            if(i<coneSplit)
            {
                var slice=FlipbookTables.DustFirstSlice+r.Next(FlipbookTables.DustSlices);
                var a=Range(r,0f,MathF.PI*2f);
                var spread=Range(r,.12f,.48f);
                var dir=SafeNorm(upAxis+(t1*MathF.Cos(a)+t2*MathF.Sin(a))*spread,upAxis);
                var s1=Range(r,3.8f,7.5f)*sq;
                into[i]=new Puff{
                    Dust=false,Style=3,Slice=slice,Born=now+Range(r,0f,.08f),Life=Range(r,3.0f,5.2f),
                    Origin=pos,Dir=dir,V0=Range(r,14f,34f)*sq,Drag=2.9f,
                    S0=Range(r,1.2f,2.4f)*sq,S1=s1,Quad=s1/FlipbookTables.Diameter[slice][^1],
                    Peak=Range(r,.52f,.78f),Rot=Range(r,-.4f,.4f),Spin=Range(r,-.15f,.15f),
                    Lift=Range(r,-.25f,.35f),Seed=Range(r,0f,97f)
                };
            }
            else
            {
                var slice=FlipbookTables.DustFirstSlice+r.Next(FlipbookTables.DustSlices);
                var a=Range(r,0f,MathF.PI*2f);
                var dir=SafeNorm(new Vector3(MathF.Cos(a),0f,MathF.Sin(a)),Vector3.UnitX);
                var s1=Range(r,4.5f,8.5f)*sq;
                into[i]=new Puff{
                    Dust=true,Style=1,Slice=slice,Born=now+Range(r,0f,.05f),Life=Range(r,2.8f,5.0f),
                    Origin=pos,Dir=dir,V0=Range(r,10f,20f)*sq,Drag=3.6f,
                    S0=Range(r,1.6f,3.0f)*sq,S1=s1,Quad=s1/FlipbookTables.Diameter[slice][^1],
                    Peak=.48f,Rot=Range(r,-.25f,.25f),Spin=0f,Lift=Range(r,.10f,.28f),Seed=Range(r,0f,97f)
                };
            }
        }
    }

    // 0.5.0: Crisp metallic impact scorch + hot flash wisp on armor hit.
    internal static void SpawnArmourImpactPuffs(Random r,Vector3 pos,Vector3 normal,float scale,float now,bool ricochet,Span<Puff> into,out int count)
    {
        var s=Math.Clamp(scale,.25f,3.5f);
        var sq=MathF.Sqrt(s);
        var target=Math.Clamp((int)MathF.Round((ricochet?5f:9f)*sq),3,10);
        count=Math.Min(target,into.Length);
        var n=SafeNorm(normal,Vector3.UnitY);
        OrthoBasis(n,out var t1,out var t2);
        for(var i=0;i<count;i++)
        {
            var slice=r.Next(FlipbookTables.SmokeSlices);
            var a=Range(r,0f,MathF.PI*2f);
            var spread=Range(r,.2f,.85f);
            var dir=SafeNorm(n+(t1*MathF.Cos(a)+t2*MathF.Sin(a))*spread,n);
            bool near=i%3==0;
            var s1=Range(r,near?1.5f:2.4f,near?2.6f:4.2f)*sq;
            into[i]=new Puff{
                Dust=false,Style=4,Slice=slice,Born=now+Range(r,0f,.04f),Life=Range(r,1.4f,2.6f),
                Origin=pos+n*.06f,Dir=dir,V0=Range(r,near?2f:9f,near?4f:19f)*sq,Drag=near?5.4f:3.4f,
                S0=Range(r,.7f,1.4f)*sq,S1=s1,Quad=s1/FlipbookTables.Diameter[slice][^1],
                Peak=Range(r,.36f,.56f),Rot=Range(r,0f,MathF.PI*2f),Spin=Range(r,-.3f,.3f),
                Lift=Range(r,.35f,.75f),Seed=Range(r,0f,97f),
                HeatPeak=i<2?1.2f:0.4f,HeatSeconds=.14f
            };
        }
    }

    // 0.5.0: Towering pitch-black oily smoke column + blazing fire puffs for ammo-rack cookoffs.
    internal static void SpawnCookoffPuffs(Random r,Vector3 pos,float scale,float now,float fireMul,Span<Puff> into,out int count)
    {
        var s=Math.Clamp(scale,.5f,3.5f);
        var sq=MathF.Sqrt(s);
        var fire=Math.Clamp(float.IsFinite(fireMul)?fireMul:1.3f,0f,3f);
        var target=Math.Clamp((int)MathF.Round(26f*sq),12,38);
        count=Math.Min(target,into.Length);
        OrthoBasis(Vector3.UnitY,out var t1,out var t2);
        for(var i=0;i<count;i++)
        {
            var slice=r.Next(FlipbookTables.SmokeSlices);
            var a=Range(r,0f,MathF.PI*2f);
            var spread=Range(r,.15f,.65f);
            var dir=SafeNorm(Vector3.UnitY+(t1*MathF.Cos(a)+t2*MathF.Sin(a))*spread,Vector3.UnitY);
            var s1=Range(r,6.0f,12.0f)*sq;
            into[i]=new Puff{
                Dust=false,Style=5,Slice=slice,Born=now+Range(r,0f,.38f),Life=Range(r,4.5f,7.5f),
                Origin=pos+Vector3.UnitY*.3f,Dir=dir,V0=Range(r,12f,28f)*sq,Drag=2.1f,
                S0=Range(r,2.2f,4.0f)*sq,S1=s1,Quad=s1/FlipbookTables.Diameter[slice][^1],
                Peak=Range(r,.68f,.94f),Rot=Range(r,0f,MathF.PI*2f),Spin=Range(r,-.3f,.3f),
                Lift=Range(r,2.0f,3.4f),Seed=Range(r,0f,97f),
                HeatPeak=Range(r,1.5f,2.1f)*fire,HeatSeconds=Range(r,.75f,1.35f)
            };
        }
    }

    // 0.5.3: Compact ERA tile puffs jetting outward along plate normal (dark explosive smoke, low glow).
    internal static void SpawnEraPuffs(Random r,Vector3 pos,Vector3 outward,float scale,float now,float fireMul,Span<Puff> into,out int count)
    {
        var s=Math.Clamp(scale,.25f,3.5f);
        var sq=MathF.Sqrt(s);
        var fire=Math.Clamp(float.IsFinite(fireMul)?fireMul:1.3f,0f,3f);
        var target=Math.Clamp((int)MathF.Round(10f*sq),8,12);
        count=Math.Min(target,into.Length);
        var axis=SafeNorm(outward,Vector3.UnitY);
        OrthoBasis(axis,out var t1,out var t2);
        for(var i=0;i<count;i++)
        {
            var slice=r.Next(FlipbookTables.SmokeSlices);
            var dir=ConeDir(r,axis,t1,t2,22f,45f);
            var s1=Range(r,1.2f,2.4f)*sq;
            into[i]=new Puff{
                Dust=false,Style=2,Slice=slice,Born=now+Range(r,0f,.025f),Life=Range(r,1.0f,1.8f),
                Origin=pos+axis*.12f,Dir=dir,V0=Range(r,14f,28f)*sq,Drag=4.2f,
                S0=Range(r,.6f,1.1f)*sq,S1=s1,Quad=s1/FlipbookTables.Diameter[slice][^1],
                Peak=Range(r,.42f,.64f),Rot=Range(r,0f,MathF.PI*2f),Spin=Range(r,-.3f,.3f),
                Lift=Range(r,.22f,.50f),Seed=Range(r,0f,97f),
                HeatPeak=Range(r,.25f,.45f)*fire,HeatSeconds=Range(r,.05f,.09f)
            };
        }
    }

    // 0.5.3: HEAT jet backsplash (~70% tight outward stream + ~30% lateral armor splash collar).
    // Sample the whole distribution when the renderer only keeps a few puffs.
    internal static int SampleIndex(int i,int kept,int total)=>(int)((i+.5f)*total/kept);

    internal static void SpawnAphePuffs(Random r,Vector3 pos,float scale,float now,float fireMul,Span<Puff> into,out int count)
    {
        var size=MathF.Sqrt(Math.Clamp(scale,.24f,.8f));
        count=Math.Min(8,into.Length);
        float phase=Range(r,0,MathF.PI*2);
        for(int i=0;i<count;i++)
        {
            int slice=r.Next(FlipbookTables.SmokeSlices);
            float azimuth=phase+i*2.399963f,y=1-2*(i+.5f)/count,radius=MathF.Sqrt(1-y*y);
            var dir=new Vector3(radius*MathF.Cos(azimuth),y,radius*MathF.Sin(azimuth));
            float diameter=Range(r,.95f,1.65f)*size;
            into[i]=new Puff{
                Dust=false,Style=4,Slice=slice,Born=now+Range(r,0,.025f),Life=Range(r,.5f,1.05f),
                Origin=pos,Dir=dir,V0=Range(r,3f,7f)*size,Drag=5f,S0=.28f*size,S1=diameter,
                Quad=diameter/FlipbookTables.Diameter[slice][^1],Peak=.47f,Rot=azimuth,Spin=.2f,
                Lift=.38f,Seed=Range(r,0,97),HeatPeak=1.1f*fireMul,HeatSeconds=.08f
            };
        }
    }

    internal static void SpawnHeatPuffs(Random r,Vector3 pos,Vector3 outward,float scale,float now,float fireMul,Span<Puff> into,out int count)
    {
        var s=Math.Clamp(scale,.25f,3.5f);
        var sq=MathF.Sqrt(s);
        var fire=Math.Clamp(float.IsFinite(fireMul)?fireMul:1.3f,0f,3f);
        var target=Math.Clamp((int)MathF.Round(14f*sq),10,16);
        count=Math.Min(target,into.Length);
        var axis=SafeNorm(outward,Vector3.UnitY);
        OrthoBasis(axis,out var t1,out var t2);
        var fwdSplit=count*7/10;
        for(var i=0;i<count;i++)
        {
            var isFwd=i<fwdSplit;
            var slice=r.Next(FlipbookTables.SmokeSlices);
            // Keep a slower smoky centre at the strike face. A nearly
            // tangential spray could cross the plane of a sloped turret.
            var dir=isFwd?ConeDir(r,axis,t1,t2,8f,26f):ConeDir(r,axis,t1,t2,32f,48f);
            var s1=(isFwd?Range(r,1.55f,2.7f):Range(r,1.2f,1.8f))*sq;
            into[i]=new Puff{
                Dust=false,Style=2,Slice=slice,Born=now+Range(r,0f,.03f),Life=Range(r,1.2f,2.0f),
                Origin=pos+axis*.16f,Dir=dir,V0=Range(r,isFwd?9f:2f,isFwd?19f:4f)*sq,Drag=isFwd?4.8f:6f,
                S0=Range(r,.8f,1.4f)*sq,S1=s1,Quad=s1/FlipbookTables.Diameter[slice][^1],
                Peak=Range(r,.44f,.68f),Rot=Range(r,0f,MathF.PI*2f),Spin=Range(r,-.25f,.25f),
                Lift=Range(r,.42f,.85f),Seed=Range(r,0f,97f),
                HeatPeak=Range(r,.42f,.66f)*fire,HeatSeconds=Range(r,.11f,.17f)
            };
        }
    }

    // HESH spreads mainly along the plate with a smaller outward plume.
    internal static void SpawnHeshPuffs(Random r,Vector3 pos,Vector3 outward,float scale,float now,float fireMul,Span<Puff> into,out int count)
    {
        var s=Math.Clamp(scale,.25f,3.5f);
        var sq=MathF.Sqrt(s);
        var fire=Math.Clamp(float.IsFinite(fireMul)?fireMul:1.3f,0f,3f);
        var target=Math.Clamp((int)MathF.Round(18f*sq),14,22);
        count=Math.Min(target,into.Length);
        var axis=SafeNorm(outward,Vector3.UnitY);
        OrthoBasis(axis,out var t1,out var t2);
        var fwdSplit=count*35/100;
        for(var i=0;i<count;i++)
        {
            var isFwd=i<fwdSplit;
            var slice=r.Next(FlipbookTables.SmokeSlices);
            var dir=isFwd?ConeDir(r,axis,t1,t2,28f,55f):ConeDir(r,axis,t1,t2,78f,88f);
            var s1=Range(r,2.2f,4.2f)*sq;
            into[i]=new Puff{
                Dust=false,Style=2,Slice=slice,Born=now+Range(r,0f,.035f),Life=Range(r,1.4f,2.3f),
                Origin=pos+axis*.12f,Dir=dir,V0=Range(r,isFwd?16f:18f,34f)*sq,Drag=isFwd?3.3f:3.5f,
                S0=Range(r,1.0f,1.8f)*sq,S1=s1,Quad=s1/FlipbookTables.Diameter[slice][^1],
                Peak=Range(r,.48f,.72f),Rot=Range(r,0f,MathF.PI*2f),Spin=Range(r,-.25f,.25f),
                Lift=Range(r,.30f,.65f),Seed=Range(r,0f,97f),
                HeatPeak=Range(r,.40f,.70f)*fire,HeatSeconds=Range(r,.08f,.14f)
            };
        }
    }

    internal static Vector3 Wind(float speed,float directionDeg)
    {
        // Compass-style: 0 = towards +Z (world north), 90 = towards +X.
        var s=Math.Clamp(float.IsFinite(speed)?speed:2.5f,0,12);var a=(float.IsFinite(directionDeg)?directionDeg:60)*MathF.PI/180;
        return new Vector3(MathF.Sin(a)*s,0,MathF.Cos(a)*s);
    }
}
