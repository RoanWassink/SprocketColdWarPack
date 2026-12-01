using Sprocket;
using Sprocket.ContinuousTracks;
using Sprocket.DamageModelling;
using Sprocket.Vehicles;
using Sprocket.Vehicles.Powertrains;
using Sprocket.Vehicles.Tracks;
using UnityEngine;
using UnityEngine.Rendering;
using Object=UnityEngine.Object;
using SimSpring=Sprocket.ContinuousTracks.SuspensionSpring;
using SimWheel=Sprocket.ContinuousTracks.Wheel;
using SimWheelFlags=Sprocket.ContinuousTracks.WheelFlags;
namespace PlateDestructionP0;

// 1.0.8: Destructible running gear — roadwheels, drive sprockets, idlers, return rollers,
// and external suspension arms/bogies blown off by heavy HE blasts and direct kinetic hits,
// with live track-belt/suspension physics simulation of missing wheels, reliable track snapping,
// spatial InPlace armour removal, flying wheel debris, and clean restore on Edit.
public sealed partial class Runtime
{
    private sealed class TrackSideState
    {
        internal TrackAssembly Assembly=null!;
        internal int TrackVuid;
        internal bool LeftSide;
        internal bool SprocketLost;
        internal bool IdlerLost;
        internal bool TrackBrokenByUs;
        internal int RoadwheelsLost;
        internal double TrackBlastDamage;
        internal bool RestHeightSignLogged;
    }

    private sealed class WheelUnit
    {
        internal TrackSideState Track=null!;
        internal RunningGearRole Role;
        internal WheelMount Mount=null!;
        internal Axle? Axle;
        internal WheelArray WheelArray=null!;
        internal AxleRod? AxleRod;
        internal SuspensionArm? Arm;
        internal AxleBogie? Bogie;
        internal int WheelVuid;
        internal int RodVuid;
        internal int MountVuid;
        internal int ArmVuid;
        internal double RadiusM=0.32;
        internal double WidthM=0.40;
        internal double Damage;
        internal bool Broken;
        internal bool ArmBroken;
        internal bool SimDisabled;
    }

    private int wheelHideSeq;

    private static void AddModelCompRenderers(IVehicleModelComponent? mc,List<Renderer> res,Vehicle v)
    {
        if(mc==null)return;
        try
        {
            var vrg=mc.TryCast<VehicleRendererGroup>();
            if(vrg!=null)
            {
                if(vrg.lods!=null)foreach(var l in vrg.lods){var r=l?.Renderer;if(r!=null&&!res.Any(x=>x.Pointer==r.Pointer))res.Add(r);}
                var sr=vrg.shadow?.Renderer;
                if(sr!=null&&!res.Any(x=>x.Pointer==sr.Pointer))res.Add(sr);
            }
            var comp=mc.TryCast<Component>();
            if(comp!=null&&!comp.WasCollected&&comp.gameObject!=v.gameObject)
            {
                foreach(var r in comp.gameObject.GetComponentsInChildren<Renderer>(true))
                    if(r!=null&&!res.Any(x=>x.Pointer==r.Pointer))res.Add(r);
            }
        }catch{}
    }

    private void DiscoverRunningGear(Tracked t)
    {
        t.Wheels.Clear();
        t.WheelByVuid.Clear();
        t.TrackSides.Clear();

        var assemblies=new List<TrackAssembly>();
        var seenTracks=new HashSet<IntPtr>();
        void AddTrack(TrackAssembly? ta)
        {
            if(ta==null||ta.WasCollected)return;
            if(seenTracks.Add(ta.Pointer))assemblies.Add(ta);
        }

        foreach(var kv in t.Map)
        {
            var c=kv.Value;
            if(c==null||c.WasCollected)continue;
            AddTrack(c.TryCast<TrackAssembly>());
        }
        try
        {
            foreach(var ta in t.V.gameObject.GetComponentsInChildren<TrackAssembly>(true))AddTrack(ta);
        }catch{}

        var seenWheelArrays=new HashSet<IntPtr>();
        foreach(var ta in assemblies)
        {
            bool left=false;
            int tvuid=0;
            try{left=ta.LeftSide;}catch{}
            try{tvuid=ta.VUID.Value;}catch{}
            var ts=new TrackSideState{Assembly=ta,TrackVuid=tvuid,LeftSide=left};
            t.TrackSides.Add(ts);

            void AddMount(WheelMount? wm,RunningGearRole role)
            {
                if(wm==null||wm.WasCollected)return;
                var armByAxle=new Dictionary<IntPtr,(SuspensionArm Arm,AxleBogie? Bogie)>();
                Suspension? susp=null;
                try{susp=wm.suspension;}catch{}
                if(susp!=null&&!susp.WasCollected)
                {
                    try
                    {
                        var arms=susp.arms;
                        if(arms!=null)
                        {
                            for(int i=0;i<arms.Length;i++)
                            {
                                var arm=arms[i];
                                if(arm==null||arm.WasCollected)continue;
                                var mounted=arm.axle;
                                if(mounted==null)continue;
                                var ax=mounted.TryCast<Axle>();
                                if(ax!=null&&!ax.WasCollected)
                                {
                                    armByAxle[ax.Pointer]=(arm,null);
                                    continue;
                                }
                                var bog=mounted.TryCast<AxleBogie>();
                                if(bog!=null&&!bog.WasCollected&&bog.axles!=null)
                                {
                                    for(int j=0;j<bog.axles.Length;j++)
                                    {
                                        var bax=bog.axles[j]?.TryCast<Axle>();
                                        if(bax!=null&&!bax.WasCollected)armByAxle[bax.Pointer]=(arm,bog);
                                    }
                                }
                            }
                        }
                    }catch{}
                }

                void AddAxle(Axle? ax,AxleBogie? explicitBogie=null)
                {
                    if(ax==null||ax.WasCollected)return;
                    WheelArray? wa=null;
                    try{wa=ax.wheelArray?.TryCast<WheelArray>();}catch{}
                    if(wa==null||wa.WasCollected||!seenWheelArrays.Add(wa.Pointer))return;
                    AxleRod? rod=null;
                    try{rod=ax.rod?.TryCast<AxleRod>();}catch{}

                    SuspensionArm? arm=null;
                    AxleBogie? bogie=explicitBogie;
                    if(armByAxle.TryGetValue(ax.Pointer,out var found))
                    {
                        arm=found.Arm;
                        bogie??=found.Bogie;
                    }
                    else
                    {
                        try
                        {
                            var arms=susp?.arms;
                            if(arms!=null&&arms.Length==1&&arms[0]!=null&&!arms[0].WasCollected)arm=arms[0];
                        }catch{}
                    }

                    double rad=0.32,wid=0.40;
                    try
                    {
                        float r0=wa.radius;
                        float r1=wm.beltWrapRadius;
                        rad=r0>0.05f&&r0<1.5f?r0:(r1>0.05f&&r1<1.5f?r1:0.32);
                        float w0=wa.width;
                        if(w0>0.05f&&w0<1.5f)wid=w0;
                    }catch{}

                    int wv=0,rv=0,mv=0,av=0;
                    try{wv=wa.VUID.Value;}catch{}
                    try{if(rod!=null)rv=rod.VUID.Value;}catch{}
                    try{mv=wm.VUID.Value;}catch{}
                    try{if(arm!=null)av=arm.VUID.Value;}catch{}

                    var unit=new WheelUnit
                    {
                        Track=ts,Role=role,Mount=wm,Axle=ax,WheelArray=wa,AxleRod=rod,Arm=arm,Bogie=bogie,
                        WheelVuid=wv,RodVuid=rv,MountVuid=mv,ArmVuid=av,RadiusM=rad,WidthM=wid
                    };
                    t.Wheels.Add(unit);
                    if(wv!=0)t.WheelByVuid.TryAdd(wv,unit);
                    if(rv!=0)t.WheelByVuid.TryAdd(rv,unit);
                }

                int addedFromAxles=0;
                try
                {
                    var axles=wm.axles;
                    if(axles!=null)
                    {
                        for(int i=0;i<axles.Length;i++)
                        {
                            var ia=axles[i];if(ia==null)continue;
                            var ax=ia.TryCast<Axle>();
                            if(ax!=null){AddAxle(ax);addedFromAxles++;continue;}
                            var bog=ia.TryCast<AxleBogie>();
                            if(bog!=null&&!bog.WasCollected&&bog.axles!=null)
                            {
                                for(int j=0;j<bog.axles.Length;j++)
                                {
                                    var bax=bog.axles[j]?.TryCast<Axle>();
                                    if(bax!=null){AddAxle(bax,bog);addedFromAxles++;}
                                }
                            }
                        }
                    }
                }catch{}

                if(addedFromAxles==0)
                {
                    try
                    {
                        foreach(var ax in wm.gameObject.GetComponentsInChildren<Axle>(true))AddAxle(ax);
                    }catch{}
                }
            }

            void AddMountArray(WheelMountArray? wma,RunningGearRole role)
            {
                if(wma==null||wma.WasCollected)return;
                bool any=false;
                try
                {
                    var arr=wma.spawner?.assemblies;
                    if(arr!=null)
                    {
                        for(int i=0;i<arr.Length;i++){AddMount(arr[i],role);any=true;}
                    }
                }catch{}
                if(!any)
                {
                    try
                    {
                        foreach(var wm in wma.gameObject.GetComponentsInChildren<WheelMount>(true))AddMount(wm,role);
                    }catch{}
                }
            }

            try{AddMount(ta.sprocketAssembly,RunningGearRole.Sprocket);}catch{}
            try{AddMount(ta.idlerAssembly,RunningGearRole.Idler);}catch{}
            try{AddMount(ta.frontWheelAssembly,RunningGearRole.Sprocket);}catch{}
            try{AddMount(ta.rearWheelAssembly,RunningGearRole.Idler);}catch{}
            try{AddMountArray(ta.rollerAssemblies,RunningGearRole.Roller);}catch{}
            try{AddMountArray(ta.suspensionMountAssemblies,RunningGearRole.Roadwheel);}catch{}
        }

        if(t.Wheels.Count>0&&(Plugin.Instance.DetailedLogging.Value||Plugin.Instance.RunningGearDestructionEnabled.Value))
        {
            int rw=0,sp=0,id=0,rl=0;
            for(int i=0;i<t.Wheels.Count;i++)
            {
                switch(t.Wheels[i].Role)
                {
                    case RunningGearRole.Roadwheel:rw++;break;
                    case RunningGearRole.Sprocket:sp++;break;
                    case RunningGearRole.Idler:id++;break;
                    case RunningGearRole.Roller:rl++;break;
                }
            }
            Plugin.Info($"[WHEEL] {t.Name}: {t.Wheels.Count} running-gear unit(s) tracked across {t.TrackSides.Count} track(s) (roadwheels={rw}, sprockets={sp}, idlers={id}, rollers={rl})");
        }
    }

    private static bool TryWheelWorldCenter(WheelUnit w,out Vector3 centerW,out Bounds worldBounds)
    {
        centerW=Vector3.zero;worldBounds=default;
        if(w.WheelArray==null||w.WheelArray.WasCollected)return false;
        Bounds b=default;bool have=false;
        void Encapsulate(Renderer? r)
        {
            if(r==null)return;
            try
            {
                if(r.shadowCastingMode==ShadowCastingMode.ShadowsOnly)return;
                string nm=r.gameObject.name??"";
                if(nm.Contains("Shadow",StringComparison.OrdinalIgnoreCase))return;
                var rb=r.bounds;
                if(rb.size.sqrMagnitude<1e-6f)return;
                if(!have){b=rb;have=true;}else b.Encapsulate(rb);
            }catch{}
        }

        try
        {
            var bm=w.WheelArray.bakedModels;
            if(bm!=null)for(int i=0;i<bm.Length;i++)Encapsulate(bm[i]?.Renderer);
        }catch{}

        if(!have)
        {
            try
            {
                var go=w.WheelArray.gameObject;
                if(go!=null)foreach(var r in go.GetComponentsInChildren<Renderer>(true))Encapsulate(r);
            }catch{}
        }

        if(have)
        {
            worldBounds=b;centerW=b.center;
            return true;
        }

        try
        {
            var tf=w.WheelArray.transform;
            if(tf==null&&w.Axle!=null&&!w.Axle.WasCollected)tf=w.Axle.transform;
            if(tf==null)return false;
            centerW=tf.position;
            float d=(float)(w.RadiusM*2.0);
            worldBounds=new Bounds(centerW,new Vector3(d,d,d));
            return true;
        }
        catch{return false;}
    }

    private static List<Renderer> CollectWheelRenderers(WheelUnit w,Vehicle v)
    {
        var res=new List<Renderer>();
        var vgo=v.gameObject;
        void AddR(Renderer? r)
        {
            if(r==null||r.gameObject==vgo)return;
            string nm=r.gameObject.name??"";
            if(nm.Contains("PlateStructure")||nm.StartsWith("PD_"))return;
            if(!res.Any(x=>x.Pointer==r.Pointer))res.Add(r);
        }
        void AddVRG(VehicleRendererGroup? g)
        {
            if(g==null)return;
            if(g.lods!=null)foreach(var l in g.lods)AddR(l?.Renderer);
            AddR(g.shadow?.Renderer);
        }

        if(w.WheelArray!=null&&!w.WheelArray.WasCollected)
        {
            try{var bm=w.WheelArray.bakedModels;if(bm!=null)for(int i=0;i<bm.Length;i++)AddR(bm[i]?.Renderer);}catch{}
            try{AddR(w.WheelArray.bakedShadowProxyRenderer?.Renderer);}catch{}
            try
            {
                var ws=w.WheelArray.wheels;
                if(ws!=null)
                {
                    for(int i=0;i<ws.Length;i++)
                    {
                        var m=ws[i];if(m==null)continue;
                        AddVRG(m.TryCast<VehicleRendererGroup>());
                        try
                        {
                            var mgo=m.gameObject;
                            if(mgo!=null&&mgo!=vgo)foreach(var r in mgo.GetComponentsInChildren<Renderer>(true))AddR(r);
                        }catch{}
                    }
                }
            }catch{}
            try
            {
                var wgo=w.WheelArray.gameObject;
                if(wgo!=null&&wgo!=vgo)foreach(var r in wgo.GetComponentsInChildren<Renderer>(true))AddR(r);
            }catch{}
        }

        if(w.AxleRod!=null&&!w.AxleRod.WasCollected)
        {
            try{AddModelCompRenderers(w.AxleRod.model,res,v);}catch{}
            try
            {
                var rgo=w.AxleRod.gameObject;
                if(rgo!=null&&rgo!=vgo)foreach(var r in rgo.GetComponentsInChildren<Renderer>(true))AddR(r);
            }catch{}
        }
        return res;
    }

    private static List<Renderer> CollectArmRenderers(WheelUnit w,Tracked t,HashSet<IntPtr> plateOwn)
    {
        var res=new List<Renderer>();
        if(w.Arm==null||w.Arm.WasCollected||w.ArmBroken)return res;

        // Multi-axle bogie safety: wait until all wheels sharing this arm/bogie are lost before shearing the arm.
        IntPtr armPtr=w.Arm.Pointer;
        for(int i=0;i<t.Wheels.Count;i++)
        {
            var other=t.Wheels[i];
            if(other!=w&&other.Arm!=null&&!other.Arm.WasCollected&&other.Arm.Pointer==armPtr&&!other.Broken)
                return res;
        }

        var vgo=t.V.gameObject;
        var exclude=new HashSet<IntPtr>(plateOwn);
        for(int i=0;i<t.Wheels.Count;i++)
        {
            var wu=t.Wheels[i];
            if(wu.Mount==w.Mount)
                foreach(var wr in CollectWheelRenderers(wu,t.V))exclude.Add(wr.Pointer);
        }
        try
        {
            var spring=w.Arm.spring;
            if(spring!=null&&!spring.WasCollected)
            {
                var sgo=spring.gameObject;
                if(sgo!=null&&sgo!=vgo)
                    foreach(var r in sgo.GetComponentsInChildren<Renderer>(true))if(r!=null)exclude.Add(r.Pointer);
            }
        }catch{}

        void AddArmR(Renderer? r)
        {
            if(r==null||r.gameObject==vgo||exclude.Contains(r.Pointer))return;
            string nm=r.gameObject.name??"";
            if(nm.Contains("PlateStructure")||nm.StartsWith("PD_"))return;
            try
            {
                if(r.GetComponentInParent<WheelArray>()!=null||r.GetComponentInParent<AxleRod>()!=null||r.GetComponentInParent<TorsionBar>()!=null)
                    return;
            }catch{}
            if(!res.Any(x=>x.Pointer==r.Pointer))res.Add(r);
        }

        try{AddModelCompRenderers(w.Arm.model,res,t.V);}catch{}
        // Re-filter model component renderers against exclude rules
        res.RemoveAll(r=>r==null||exclude.Contains(r.Pointer)||r.gameObject.name.Contains("PlateStructure")||r.gameObject.name.StartsWith("PD_"));

        try
        {
            var ago=w.Arm.gameObject;
            if(ago!=null&&ago!=vgo)foreach(var r in ago.GetComponentsInChildren<Renderer>(true))AddArmR(r);
        }catch{}

        if(w.Bogie!=null&&!w.Bogie.WasCollected)
        {
            try
            {
                var bgo=w.Bogie.gameObject;
                if(bgo!=null&&bgo!=vgo)foreach(var r in bgo.GetComponentsInChildren<Renderer>(true))AddArmR(r);
            }catch{}
        }
        return res;
    }

    private void HandleRunningGearBlast(BlastEvent e,double effBase,double reach,double cal)
    {
        var p=Plugin.Instance;
        if(!p.RunningGearDestructionEnabled.Value||effBase<=0)return;
        string kind=(e.Kind??"").Trim().ToLowerInvariant();
        if(kind is "era" or "aphe")return;
        double vehicleCutoffSq=(reach+45.0)*(reach+45.0);
        double baseStr=p.RunningGearStrength.Value;

        foreach(var t in tracked.Values)
        {
            if(t.Wheels.Count==0)continue;
            try{if((t.V.transform.position-e.Pos).sqrMagnitude>vehicleCutoffSq)continue;}catch{}

            var toBreak=new List<(WheelUnit W,double Dist,double Ratio,bool ShearArm)>();
            var bestTrackBlast=new Dictionary<TrackSideState,double>();
            Vector3 upDir;
            try{upDir=t.V.transform.up;}catch{upDir=Vector3.up;}

            for(int i=0;i<t.Wheels.Count;i++)
            {
                var w=t.Wheels[i];
                if(!TryWheelWorldCenter(w,out var cW,out _))continue;
                double centerDist=(cW-e.Pos).magnitude;
                double effDist=RunningGearMath.EffectiveBlastDistance(centerDist,w.RadiusM);
                if(effDist>reach)continue;
                double dmg=RunningGearMath.WheelBlastDamage(effBase,cal,effDist,p.BlastRadiusPer100mm.Value,p.MinCalibreMm.Value);
                if(dmg<=0)continue;
                if(centerDist>0.15)
                {
                    Vector3 cBottom=cW-upDir*(float)(w.RadiusM*0.65);
                    if(IsBlastOccluded(t,-1,e.Pos,cW)&&IsBlastOccluded(t,-1,e.Pos,cBottom))continue;
                }
                if(!bestTrackBlast.TryGetValue(w.Track,out double prevTDmg)||dmg>prevTDmg)
                    bestTrackBlast[w.Track]=dmg;

                if(w.Broken&&(w.ArmBroken||w.Arm==null))continue;
                double str=RunningGearMath.WheelStrength(baseStr,w.Role,w.RadiusM);
                double armStr=RunningGearMath.ArmShearStrength(str);
                w.Damage+=dmg;
                bool breakWheel=!w.Broken&&w.Damage>=str;
                bool shearArm=!w.ArmBroken&&w.Arm!=null&&w.Damage>=armStr;
                if(breakWheel||shearArm)
                    toBreak.Add((w,effDist,w.Damage/str,shearArm));
            }
            if(toBreak.Count>0)
            {
                toBreak.Sort((a,b)=>a.Dist.CompareTo(b.Dist));
                int cap=Math.Min(RunningGearMath.MaxWheelsPerBlast,toBreak.Count);
                var batch=new List<(WheelUnit W,Vector3 BlastOrHitPos,Vector3 PushDir,double Ratio,bool ShearArm,bool IsKinetic)>(cap);
                for(int i=0;i<cap;i++)
                {
                    var x=toBreak[i];
                    TryWheelWorldCenter(x.W,out var cW,out _);
                    var dir=cW-e.Pos;
                    batch.Add((x.W,e.Pos,dir.sqrMagnitude>1e-6f?dir.normalized:Vector3.up,x.Ratio,x.ShearArm,false));
                }
                BreakRunningGearUnits(t,batch);
            }

            foreach(var kv in bestTrackBlast)
            {
                var ts=kv.Key;
                double trackDmg=kv.Value;
                if(ts.Assembly==null||ts.Assembly.WasCollected)continue;
                bool alreadyBroken=false;
                try{alreadyBroken=ts.Assembly.Broken;}catch{}
                if(alreadyBroken||ts.TrackBrokenByUs)continue;
                ts.TrackBlastDamage+=trackDmg;
                double trackStr=RunningGearMath.TrackStrength(baseStr);
                if(ts.TrackBlastDamage>=trackStr)
                    TryBreakTrack(t,ts);
                else if(p.BreakTrackOnWheelLoss.Value)
                    ApplyPartialTrackHealthDamage(t,ts,trackDmg,trackStr);
            }
        }
    }

    private void HandleRunningGearKinetic(Tracked t,bool haveSeg,Vector3 seg0,Vector3 seg1,List<PathHit> path)
    {
        var p=Plugin.Instance;
        if(!p.RunningGearDestructionEnabled.Value||t.Wheels.Count==0)return;
        double baseStr=p.RunningGearStrength.Value;
        var hitWheelPtrs=new HashSet<IntPtr>();
        var batch=new List<(WheelUnit W,Vector3 BlastOrHitPos,Vector3 PushDir,double Ratio,bool ShearArm,bool IsKinetic)>();

        // Route 1: exact DamageModel collider hits from SimulationRan
        for(int i=0;i<path.Count;i++)
        {
            var ph=path[i];
            if(!t.WheelByVuid.TryGetValue(ph.Vuid,out var w))
            {
                string cn=ClassName(ph.Comp);
                if(cn is "WheelArray" or "AxleRod" or "Axle" or "WheelMount" && IsFinite(ph.End))
                {
                    double bestD=double.MaxValue;
                    for(int k=0;k<t.Wheels.Count;k++)
                    {
                        var cand=t.Wheels[k];
                        if(!TryWheelWorldCenter(cand,out var cW,out _))continue;
                        double d=(cW-ph.End).magnitude;
                        if(d<=cand.RadiusM+0.35&&d<bestD){bestD=d;w=cand;}
                    }
                }
            }
            if(w==null||w.WheelArray==null||w.WheelArray.WasCollected)continue;
            if(!hitWheelPtrs.Add(w.WheelArray.Pointer))continue;
            if(w.Broken&&(w.ArmBroken||w.Arm==null))continue;
            double dmg=RunningGearMath.KineticWheelDamage(DamageFormula.KineticMJ(ph.Mass,ph.Speed),ph.CalibreMm);
            if(dmg<=0)continue;
            double str=RunningGearMath.WheelStrength(baseStr,w.Role,w.RadiusM);
            double armStr=RunningGearMath.ArmShearStrength(str);
            w.Damage+=dmg;
            bool breakWheel=!w.Broken&&w.Damage>=str;
            bool shearArm=!w.ArmBroken&&w.Arm!=null&&w.Damage>=armStr;
            if(breakWheel||shearArm)
            {
                var dir=ph.Dir.sqrMagnitude>1e-6f?ph.Dir.normalized:Vector3.forward;
                batch.Add((w,IsFinite(ph.End)?ph.End:seg1,dir,w.Damage/str,shearArm,true));
            }
        }

        // Route 2: segment-AABB check along the projectile path for wheels without hit colliders
        if(haveSeg&&path.Count>0)
        {
            var p0=path[0];
            double dmg=RunningGearMath.KineticWheelDamage(DamageFormula.KineticMJ(p0.Mass,p0.Speed),p0.CalibreMm);
            if(dmg>0)
            {
                float projR=Math.Max(0.025f,p0.CalibreMm/2000f);
                var s0=new V3(seg0.x,seg0.y,seg0.z);
                var s1=new V3(seg1.x,seg1.y,seg1.z);
                var dir=seg1-seg0;
                dir=dir.sqrMagnitude>1e-6f?dir.normalized:(p0.Dir.sqrMagnitude>1e-6f?p0.Dir.normalized:Vector3.forward);
                for(int i=0;i<t.Wheels.Count;i++)
                {
                    var w=t.Wheels[i];
                    if(w.WheelArray==null||w.WheelArray.WasCollected||hitWheelPtrs.Contains(w.WheelArray.Pointer))continue;
                    if(w.Broken&&(w.ArmBroken||w.Arm==null))continue;
                    if(!TryWheelWorldCenter(w,out var cW,out var wb))continue;
                    double rSum=w.RadiusM+projR+0.15;
                    if(LoosePartMath.SegmentDistSq(new V3(cW.x,cW.y,cW.z),s0,s1)>rSum*rSum)continue;
                    var bmin=new V3(wb.min.x-projR,wb.min.y-projR,wb.min.z-projR);
                    var bmax=new V3(wb.max.x+projR,wb.max.y+projR,wb.max.z+projR);
                    if(!SegmentBox.Intersects(s0,s1,bmin,bmax))continue;
                    hitWheelPtrs.Add(w.WheelArray.Pointer);
                    double str=RunningGearMath.WheelStrength(baseStr,w.Role,w.RadiusM);
                    double armStr=RunningGearMath.ArmShearStrength(str);
                    w.Damage+=dmg;
                    bool breakWheel=!w.Broken&&w.Damage>=str;
                    bool shearArm=!w.ArmBroken&&w.Arm!=null&&w.Damage>=armStr;
                    if(breakWheel||shearArm)
                        batch.Add((w,cW,dir,w.Damage/str,shearArm,true));
                }
            }
        }

        if(batch.Count>0)BreakRunningGearUnits(t,batch);
    }

    private void BreakRunningGearUnits(Tracked t,List<(WheelUnit W,Vector3 BlastOrHitPos,Vector3 PushDir,double Ratio,bool ShearArm,bool IsKinetic)> items)
    {
        long root=t.Root;
        var p=Plugin.Instance;
        var plateOwn=new HashSet<IntPtr>();
        foreach(var pe in t.AllPlates)
            foreach(var pr in pe.Rends)
                if(pr!=null)plateOwn.Add(pr.Pointer);

        var affectedTracks=new HashSet<TrackSideState>();
        foreach(var entry in items)
        {
            var w=entry.W;
            if(w.WheelArray==null||w.WheelArray.WasCollected)continue;

            var ownMeshes=new List<(Renderer R,Mesh M)>();
            var meshSeen=new HashSet<IntPtr>();
            int hiddenRends=0;

            void HideAndCollect(List<Renderer> rends,int keyVuid)
            {
                var key=(root,keyVuid);
                if(!hideRecords.TryGetValue(key,out var rec)){rec=new HideRecord();hideRecords[key]=rec;}
                (Renderer R,Mesh M)? fallbackMesh=null;
                int fallbackVerts=-1;
                for(int i=0;i<rends.Count;i++)
                {
                    var r=rends[i];
                    if(r==null||plateOwn.Contains(r.Pointer))continue;
                    try
                    {
                        bool isShadow=r.shadowCastingMode==ShadowCastingMode.ShadowsOnly||(r.gameObject.name??"").Contains("Shadow",StringComparison.OrdinalIgnoreCase);
                        var mf=r.GetComponent<MeshFilter>();
                        var m=mf==null?null:mf.sharedMesh;
                        if(!isShadow&&m!=null&&m.vertexCount>0)
                        {
                            if(ScreenVisible(r))
                            {
                                if(meshSeen.Add(r.Pointer))ownMeshes.Add((r,m));
                            }
                            else if(m.vertexCount>fallbackVerts)
                            {
                                fallbackVerts=m.vertexCount;
                                fallbackMesh=(r,m);
                            }
                        }
                        if(!rec.Enabled.Any(x=>x.R!=null&&x.R.Pointer==r.Pointer))
                            rec.Enabled.Add((r,r.enabled));
                        r.enabled=false;
                        hiddenRends++;
                    }catch{}
                }
                if(ownMeshes.Count==0&&fallbackMesh is {} fb&&meshSeen.Add(fb.R.Pointer))
                    ownMeshes.Add(fb);
            }

            bool brokeWheelNow=false;
            bool colRemoved=false;
            Vector3 wheelCenterW=entry.BlastOrHitPos;
            bool hasWheelCenter=TryWheelWorldCenter(w,out wheelCenterW,out _);
            if(!w.Broken)
            {
                w.Broken=true;
                brokeWheelNow=true;
                if(w.Role==RunningGearRole.Sprocket)w.Track.SprocketLost=true;
                else if(w.Role==RunningGearRole.Idler)w.Track.IdlerLost=true;
                else if(w.Role==RunningGearRole.Roadwheel)w.Track.RoadwheelsLost++;
                affectedTracks.Add(w.Track);

                int wKey=w.WheelVuid!=0?w.WheelVuid:-(++wheelHideSeq);
                HideAndCollect(CollectWheelRenderers(w,t.V),wKey);
                if(hasWheelCenter)
                    colRemoved=RemoveTrackWheelArmourInPlace(t,root,w.Track.TrackVuid,w.WheelVuid,w.RodVuid,w.MountVuid,wheelCenterW,w.RadiusM);
                else
                {
                    if(w.WheelVuid!=0)colRemoved|=RemovePartArmourInPlace(t,root,w.WheelVuid);
                    if(w.RodVuid!=0&&w.RodVuid!=w.WheelVuid)colRemoved|=RemovePartArmourInPlace(t,root,w.RodVuid);
                }
                if(p.SimulateMissingWheels.Value&&!w.SimDisabled)
                    DisableWheelInSimulation(t,w,hasWheelCenter?wheelCenterW:entry.BlastOrHitPos);
            }

            bool shearedArmNow=false;
            if(entry.ShearArm&&!w.ArmBroken&&w.Arm!=null&&!w.Arm.WasCollected)
            {
                var armRends=CollectArmRenderers(w,t,plateOwn);
                if(armRends.Count>0)
                {
                    w.ArmBroken=true;
                    shearedArmNow=true;
                    int aKey=(w.ArmVuid!=0&&w.ArmVuid!=w.WheelVuid)?w.ArmVuid:-(++wheelHideSeq);
                    HideAndCollect(armRends,aKey);
                }
            }

            if(!brokeWheelNow&&!shearedArmNow)continue;

            bool spawnedDebris=false;
            if(p.DebrisEnabled.Value&&ownMeshes.Count>0)
            {
                ownMeshes.Sort((a,b)=>b.M.vertexCount.CompareTo(a.M.vertexCount));
                var primary=ownMeshes[0];
                int debVuid=w.WheelVuid!=0?w.WheelVuid:-(++wheelHideSeq);
                var item=new DebrisItem{Vuid=debVuid,Side="wheel"};
                var holder=new GameObject("PD_wheel_debris_"+debVuid);
                holder.layer=primary.R.gameObject.layer;
                var ht=holder.transform;var pt=primary.R.transform;
                ht.position=pt.position;ht.rotation=pt.rotation;ht.localScale=pt.lossyScale;
                holder.AddComponent<MeshFilter>().sharedMesh=primary.M;
                holder.AddComponent<MeshRenderer>().sharedMaterials=primary.R.sharedMaterials;
                int subParts=0;
                for(int i=1;i<ownMeshes.Count&&subParts<6;i++)
                {
                    var sub=ownMeshes[i];
                    var g=new GameObject("PD_wheel_sub");g.layer=sub.R.gameObject.layer;
                    var gt=g.transform;var st=sub.R.transform;
                    gt.position=st.position;gt.rotation=st.rotation;gt.localScale=st.lossyScale;
                    g.AddComponent<MeshFilter>().sharedMesh=sub.M;
                    g.AddComponent<MeshRenderer>().sharedMaterials=sub.R.sharedMaterials;
                    gt.SetParent(ht,true);subParts++;
                }
                var centre=ht.TransformPoint(primary.M.bounds.center);
                var blastPos=entry.IsKinetic?centre-entry.PushDir*0.5f:entry.BlastOrHitPos;
                var debJob=new BreakJob{T=t,Comp=w.WheelArray,Vuid=debVuid,Side=PlateSide.Whole,HasBlast=true,BlastPos=blastPos,Ratio=Math.Clamp(entry.Ratio,0.8,2.6)};
                FinishDebris(debJob,item,ht,primary.M,subParts+1,$"wheel={w.Role}");
                spawnedDebris=true;
            }

            if(p.LogDamage.Value||p.DetailedLogging.Value)
                Plugin.Info($"[WHEEL] {t.Name} {(w.Track.LeftSide?"L":"R")} {w.Role} (vuid={w.WheelVuid}) {(shearedArmNow?"+ arm ":"")}blown off by {(entry.IsKinetic?"kinetic":"blast")} (dmg={w.Damage:0.0} ratio={entry.Ratio:0.00}): rends={hiddenRends} debris={spawnedDebris} colliderRemoved={colRemoved}");
        }

        foreach(var ts in affectedTracks)
            TryBreakTrack(t,ts);
    }

    private static HealthPool? FindTrackHealthPool(Tracked t,TrackSideState ts,out VehicleHealthRegister? reg)
    {
        reg=null;
        try
        {
            var applier=t.Model?.TryCast<CompoundStructure>()?.DamageApplier;
            var health=applier?.TryCast<VehicleHealthRegister>();
            reg=health;
            var entries=health?.entries;
            if(entries==null)return null;
            for(int i=0;i<entries.Count;i++)
            {
                var entry=entries[i];if(entry==null)continue;
                var owner=entry.Owner;
                if(owner==null||owner.WasCollected)continue;
                if(owner.Pointer!=ts.Assembly.Pointer&&owner.VUID.Value!=ts.TrackVuid)continue;
                return entry.HealthPool?.TryCast<HealthPool>();
            }
        }catch{}
        return null;
    }

    private static void ApplyPartialTrackHealthDamage(Tracked t,TrackSideState ts,double trackDmg,double trackStr)
    {
        try
        {
            var pool=FindTrackHealthPool(t,ts,out var health);
            if(pool==null||!pool.Alive||trackStr<=0)return;
            float cur=pool.Current;
            float frac=pool.Fraction;
            float maxHp=frac>1e-4f?cur/frac:Math.Max(cur,1f);
            float floorHp=Math.Max(1f,maxHp*0.08f);
            if(cur<=floorHp)return;
            float delta=(float)Math.Clamp(trackDmg/trackStr,0.0,0.90)*maxHp;
            float apply=Math.Min(delta,cur-floorHp);
            if(apply>0.1f)
            {
                pool.HealthDelta(-apply);
                try{pool.NotifyHealthChanges();}catch{}
                try{health?.register?.NotifyHealthChanges();}catch{}
            }
        }catch{}
    }

    private static void CompleteTrackJobs()
    {
        try
        {
            var vmr=VehicleMovementRegister.Instance;
            if(vmr!=null)
            {
                var h=vmr.currentUpdateHandle;
                h.Complete();
            }
        }catch{}
    }

    private void DisableWheelInSimulation(Tracked t,WheelUnit w,Vector3 wheelCenterW)
    {
        if(w.SimDisabled||w.Track.Assembly==null||w.Track.Assembly.WasCollected)return;
        TrackBehaviour? tb=null;
        try{tb=w.Track.Assembly.Controller?.TryCast<TrackBehaviour>();}catch{}
        if(tb==null)return;
        TrackBeltBehaviour? tbb=null;
        try{tbb=tb.segmentController?.TryCast<TrackBeltBehaviour>();}catch{}

        CompleteTrackJobs();
        try
        {
            if(tbb!=null)
            {
                var h1=tbb.simJobHandle;h1.Complete();
                var h2=tbb.updateJobHandle;h2.Complete();
            }
        }catch{}

        int wheelIdx=-1;
        try
        {
            var wt=tb.wheelTransforms;
            if(wt!=null&&wt.Length>0)
            {
                Transform? waTf=w.WheelArray?.transform;
                Transform? axTf=w.Axle?.transform;
                Transform? rodTf=w.AxleRod?.transform;
                for(int i=0;i<wt.Length;i++)
                {
                    var tf=wt[i];
                    if(tf==null||tf.WasCollected)continue;
                    if((waTf!=null&&(tf.Pointer==waTf.Pointer||waTf.IsChildOf(tf)||tf.IsChildOf(waTf)))
                        ||(axTf!=null&&(tf.Pointer==axTf.Pointer||axTf.IsChildOf(tf)||tf.IsChildOf(axTf)))
                        ||(rodTf!=null&&(tf.Pointer==rodTf.Pointer||rodTf.IsChildOf(tf)||tf.IsChildOf(rodTf))))
                    {
                        wheelIdx=i;
                        break;
                    }
                }
                if(wheelIdx<0)
                {
                    double bestD=Math.Max(0.40,w.RadiusM*1.25);
                    for(int i=0;i<wt.Length;i++)
                    {
                        var tf=wt[i];
                        if(tf==null||tf.WasCollected)continue;
                        double d=(tf.position-wheelCenterW).magnitude;
                        if(d<=bestD){bestD=d;wheelIdx=i;}
                    }
                }
            }
        }catch{}

        if(wheelIdx<0)
        {
            if(Plugin.Instance.DetailedLogging.Value)
                Plugin.Info($"[WHEEL-SIM] {t.Name} {(w.Track.LeftSide?"L":"R")} {w.Role} (vuid={w.WheelVuid}): no matching TrackBehaviour.wheelTransforms entry");
            return;
        }

        w.SimDisabled=true;

        // 1. Remove wheel collision circle from live TrackBeltBehaviour so belt sags over the missing wheel
        try
        {
            if(tbb!=null)
            {
                var radii=tbb.wheelRadii;
                if(radii.IsCreated&&wheelIdx<radii.Length)
                    radii[wheelIdx]=0.01f;
            }
        }catch{}

        // 2. Shrink wheel radius & clear contact/collision flags in TrackBehaviour; zero/halve coupled suspension spring
        int springIdx=-1;
        try
        {
            var wheels=tb.wheels;
            if(wheels.IsCreated&&wheelIdx<wheels.Length)
            {
                SimWheel wh=wheels[wheelIdx];
                springIdx=wh.springIndex;
                wh.radius=0.01f;
                wh.flags=wh.flags&~(SimWheelFlags.CollisionDetection|SimWheelFlags.InContact);
                wheels[wheelIdx]=wh;
                try
                {
                    var wm=tb.wheelsManaged;
                    if(wm!=null&&wheelIdx<wm.Length)wm[wheelIdx]=wh;
                }catch{}

                if(w.Role==RunningGearRole.Roadwheel&&springIdx>=0)
                {
                    bool sharedAlive=false;
                    for(int i=0;i<wheels.Length;i++)
                    {
                        if(i==wheelIdx)continue;
                        var other=wheels[i];
                        if(other.springIndex==springIdx&&other.radius>0.02f){sharedAlive=true;break;}
                    }
                    var springs=tb.springs;
                    if(springs.IsCreated&&springIdx<springs.Length)
                    {
                        SimSpring sp=springs[springIdx];
                        if(sharedAlive)
                        {
                            sp.springConstant=Math.Max(sp.springConstant*0.5f,1.0f);
                            sp.damping=Math.Max(sp.damping*0.5f,1.0f);
                        }
                        else
                        {
                            sp.springConstant=Math.Max(sp.springConstant*0.02f,1.0f);
                            sp.damping=Math.Max(sp.damping*0.05f,1.0f);
                            sp.radius=0.01f;
                        }
                        springs[springIdx]=sp;
                        try
                        {
                            var sm=tb.suspensionsManaged;
                            if(sm!=null&&springIdx<sm.Length)sm[springIdx]=sp;
                        }catch{}
                    }
                }
            }
        }catch{}

        // 3. Shift track ground-support rest heights upward so tank chassis sags & belt drops into gap
        int shifted=0;
        if(w.Role==RunningGearRole.Roadwheel&&tbb!=null)
        {
            try
            {
                var tbTf=tb.Transform;
                var restHeights=tbb.beltRestHeights;
                var gs=tb.groundSampler;
                if(tbTf!=null&&restHeights.IsCreated&&gs!=null)
                {
                    Vector3 wheelLocal=tbTf.InverseTransformPoint(wheelCenterW);
                    float wheelBottomY=wheelLocal.y-(float)w.RadiusM;
                    var aliveZones=new List<(float Z,float R)>();
                    for(int i=0;i<t.Wheels.Count;i++)
                    {
                        var ow=t.Wheels[i];
                        if(ow==w||ow.Track!=w.Track||ow.Role!=RunningGearRole.Roadwheel||ow.Broken)continue;
                        if(!TryWheelWorldCenter(ow,out var ocW,out _))continue;
                        Vector3 ol=tbTf.InverseTransformPoint(ocW);
                        aliveZones.Add((ol.z,(float)ow.RadiusM));
                    }

                    int nSamples=Math.Min(restHeights.Length,gs.SampleCount);
                    float lift=(float)Math.Clamp(w.RadiusM*0.85,0.12,0.45);
                    for(int si=0;si<nSamples;si++)
                    {
                        var castOrig=gs.GetCastOrigin(si);
                        if(Math.Abs(castOrig.z-wheelLocal.z)>w.RadiusM*1.15f)continue;
                        bool guarded=false;
                        for(int ai=0;ai<aliveZones.Count;ai++)
                        {
                            if(Math.Abs(castOrig.z-aliveZones[ai].Z)<=aliveZones[ai].R*0.85f){guarded=true;break;}
                        }
                        if(guarded)continue;
                        float oldH=restHeights[si];
                        float newH=RunningGearMath.ShiftBeltRestHeight(oldH,wheelBottomY,lift);
                        restHeights[si]=newH;
                        shifted++;
                        if(!w.Track.RestHeightSignLogged)
                        {
                            w.Track.RestHeightSignLogged=true;
                            if(Plugin.Instance.DetailedLogging.Value||Plugin.Instance.LogDamage.Value)
                                Plugin.Info($"[WHEEL-SIM] sample={si} castOrigZ={castOrig.z:0.00} wheelZ={wheelLocal.z:0.00} wheelBotY={wheelBottomY:0.00} restH {oldH:0.00}->{newH:0.00}");
                        }
                    }
                }
            }catch{}
        }

        if(Plugin.Instance.LogDamage.Value||Plugin.Instance.DetailedLogging.Value)
            Plugin.Info($"[WHEEL-SIM] {t.Name} {(w.Track.LeftSide?"L":"R")} {w.Role} idx={wheelIdx} spring={springIdx} patchesShifted={shifted} disabled in track simulation");
    }

    private void TryBreakTrack(Tracked t,TrackSideState ts)
    {
        if(!Plugin.Instance.BreakTrackOnWheelLoss.Value)return;
        double trackStr=RunningGearMath.TrackStrength(Plugin.Instance.RunningGearStrength.Value);
        if(!RunningGearMath.ShouldBreakTrack(ts.SprocketLost,ts.IdlerLost,ts.RoadwheelsLost,ts.TrackBlastDamage,trackStr))return;
        if(ts.Assembly==null||ts.Assembly.WasCollected)return;

        bool alreadyBroken=false;
        try
        {
            var tb0=ts.Assembly.Controller?.TryCast<TrackBehaviour>();
            alreadyBroken=ts.Assembly.Broken&&(tb0==null||tb0.Broken);
        }catch{}
        if(alreadyBroken&&ts.TrackBrokenByUs)return;

        ts.TrackBrokenByUs=true;
        string sideLabel=ts.LeftSide?"left":"right";

        // 1. Kill TrackAssembly's native HealthPool cleanly without DamageModifiers reduction
        try
        {
            var pool=FindTrackHealthPool(t,ts,out var health);
            if(pool!=null&&pool.Alive)
            {
                var durable=pool.TryCast<IDurable>();
                if(durable!=null)HealthUtils.Kill(durable);
                else pool.HealthDelta(-(pool.Current+100f));
                try{pool.NotifyHealthChanges();}catch{}
                try{health?.register?.NotifyHealthChanges();}catch{}
            }
        }
        catch(Exception ex){Plugin.Warn("[WHEEL] HealthPool track kill warning: "+ex.Message);}

        // 2. Also call native TrackBehaviour.SetBroken() & TrackBeltBehaviour.Break() to guarantee physical/visual snap
        TrackBehaviour? tb=null;
        TrackBeltBehaviour? tbb=null;
        try{if(!ts.Assembly.Broken)ts.Assembly.Broken=true;}catch{}
        try{tb=ts.Assembly.Controller?.TryCast<TrackBehaviour>();}catch{}
        try{if(tb!=null&&!tb.Broken)tb.SetBroken();}catch{}
        try{tbb=tb?.segmentController?.TryCast<TrackBeltBehaviour>();}catch{}
        try{if(tbb!=null&&!tbb.broken&&!tbb.breakRequested)tbb.Break();}catch{}

        bool asmBrk=false,tbBrk=false,beltBrk=false;
        try{asmBrk=ts.Assembly.Broken;}catch{}
        try{tbBrk=tb!=null&&tb.Broken;}catch{}
        try{beltBrk=tbb!=null&&(tbb.broken||tbb.breakRequested);}catch{}
        Plugin.Info($"[WHEEL] {t.Name}: {sideLabel} track snapped (asmBroken={asmBrk}, tbBroken={tbBrk}, beltBroken={beltBrk}, trackDmg={ts.TrackBlastDamage:0.0}/{trackStr:0.0}, sprocket={ts.SprocketLost}, idler={ts.IdlerLost}, roadwheels={ts.RoadwheelsLost})");
    }
}
