using Sprocket;
using Sprocket.DamageModelling;
using Sprocket.Vehicles;
using Sprocket.Vehicles.AttachedBehaviours;
using Sprocket.Vehicles.Cannons;
using Sprocket.Vehicles.PartDecoupling;
using Sprocket.Vehicles.PlateStructures;
using Sprocket.Vehicles.Tracks;
using Sprocket.Vehicles.Turrets;
using Sprocket.Vehicles.Weapons;
using UnityEngine;
using UnityEngine.Rendering;
using Object=UnityEngine.Object;
namespace PlateDestructionP0;

// 1.0.10: Whole-cannon assembly (barrel segments + breech + mantlet + laying drive) detachment
// and collapse when supporting turret/hull armour is blown away or blasted directly by heavy HE.
public sealed partial class Runtime
{
    private sealed class CannonAssembly
    {
        internal Cannon Cannon=null!;
        internal int CannonVuid;
        internal double CalibreMm=75.0;
        internal CannonBreech? Breech;
        internal int BreechVuid;
        internal Mantlet? Mantlet;
        internal int MantletVuid;
        internal LayingDrive? LayingDrive;
        internal int LayingDriveVuid;
        internal readonly List<BarrelEntry> Segments=new();
        internal readonly List<int> SegmentVuids=new();
        internal readonly HashSet<IntPtr> ShieldPlatePtrs=new();
        internal readonly List<int> ShieldPlateVuids=new();
        internal int SupportPlateVuid;
        internal PlateEntry? SupportPlate;
        internal double MountRadiusM=0.22;
        internal double Damage;
        internal bool Detached;
    }

    private int cannonHideSeq;

    private static int SafeVuid(VehicleComponent? comp)
    {
        if(comp==null||comp.WasCollected)return 0;
        try{return comp.VUID.Value;}catch{return 0;}
    }

    private void DiscoverCannons(Tracked t)
    {
        t.Cannons.Clear();
        t.CannonByVuid.Clear();

        var cannons=new List<Cannon>();
        var seenCannons=new HashSet<IntPtr>();
        void AddCannon(Cannon? c)
        {
            if(c==null||c.WasCollected)return;
            if(seenCannons.Add(c.Pointer))cannons.Add(c);
        }

        var breeches=new List<CannonBreech>();
        var seenBreeches=new HashSet<IntPtr>();
        void AddBreech(CannonBreech? b)
        {
            if(b==null||b.WasCollected)return;
            if(seenBreeches.Add(b.Pointer))breeches.Add(b);
        }

        var mantlets=new List<Mantlet>();
        var seenMantlets=new HashSet<IntPtr>();
        void AddMantlet(Mantlet? m)
        {
            if(m==null||m.WasCollected)return;
            if(seenMantlets.Add(m.Pointer))mantlets.Add(m);
        }

        foreach(var kv in t.Map)
        {
            var c=kv.Value;
            if(c==null||c.WasCollected)continue;
            AddCannon(c.TryCast<Cannon>());
            AddBreech(c.TryCast<CannonBreech>());
            AddMantlet(c.TryCast<Mantlet>());
        }
        try
        {
            var vgo=t.V.gameObject;
            foreach(var c in vgo.GetComponentsInChildren<Cannon>(true))AddCannon(c);
            foreach(var b in vgo.GetComponentsInChildren<CannonBreech>(true))AddBreech(b);
            foreach(var m in vgo.GetComponentsInChildren<Mantlet>(true))AddMantlet(m);
        }catch{}

        for(int i=0;i<t.Barrels.Count;i++)
            AddCannon(t.Barrels[i].Cannon);

        var mantletByShieldVt=new Dictionary<IntPtr,Mantlet>();
        for(int i=0;i<mantlets.Count;i++)
        {
            var m=mantlets[i];
            try
            {
                var svt=m.shieldTransform;
                if(svt!=null&&!svt.WasCollected)mantletByShieldVt[svt.Pointer]=m;
            }catch{}
        }

        GameObject? rootVoGo=null;
        try{rootVoGo=t.V.ObjectReader?.Root?.gameObject;}catch{}

        for(int ci=0;ci<cannons.Count;ci++)
        {
            var cannon=cannons[ci];
            if(cannon==null||cannon.WasCollected)continue;
            int cannonVuid=SafeVuid(cannon);

            double calMm=75.0;
            try
            {
                var bp=cannon.Blueprint;
                if(bp!=null&&bp.Caliber>0)calMm=bp.Caliber;
            }catch{}

            CannonBreech? breech=null;
            try{breech=cannon.breechModel?.TryCast<CannonBreech>();}catch{}
            if(breech==null||breech.WasCollected)
            {
                for(int bi=0;bi<breeches.Count;bi++)
                {
                    var cand=breeches[bi];
                    if(cand==null||cand.WasCollected)continue;
                    try
                    {
                        if(cannonVuid!=0&&cand.parentCannonVuid.Value==cannonVuid){breech=cand;break;}
                        var pc=cand.GetComponentInParent<Cannon>();
                        if(pc!=null&&pc.Pointer==cannon.Pointer){breech=cand;break;}
                    }catch{}
                }
            }

            Mantlet? mantlet=null;
            try
            {
                var cur=cannon.VehicleTransform?.Parent;
                int depth=0;
                while(cur!=null&&depth++<8)
                {
                    if(mantletByShieldVt.TryGetValue(cur.Pointer,out var sm)){mantlet=sm;break;}
                    var vo=cur.VehicleObject;
                    if(vo!=null&&vo.behaviours!=null)
                    {
                        bool hasPlate=false;
                        for(int bi=0;bi<vo.behaviours.Count;bi++)
                        {
                            var b=vo.behaviours[bi];
                            if(b==null||b.WasCollected)continue;
                            var mm=b.TryCast<Mantlet>();
                            if(mm!=null&&!mm.WasCollected){mantlet=mm;break;}
                            if(b.TryCast<PlateStructure>()!=null)hasPlate=true;
                        }
                        if(mantlet!=null)break;
                        if(hasPlate)break;
                    }
                    cur=cur.Parent;
                }
            }catch{}
            if(mantlet==null)
            {
                try{mantlet=cannon.GetComponentInParent<Mantlet>();}catch{}
            }
            if(mantlet==null&&mantlets.Count>0)
            {
                try
                {
                    Vector3 cpos=cannon.transform.position;
                    double bestD=0.45;
                    for(int mi=0;mi<mantlets.Count;mi++)
                    {
                        var cand=mantlets[mi];
                        if(cand==null||cand.WasCollected)continue;
                        double d=(cand.transform.position-cpos).magnitude;
                        if(d<=bestD){bestD=d;mantlet=cand;}
                    }
                }catch{}
            }

            LayingDrive? layingDrive=null;
            try
            {
                var ld=mantlet?.layingDrive;
                if(ld!=null&&!ld.WasCollected)layingDrive=ld;
            }catch{}

            var ca=new CannonAssembly
            {
                Cannon=cannon,
                CannonVuid=cannonVuid,
                CalibreMm=calMm,
                Breech=breech!=null&&!breech.WasCollected?breech:null,
                BreechVuid=SafeVuid(breech),
                Mantlet=mantlet!=null&&!mantlet.WasCollected?mantlet:null,
                MantletVuid=SafeVuid(mantlet),
                LayingDrive=layingDrive,
                LayingDriveVuid=SafeVuid(layingDrive)
            };

            // Collect shield plates owned strictly by this mantlet's shieldTransform so they detach with the gun.
            if(ca.Mantlet!=null)
            {
                void AddShieldPlate(PlateStructure? ps)
                {
                    if(ps==null||ps.WasCollected)return;
                    try
                    {
                        var pgo=ps.gameObject;
                        if(pgo==null||pgo==t.V.gameObject||(rootVoGo!=null&&pgo==rootVoGo))return;
                    }catch{return;}
                    if(ca.ShieldPlatePtrs.Add(ps.Pointer))
                    {
                        int sv=SafeVuid(ps);
                        if(sv!=0&&!ca.ShieldPlateVuids.Contains(sv))ca.ShieldPlateVuids.Add(sv);
                    }
                }
                void WalkShieldVt(VehicleTransform? vt,int depth)
                {
                    if(vt==null||depth>6)return;
                    try
                    {
                        var vo=vt.VehicleObject;
                        if(vo!=null&&vo.behaviours!=null)
                        {
                            for(int bi=0;bi<vo.behaviours.Count;bi++)
                            {
                                var b=vo.behaviours[bi];
                                if(b==null||b.WasCollected)continue;
                                if(b.TryCast<TurretRing>()!=null||b.TryCast<PartDecoupler>()!=null)return;
                                AddShieldPlate(b.TryCast<PlateStructure>());
                            }
                        }
                        var ch=vt.Children;int n=ChildCount(ch);
                        for(int k=0;k<n;k++)WalkShieldVt(ch![k],depth+1);
                    }catch{}
                }
                try
                {
                    var svt=ca.Mantlet.shieldTransform;
                    if(svt!=null&&!svt.WasCollected)
                    {
                        WalkShieldVt(svt,0);
                        var sgo=svt.gameObject;
                        if(sgo!=null&&sgo!=t.V.gameObject)
                            foreach(var ps in sgo.GetComponentsInChildren<PlateStructure>(true))AddShieldPlate(ps);
                    }
                }catch{}
                // Custom gun shields/mantlet blocks (e.g. Leopard 2A5 mantlet) are often mounted under the mantlet or trunnions VehicleTransform even when shieldTransform is unset.
                try{WalkShieldVt(ca.Mantlet.VehicleTransform,0);}catch{}
                try{WalkShieldVt(ca.Cannon.VehicleTransform,0);}catch{}
            }

            // Match BarrelEntry items belonging to this cannon.
            IntPtr cannonVtPtr=IntPtr.Zero;
            try{if(cannon.VehicleTransform!=null)cannonVtPtr=cannon.VehicleTransform.Pointer;}catch{}
            for(int bi=0;bi<t.Barrels.Count;bi++)
            {
                var be=t.Barrels[bi];
                bool match=(be.Cannon!=null&&!be.Cannon.WasCollected&&be.Cannon.Pointer==cannon.Pointer)
                    ||(cannonVuid!=0&&be.CannonVuid==cannonVuid);
                if(!match)
                {
                    try{match=be.Segment!=null&&!be.Segment.WasCollected&&be.Segment.transform.IsChildOf(cannon.transform);}catch{}
                }
                if(!match&&cannonVtPtr!=IntPtr.Zero&&be.Segment!=null&&!be.Segment.WasCollected)
                {
                    try
                    {
                        var cur=be.Segment.VehicleTransform;
                        int d=0;
                        while(cur!=null&&d++<10)
                        {
                            if(cur.Pointer==cannonVtPtr){match=true;break;}
                            cur=cur.Parent;
                        }
                    }catch{}
                }
                if(!match&&cannons.Count==1&&be.Cannon==null)
                    match=true;
                if(!match)continue;
                ca.Segments.Add(be);
                if(be.SegmentVuid!=0&&!ca.SegmentVuids.Contains(be.SegmentVuid))
                    ca.SegmentVuids.Add(be.SegmentVuid);
            }

            // Identify supporting hull/turret PlateStructure (never a mantlet shield plate).
            PlateEntry? supportPe=null;
            try
            {
                var startVt=ca.Mantlet?.VehicleTransform?.Parent??cannon.VehicleTransform?.Parent;
                var cur=startVt;
                int depth=0;
                while(cur!=null&&depth++<12&&supportPe==null)
                {
                    var vo=cur.VehicleObject;
                    if(vo!=null&&vo.behaviours!=null)
                    {
                        for(int bi=0;bi<vo.behaviours.Count;bi++)
                        {
                            var ps=vo.behaviours[bi]?.TryCast<PlateStructure>();
                            if(ps==null||ps.WasCollected||ca.ShieldPlatePtrs.Contains(ps.Pointer))continue;
                            int pv=SafeVuid(ps);
                            if(pv!=0&&t.PlateByVuid.TryGetValue(pv,out var pe))
                            {
                                supportPe=pe;
                                break;
                            }
                        }
                    }
                    cur=cur.Parent;
                }
            }catch{}
            if(supportPe==null)
            {
                try
                {
                    var hostGo=ca.Mantlet?.gameObject??cannon.gameObject;
                    var ps=hostGo.GetComponentInParent<PlateStructure>();
                    if(ps!=null&&!ps.WasCollected&&!ca.ShieldPlatePtrs.Contains(ps.Pointer))
                    {
                        int pv=SafeVuid(ps);
                        if(pv!=0)t.PlateByVuid.TryGetValue(pv,out supportPe);
                    }
                }catch{}
            }
            if(supportPe==null&&TryCannonMountPose(ca,out var mPosW,out _,out _,out _))
            {
                float bestD=0.75f;
                for(int pi=0;pi<t.AllPlates.Count;pi++)
                {
                    var pe=t.AllPlates[pi];
                    if(pe.Plate==null||pe.Plate.WasCollected||ca.ShieldPlatePtrs.Contains(pe.Plate.Pointer))continue;
                    float pd=BoundsDistance(pe.Rends,mPosW,out _);
                    if(pd<bestD){bestD=pd;supportPe=pe;}
                }
            }
            if(supportPe!=null)
            {
                ca.SupportPlate=supportPe;
                ca.SupportPlateVuid=supportPe.Vuid;
            }

            ca.MountRadiusM=EstimateCannonMountRadiusM(ca);

            t.Cannons.Add(ca);
            if(ca.CannonVuid!=0)t.CannonByVuid.TryAdd(ca.CannonVuid,ca);
            if(ca.BreechVuid!=0)t.CannonByVuid.TryAdd(ca.BreechVuid,ca);
            if(ca.MantletVuid!=0)t.CannonByVuid.TryAdd(ca.MantletVuid,ca);
            for(int si=0;si<ca.SegmentVuids.Count;si++)
                t.CannonByVuid.TryAdd(ca.SegmentVuids[si],ca);
        }

        if(t.Cannons.Count>0&&(Plugin.Instance.DetailedLogging.Value||Plugin.Instance.CannonDetachEnabled.Value))
            Plugin.Info($"[CANNON] {t.Name}: {t.Cannons.Count} cannon assembly(ies) tracked ({string.Join(", ",t.Cannons.Select(c=>$"cal={c.CalibreMm:0}mm vuid={c.CannonVuid} mantlet={c.MantletVuid} supportPlate={c.SupportPlateVuid} segs={c.Segments.Count}"))})");
    }

    private static double EstimateCannonMountRadiusM(CannonAssembly ca)
    {
        double sum=0;int cnt=0;
        void SampleComp(IVehicleModelComponent? mc)
        {
            if(mc==null)return;
            try
            {
                var vrg=mc.TryCast<VehicleRendererGroup>();
                if(vrg?.lods!=null)
                {
                    for(int i=0;i<vrg.lods.Length;i++)
                    {
                        var r=vrg.lods[i]?.Renderer;
                        if(r==null)continue;
                        var b=r.bounds;
                        double w=Math.Max(b.size.x,b.size.y)*0.5;
                        if(w>0.05&&w<0.80){sum+=w;cnt++;return;}
                    }
                }
                var comp=mc.TryCast<Component>();
                if(comp!=null&&!comp.WasCollected)
                {
                    foreach(var r in comp.gameObject.GetComponentsInChildren<Renderer>(true))
                    {
                        if(r==null)continue;
                        var b=r.bounds;
                        double w=Math.Max(b.size.x,b.size.y)*0.5;
                        if(w>0.05&&w<0.80){sum+=w;cnt++;return;}
                    }
                }
            }catch{}
        }
        if(ca.Mantlet!=null)
        {
            try{SampleComp(ca.Mantlet.baseModel);}catch{}
            try{SampleComp(ca.Mantlet.trunnionModel);}catch{}
        }
        if(ca.Breech!=null)
        {
            try
            {
                var bs=ca.Breech.breechSize;
                double r=0.5*Math.Max(bs.x,bs.y);
                if(r>0.05&&r<0.80){sum+=r;cnt++;}
            }catch{}
        }
        if(cnt==0)return 0.22;
        return Math.Clamp(sum/cnt,0.14,0.42);
    }

    private bool IsBarrelDetached(Tracked t,BarrelEntry be)
    {
        if(be.SegmentVuid!=0&&t.CannonByVuid.TryGetValue(be.SegmentVuid,out var bySeg))return bySeg.Detached;
        if(be.CannonVuid!=0&&t.CannonByVuid.TryGetValue(be.CannonVuid,out var byCan))return byCan.Detached;
        if(be.Cannon!=null&&!be.Cannon.WasCollected)
        {
            for(int i=0;i<t.Cannons.Count;i++)
                if(t.Cannons[i].Cannon.Pointer==be.Cannon.Pointer)return t.Cannons[i].Detached;
        }
        return false;
    }

    private static bool TryCannonMountPose(CannonAssembly ca,out Vector3 mountPosW,out Vector3 rightW,out Vector3 upW,out Vector3 forwardW)
    {
        mountPosW=Vector3.zero;
        rightW=Vector3.right;
        upW=Vector3.up;
        forwardW=Vector3.forward;
        Transform? tf=null;
        try{if(ca.Mantlet!=null&&!ca.Mantlet.WasCollected)tf=ca.Mantlet.transform;}catch{}
        if(tf==null)try{if(ca.Cannon!=null&&!ca.Cannon.WasCollected)tf=ca.Cannon.transform;}catch{}
        if(tf==null)try{if(ca.Breech!=null&&!ca.Breech.WasCollected)tf=ca.Breech.transform;}catch{}
        if(tf==null||tf.WasCollected)return false;
        try
        {
            mountPosW=tf.position;
            rightW=tf.right.sqrMagnitude>1e-6f?tf.right.normalized:Vector3.right;
            upW=tf.up.sqrMagnitude>1e-6f?tf.up.normalized:Vector3.up;
            forwardW=tf.forward.sqrMagnitude>1e-6f?tf.forward.normalized:Vector3.forward;
            return true;
        }
        catch{return false;}
    }

    private static void FillCollarProbes(Vector3 mountPosW,Vector3 rightW,Vector3 upW,double collarR,Vector3[] dst)
    {
        dst[0]=mountPosW;
        for(int i=0;i<8;i++)
        {
            double ang=i*(Math.PI*0.25);
            Vector3 off=rightW*(float)(Math.Cos(ang)*collarR)+upW*(float)(Math.Sin(ang)*collarR);
            dst[i+1]=mountPosW+off;
        }
    }

    private bool ProbePlateSupportForCannon(Tracked t,int plateVuid,Vector3 mountPosW,Vector3 rightW,Vector3 upW,double mountRadiusM,out bool lost,out int supInit,out int supNow)
    {
        lost=false;supInit=0;supNow=0;
        if(!dents.TryGetValue((t.Root,plateVuid),out var ds))return false;
        var tg=ds.Targets.FirstOrDefault(x=>!x.IsLow&&x.Filter!=null&&x.Mesh!=null)??ds.Targets.FirstOrDefault(x=>x.Filter!=null&&x.Mesh!=null);
        if(tg==null||tg.Mesh==null||tg.Filter==null)return false;

        var sm=tg.Mesh;
        var tf=tg.Filter.transform;
        float sc=Math.Max(tg.Scale,1e-4f);
        double collarR=CannonMountMath.CollarRadiusM(mountRadiusM);

        bool brokenO=State.IsSideBroken(t.Root,plateVuid,PlateSide.Original);
        bool brokenM=State.IsSideBroken(t.Root,plateVuid,PlateSide.Mirror);
        bool sideFilter=(brokenO||brokenM)&&sm.FlatTriSide!=null;
        bool cellFilter=tg.AppliedBroken.Count>0&&sm.FlatTriCell!=null;
        Func<int,bool>? survivingOk=null;
        if(sideFilter||cellFilter)
        {
            var tcl=sm.FlatTriCell;
            var tside=sm.FlatTriSide;
            var ab=tg.AppliedBroken;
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

        Span<double> intactDists=stackalloc double[9];
        Span<double> survivingDists=stackalloc double[9];
        var probesW=new Vector3[9];
        FillCollarProbes(mountPosW,rightW,upW,collarR,probesW);
        double maxInitL=0.80/sc;
        double maxSurvL=1.20/sc;

        for(int k=0;k<9;k++)
        {
            var pL3=tf.InverseTransformPoint(probesW[k]);
            var pL=new V3(pL3.x,pL3.y,pL3.z);
            intactDists[k]=tg.Accel.ClosestTri(sm.FlatBasis,sm.FlatTris,sm.TopologyVersion,pL,maxInitL,null,out var q0,out _)
                ?VM.Len(VM.Sub(q0,pL))*sc
                :double.PositiveInfinity;
            survivingDists[k]=tg.Accel.ClosestTri(sm.FlatBasis,sm.FlatTris,sm.TopologyVersion,pL,maxSurvL,survivingOk,out var q1,out _)
                ?VM.Len(VM.Sub(q1,pL))*sc
                :double.PositiveInfinity;
        }

        lost=CannonMountMath.IsSupportLost(intactDists,survivingDists,out supInit,out supNow);
        return true;
    }

    private bool IsSupportPlateIntact(Tracked t,int supVuid,Vector3 mountPosW,Vector3 rightW,Vector3 upW,double mountRadiusM)
    {
        if(supVuid==0)return false;
        if(led.IsGone(t.Root,supVuid)||State.IsHidden(t.Root,supVuid))return false;
        if(!dents.ContainsKey((t.Root,supVuid)))return true;
        if(ProbePlateSupportForCannon(t,supVuid,mountPosW,rightW,upW,mountRadiusM,out bool supLost,out int supInit,out _))
            return !supLost&&supInit>=2;
        return true;
    }

    private void CheckCannonSupportAfterPlateDamage(Tracked t,int plateVuid,PlateSide brokenSide,bool plateBroken,Vector3 holeHitW,double holeRadiusM,Vector3 blastPos,bool hasBlast)
    {
        var p=Plugin.Instance;
        if(!p.CannonDetachEnabled.Value||!p.BreakEnabled.Value||t.Cannons.Count==0)return;

        PlateStructure? damagedPlate=null;
        if(t.PlateByVuid.TryGetValue(plateVuid,out var pe))damagedPlate=pe.Plate;
        else damagedPlate=Resolve(t,plateVuid)?.TryCast<PlateStructure>();

        SidePlan? plan=null;
        if(brokenSide!=PlateSide.Whole)Plans.TryGetValue((t.Root,plateVuid),out plan);

        for(int i=0;i<t.Cannons.Count;i++)
        {
            var ca=t.Cannons[i];
            if(ca.Detached)continue;
            if(damagedPlate!=null&&ca.ShieldPlatePtrs.Contains(damagedPlate.Pointer))continue;
            if(!TryCannonMountPose(ca,out var mountPosW,out var rightW,out var upW,out _))continue;

            bool isSupport=ca.SupportPlateVuid==plateVuid;
            double distToHole=(mountPosW-holeHitW).magnitude;
            if(!isSupport)
            {
                if(ca.SupportPlateVuid!=0&&distToHole>holeRadiusM+ca.MountRadiusM+0.35)continue;
                if(ca.SupportPlateVuid==0&&distToHole>holeRadiusM+0.50)continue;
            }

            if(plateBroken)
            {
                bool sideMatches=brokenSide==PlateSide.Whole||(damagedPlate!=null&&SideOfPoint(damagedPlate,plan,mountPosW)==brokenSide);
                if(!sideMatches)continue;
                if(!isSupport&&ca.SupportPlateVuid!=0)
                {
                    if(IsSupportPlateIntact(t,ca.SupportPlateVuid,mountPosW,rightW,upW,ca.MountRadiusM))
                        continue;
                    if(distToHole>ca.MountRadiusM+0.50)continue;
                }
                DetachCannonAssembly(t,ca,CannonDetachCause.MountLost,blastPos,hasBlast,ratio:1.0,extraNote:$"support plate vuid={plateVuid} broken ({SideName(brokenSide)})");
                continue;
            }

            if(ProbePlateSupportForCannon(t,plateVuid,mountPosW,rightW,upW,ca.MountRadiusM,out bool lost,out int supInit,out int supNow))
            {
                bool trigger=lost||(supInit<2&&isSupport&&CannonMountMath.IsFallbackHoleEngulfingMount(distToHole,holeRadiusM,ca.MountRadiusM));
                if(!trigger)continue;
                if(!isSupport&&ca.SupportPlateVuid!=0)
                {
                    if(IsSupportPlateIntact(t,ca.SupportPlateVuid,mountPosW,rightW,upW,ca.MountRadiusM))
                        continue;
                }
                DetachCannonAssembly(t,ca,CannonDetachCause.MountLost,blastPos,hasBlast,ratio:Math.Clamp(holeRadiusM/0.35,0.8,2.5),extraNote:$"collar support lost on vuid={plateVuid} ({supNow}/{supInit})");
            }
            else if(isSupport&&CannonMountMath.IsFallbackHoleEngulfingMount(distToHole,holeRadiusM,ca.MountRadiusM))
            {
                DetachCannonAssembly(t,ca,CannonDetachCause.MountLost,blastPos,hasBlast,ratio:Math.Clamp(holeRadiusM/0.35,0.8,2.5),extraNote:$"mount engulfed by vuid={plateVuid} breach (d={distToHole:0.00}m, R={holeRadiusM:0.00}m)");
            }
        }
    }

    private void HandleCannonBlast(BlastEvent e,double effBase,double reach,double cal,double destrScale,Dictionary<long,BlastWaveState>? blastWaves)
    {
        var p=Plugin.Instance;
        if(!p.CannonDetachEnabled.Value||!p.BreakEnabled.Value||effBase<=0)return;
        string kind=(e.Kind??"").Trim().ToLowerInvariant();
        if(kind is "era" or "heat")return;
        bool isAphe=kind=="aphe";

        double vehicleCutoffSq=(reach+45.0)*(reach+45.0);
        double baseStr=p.CannonMountStrength.Value;

        foreach(var t in tracked.Values)
        {
            if(t.Cannons.Count==0)continue;
            if(isAphe&&!HasRecentPlatePen(t.Root,e.Frame))continue;
            try{if((t.V.transform.position-e.Pos).sqrMagnitude>vehicleCutoffSq)continue;}catch{}

            BlastWaveState? wave=null;
            blastWaves?.TryGetValue(t.Root,out wave);

            var toDetach=new List<(CannonAssembly Ca,double Dist,double Ratio)>();
            for(int i=0;i<t.Cannons.Count;i++)
            {
                var ca=t.Cannons[i];
                if(ca.Detached)continue;
                if(!TryCannonMountPose(ca,out var mountPosW,out _,out _,out _))continue;

                double centerDist=(mountPosW-e.Pos).magnitude;
                double effDist=CannonMountMath.EffectiveBlastDistance(centerDist,ca.MountRadiusM);
                if(effDist>reach)continue;

                if(centerDist>0.18&&IsBlastOccluded(t,ca.MantletVuid!=0?ca.MantletVuid:ca.CannonVuid,e.Pos,mountPosW))
                {
                    bool portalOk=(isAphe&&centerDist<=1.35)
                        ||(wave!=null&&wave.AnyBreached&&wave.ResidualBreachMm>2.0
                           &&(centerDist<=Math.Max(0.60,wave.MaxBreachHoleR+0.35)
                              ||BreachDamageMath.IsBehindHole(new V3(wave.BreachPosW.x,wave.BreachPosW.y,wave.BreachPosW.z),new V3(wave.BreachInwardW.x,wave.BreachInwardW.y,wave.BreachInwardW.z),new V3(mountPosW.x,mountPosW.y,mountPosW.z),Math.Max(0.45,wave.MaxBreachHoleR*1.5))));
                    if(!portalOk)continue;
                }

                double dmg=CannonMountMath.CannonBlastDamage(effBase,cal,effDist,p.BlastRadiusPer100mm.Value,p.MinCalibreMm.Value,destrScale);
                if(dmg<=0)continue;
                ca.Damage+=dmg;
                double str=CannonMountMath.MountStrength(baseStr,ca.CalibreMm);
                if(ca.Damage>=str)
                    toDetach.Add((ca,effDist,ca.Damage/str));
            }

            if(toDetach.Count==0)continue;
            toDetach.Sort((a,b)=>a.Dist.CompareTo(b.Dist));
            int cap=Math.Min(CannonMountMath.MaxCannonsPerBlast,toDetach.Count);
            for(int i=0;i<cap;i++)
            {
                var x=toDetach[i];
                if(x.Ca.Detached)continue;
                DetachCannonAssembly(t,x.Ca,CannonDetachCause.DirectBlast,e.Pos,hasBlast:true,ratio:x.Ratio,extraNote:$"HE cal={cal:0}mm d={x.Dist:0.00}m dmg={x.Ca.Damage:0.0}/{CannonMountMath.MountStrength(baseStr,x.Ca.CalibreMm):0.0}");
            }
        }
    }

    private void DetachCannonAssembly(Tracked t,CannonAssembly ca,CannonDetachCause cause,Vector3 blastPos,bool hasBlast,double ratio,string extraNote)
    {
        if(ca.Detached)return;
        var p=Plugin.Instance;
        long root=t.Root;

        // Gather this cannon assembly plus any twin cannon sharing the exact same mantlet.
        var batch=new List<CannonAssembly>{ca};
        if(ca.Mantlet!=null&&!ca.Mantlet.WasCollected)
        {
            IntPtr mPtr=ca.Mantlet.Pointer;
            for(int i=0;i<t.Cannons.Count;i++)
            {
                var other=t.Cannons[i];
                if(other!=ca&&!other.Detached&&other.Mantlet!=null&&!other.Mantlet.WasCollected&&other.Mantlet.Pointer==mPtr)
                    batch.Add(other);
            }
        }

        var vgo=t.V.gameObject;
        var combinedShieldPtrs=new HashSet<IntPtr>();
        var combinedShieldVuids=new List<int>();
        for(int bi=0;bi<batch.Count;bi++)
        {
            batch[bi].Detached=true;
            foreach(var ptr in batch[bi].ShieldPlatePtrs)combinedShieldPtrs.Add(ptr);
            foreach(int sv in batch[bi].ShieldPlateVuids)if(!combinedShieldVuids.Contains(sv))combinedShieldVuids.Add(sv);
        }

        var plateOwn=new HashSet<IntPtr>();
        foreach(var pe in t.AllPlates)
        {
            if(pe.Plate!=null&&combinedShieldPtrs.Contains(pe.Plate.Pointer))continue;
            foreach(var pr in pe.Rends)
                if(pr!=null)plateOwn.Add(pr.Pointer);
        }

        var rends=new List<Renderer>();
        var seenRends=new HashSet<IntPtr>();
        void AddRend(Renderer? r,bool allowShieldPlate=false)
        {
            if(r==null||r.WasCollected||r.gameObject==vgo||plateOwn.Contains(r.Pointer))return;
            string nm=r.gameObject.name??"";
            if(nm.StartsWith("PD_"))return;
            try
            {
                if(r.GetComponentInParent<TrackAssembly>()!=null||r.GetComponentInParent<WheelArray>()!=null)return;
                if(!allowShieldPlate&&nm.Contains("PlateStructure"))
                {
                    var ps=r.GetComponentInParent<PlateStructure>();
                    if(ps!=null&&!combinedShieldPtrs.Contains(ps.Pointer))return;
                }
            }catch{}
            if(seenRends.Add(r.Pointer))rends.Add(r);
        }
        void AddTree(GameObject? go,bool allowShieldPlate=false)
        {
            if(go==null||go.WasCollected||go==vgo)return;
            try
            {
                foreach(var r in go.GetComponentsInChildren<Renderer>(true))
                    AddRend(r,allowShieldPlate);
            }catch{}
        }
        void AddModelCompSafe(IVehicleModelComponent? mc)
        {
            if(mc==null)return;
            var tmp=new List<Renderer>();
            AddModelCompRenderers(mc,tmp,t.V);
            for(int i=0;i<tmp.Count;i++)AddRend(tmp[i]);
        }

        void WalkCannonVt(VehicleTransform? vt,int depth)
        {
            if(vt==null||depth>10)return;
            try
            {
                var vo=vt.VehicleObject;
                if(vo!=null&&!vo.WasCollected)
                {
                    if(vo.behaviours!=null)
                    {
                        for(int i=0;i<vo.behaviours.Count;i++)
                        {
                            var b=vo.behaviours[i];
                            if(b==null||b.WasCollected)continue;
                            if(b.TryCast<TurretRing>()!=null||b.TryCast<PartDecoupler>()!=null)return;
                        }
                    }
                    AddTree(vo.gameObject);
                    if(vo.behaviours!=null)
                    {
                        for(int i=0;i<vo.behaviours.Count;i++)
                        {
                            var b=vo.behaviours[i];
                            if(b==null||b.WasCollected)continue;
                            foreach(var r in ModelRenderers(b))AddRend(r);
                            var ps=b.TryCast<PlateStructure>();
                            if(ps!=null&&combinedShieldPtrs.Contains(ps.Pointer))
                                foreach(var r in PlateUnityRenderers(ps,t.V))AddRend(r,allowShieldPlate:true);
                            var cbs=b.TryCast<CannonBarrelSegment>();
                            if(cbs!=null)
                            {
                                AddVehicleModelRenderers(cbs.model,r=>AddRend(r),t.V);
                                AddTree(cbs.gameObject);
                            }
                            var cc=b.TryCast<Cannon>();
                            if(cc!=null)
                            {
                                var cbm=cc.Barrel?.TryCast<CannonBarrelModel>();
                                if(cbm?.segments!=null&&!cbm.WasCollected)
                                {
                                    for(int bi2=0;bi2<cbm.segments.Length;bi2++){var s=cbm.segments[bi2];if(s!=null&&!s.WasCollected){AddTree(s.gameObject);AddVehicleModelRenderers(s.model,r=>AddRend(r),t.V);}}
                                }
                            }
                            var br=b.TryCast<CannonBreech>();
                            if(br!=null){AddModelCompSafe(br.model);AddVehicleModelRenderers(br.model,r=>AddRend(r),t.V);}
                            var mt=b.TryCast<Mantlet>();
                            if(mt!=null){AddModelCompSafe(mt.baseModel);AddModelCompSafe(mt.trunnionModel);AddVehicleModelRenderers(mt.baseModel,r=>AddRend(r),t.V);AddVehicleModelRenderers(mt.trunnionModel,r=>AddRend(r),t.V);}
                            var ld=b.TryCast<LayingDrive>();
                            if(ld!=null){AddModelCompSafe(ld.model);AddVehicleModelRenderers(ld.model,r=>AddRend(r),t.V);}
                        }
                    }
                }
                var ch=vt.Children;int n=ChildCount(ch);
                for(int k=0;k<n;k++)WalkCannonVt(ch![k],depth+1);
            }catch{}
        }

        for(int bi=0;bi<batch.Count;bi++)
        {
            var c=batch[bi];
            try
            {
                if(c.Cannon!=null&&!c.Cannon.WasCollected)
                {
                    WalkCannonVt(c.Cannon.VehicleTransform,0);
                    AddTree(c.Cannon.gameObject);
                    AddTree(c.Cannon.vehicleObject?.gameObject);
                    var bm=c.Cannon.Barrel?.TryCast<CannonBarrelModel>();
                    if(bm!=null&&!bm.WasCollected)
                    {
                        var segs=bm.segments;
                        if(segs!=null)
                        {
                            for(int si=0;si<segs.Length;si++)
                            {
                                var s=segs[si];
                                if(s==null||s.WasCollected)continue;
                                AddTree(s.gameObject);
                                AddVehicleModelRenderers(s.model,r=>AddRend(r),t.V);
                            }
                        }
                        var trs=bm.BarrelTransforms;
                        if(trs!=null)for(int ti=0;ti<trs.Length;ti++){var tr=trs[ti];if(tr!=null&&!tr.WasCollected)AddTree(tr.gameObject);}
                        try{AddTree(bm.muzzle?.gameObject);}catch{}
                        try{AddTree(bm.boreModel?.gameObject);AddVehicleModelRenderers(bm.boreModel,r=>AddRend(r),t.V);}catch{}
                    }
                }
            }catch{}

            for(int si=0;si<c.Segments.Count;si++)
            {
                var be=c.Segments[si];
                AddRend(be.Rend);
                try{if(be.Filter!=null&&!be.Filter.WasCollected)AddRend(be.Filter.GetComponent<Renderer>());}catch{}
                try
                {
                    if(be.Segment!=null&&!be.Segment.WasCollected)
                    {
                        AddTree(be.Segment.gameObject);
                        AddTree(be.Segment.vehicleObject?.gameObject);
                        AddVehicleModelRenderers(be.Segment.model,r=>AddRend(r),t.V);
                    }
                }catch{}
            }

            if(c.Breech!=null&&!c.Breech.WasCollected)
            {
                try{AddModelCompSafe(c.Breech.model);AddVehicleModelRenderers(c.Breech.model,r=>AddRend(r),t.V);}catch{}
                AddTree(c.Breech.gameObject);
                try{AddTree(c.Breech.vehicleObject?.gameObject);}catch{}
            }

            if(c.Mantlet!=null&&!c.Mantlet.WasCollected)
            {
                try{WalkCannonVt(c.Mantlet.VehicleTransform,0);}catch{}
                try{AddModelCompSafe(c.Mantlet.baseModel);AddVehicleModelRenderers(c.Mantlet.baseModel,r=>AddRend(r),t.V);}catch{}
                try{AddModelCompSafe(c.Mantlet.trunnionModel);AddVehicleModelRenderers(c.Mantlet.trunnionModel,r=>AddRend(r),t.V);}catch{}
                try{if(c.Mantlet.shieldTransform!=null&&!c.Mantlet.shieldTransform.WasCollected)AddTree(c.Mantlet.shieldTransform.gameObject,allowShieldPlate:true);}catch{}
                AddTree(c.Mantlet.gameObject,allowShieldPlate:true);
                try{AddTree(c.Mantlet.vehicleObject?.gameObject,allowShieldPlate:true);}catch{}
            }

            if(c.LayingDrive!=null&&!c.LayingDrive.WasCollected)
            {
                try{AddModelCompSafe(c.LayingDrive.model);AddVehicleModelRenderers(c.LayingDrive.model,r=>AddRend(r),t.V);}catch{}
                AddTree(c.LayingDrive.gameObject);
                try{AddTree(c.LayingDrive.vehicleObject?.gameObject);}catch{}
            }
        }

        for(int si=0;si<combinedShieldVuids.Count;si++)
        {
            int sv=combinedShieldVuids[si];
            var spComp=Resolve(t,sv);
            if(spComp==null||spComp.WasCollected)continue;
            foreach(var r in PlateUnityRenderers(spComp,t.V))AddRend(r,allowShieldPlate:true);
            try{DisposeGlowsUnder(root,spComp.transform);}catch{}
        }

        // Hide decals & glow/bore rings attached to the detaching cannon before creating debris.
        void HideDecalsAndGlows(GameObject? go)
        {
            if(go==null||go.WasCollected||go==vgo)return;
            try
            {
                foreach(var tr in go.GetComponentsInChildren<Transform>(true))
                {
                    if(tr==null||tr.gameObject==go||!tr.name.Contains("ProjectileImpactMark")||!tr.gameObject.activeSelf)continue;
                    tr.gameObject.SetActive(false);
                    hiddenDecals.Add(tr.gameObject);
                }
            }catch{}
        }

        for(int bi=0;bi<batch.Count;bi++)
        {
            var c=batch[bi];
            try{if(c.Cannon!=null&&!c.Cannon.WasCollected){HideDecalsAndGlows(c.Cannon.gameObject);DisposeGlowsUnder(root,c.Cannon.transform);}}catch{}
            try{if(c.Mantlet!=null&&!c.Mantlet.WasCollected){HideDecalsAndGlows(c.Mantlet.gameObject);DisposeGlowsUnder(root,c.Mantlet.transform);}}catch{}
            try{if(c.Breech!=null&&!c.Breech.WasCollected)HideDecalsAndGlows(c.Breech.gameObject);}catch{}
            for(int si=0;si<c.Segments.Count;si++)
            {
                var be=c.Segments[si];
                try
                {
                    if(be.Segment!=null&&!be.Segment.WasCollected){HideDecalsAndGlows(be.Segment.gameObject);DisposeGlowsUnder(root,be.Segment.transform);}
                    if(be.Filter!=null&&!be.Filter.WasCollected)DisposeGlowsUnder(root,be.Filter.transform);
                }catch{}
            }
        }

        // Collect visible non-shadow meshes (with bounds BEFORE disabling renderers), then lock hidden in hideRecords.
        var ownMeshes=new List<(Renderer R,Mesh M,Bounds WorldB)>();
        var allNonShadowMeshes=new List<(Renderer R,Mesh M,Bounds WorldB)>();
        var meshSeen=new HashSet<IntPtr>();

        int recVuid=ca.CannonVuid!=0?ca.CannonVuid:(ca.MantletVuid!=0?ca.MantletVuid:-(++cannonHideSeq));
        var hKey=(root,recVuid);
        if(!hideRecords.TryGetValue(hKey,out var rec)){rec=new HideRecord();hideRecords[hKey]=rec;}

        int hiddenRends=0;
        for(int i=0;i<rends.Count;i++)
        {
            var r=rends[i];
            if(r==null||r.WasCollected)continue;
            try
            {
                string rnm=r.gameObject.name??"";
                bool isShadow=r.shadowCastingMode==ShadowCastingMode.ShadowsOnly||rnm.Contains("Shadow",StringComparison.OrdinalIgnoreCase);
                bool isLow=rnm.Contains("LowDetail",StringComparison.OrdinalIgnoreCase)||rnm.Contains("LOD1",StringComparison.OrdinalIgnoreCase)||rnm.Contains("LOD2",StringComparison.OrdinalIgnoreCase);
                var mf=r.GetComponent<MeshFilter>();
                var m=mf==null?null:mf.sharedMesh;
                if(!isShadow&&!isLow&&m!=null&&m.vertexCount>0)
                {
                    var wb=r.bounds;
                    if(ScreenVisible(r))
                    {
                        if(meshSeen.Add(r.Pointer))ownMeshes.Add((r,m,wb));
                    }
                    else allNonShadowMeshes.Add((r,m,wb));
                }
                if(!rec.Enabled.Any(x=>x.R!=null&&x.R.Pointer==r.Pointer))
                    rec.Enabled.Add((r,r.enabled));
                r.enabled=false;
                HideRendererGroup(rec,r,t.V,plateOwn);
                hiddenRends++;
            }catch{}
        }
        if(ownMeshes.Count==0)
        {
            for(int i=0;i<allNonShadowMeshes.Count;i++)
            {
                var x=allNonShadowMeshes[i];
                if(meshSeen.Add(x.R.Pointer))ownMeshes.Add(x);
            }
        }
        if(ownMeshes.Count==0)
        {
            for(int bi=0;bi<batch.Count;bi++)
            {
                var c=batch[bi];
                for(int si=0;si<c.Segments.Count;si++)
                {
                    var be=c.Segments[si];
                    try
                    {
                        var mf=be.Filter;
                        var r=be.Rend??mf?.GetComponent<Renderer>();
                        var m=mf?.sharedMesh;
                        if(r!=null&&!r.WasCollected&&m!=null&&m.vertexCount>0&&meshSeen.Add(r.Pointer))
                            ownMeshes.Add((r,m,r.bounds));
                    }catch{}
                }
            }
        }
        // Strict invariant: never clone a renderer into debris without also disabling & locking it in hideRecords.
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

        bool spawnedDebris=false;
        if(p.DebrisEnabled.Value&&ownMeshes.Count>0)
        {
            ownMeshes.Sort((a,b)=>b.M.vertexCount.CompareTo(a.M.vertexCount));
            var primary=ownMeshes[0];
            int debVuid=recVuid;
            var item=new DebrisItem{Vuid=debVuid,Side=cause==CannonDetachCause.MountLost?"cannon-drop":"cannon-blast"};
            var holder=new GameObject("PD_cannon_debris_"+debVuid);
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
            for(int i=1;i<ownMeshes.Count&&subParts<24;i++)
            {
                var sub=ownMeshes[i];
                var g=new GameObject("PD_cannon_sub");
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

            Vector3 centre=haveCombined?combinedB.center:ht.TransformPoint(primary.M.bounds.center);
            TryCannonMountPose(ca,out _,out var rightW,out _,out var forwardW);
            var cV3=new V3(centre.x,centre.y,centre.z);
            var bV3=new V3(blastPos.x,blastPos.y,blastPos.z);
            var fV3=new V3(forwardW.x,forwardW.y,forwardW.z);
            int seed=unchecked(debVuid*7919+Time.frameCount*31+(debrisSeq++));
            var kin=CannonMountMath.ComputeDetachKinematics(cause,cV3,bV3,hasBlast,fV3,ratio,seed);

            var sp=Ballistics.Spin(seed,kin.SpinDegPerS);
            Vector3 spinAxis;
            if(cause==CannonDetachCause.MountLost)
            {
                var rNorm=rightW.sqrMagnitude>1e-6f?rightW.normalized:Vector3.right;
                var rRaw=new Vector3(sp.Axis.X,sp.Axis.Y,sp.Axis.Z);
                spinAxis=(rNorm*0.75f+rRaw*0.25f).normalized;
                if(spinAxis.sqrMagnitude<1e-6f)spinAxis=rNorm;
            }
            else
            {
                spinAxis=new Vector3(sp.Axis.X,sp.Axis.Y,sp.Axis.Z);
            }

            var pivot=new GameObject("PD_debris");
            pivot.transform.position=centre;
            pivot.transform.rotation=Quaternion.identity;
            ht.SetParent(pivot.transform,true);
            item.Pivot=pivot;
            item.Body=new DebrisBody(cV3,kin.Vel){IgnoreFirstS=kin.IgnoreFirstS};
            flyingDebris++;
            item.Axis=spinAxis;
            item.SpinDeg=kin.SpinDegPerS;
            foreach(var old in debris.Add(item,Time.time))DestroyDebris(old,"cap");
            double v0=VM.Len(kin.Vel);
            DebrisLine($"[DEBRIS] cannon vuid={debVuid} cause={cause} parts={subParts+1} v0={v0:0.0}m/s spin={kin.SpinDegPerS:0}deg/s live={debris.Count}");
            spawnedDebris=true;
        }

        // Remove DamageModel armour triangles InPlace + mark shield plates broken.
        bool colRemoved=false;
        for(int bi=0;bi<batch.Count;bi++)
        {
            var c=batch[bi];
            if(c.CannonVuid!=0)colRemoved|=RemovePartArmourInPlace(t,root,c.CannonVuid);
            if(c.BreechVuid!=0)colRemoved|=RemovePartArmourInPlace(t,root,c.BreechVuid);
            if(c.MantletVuid!=0)colRemoved|=RemovePartArmourInPlace(t,root,c.MantletVuid);
            if(c.LayingDriveVuid!=0)colRemoved|=RemovePartArmourInPlace(t,root,c.LayingDriveVuid);
            for(int si=0;si<c.SegmentVuids.Count;si++)
                colRemoved|=RemovePartArmourInPlace(t,root,c.SegmentVuids[si]);
        }
        for(int si=0;si<combinedShieldVuids.Count;si++)
        {
            int sv=combinedShieldVuids[si];
            colRemoved|=RemovePartArmourInPlace(t,root,sv);
            led.ForceBreak(root,sv,PlateSide.Whole);
            State.SetHidden(root,sv,true);
        }

        int poolsKilled=KillCannonHealthPools(t,batch);

        Plugin.Info($"[CANNON] {t.Name}: detached cannon assembly vuid={ca.CannonVuid} (cal={ca.CalibreMm:0}mm, cause={cause}, {extraNote}): rends={hiddenRends} debris={spawnedDebris} colliderRemoved={colRemoved} poolsKilled={poolsKilled}");
    }

    private static int KillCannonHealthPools(Tracked t,List<CannonAssembly> batch)
    {
        int killed=0;
        var ownerPtrs=new HashSet<IntPtr>();
        var ownerVuids=new HashSet<int>();
        for(int bi=0;bi<batch.Count;bi++)
        {
            var ca=batch[bi];
            void AddComp(Component? c,int v)
            {
                if(c!=null&&!c.WasCollected)ownerPtrs.Add(c.Pointer);
                if(v!=0)ownerVuids.Add(v);
            }
            AddComp(ca.Cannon,ca.CannonVuid);
            AddComp(ca.Breech,ca.BreechVuid);
            AddComp(ca.Mantlet,ca.MantletVuid);
            AddComp(ca.LayingDrive,ca.LayingDriveVuid);
            for(int si=0;si<ca.Segments.Count;si++)
                AddComp(ca.Segments[si].Segment,ca.Segments[si].SegmentVuid);
        }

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
                if(!ownerPtrs.Contains(owner.Pointer)&&(ov==0||!ownerVuids.Contains(ov)))continue;
                var pool=entry.HealthPool?.TryCast<HealthPool>();
                if(pool==null||!pool.Alive)continue;
                var durable=pool.TryCast<IDurable>();
                if(durable!=null)HealthUtils.Kill(durable);
                else pool.HealthDelta(-(pool.Current+100f));
                try{pool.NotifyHealthChanges();}catch{}
                killed++;
            }
            if(killed>0)try{health?.register?.NotifyHealthChanges();}catch{}
        }
        catch(Exception ex){Plugin.Warn("[CANNON] HealthPool kill warning: "+ex.Message);}
        return killed;
    }
}
