using Sprocket;
using Sprocket.DamageModelling;
using Sprocket.Vehicles;
using Sprocket.Vehicles.AmmunitionStorage;
using Sprocket.Vehicles.AttachedBehaviours;
using Sprocket.Vehicles.Cannons;
using Sprocket.Vehicles.CrewSystems;
using Sprocket.Vehicles.Engines;
using Sprocket.Vehicles.Exhausts;
using Sprocket.Vehicles.FuelTanks;
using Sprocket.Vehicles.PartDecoupling;
using Sprocket.Vehicles.PlateStructures;
using Sprocket.Vehicles.Powertrains.Layouts;
using Sprocket.Vehicles.RadioSystems;
using Sprocket.Vehicles.Radios;
using Sprocket.Vehicles.Tracks;
using Sprocket.Vehicles.Transmissions;
using Sprocket.Vehicles.Turrets;
using Sprocket.Vehicles.Weapons;
using UnityEngine;
using UnityEngine.Rendering;
using Object=UnityEngine.Object;
namespace PlateDestructionP0;

// 1.1.0: Whole-tank physical module & turret destruction — engine, transmission, driveshafts,
// turret pop-off (PartDecoupler + TurretRing), fuel tanks, ammo cook-off, crew/interior systems,
// and exterior fittings/optics/hatches/spare wheels with occlusion, through-breach blast waves,
// mounting-plate support loss, InPlace armour removal, and clean Edit restore.
public sealed partial class Runtime
{
    private sealed class TankModule
    {
        internal VehicleComponent Comp=null!;
        internal int Vuid;
        internal readonly List<int> AllVuids=new();
        internal ModuleCategory Category;
        internal string TypeName="",Label="";
        internal int SupportPlateVuid;
        internal double HalfSizeM=0.25;
        internal double Strength=100.0;
        internal double Damage;
        internal bool Destroyed;
        internal bool HasCollider;
        internal int Priority;
        internal List<Renderer>? BoundsRenderers;
    }

    private sealed class TurretUnit
    {
        internal PartDecoupler Decoupler=null!;
        internal TurretRing? Ring;
        internal TraverseMotor? Motor;
        internal int DecouplerVuid;
        internal int RingVuid;
        internal int MotorVuid;
        internal int SupportPlateVuid;
        internal double RingRadiusM=0.70;
        internal double Damage;
        internal bool Decoupled;
    }

    private int moduleHideSeq;

    private static int ComponentPriority(string typeName,ModuleCategory cat)=>cat switch
    {
        ModuleCategory.Powertrain=>6,
        ModuleCategory.Ammo=>5,
        ModuleCategory.Fuel=>4,
        ModuleCategory.Interior=>3,
        ModuleCategory.Exterior=>typeName=="VehicleObjectModel"?1:2,
        _=>0
    };

    private static bool IsUnderCannonOrTrack(VehicleComponent comp)
    {
        try
        {
            var tf=comp.transform;
            if(tf!=null&&(tf.GetComponentInParent<Cannon>()!=null
                ||tf.GetComponentInParent<Mantlet>()!=null
                ||tf.GetComponentInParent<TrackAssembly>()!=null
                ||tf.GetComponentInParent<WheelMount>()!=null))
                return true;

            var cur=comp.VehicleTransform?.Parent;
            int depth=0;
            while(cur!=null&&depth++<8)
            {
                var vo=cur.VehicleObject;
                if(vo!=null&&vo.behaviours!=null)
                {
                    bool hitPlate=false;
                    for(int i=0;i<vo.behaviours.Count;i++)
                    {
                        var b=vo.behaviours[i];
                        if(b==null||b.WasCollected)continue;
                        if(b.TryCast<PlateStructure>()!=null){hitPlate=true;continue;}
                        if(b.TryCast<Cannon>()!=null||b.TryCast<Mantlet>()!=null||b.TryCast<TrackAssembly>()!=null||b.TryCast<WheelMount>()!=null)
                            return true;
                    }
                    if(hitPlate)break;
                }
                cur=cur.Parent;
            }
        }catch{}
        return false;
    }

    private int FindSupportPlateVuid(Tracked t,VehicleComponent comp,Vector3 worldCenter,double maxFallbackDistM,Transform? excludeSubtree=null)
    {
        try
        {
            var cur=comp.VehicleTransform?.Parent;
            int depth=0;
            while(cur!=null&&depth++<12)
            {
                var vo=cur.VehicleObject;
                if(vo!=null&&vo.behaviours!=null)
                {
                    for(int i=0;i<vo.behaviours.Count;i++)
                    {
                        var ps=vo.behaviours[i]?.TryCast<PlateStructure>();
                        if(ps==null||ps.WasCollected)continue;
                        if(excludeSubtree!=null)
                        {
                            try{if(ps.transform.IsChildOf(excludeSubtree))continue;}catch{}
                        }
                        int pv=SafeVuid(ps);
                        if(pv!=0&&t.PlateByVuid.ContainsKey(pv))return pv;
                    }
                }
                cur=cur.Parent;
            }
        }catch{}

        try
        {
            var ps=comp.GetComponentInParent<PlateStructure>();
            if(ps!=null&&!ps.WasCollected&&(excludeSubtree==null||!ps.transform.IsChildOf(excludeSubtree)))
            {
                int pv=SafeVuid(ps);
                if(pv!=0&&t.PlateByVuid.ContainsKey(pv))return pv;
            }
        }catch{}

        float bestD=(float)maxFallbackDistM;
        int bestVuid=0;
        for(int i=0;i<t.AllPlates.Count;i++)
        {
            var pe=t.AllPlates[i];
            if(pe.Plate==null||pe.Plate.WasCollected)continue;
            if(excludeSubtree!=null)
            {
                try{if(pe.Plate.transform.IsChildOf(excludeSubtree))continue;}catch{}
            }
            float pd=BoundsDistance(pe.Rends,worldCenter,out _);
            if(pd<bestD){bestD=pd;bestVuid=pe.Vuid;}
        }
        return bestVuid;
    }

    private void DiscoverModulesAndTurrets(Tracked t)
    {
        t.Modules.Clear();
        t.ModuleByVuid.Clear();
        t.Turrets.Clear();

        var p=Plugin.Instance;
        var vgo=t.V.gameObject;

        // 1. Discover turrets (PartDecoupler + TurretRing + TraverseMotor).
        var decouplers=new List<PartDecoupler>();
        var seenDec=new HashSet<IntPtr>();
        void AddDec(PartDecoupler? pd)
        {
            if(pd==null||pd.WasCollected)return;
            try{if(pd.gameObject==vgo)return;}catch{return;}
            if(seenDec.Add(pd.Pointer))decouplers.Add(pd);
        }

        var rings=new List<TurretRing>();
        var seenRings=new HashSet<IntPtr>();
        void AddRing(TurretRing? tr)
        {
            if(tr==null||tr.WasCollected)return;
            if(seenRings.Add(tr.Pointer))rings.Add(tr);
        }

        var rawComps=new List<VehicleComponent>();
        var seenComps=new HashSet<IntPtr>();
        void AddRaw(VehicleComponent? c)
        {
            if(c==null||c.WasCollected)return;
            if(seenComps.Add(c.Pointer))rawComps.Add(c);
        }

        foreach(var kv in t.Map)
        {
            var c=kv.Value;
            if(c==null||c.WasCollected)continue;
            AddRaw(c);
            AddDec(c.TryCast<PartDecoupler>());
            AddRing(c.TryCast<TurretRing>());
        }
        try
        {
            foreach(var c in vgo.GetComponentsInChildren<VehicleComponent>(true))AddRaw(c);
            foreach(var pd in vgo.GetComponentsInChildren<PartDecoupler>(true))AddDec(pd);
            foreach(var tr in vgo.GetComponentsInChildren<TurretRing>(true))AddRing(tr);
        }catch{}

        for(int di=0;di<decouplers.Count;di++)
        {
            var pd=decouplers[di];
            TurretRing? ring=null;
            try
            {
                var pdVo=pd.vehicleObject;
                if(pdVo?.behaviours!=null)
                {
                    for(int bi=0;bi<pdVo.behaviours.Count;bi++)
                    {
                        ring=pdVo.behaviours[bi]?.TryCast<TurretRing>();
                        if(ring!=null&&!ring.WasCollected)break;
                    }
                }
            }catch{}
            if(ring==null)try{ring=pd.GetComponentInParent<TurretRing>();}catch{}
            if(ring==null)
            {
                for(int ri=0;ri<rings.Count;ri++)
                {
                    var cand=rings[ri];
                    try
                    {
                        if(cand.structure!=null&&cand.structure.gameObject==pd.gameObject){ring=cand;break;}
                    }catch{}
                }
            }
            if(ring==null&&rings.Count>0)
            {
                try
                {
                    Vector3 pdPos=pd.transform.position;
                    double bestD=0.85;
                    for(int ri=0;ri<rings.Count;ri++)
                    {
                        var cand=rings[ri];
                        double d=(cand.transform.position-pdPos).magnitude;
                        if(d<=bestD){bestD=d;ring=cand;}
                    }
                }catch{}
            }

            TraverseMotor? motor=null;
            try{if(ring?.motor!=null&&!ring.motor.WasCollected)motor=ring.motor;}catch{}

            double radius=0.70;
            try{if(ring!=null&&ring.ringRadius>0.15f&&ring.ringRadius<3.5f)radius=ring.ringRadius;}catch{}

            Vector3 ringPos=Vector3.zero;
            try{ringPos=(ring!=null?ring.transform:pd.transform).position;}catch{}

            int supVuid=FindSupportPlateVuid(t,(VehicleComponent?)ring??pd,ringPos,0.85,pd.transform);
            t.Turrets.Add(new TurretUnit
            {
                Decoupler=pd,
                Ring=ring,
                Motor=motor,
                DecouplerVuid=SafeVuid(pd),
                RingVuid=SafeVuid(ring),
                MotorVuid=SafeVuid(motor),
                SupportPlateVuid=supVuid,
                RingRadiusM=radius
            });
        }

        // 2. Discover vehicle modules & exterior fittings, deduplicated by VehicleObject/GameObject.
        bool incOptics=p.ModuleIncludeOpticsAndHatches.Value;
        double basePt=p.PowertrainStrength.Value;
        double baseExt=p.LoosePartStrength.Value;

        // A vehicle object can present its model before the basket behaviour.
        // Exclude the owner as a unit, never child objects mounted on the turret.
        var basketOwners=new HashSet<IntPtr>();
        var byObj=new Dictionary<IntPtr,TankModule>();
        for(int i=0;i<rawComps.Count;i++)
        {
            var comp=rawComps[i];
            if(comp==null||comp.WasCollected)continue;
            GameObject? go=null;
            try{go=comp.gameObject;}catch{}
            if(go==null||go==vgo)continue;

            string tn=ClassName(comp);
            if(tn=="TurretBasket")
            {
                basketOwners.Add(go.Pointer);
                try{if(comp.vehicleObject is {} basket)basketOwners.Add(basket.Pointer);}catch{}
                continue;
            }
            string cid="",gname="";
            try{cid=comp.ComponentID??"";gname=go.name??"";}catch{}
            var cat=ModuleDestructionMath.ClassifyComponent(tn,cid,gname,incOptics);
            if(cat==ModuleCategory.None)continue;
            if(IsUnderCannonOrTrack(comp))continue;

            int vuid=SafeVuid(comp);
            if(vuid==0)continue;
            if(t.DestrSet.Contains(vuid))continue;

            IntPtr objKey=IntPtr.Zero;
            try{objKey=comp.vehicleObject?.Pointer??go.Pointer;}catch{objKey=go.Pointer;}
            if(objKey==IntPtr.Zero)objKey=comp.Pointer;

            if(basketOwners.Contains(objKey)||basketOwners.Contains(go.Pointer))continue;
            int prio=ComponentPriority(tn,cat);
            if(byObj.TryGetValue(objKey,out var existing))
            {
                if(!existing.AllVuids.Contains(vuid))existing.AllVuids.Add(vuid);
                try{var vom=comp.TryCast<VehicleObjectModel>();if(vom!=null&&vom.generateDamageColliders)existing.HasCollider=true;}catch{}
                if(prio>existing.Priority)
                {
                    existing.Comp=comp;
                    existing.Vuid=vuid;
                    existing.Category=cat;
                    existing.TypeName=tn;
                    existing.Label=cid.Length>0?cid:(gname.Length>0?gname:tn);
                    existing.Priority=prio;
                }
                continue;
            }

            var mod=new TankModule
            {
                Comp=comp,
                Vuid=vuid,
                Category=cat,
                TypeName=tn,
                Label=cid.Length>0?cid:(gname.Length>0?gname:tn),
                Priority=prio
            };
            mod.AllVuids.Add(vuid);
            try
            {
                var vo=comp.vehicleObject;
                if(vo?.behaviours!=null)
                {
                    for(int bi=0;bi<vo.behaviours.Count;bi++)
                    {
                        var sb=vo.behaviours[bi];
                        if(sb==null||sb.WasCollected)continue;
                        if(ClassName(sb)=="TurretBasket"){basketOwners.Add(objKey);break;}
                        int sv=SafeVuid(sb);
                        if(sv!=0&&!mod.AllVuids.Contains(sv))mod.AllVuids.Add(sv);
                        var vom=sb.TryCast<VehicleObjectModel>();
                        if(vom!=null&&vom.generateDamageColliders)mod.HasCollider=true;
                    }
                }
                else
                {
                    var vom=comp.TryCast<VehicleObjectModel>();
                    if(vom!=null&&vom.generateDamageColliders)mod.HasCollider=true;
                }
            }catch{}

            if(cat is ModuleCategory.Powertrain or ModuleCategory.Ammo or ModuleCategory.Fuel or ModuleCategory.Interior)
                mod.HasCollider=true;

            byObj[objKey]=mod;
        }

        var plateOwn=BuildPlateOwnSet(t);
        foreach(var pair in byObj)
        {
            var mod=pair.Value;
            if(basketOwners.Contains(pair.Key)||basketOwners.Contains(mod.Comp.gameObject.Pointer))continue;
            double sizeM=EstimateModuleSizeM(mod,t.V,plateOwn,out var centerW);
            double maxSize=mod.Category==ModuleCategory.Exterior?LoosePartMath.MaxPartSizeM:6.5;
            if(sizeM<0.02||sizeM>maxSize)continue;

            mod.HalfSizeM=Math.Clamp(sizeM*0.5,0.06,2.2);
            mod.Strength=ModuleDestructionMath.ModuleStrength(mod.Category,basePt,baseExt,sizeM);
            mod.SupportPlateVuid=FindSupportPlateVuid(t,mod.Comp,centerW,0.55);
            t.Modules.Add(mod);
            for(int vi=0;vi<mod.AllVuids.Count;vi++)
                t.ModuleByVuid.TryAdd(mod.AllVuids[vi],mod);
        }

        if((t.Modules.Count>0||t.Turrets.Count>0)&&(p.DetailedLogging.Value||p.ModuleDestructionEnabled.Value||p.TurretDetachEnabled.Value))
        {
            int pt=0,fl=0,am=0,it=0,ex=0;
            for(int i=0;i<t.Modules.Count;i++)
            {
                switch(t.Modules[i].Category)
                {
                    case ModuleCategory.Powertrain:pt++;break;
                    case ModuleCategory.Fuel:fl++;break;
                    case ModuleCategory.Ammo:am++;break;
                    case ModuleCategory.Interior:it++;break;
                    case ModuleCategory.Exterior:ex++;break;
                }
            }
            Plugin.Info($"[MODULE] {t.Name}: {t.Modules.Count} module(s) (powertrain={pt}, fuel={fl}, ammo={am}, interior={it}, exterior={ex}), {t.Turrets.Count} turret ring(s)");
        }
    }

    private static HashSet<IntPtr> BuildPlateOwnSet(Tracked t)
    {
        var plateOwn=new HashSet<IntPtr>();
        for(int i=0;i<t.AllPlates.Count;i++)
        {
            foreach(var pr in t.AllPlates[i].Rends)
                if(pr!=null)plateOwn.Add(pr.Pointer);
        }
        return plateOwn;
    }

    private static void AddVehicleModelRenderers(object? rawObj,Action<Renderer?> addR,Vehicle v,int depth=0)
    {
        if(depth>3||rawObj is not Il2CppInterop.Runtime.InteropTypes.Il2CppObjectBase obj)return;
        try
        {
            var vtm=obj.TryCast<VehicleTransmissionModel>();
            if(vtm!=null&&!vtm.WasCollected&&vtm.model!=null)
                AddVehicleModelRenderers(vtm.model,addR,v,depth+1);
        }catch{}
        try
        {
            var vrg=obj.TryCast<VehicleRendererGroup>();
            if(vrg==null)
            {
                var vm=obj.TryCast<IVehicleModel>();
                vrg=vm?.TryCast<VehicleRendererGroup>();
            }
            if(vrg!=null&&!vrg.WasCollected)
            {
                var lods=vrg.lods;
                if(lods!=null)
                {
                    for(int i=0;i<lods.Count;i++)
                        addR(lods[i]?.Renderer);
                }
                addR(vrg.shadow?.Renderer);
            }
        }catch{}
        try
        {
            var comp=obj.TryCast<Component>()??obj.TryCast<IVehicleModel>()?.TryCast<Component>();
            var go=comp?.gameObject;
            if(go!=null&&!go.WasCollected&&go!=v.gameObject&&go.GetComponent<PlateStructure>()==null)
            {
                foreach(var r in go.GetComponentsInChildren<Renderer>(true))
                    addR(r);
            }
        }catch{}
    }

    private static List<Renderer> CollectModuleRenderers(VehicleComponent comp,Vehicle v,HashSet<IntPtr> plateOwn)
    {
        var res=new List<Renderer>();
        var vgo=v.gameObject;
        var seen=new HashSet<IntPtr>();

        void AddR(Renderer? r)
        {
            if(r==null||r.WasCollected||r.gameObject==vgo||plateOwn.Contains(r.Pointer))return;
            string nm=r.gameObject.name??"";
            if(nm.Contains("PlateStructure")||nm.StartsWith("PD_"))return;
            try
            {
                if(r.GetComponentInParent<Cannon>()!=null||r.GetComponentInParent<Mantlet>()!=null)return;
                if(r.GetComponentInParent<TrackAssembly>()!=null||r.GetComponentInParent<WheelArray>()!=null)return;
            }catch{}
            if(seen.Add(r.Pointer))res.Add(r);
        }
        void AddTree(GameObject? go)
        {
            if(go==null||go.WasCollected||go==vgo)return;
            try{if(go.GetComponent<PlateStructure>()!=null)return;}catch{return;}
            try{foreach(var r in go.GetComponentsInChildren<Renderer>(true))AddR(r);}catch{}
        }
        void AddMc(IVehicleModelComponent? mc)
        {
            if(mc==null)return;
            var tmp=new List<Renderer>();
            AddModelCompRenderers(mc,tmp,v);
            for(int i=0;i<tmp.Count;i++)AddR(tmp[i]);
        }

        foreach(var r in ModelRenderers(comp))AddR(r);
        try
        {
            var vo=comp.vehicleObject;
            if(vo?.behaviours!=null)
            {
                for(int bi=0;bi<vo.behaviours.Count;bi++)
                {
                    var sb=vo.behaviours[bi];
                    if(sb==null||sb.WasCollected||sb.Pointer==comp.Pointer)continue;
                    foreach(var r in ModelRenderers(sb))AddR(r);
                }
            }
        }catch{}
        try{var ft=comp.TryCast<FuelTank>();if(ft!=null)AddMc(ft.model);}catch{}
        try{var rd=comp.TryCast<Radio>();if(rd!=null)AddMc(rd.model);}catch{}
        try{var ht=comp.TryCast<Hatch>();if(ht!=null)AddMc(ht.DoorModel);}catch{}
        try{var sw=comp.TryCast<SpareWheel>();if(sw?.model!=null)AddVehicleModelRenderers(sw.model,AddR,v);}catch{}
        try{var ce=comp.TryCast<CombustionEngine>();if(ce?.model!=null)AddVehicleModelRenderers(ce.model,AddR,v);}catch{}
        try{var ar=comp.TryCast<AmmoRack>();if(ar?.model!=null)AddVehicleModelRenderers(ar.model,AddR,v);}catch{}
        try
        {
            var tb=comp.TryCast<TransmissionBlock>();
            if(tb?.model!=null)
            {
                AddVehicleModelRenderers(tb.model,AddR,v);
                var tbm=tb.model.TryCast<TransmissionBlockModel>();
                if(tbm!=null&&!tbm.WasCollected)
                {
                    void AddSeg(TransmissionBlockModel.Segment? seg)
                    {
                        if(seg==null)return;
                        AddVehicleModelRenderers(seg.Model,AddR,v);
                        try{AddTree(seg.Transform?.gameObject);}catch{}
                    }
                    try{AddSeg(tbm.input);}catch{}
                    try{if(tbm.gearShrouds!=null)for(int i=0;i<tbm.gearShrouds.Length;i++)AddSeg(tbm.gearShrouds[i]);}catch{}
                    try{if(tbm.outputs!=null)for(int i=0;i<tbm.outputs.Length;i++)AddSeg(tbm.outputs[i]);}catch{}
                }
                var tgv=tb.model.TryCast<TransmissionGearVisualizer>();
                if(tgv!=null&&!tgv.WasCollected)
                    AddVehicleModelRenderers(tgv,AddR,v);
                var gv=tb.gearVisualizerModel?.TryCast<TransmissionGearVisualizer>();
                if(gv!=null&&!gv.WasCollected)
                {
                    AddVehicleModelRenderers(gv,AddR,v);
                    try
                    {
                        if(gv.pairs!=null)
                        {
                            for(int pi=0;pi<gv.pairs.Length;pi++)
                            {
                                var gp=gv.pairs[pi];if(gp==null)continue;
                                if(gp.gear1!=null){AddVehicleModelRenderers(gp.gear1.Model,AddR,v);try{AddTree(gp.gear1.Transform?.gameObject);}catch{}}
                                if(gp.gear2!=null){AddVehicleModelRenderers(gp.gear2.Model,AddR,v);try{AddTree(gp.gear2.Transform?.gameObject);}catch{}}
                            }
                        }
                    }catch{}
                }
            }
        }catch{}
        try
        {
            var db=comp.TryCast<DriveshaftBuilder>();
            if(db!=null)
            {
                if(db.driveShafts!=null)
                {
                    for(int i=0;i<db.driveShafts.Length;i++)
                    {
                        var ds=db.driveShafts[i];
                        if(ds==null)continue;
                        AddVehicleModelRenderers(ds.model,AddR,v);
                        AddVehicleModelRenderers(ds.inputModel,AddR,v);
                        AddVehicleModelRenderers(ds.outputModel,AddR,v);
                    }
                }
                if(db.driveShaftJunctions!=null)
                {
                    for(int i=0;i<db.driveShaftJunctions.Length;i++)
                    {
                        var dj=db.driveShaftJunctions[i];
                        if(dj!=null)AddVehicleModelRenderers(dj.model,AddR,v);
                    }
                }
            }
        }catch{}

        try{AddTree(comp.gameObject);}catch{}
        try{AddTree(comp.vehicleObject?.gameObject);}catch{}
        return res;
    }

    private static bool TryModuleWorldCenter(TankModule m,Vehicle v,HashSet<IntPtr> plateOwn,out Vector3 centerW,out Bounds worldBounds)
    {
        centerW=Vector3.zero;worldBounds=default;
        if(m.Comp==null||m.Comp.WasCollected)return false;

        Bounds b=default;bool have=false;
        // Cache membership during discovery. Bounds and visibility remain live as
        // the vehicle moves. Destruction still collects fresh replacement renderers.
        var rends=m.BoundsRenderers??=CollectModuleRenderers(m.Comp,v,plateOwn);
        for(int i=0;i<rends.Count;i++)
        {
            var r=rends[i];
            if(r==null||r.WasCollected)continue;
            try
            {
                if(r.shadowCastingMode==ShadowCastingMode.ShadowsOnly)continue;
                string nm=r.gameObject.name??"";
                if(nm.Contains("Shadow",StringComparison.OrdinalIgnoreCase))continue;
                if(!r.enabled||!r.gameObject.activeInHierarchy)continue;
                var rb=r.bounds;
                if(rb.size.sqrMagnitude<1e-6f)continue;
                if(!have){b=rb;have=true;}else b.Encapsulate(rb);
            }catch{}
        }
        if(have)
        {
            worldBounds=b;centerW=b.center;
            return true;
        }

        if(TryModuleLocalBox(m,v,out var ptf,out var plb,out _))
        {
            try
            {
                centerW=ptf.TransformPoint(plb.center);
                float sc=MeanScale(ptf);
                worldBounds=new Bounds(centerW,plb.size*sc);
                return true;
            }catch{}
        }

        try
        {
            centerW=m.Comp.transform.position;
            float s=(float)Math.Max(0.25,m.HalfSizeM*2.0);
            worldBounds=new Bounds(centerW,new Vector3(s,s,s));
            return true;
        }
        catch{return false;}
    }

    private static bool TryModuleLocalBox(TankModule m,Vehicle v,out Transform boxTf,out Bounds localBounds,out string how)
    {
        boxTf=m.Comp.transform;localBounds=default;how="fallback";
        if(PartBox(m.Comp,out boxTf,out localBounds,out how))return true;
        try
        {
            var vo=m.Comp.vehicleObject;
            if(vo?.behaviours!=null)
            {
                for(int bi=0;bi<vo.behaviours.Count;bi++)
                {
                    var sb=vo.behaviours[bi];
                    if(sb==null||sb.WasCollected||sb.Pointer==m.Comp.Pointer)continue;
                    if(PartBox(sb,out boxTf,out localBounds,out how))return true;
                }
            }
        }catch{}
        try
        {
            var ce=m.Comp.TryCast<CombustionEngine>();
            if(ce!=null)
            {
                var vrg=ce.model?.TryCast<VehicleRendererGroup>();
                if(vrg!=null)
                {
                    var lb=vrg.LocalBounds;
                    if(lb.size.sqrMagnitude>1e-6f)
                    {
                        Transform? mt=null;
                        try{mt=ce.model?.transform;}catch{}
                        boxTf=mt!=null&&!mt.WasCollected?mt:ce.transform;
                        localBounds=lb;how="engine VRG LocalBounds";return true;
                    }
                    if(vrg.CollisionMesh!=null&&vrg.CollisionMesh.bounds.size.sqrMagnitude>1e-6f)
                    {
                        Transform? mt=null;
                        try{mt=ce.model?.transform;}catch{}
                        boxTf=mt!=null&&!mt.WasCollected?mt:ce.transform;
                        localBounds=vrg.CollisionMesh.bounds;how="engine collision bounds";return true;
                    }
                }
                var cem=ce.modelGenerator?.TryCast<CombustionEngineModel>();
                if(cem?.Output?.CollisionMesh!=null&&cem.Output.CollisionMesh.bounds.size.sqrMagnitude>1e-6f)
                {
                    boxTf=ce.transform;localBounds=cem.Output.CollisionMesh.bounds;how="engine generator collision";return true;
                }
            }
        }catch{}
        try
        {
            var ft=m.Comp.TryCast<FuelTank>();
            if(ft!=null&&ft.Dimensions.sqrMagnitude>1e-4f)
            {
                boxTf=ft.transform;localBounds=new Bounds(Vector3.zero,ft.Dimensions);how="fuel tank dimensions";return true;
            }
        }catch{}
        try
        {
            var rd=m.Comp.TryCast<Radio>();
            if(rd!=null&&rd.size.sqrMagnitude>1e-4f)
            {
                boxTf=rd.transform;localBounds=new Bounds(Vector3.zero,rd.size);how="radio size";return true;
            }
        }catch{}
        try
        {
            var ar=m.Comp.TryCast<AmmoRack>();
            if(ar!=null&&ar.damageModelSize.sqrMagnitude>1e-4f)
            {
                boxTf=ar.transform;localBounds=new Bounds(Vector3.zero,ar.damageModelSize);how="ammo rack size";return true;
            }
        }catch{}
        try
        {
            var cs=m.Comp.TryCast<CrewSeat>();
            if(cs?.collisionMesh!=null&&cs.collisionMesh.bounds.size.sqrMagnitude>1e-4f)
            {
                boxTf=cs.transform;localBounds=cs.collisionMesh.bounds;how="crew seat collision";return true;
            }
        }catch{}
        try
        {
            var tb=m.Comp.TryCast<TransmissionBlock>();
            var tbm=tb?.model?.TryCast<TransmissionBlockModel>();
            if(tb!=null&&tbm!=null&&!tbm.WasCollected)
            {
                Bounds acc=default;bool haveAcc=false;
                void AddSegBox(TransmissionBlockModel.Segment? seg)
                {
                    if(seg==null)return;
                    var vtm=seg.Model?.TryCast<VehicleTransmissionModel>();
                    var vrg=vtm?.model?.TryCast<VehicleRendererGroup>();
                    if(vrg==null||vrg.WasCollected)return;
                    Bounds sb=default;bool haveSb=false;
                    try{if(vrg.LocalBounds.size.sqrMagnitude>1e-6f){sb=vrg.LocalBounds;haveSb=true;}}catch{}
                    if(!haveSb)try{if(vrg.CollisionMesh!=null&&vrg.CollisionMesh.bounds.size.sqrMagnitude>1e-6f){sb=vrg.CollisionMesh.bounds;haveSb=true;}}catch{}
                    if(!haveSb)return;
                    Transform? stf=null;
                    try{stf=vtm?.model?.transform??seg.Transform;}catch{}
                    if(stf==null||stf.WasCollected)return;
                    var c0=sb.center;var ex=sb.extents;
                    for(int sx=-1;sx<=1;sx+=2)
                        for(int sy=-1;sy<=1;sy+=2)
                            for(int sz=-1;sz<=1;sz+=2)
                            {
                                var wp=stf.TransformPoint(new Vector3(c0.x+sx*ex.x,c0.y+sy*ex.y,c0.z+sz*ex.z));
                                var lp=tb.transform.InverseTransformPoint(wp);
                                if(!haveAcc){acc=new Bounds(lp,Vector3.zero);haveAcc=true;}
                                else acc.Encapsulate(lp);
                            }
                }
                try{AddSegBox(tbm.input);}catch{}
                try{if(tbm.gearShrouds!=null)for(int i=0;i<tbm.gearShrouds.Length;i++)AddSegBox(tbm.gearShrouds[i]);}catch{}
                try{if(tbm.outputs!=null)for(int i=0;i<tbm.outputs.Length;i++)AddSegBox(tbm.outputs[i]);}catch{}
                if(haveAcc&&acc.size.sqrMagnitude>1e-6f)
                {
                    boxTf=tb.transform;localBounds=acc;how="transmission segments";return true;
                }
            }
        }catch{}
        try
        {
            var go=m.Comp.gameObject;
            if(go!=v.gameObject&&go.GetComponent<PlateStructure>()==null)
            {
                boxTf=m.Comp.transform;
                float s=(float)Math.Clamp(m.HalfSizeM*2.0,0.24,1.5);
                localBounds=new Bounds(Vector3.zero,new Vector3(s,s,s));
                how="module half-size fallback";
                return true;
            }
        }catch{}
        return false;
    }

    private static double EstimateModuleSizeM(TankModule m,Vehicle v,HashSet<IntPtr> plateOwn,out Vector3 centerW)
    {
        if(TryModuleWorldCenter(m,v,plateOwn,out centerW,out var wb))
            return wb.size.magnitude;

        try
        {
            var ft=m.Comp.TryCast<FuelTank>();
            if(ft!=null&&ft.Dimensions.sqrMagnitude>1e-4f)return ft.Dimensions.magnitude*MeanScale(ft.transform);
        }catch{}
        try
        {
            var rd=m.Comp.TryCast<Radio>();
            if(rd!=null&&rd.size.sqrMagnitude>1e-4f)return rd.size.magnitude*MeanScale(rd.transform);
        }catch{}
        try
        {
            var ar=m.Comp.TryCast<AmmoRack>();
            if(ar!=null&&ar.damageModelSize.sqrMagnitude>1e-4f)return ar.damageModelSize.magnitude*MeanScale(ar.transform);
        }catch{}
        return m.Category==ModuleCategory.Powertrain?0.85:m.Category==ModuleCategory.Interior?0.60:0.35;
    }

    private void CheckModulesAndTurretsAfterPlateDamage(Tracked t,int plateVuid,PlateSide brokenSide,bool plateBroken,Vector3 holeHitW,double holeRadiusM,Vector3 blastPos,bool hasBlast)
    {
        var p=Plugin.Instance;
        if(!p.BreakEnabled.Value)return;
        if(t.Turrets.Count==0&&t.Modules.Count==0)return;

        PlateStructure? damagedPlate=null;
        if(t.PlateByVuid.TryGetValue(plateVuid,out var pe))damagedPlate=pe.Plate;
        else damagedPlate=Resolve(t,plateVuid)?.TryCast<PlateStructure>();

        SidePlan? plan=null;
        if(brokenSide!=PlateSide.Whole)Plans.TryGetValue((t.Root,plateVuid),out plan);

        DentTarget? plateTg=null;
        Func<int,bool>? survivingOk=null;
        if(!plateBroken&&dents.TryGetValue((t.Root,plateVuid),out var ds))
        {
            plateTg=ds.Targets.FirstOrDefault(x=>!x.IsLow&&x.Filter!=null&&x.Mesh!=null)??ds.Targets.FirstOrDefault(x=>x.Filter!=null&&x.Mesh!=null);
            if(plateTg?.Mesh!=null)
            {
                var sm=plateTg.Mesh;
                bool brokenO=State.IsSideBroken(t.Root,plateVuid,PlateSide.Original);
                bool brokenM=State.IsSideBroken(t.Root,plateVuid,PlateSide.Mirror);
                bool sideFilter=(brokenO||brokenM)&&sm.FlatTriSide!=null;
                bool cellFilter=plateTg.AppliedBroken.Count>0&&sm.FlatTriCell!=null;
                if(sideFilter||cellFilter)
                {
                    var tcl=sm.FlatTriCell;
                    var tside=sm.FlatTriSide;
                    var ab=plateTg.AppliedBroken;
                    survivingOk=ti=>
                    {
                        if(sideFilter&&ti<tside!.Length)
                        {
                            byte sb=tside[ti];
                            if((brokenO&&sb==(byte)PlateSide.Original)||(brokenM&&sb==(byte)PlateSide.Mirror))return false;
                        }
                        if(cellFilter&&ti<tcl!.Length&&ab.Contains(tcl[ti]))return false;
                        return true;
                    };
                }
            }
        }

        // 1. Check turrets whose supporting hull plate broke or got torn open underneath the ring.
        if(p.TurretDetachEnabled.Value)
        {
            Span<double> intactD=stackalloc double[8];
            Span<double> survD=stackalloc double[8];
            for(int i=0;i<t.Turrets.Count;i++)
            {
                var tu=t.Turrets[i];
                if(tu.Decoupled||tu.SupportPlateVuid!=plateVuid)continue;
                if(tu.Decoupler==null||tu.Decoupler.WasCollected||tu.Decoupler.Decoupled)continue;

                Transform? ringTf=null;
                try{ringTf=(tu.Ring!=null&&!tu.Ring.WasCollected)?tu.Ring.transform:tu.Decoupler.transform;}catch{}
                if(ringTf==null||ringTf.WasCollected)continue;

                Vector3 ringPosW,rightW,fwdW;
                try
                {
                    ringPosW=ringTf.position;
                    rightW=ringTf.right.sqrMagnitude>1e-6f?ringTf.right.normalized:Vector3.right;
                    fwdW=ringTf.forward.sqrMagnitude>1e-6f?ringTf.forward.normalized:Vector3.forward;
                }catch{continue;}

                if(plateBroken)
                {
                    bool sideMatches=brokenSide==PlateSide.Whole||(damagedPlate!=null&&SideOfPoint(damagedPlate,plan,ringPosW)==brokenSide);
                    if(sideMatches)
                        DecoupleTurret(t,tu,CannonDetachCause.MountLost,hasBlast?blastPos:ringPosW,ratio:1.0,$"hull support plate vuid={plateVuid} broken ({SideName(brokenSide)})");
                    continue;
                }

                double distToHole=(ringPosW-holeHitW).magnitude;
                if(distToHole>holeRadiusM+tu.RingRadiusM+0.55)continue;

                if(plateTg?.Mesh!=null&&plateTg.Filter!=null)
                {
                    var sm=plateTg.Mesh;
                    var ptf=plateTg.Filter.transform;
                    float sc=Math.Max(plateTg.Scale,1e-4f);
                    double probeR=Math.Clamp(tu.RingRadiusM+0.12,0.35,1.45);
                    double maxInitL=0.85/sc,maxSurvL=1.40/sc;
                    for(int k=0;k<8;k++)
                    {
                        double ang=k*(Math.PI*0.25);
                        Vector3 pw=ringPosW+rightW*(float)(Math.Cos(ang)*probeR)+fwdW*(float)(Math.Sin(ang)*probeR);
                        var pL3=ptf.InverseTransformPoint(pw);
                        var pL=new V3(pL3.x,pL3.y,pL3.z);
                        intactD[k]=plateTg.Accel.ClosestTri(sm.FlatBasis,sm.FlatTris,sm.TopologyVersion,pL,maxInitL,null,out var q0,out _)
                            ?VM.Len(VM.Sub(q0,pL))*sc:double.PositiveInfinity;
                        survD[k]=plateTg.Accel.ClosestTri(sm.FlatBasis,sm.FlatTris,sm.TopologyVersion,pL,maxSurvL,survivingOk,out var q1,out _)
                            ?VM.Len(VM.Sub(q1,pL))*sc:double.PositiveInfinity;
                    }
                    if(ModuleDestructionMath.IsTurretSupportLost(intactD,survD,out int sInit,out int sNow))
                        DecoupleTurret(t,tu,CannonDetachCause.MountLost,hasBlast?blastPos:holeHitW,Math.Clamp(holeRadiusM/Math.Max(0.35,tu.RingRadiusM),0.8,2.5),$"turret ring support lost on vuid={plateVuid} ({sNow}/{sInit})");
                }
                else if(holeRadiusM>=tu.RingRadiusM*0.85&&distToHole<=holeRadiusM+tu.RingRadiusM*0.50)
                {
                    DecoupleTurret(t,tu,CannonDetachCause.MountLost,hasBlast?blastPos:holeHitW,1.2,$"turret ring engulfed on vuid={plateVuid}");
                }
            }
        }

        // 2. Check modules & exterior parts anchored to the damaged plate.
        if(!p.ModuleDestructionEnabled.Value)return;
        Vector3 vehUp;
        try{vehUp=t.V.transform.up;}catch{vehUp=Vector3.up;}

        var plateOwn=BuildPlateOwnSet(t);
        int burstFx=0;
        for(int i=0;i<t.Modules.Count;i++)
        {
            var mod=t.Modules[i];
            if(mod.Destroyed||mod.SupportPlateVuid!=plateVuid)continue;
            if(!TryModuleWorldCenter(mod,t.V,plateOwn,out var centerW,out _))continue;

            if(plateBroken)
            {
                bool sideMatches=brokenSide==PlateSide.Whole||(damagedPlate!=null&&SideOfPoint(damagedPlate,plan,centerW)==brokenSide);
                if(sideMatches)
                    DestroyTankModule(t,mod,ModuleDetachCause.MountLost,blastPos,hasBlast,ratio:1.0,$"mount plate vuid={plateVuid} broken",ref burstFx);
                continue;
            }

            double distToHole=(centerW-holeHitW).magnitude;
            if(distToHole>holeRadiusM+mod.HalfSizeM+0.35)continue;

            if(plateTg?.Mesh!=null&&plateTg.Filter!=null)
            {
                var sm=plateTg.Mesh;
                var ptf=plateTg.Filter.transform;
                float sc=Math.Max(plateTg.Scale,1e-4f);
                double maxInitL=0.70/sc,maxSurvL=1.20/sc;

                int nProbes=mod.HalfSizeM>=0.25?3:1;
                double bestInit=double.PositiveInfinity,matchSurv=double.PositiveInfinity;
                for(int k=0;k<nProbes;k++)
                {
                    Vector3 pw=k==0?centerW:(k==1?centerW-vehUp*(float)(mod.HalfSizeM*0.5):centerW+vehUp*(float)(mod.HalfSizeM*0.5));
                    var pL3=ptf.InverseTransformPoint(pw);
                    var pL=new V3(pL3.x,pL3.y,pL3.z);
                    double d0=plateTg.Accel.ClosestTri(sm.FlatBasis,sm.FlatTris,sm.TopologyVersion,pL,maxInitL,null,out var q0,out _)
                        ?VM.Len(VM.Sub(q0,pL))*sc:double.PositiveInfinity;
                    double d1=plateTg.Accel.ClosestTri(sm.FlatBasis,sm.FlatTris,sm.TopologyVersion,pL,maxSurvL,survivingOk,out var q1,out _)
                        ?VM.Len(VM.Sub(q1,pL))*sc:double.PositiveInfinity;
                    if(d0<bestInit){bestInit=d0;matchSurv=d1;}
                }
                if(ModuleDestructionMath.IsModuleSupportLost(bestInit,matchSurv))
                    DestroyTankModule(t,mod,ModuleDetachCause.MountLost,blastPos,hasBlast,Math.Clamp(holeRadiusM/0.35,0.8,2.2),$"mount support lost on vuid={plateVuid}",ref burstFx);
            }
            else if(holeRadiusM>=0.28&&distToHole<=holeRadiusM*0.95+mod.HalfSizeM)
            {
                DestroyTankModule(t,mod,ModuleDetachCause.MountLost,blastPos,hasBlast,Math.Clamp(holeRadiusM/0.35,0.8,2.2),$"mount engulfed on vuid={plateVuid}",ref burstFx);
            }
        }
    }

    private void HandleModulesAndTurretsBlast(BlastEvent e,double effBase,double reach,double cal,double destrScale,Dictionary<long,BlastWaveState>? blastWaves)
    {
        var p=Plugin.Instance;
        if(!p.BreakEnabled.Value||effBase<=0)return;
        string kind=(e.Kind??"").Trim().ToLowerInvariant();
        if(kind=="era")return;
        bool isHeat=kind=="heat";
        bool isAphe=kind=="aphe";

        double vehicleCutoffSq=(reach+45.0)*(reach+45.0);
        double basePt=p.PowertrainStrength.Value;
        double baseTurretStr=p.TurretDetachStrength.Value;

        foreach(var t in tracked.Values)
        {
            if(t.Turrets.Count==0&&t.Modules.Count==0)continue;
            if(isAphe&&!HasRecentPlatePen(t.Root,e.Frame))continue;
            try{if((t.V.transform.position-e.Pos).sqrMagnitude>vehicleCutoffSq)continue;}catch{}

            BlastWaveState? wave=null;
            blastWaves?.TryGetValue(t.Root,out wave);
            bool hasPortal=wave!=null&&wave.AnyBreached&&wave.ResidualBreachMm>2.0;

            bool BlastCanReachPoint(Vector3 ptW,double portalScale)
            {
                float d=(ptW-e.Pos).magnitude;
                if(isAphe&&d<=1.85f)return true;
                if(d<=0.16f||!IsBlastOccluded(t,-1,e.Pos,ptW))return true;
                if(!hasPortal)return false;
                Vector3 portalW=wave!.BreachPosW+wave.BreachInwardW*0.08f;
                if(!BreachDamageMath.IsBehindHole(new V3(wave.BreachPosW.x,wave.BreachPosW.y,wave.BreachPosW.z),new V3(wave.BreachInwardW.x,wave.BreachInwardW.y,wave.BreachInwardW.z),new V3(ptW.x,ptW.y,ptW.z),Math.Max(0.55,wave.MaxBreachHoleR*portalScale)))
                    return false;
                float pDist=(ptW-portalW).magnitude;
                return pDist<=0.20f||!IsBlastOccluded(t,-1,portalW,ptW);
            }

            // 1. Turret ring blast pop-off (non-HEAT).
            if(p.TurretDetachEnabled.Value&&!isHeat&&t.Turrets.Count>0)
            {
                for(int i=0;i<t.Turrets.Count;i++)
                {
                    var tu=t.Turrets[i];
                    if(tu.Decoupled||tu.Decoupler==null||tu.Decoupler.WasCollected||tu.Decoupler.Decoupled)continue;
                    Vector3 ringPosW;
                    try{ringPosW=(tu.Ring!=null&&!tu.Ring.WasCollected?tu.Ring.transform:tu.Decoupler.transform).position;}
                    catch{continue;}
                    double centerDist=(ringPosW-e.Pos).magnitude;
                    double effDist=Math.Max(0.0,centerDist-Math.Clamp(tu.RingRadiusM,0.30,1.40)*0.45);
                    if(effDist>reach)continue;
                    if(!BlastCanReachPoint(ringPosW,1.7))continue;

                    double dmg=ModuleDestructionMath.TurretBlastDamage(effBase,cal,effDist,p.BlastRadiusPer100mm.Value,p.MinCalibreMm.Value,destrScale);
                    if(dmg<=0)continue;
                    tu.Damage+=dmg;
                    double str=ModuleDestructionMath.TurretDetachStrength(baseTurretStr,tu.RingRadiusM);
                    if(tu.Damage>=str)
                        DecoupleTurret(t,tu,CannonDetachCause.DirectBlast,e.Pos,tu.Damage/str,$"HE cal={cal:0}mm d={effDist:0.00}m dmg={tu.Damage:0.0}/{str:0.0}");
                }
            }

            // 2. Tank modules & fittings blast damage (respects armour occlusion + breach portals).
            if(p.ModuleDestructionEnabled.Value&&t.Modules.Count>0)
            {
                var plateOwn=BuildPlateOwnSet(t);
                var toDestroy=new List<(TankModule Mod,double Dist,double Ratio)>();
                for(int i=0;i<t.Modules.Count;i++)
                {
                    var mod=t.Modules[i];
                    if(mod.Destroyed||State.IsHidden(t.Root,mod.Vuid))continue;
                    if(isHeat&&mod.Category is not (ModuleCategory.Exterior or ModuleCategory.Fuel))continue;
                    if(!TryModuleWorldCenter(mod,t.V,plateOwn,out var centerW,out _))continue;

                    double centerDist=(centerW-e.Pos).magnitude;
                    double effDist=ModuleDestructionMath.EffectiveBlastDistance(centerDist,mod.HalfSizeM);
                    if(effDist>reach)continue;

                    // HEAT only affects unoccluded exterior fittings / external fuel drums.
                    if(isHeat&&centerDist>0.14&&IsBlastOccluded(t,-1,e.Pos,centerW))continue;
                    if(!isHeat&&!BlastCanReachPoint(centerW,1.6))continue;

                    double dmg=ModuleDestructionMath.ModuleBlastDamage(mod.Category,effBase,cal,effDist,p.BlastRadiusPer100mm.Value,p.MinCalibreMm.Value,destrScale);
                    if(dmg<=0)continue;
                    mod.Damage+=dmg;
                    if(mod.Damage>=mod.Strength)
                        toDestroy.Add((mod,effDist,mod.Strength>0?mod.Damage/mod.Strength:1.0));
                }

                if(toDestroy.Count>0)
                {
                    toDestroy.Sort((a,b)=>a.Dist.CompareTo(b.Dist));
                    int cap=Math.Min(ModuleDestructionMath.MaxModulesPerBlast,toDestroy.Count);
                    int burstFx=0;
                    for(int i=0;i<cap;i++)
                    {
                        var x=toDestroy[i];
                        if(x.Mod.Destroyed)continue;
                        DestroyTankModule(t,x.Mod,ModuleDetachCause.DirectBlast,e.Pos,hasBlast:true,x.Ratio,$"HE cal={cal:0}mm d={x.Dist:0.00}m ({x.Mod.Damage:0.0}/{x.Mod.Strength:0.0})",ref burstFx,hasImpactEffect:isAphe||kind=="hesh");
                    }
                }
            }
        }
    }

    private void HandleModuleKinetic(Tracked t,bool haveSeg,Vector3 seg0,Vector3 seg1,List<PathHit> path)
    {
        var p=Plugin.Instance;
        if(!p.ModuleDestructionEnabled.Value||t.Modules.Count==0)return;

        var hitMods=new HashSet<TankModule>();
        var toDestroy=new List<(TankModule Mod,Vector3 HitPos,double Ratio)>();

        for(int i=0;i<path.Count;i++)
        {
            var ph=path[i];
            if(!t.ModuleByVuid.TryGetValue(ph.Vuid,out var mod)||mod.Destroyed||State.IsHidden(t.Root,mod.Vuid))continue;
            if(mod.Category is not (ModuleCategory.Exterior or ModuleCategory.Fuel))continue;
            if(!hitMods.Add(mod))continue;
            double dmg=LoosePartMath.KineticDamage(DamageFormula.KineticMJ(ph.Mass,ph.Speed),ph.CalibreMm);
            if(dmg<=0)continue;
            mod.Damage+=dmg;
            if(mod.Damage>=mod.Strength)
                toDestroy.Add((mod,IsFinite(ph.End)?ph.End:seg1,mod.Strength>0?mod.Damage/mod.Strength:1.0));
        }

        if(haveSeg&&path.Count>0)
        {
            var p0=path[0];
            if(p0.CalibreMm>=20)
            {
                double dmg=LoosePartMath.KineticDamage(DamageFormula.KineticMJ(p0.Mass,p0.Speed),p0.CalibreMm);
                if(dmg>0)
                {
                    float projR=Math.Max(0.025f,p0.CalibreMm/2000f);
                    var s0=new V3(seg0.x,seg0.y,seg0.z);
                    var s1=new V3(seg1.x,seg1.y,seg1.z);
                    var plateOwn=BuildPlateOwnSet(t);
                    for(int i=0;i<t.Modules.Count;i++)
                    {
                        var mod=t.Modules[i];
                        if(mod.Destroyed||hitMods.Contains(mod)||State.IsHidden(t.Root,mod.Vuid))continue;
                        if(mod.Category is not (ModuleCategory.Exterior or ModuleCategory.Fuel))continue;
                        if(!TryModuleWorldCenter(mod,t.V,plateOwn,out var cW,out var wb))continue;
                        double rSum=mod.HalfSizeM+projR+0.10;
                        if(LoosePartMath.SegmentDistSq(new V3(cW.x,cW.y,cW.z),s0,s1)>rSum*rSum)continue;
                        var bmin=new V3(wb.min.x-projR,wb.min.y-projR,wb.min.z-projR);
                        var bmax=new V3(wb.max.x+projR,wb.max.y+projR,wb.max.z+projR);
                        if(!SegmentBox.Intersects(s0,s1,bmin,bmax))continue;
                        hitMods.Add(mod);
                        mod.Damage+=dmg;
                        if(mod.Damage>=mod.Strength)
                            toDestroy.Add((mod,cW,mod.Strength>0?mod.Damage/mod.Strength:1.0));
                    }
                }
            }
        }

        if(toDestroy.Count>0)
        {
            int burstFx=0;
            for(int i=0;i<toDestroy.Count;i++)
            {
                var x=toDestroy[i];
                if(!x.Mod.Destroyed)
                    DestroyTankModule(t,x.Mod,ModuleDetachCause.Kinetic,x.HitPos,hasBlast:false,x.Ratio,$"kinetic hit ({x.Mod.Damage:0.0}/{x.Mod.Strength:0.0})",ref burstFx);
            }
        }
    }

    private void DestroyTankModule(Tracked t,TankModule mod,ModuleDetachCause cause,Vector3 blastPos,bool hasBlast,double ratio,string note,ref int burstFx,bool hasImpactEffect=false)
    {
        if(mod.Destroyed||mod.Comp==null||mod.Comp.WasCollected)return;
        mod.Destroyed=true;
        var p=Plugin.Instance;
        long root=t.Root;

        for(int vi=0;vi<mod.AllVuids.Count;vi++)
            State.SetHidden(root,mod.AllVuids[vi],true);

        // Turn off VehicleLight light emitters immediately.
        try
        {
            var vl=mod.Comp.TryCast<VehicleLight>();
            if(vl!=null)vl.SetOn(false);
        }catch{}

        var plateOwn=BuildPlateOwnSet(t);
        Vector3 centreW=blastPos;
        TryModuleWorldCenter(mod,t.V,plateOwn,out centreW,out _);

        // Capture visible meshes before native fail/health callbacks swap or disable LOD/state renderers.
        var rends=CollectModuleRenderers(mod.Comp,t.V,plateOwn);
        var ownMeshes=new List<(Renderer R,Mesh M,Bounds WorldB)>();
        var meshSeen=new HashSet<IntPtr>();
        (Renderer R,Mesh M,Bounds WorldB)? fallbackMesh=null;
        int fallbackVerts=-1;

        void SampleMesh(Renderer r)
        {
            if(r==null||r.WasCollected)return;
            try
            {
                bool isSkinned=r.TryCast<SkinnedMeshRenderer>()!=null;
                bool isShadow=r.shadowCastingMode==ShadowCastingMode.ShadowsOnly||(r.gameObject.name??"").Contains("Shadow",StringComparison.OrdinalIgnoreCase);
                if(isSkinned||isShadow)return;
                var mf=r.GetComponent<MeshFilter>();
                var m=mf==null?null:mf.sharedMesh;
                if(m==null||m.vertexCount<=0)return;
                var wb=r.bounds;
                if(ScreenVisible(r))
                {
                    if(meshSeen.Add(r.Pointer))ownMeshes.Add((r,m,wb));
                }
                else if(m.vertexCount>fallbackVerts)
                {
                    fallbackVerts=m.vertexCount;
                    fallbackMesh=(r,m,wb);
                }
            }catch{}
        }

        for(int i=0;i<rends.Count;i++)SampleMesh(rends[i]);

        // Run health pool kills and TransmissionFail BEFORE locking renderers disabled so
        // native SetModelState/OnHealthChanged callbacks cannot re-enable renderers afterward.
        int poolsKilled=KillModuleHealthPools(t,mod);
        try
        {
            if(mod.TypeName=="TransmissionBlock")
                mod.Comp.TryCast<TransmissionBlock>()?.TransmissionFail();
        }catch{}

        // Re-collect in case KillModuleHealthPools or TransmissionFail activated replacement state renderers.
        var rendsAfter=CollectModuleRenderers(mod.Comp,t.V,plateOwn);
        var rendSeen=new HashSet<IntPtr>();
        var allRends=new List<Renderer>(rends.Count+rendsAfter.Count);
        for(int i=0;i<rends.Count;i++){var r=rends[i];if(r!=null&&!r.WasCollected&&rendSeen.Add(r.Pointer))allRends.Add(r);}
        for(int i=0;i<rendsAfter.Count;i++){var r=rendsAfter[i];if(r!=null&&!r.WasCollected&&rendSeen.Add(r.Pointer)){SampleMesh(r);allRends.Add(r);}}

        int recVuid=mod.Vuid!=0?mod.Vuid:-(++moduleHideSeq);
        var hKey=(root,recVuid);
        if(!hideRecords.TryGetValue(hKey,out var rec)){rec=new HideRecord();hideRecords[hKey]=rec;}

        int hiddenRends=0;
        for(int i=0;i<allRends.Count;i++)
        {
            var r=allRends[i];
            if(r==null||r.WasCollected)continue;
            try
            {
                if(!rec.Enabled.Any(x=>x.R!=null&&x.R.Pointer==r.Pointer))
                    rec.Enabled.Add((r,r.enabled));
                r.enabled=false;
                HideRendererGroup(rec,r,t.V,plateOwn);
                hiddenRends++;
            }catch{}
        }

        if(ownMeshes.Count==0)
        {
            double maxDiam=Math.Max(0.30,mod.HalfSizeM*2.8+0.12);
            double maxOff=Math.Max(0.12,mod.HalfSizeM*0.85);
            try
            {
                foreach(var mr in t.V.gameObject.GetComponentsInChildren<MeshRenderer>(false))
                {
                    if(mr==null||mr.WasCollected||plateOwn.Contains(mr.Pointer)||mr.gameObject.name.Contains("PlateStructure"))continue;
                    if(mr.gameObject.name.StartsWith("PD_"))continue;
                    if(mr.GetComponentInParent<Cannon>()!=null||mr.GetComponentInParent<Mantlet>()!=null)continue;
                    if(mr.GetComponentInParent<TrackAssembly>()!=null||mr.GetComponentInParent<WheelArray>()!=null)continue;
                    var b=mr.bounds;
                    if(b.size.magnitude>maxDiam||(b.center-centreW).magnitude>maxOff)continue;
                    var mf=mr.GetComponent<MeshFilter>();
                    var m=mf==null?null:mf.sharedMesh;
                    if(m!=null&&m.name.StartsWith("PD_"))continue;
                    if(m!=null&&m.vertexCount>0&&meshSeen.Add(mr.Pointer))ownMeshes.Add((mr,m,b));
                    if(!rec.Enabled.Any(x=>x.R!=null&&x.R.Pointer==mr.Pointer))rec.Enabled.Add((mr,mr.enabled));
                    mr.enabled=false;
                    HideRendererGroup(rec,mr,t.V,plateOwn);
                    hiddenRends++;
                }
            }catch{}
        }

        if(ownMeshes.Count==0&&fallbackMesh is {} fb&&meshSeen.Add(fb.R.Pointer))
            ownMeshes.Add(fb);

        // Strict invariant: every renderer cloned into debris is disabled and locked in hideRecords.
        for(int i=0;i<ownMeshes.Count;i++)
        {
            var r=ownMeshes[i].R;
            if(r==null||r.WasCollected)continue;
            try
            {
                if(!rec.Enabled.Any(x=>x.R!=null&&x.R.Pointer==r.Pointer))
                {
                    rec.Enabled.Add((r,r.enabled));
                    hiddenRends++;
                }
                r.enabled=false;
                HideRendererGroup(rec,r,t.V,plateOwn);
            }catch{}
        }

        int removedTris=0;
        var batchJob=new BreakJob{T=t,Comp=mod.Comp,Vuid=recVuid,Side=PlateSide.Whole};
        if(TryModuleLocalBox(mod,t.V,out var boxTf,out var localB,out var boxHow)
            &&(ownMeshes.Count==0||(mod.Category==ModuleCategory.Powertrain&&hiddenRends<4&&boxHow!="module half-size fallback")))
        {
            var emptyOther=new HashSet<IntPtr>();
            try
            {
                removedTris=HideMergedBox(boxTf,localB,recVuid,batchJob,root,plateOwn,emptyOther,boxHow,out _);
                FlushMerged(batchJob);
            }catch{}
        }

        try
        {
            var mgo=mod.Comp.gameObject;
            if(mgo!=null&&mgo!=t.V.gameObject)
            {
                foreach(var tr in mgo.GetComponentsInChildren<Transform>(true))
                {
                    if(tr==null||tr.gameObject==mgo||!tr.name.Contains("ProjectileImpactMark")||!tr.gameObject.activeSelf)continue;
                    RetireImpactMark(tr);
                }
            }
        }catch{}

        void LaunchModuleDebris(DebrisItem item,GameObject holder,Mesh boundsMesh,int partCount,Vector3 debrisCentre)
        {
            centreW=debrisCentre;
            var cV3=new V3(debrisCentre.x,debrisCentre.y,debrisCentre.z);
            var bV3=new V3(blastPos.x,blastPos.y,blastPos.z);
            int seed=unchecked(recVuid*7919+Time.frameCount*31+(debrisSeq++));
            var kin=ModuleDestructionMath.ComputeModuleDebrisKinematics(mod.Category,cause,cV3,bV3,hasBlast,ratio,seed);
            var sp=Ballistics.Spin(seed,kin.SpinDegPerS);

            var pivot=new GameObject("PD_debris");
            pivot.transform.position=debrisCentre;
            pivot.transform.rotation=Quaternion.identity;
            holder.transform.SetParent(pivot.transform,true);
            item.Pivot=pivot;
            item.Body=new DebrisBody(cV3,kin.Vel){IgnoreFirstS=kin.IgnoreFirstS};
            flyingDebris++;
            item.Axis=new Vector3(sp.Axis.X,sp.Axis.Y,sp.Axis.Z);
            item.SpinDeg=kin.SpinDegPerS;
            foreach(var old in debris.Add(item,Time.time))DestroyDebris(old,"cap");
            DebrisLine($"[DEBRIS] module vuid={recVuid} ({mod.Category}) parts={partCount} v0={VM.Len(kin.Vel):0.0}m/s spin={kin.SpinDegPerS:0}deg/s live={debris.Count}");
        }

        bool spawnedDebris=false;
        if(p.DebrisEnabled.Value&&ownMeshes.Count>0)
        {
            ownMeshes.Sort((a,b)=>b.M.vertexCount.CompareTo(a.M.vertexCount));
            var primary=ownMeshes[0];
            var item=new DebrisItem{Vuid=recVuid,Side=$"mod-{mod.Category.ToString().ToLowerInvariant()}"};
            var holder=new GameObject("PD_mod_debris_"+recVuid);
            holder.layer=primary.R.gameObject.layer;
            var ht=holder.transform;
            var pt=primary.R.transform;
            ht.position=pt.position;
            ht.rotation=pt.rotation;
            ht.localScale=pt.lossyScale;
            holder.AddComponent<MeshFilter>().sharedMesh=primary.M;
            holder.AddComponent<MeshRenderer>().sharedMaterials=primary.R.sharedMaterials;

            Bounds combinedB=primary.WorldB;
            bool haveCombined=combinedB.size.sqrMagnitude>1e-6f;
            int subParts=0;
            for(int i=1;i<ownMeshes.Count&&subParts<16;i++)
            {
                var sub=ownMeshes[i];
                var g=new GameObject("PD_mod_sub");
                g.layer=sub.R.gameObject.layer;
                var gt=g.transform;
                var st=sub.R.transform;
                gt.position=st.position;
                gt.rotation=st.rotation;
                gt.localScale=st.lossyScale;
                g.AddComponent<MeshFilter>().sharedMesh=sub.M;
                g.AddComponent<MeshRenderer>().sharedMaterials=sub.R.sharedMaterials;
                gt.SetParent(ht,true);
                if(sub.WorldB.size.sqrMagnitude>1e-6f)
                {
                    if(!haveCombined){combinedB=sub.WorldB;haveCombined=true;}
                    else combinedB.Encapsulate(sub.WorldB);
                }
                subParts++;
            }
            for(int i=0;i<batchJob.Extra.Count;i++)
            {
                var x=batchJob.Extra[i];
                if(subParts>=24)
                {
                    if(x.Owned)try{Object.Destroy(x.Mesh);}catch{}
                    continue;
                }
                var g=new GameObject("PD_mod_sub_merged");
                g.layer=x.Layer;
                var gt=g.transform;
                gt.position=x.Pos;
                gt.rotation=x.Rot;
                gt.localScale=x.Scale;
                g.AddComponent<MeshFilter>().sharedMesh=x.Mesh;
                var smr=g.AddComponent<MeshRenderer>();
                if(x.Mats!=null)smr.sharedMaterials=x.Mats;
                gt.SetParent(ht,true);
                if(x.Owned)item.Meshes.Add(x.Mesh);
                subParts++;
            }

            Vector3 debrisCentre=haveCombined?combinedB.center:ht.TransformPoint(primary.M.bounds.center);
            LaunchModuleDebris(item,holder,primary.M,subParts+1,debrisCentre);
            spawnedDebris=true;
        }
        else if(p.DebrisEnabled.Value&&batchJob.Extra.Count>0)
        {
            var pk=batchJob.Extra[0];
            var item=new DebrisItem{Vuid=recVuid,Side=$"mod-{mod.Category.ToString().ToLowerInvariant()}"};
            if(pk.Owned)item.Meshes.Add(pk.Mesh);
            var holder=new GameObject("PD_mod_debris_"+recVuid);
            holder.layer=pk.Layer;
            var ht=holder.transform;
            ht.position=pk.Pos;
            ht.rotation=pk.Rot;
            ht.localScale=pk.Scale;
            holder.AddComponent<MeshFilter>().sharedMesh=pk.Mesh;
            var mr=holder.AddComponent<MeshRenderer>();
            if(pk.Mats!=null)mr.sharedMaterials=pk.Mats;

            int subParts=0;
            for(int i=1;i<batchJob.Extra.Count;i++)
            {
                var x=batchJob.Extra[i];
                if(subParts>=12)
                {
                    if(x.Owned)try{Object.Destroy(x.Mesh);}catch{}
                    continue;
                }
                var g=new GameObject("PD_mod_sub");
                g.layer=x.Layer;
                var gt=g.transform;
                gt.position=x.Pos;
                gt.rotation=x.Rot;
                gt.localScale=x.Scale;
                g.AddComponent<MeshFilter>().sharedMesh=x.Mesh;
                var smr=g.AddComponent<MeshRenderer>();
                if(x.Mats!=null)smr.sharedMaterials=x.Mats;
                gt.SetParent(ht,true);
                if(x.Owned)item.Meshes.Add(x.Mesh);
                subParts++;
            }
            Vector3 debrisCentre=ht.TransformPoint(pk.Mesh.bounds.center);
            LaunchModuleDebris(item,holder,pk.Mesh,subParts+1,debrisCentre);
            spawnedDebris=true;
        }

        if(!spawnedDebris&&batchJob.Extra.Count>0)
        {
            for(int i=0;i<batchJob.Extra.Count;i++)
                if(batchJob.Extra[i].Owned)try{Object.Destroy(batchJob.Extra[i].Mesh);}catch{}
        }
        batchJob.Extra.Clear();

        bool colRemoved=false;
        if(mod.HasCollider)
        {
            for(int vi=0;vi<mod.AllVuids.Count;vi++)
                colRemoved|=RemovePartArmourInPlace(t,root,mod.AllVuids[vi]);
        }

        // Ammo cook-off runs AFTER intact meshes were captured for debris.
        bool cookoff=false;
        try
        {
            if(mod.TypeName=="AmmoRack")
            {
                var ar=mod.Comp.TryCast<AmmoRack>();
                if(ar?.behaviour!=null&&ar.behaviour.AmountStored>0)
                {
                    ar.behaviour.Detonate();
                    cookoff=true;
                }
            }
        }catch{}

        // APHE and HESH already played a blast. Keep damage, debris and real
        // ammunition ignition above, without a second synthetic dirt burst.
        if(!hasImpactEffect&&p.EnableEffects.Value&&burstFx<2&&(mod.Category is ModuleCategory.Ammo or ModuleCategory.Fuel or ModuleCategory.Powertrain))
        {
            burstFx++;
            Vector3 dir=hasBlast?(centreW-blastPos):Vector3.up;
            dir=dir.sqrMagnitude>1e-6f?dir.normalized:Vector3.up;
            PlayExplosion(new Hit{T=t,Comp=mod.Comp,Vuid=mod.Vuid,Pos=centreW,Normal=Vector3.up,Dir=dir,CalibreMm=105});
        }

        if(p.LogDamage.Value||p.DetailedLogging.Value)
            Plugin.Info($"[MODULE] {t.Name}: {mod.Category} {mod.TypeName} ('{mod.Label}' vuid={mod.Vuid}) destroyed ({cause}, {note}): rends={hiddenRends} mergedTris={removedTris} debris={spawnedDebris} colRemoved={colRemoved} poolsKilled={poolsKilled}{(cookoff?" COOKOFF":"")}");
    }

    private static int KillModuleHealthPools(Tracked t,TankModule mod)
    {
        int killed=0;
        var vuidSet=new HashSet<int>(mod.AllVuids);
        IntPtr compPtr=mod.Comp!=null&&!mod.Comp.WasCollected?mod.Comp.Pointer:IntPtr.Zero;
        try
        {
            var applier=t.Model?.TryCast<CompoundStructure>()?.DamageApplier;
            var health=applier?.TryCast<VehicleHealthRegister>();
            var entries=health?.entries;
            if(entries==null)return 0;
            for(int i=0;i<entries.Count;i++)
            {
                var entry=entries[i];
                if(entry==null)continue;
                var owner=entry.Owner;
                if(owner==null||owner.WasCollected)continue;
                int ov=0;
                try{ov=owner.VUID.Value;}catch{}
                if((compPtr==IntPtr.Zero||owner.Pointer!=compPtr)&&(ov==0||!vuidSet.Contains(ov)))continue;
                if(ClassName(owner)=="TurretBasket")continue;
                var pool=entry.HealthPool?.TryCast<HealthPool>();
                if(pool==null||!pool.Alive)continue;
                var durable=pool.TryCast<IDurable>();
                if(durable!=null)HealthUtils.Kill(durable);
                else pool.HealthDelta(-(pool.Current+100f));
                try{pool.NotifyHealthChanges();}catch{}
                killed++;
            }
            if(killed>0)try{health?.register?.NotifyHealthChanges();}catch{}
        }catch{}
        return killed;
    }

    private static void DecoupleTurret(Tracked t,TurretUnit tu,CannonDetachCause cause,Vector3 blastPos,double ratio,string note)
    {
        if(tu.Decoupled||tu.Decoupler==null||tu.Decoupler.WasCollected)return;
        try{if(tu.Decoupler.Decoupled){tu.Decoupled=true;return;}}catch{}
        tu.Decoupled=true;

        // Disable traverse motor so blown turret cannot keep rotating.
        if(tu.Motor!=null&&!tu.Motor.WasCollected)
        {
            try
            {
                var applier=t.Model?.TryCast<CompoundStructure>()?.DamageApplier;
                var health=applier?.TryCast<VehicleHealthRegister>();
                var entries=health?.entries;
                if(entries!=null)
                {
                    IntPtr mp=tu.Motor.Pointer;
                    for(int i=0;i<entries.Count;i++)
                    {
                        var entry=entries[i];
                        var owner=entry?.Owner;
                        if(owner==null||owner.WasCollected)continue;
                        if(owner.Pointer!=mp&&(tu.MotorVuid==0||owner.VUID.Value!=tu.MotorVuid))continue;
                        var pool=entry?.HealthPool?.TryCast<HealthPool>();
                        if(pool!=null&&pool.Alive)
                        {
                            var dur=pool.TryCast<IDurable>();
                            if(dur!=null)HealthUtils.Kill(dur);
                            else pool.HealthDelta(-(pool.Current+100f));
                            try{pool.NotifyHealthChanges();}catch{}
                        }
                    }
                    try{health?.register?.NotifyHealthChanges();}catch{}
                }
            }catch{}
        }

        double nativeAccel=12.0;
        try{nativeAccel=TurretRing.TurretBlowAcceleration;}catch{}
        double accel=ModuleDestructionMath.TurretDecoupleAccel(cause,nativeAccel,ratio);

        Vector3 turretPosW=blastPos+Vector3.up;
        try{turretPosW=(tu.Ring!=null&&!tu.Ring.WasCollected?tu.Ring.transform:tu.Decoupler.transform).position;}catch{}
        var horiz=turretPosW-blastPos;
        horiz.y=0f;
        horiz=horiz.sqrMagnitude>1e-5f?horiz.normalized:Vector3.forward;
        float upShare=cause==CannonDetachCause.DirectBlast?0.65f:0.25f;
        var dir=(horiz*(1f-upShare*0.5f)+Vector3.up*upShare).normalized;

        try
        {
            tu.Decoupler.RequestDecouple(dir*(float)accel,DecoupleForceType.Acceleration);
            Plugin.Info($"[TURRET] {t.Name}: decoupled turret vuid={tu.DecouplerVuid} (cause={cause}, accel={accel:0.0} m/s^2, {note})");
        }
        catch(Exception ex)
        {
            Plugin.Warn("[TURRET] RequestDecouple failed: "+ex.Message);
        }
    }

    private void RecoupleTurretsOnReset()
    {
        foreach(var t in tracked.Values)
        {
            for(int i=0;i<t.Turrets.Count;i++)
            {
                var tu=t.Turrets[i];
                if(!tu.Decoupled||tu.Decoupler==null||tu.Decoupler.WasCollected)continue;
                try{if(tu.Decoupler.Decoupled)tu.Decoupler.Recouple();}catch{}
            }
        }
    }
}
