using System.Diagnostics;
using Sprocket.Vehicles;
using Sprocket.Vehicles.PartDecoupling;
using Sprocket.Vehicles.PlateStructures;
using Sprocket.Vehicles.Turrets;
using UnityEngine;
using UnityEngine.Rendering;
using Object=UnityEngine.Object;
namespace PlateDestructionP0;

// 1.1.4: Blast shockwave propagation (tank rigidbody impulse, staggered radial damage wave)
// and structural detachment of addon/composite plates when their backing armour is destroyed.
public sealed partial class Runtime
{
    private sealed class ShockwaveStep
    {
        internal long Root;
        internal float ExecuteAt;
        internal Action Run=null!;
    }

    private readonly List<ShockwaveStep> shockwaveQueue=new();
    private float shockSimTime;
    private int addonHideSeq;

    private void QueueShockwave(long root,double delayS,Action run)
    {
        if(delayS<=0.005)
        {
            Safe("shockwave",run);
            return;
        }
        if(shockwaveQueue.Count>=96)shockwaveQueue.RemoveAt(0);
        shockwaveQueue.Add(new ShockwaveStep
        {
            Root=root,
            ExecuteAt=shockSimTime+(float)delayS,
            Run=run
        });
    }

    private void StepShockwaves()
    {
        if(inPhotomode||Time.deltaTime<=0f||shockwaveQueue.Count==0)return;
        shockSimTime+=Math.Min(Time.deltaTime,0.05f);

        activeRoots.Clear();
        foreach(var t in tracked.Values)activeRoots.Add(t.Root);

        // Keep due effects in submission order, but don't drain a whole backlog
        // in one frame after a slow impact. Direct hits still run synchronously.
        long start=Stopwatch.GetTimestamp();
        double budgetMs=DentQueuePolicy.FrameBudget(Plugin.Instance.DentFrameBudgetMs.Value);
        for(int i=0;i<shockwaveQueue.Count;)
        {
            var s=shockwaveQueue[i];
            if(s.Root!=0&&!activeRoots.Contains(s.Root))
            {
                shockwaveQueue.RemoveAt(i);
                continue;
            }
            if(shockSimTime<s.ExecuteAt){i++;continue;}
            shockwaveQueue.RemoveAt(i);
            Safe("shockwave step",s.Run);
            if(Ms(start,Stopwatch.GetTimestamp())>=budgetMs)break;
        }
    }

    private void ClearShockwaves(long? onlyRoot=null)
    {
        if(!onlyRoot.HasValue)
        {
            shockwaveQueue.Clear();
            shockSimTime=0f;
            return;
        }
        long r=onlyRoot.Value;
        shockwaveQueue.RemoveAll(s=>s.Root==r);
    }

    private void ApplyBlastShockwaveImpulse(BlastEvent e,double cal,double tntEq,double destrScale,double reach)
    {
        var p=Plugin.Instance;
        float impScale=p.ShockwaveImpulseScale.Value;
        if(impScale<=0f||cal<50.0)return;
        string kind=(e.Kind??"").Trim().ToLowerInvariant();
        if(kind is "era" or "heat")return;
        float effImpScale=kind=="aphe"?impScale*0.45f:impScale;

        double maxCutoffSq=(reach+18.0)*(reach+18.0);
        foreach(var t in tracked.Values)
        {
            try
            {
                if(kind=="aphe"&&!HasRecentPlatePen(t.Root,e.Frame))continue;
                var v=t.V;
                if(v==null||v.WasCollected)continue;
                if((v.transform.position-e.Pos).sqrMagnitude>maxCutoffSq)continue;
                var rb=v.Rigidbody;
                if(rb==null||rb.WasCollected||rb.isKinematic)continue;

                float mass=rb.mass>100f?rb.mass:v.Mass;
                Vector3 com=rb.worldCenterOfMass;
                Vector3 hitW=rb.ClosestPointOnBounds(e.Pos);
                double bestD=(hitW-e.Pos).magnitude;
                for(int i=0;i<t.AllPlates.Count;i++)
                {
                    var pe=t.AllPlates[i];
                    if(pe.Rends.Length==0)continue;
                    float pd=BoundsDistance(pe.Rends,e.Pos,out var cp);
                    if(pd<bestD){bestD=pd;hitW=cp;}
                }

                if(!BlastShockwaveMath.ComputeTankImpulse(
                    new V3(e.Pos.x,e.Pos.y,e.Pos.z),
                    new V3(com.x,com.y,com.z),
                    new V3(hitW.x,hitW.y,hitW.z),
                    mass,cal,tntEq,destrScale,effImpScale,isHeat:false,
                    out var imp,out var ap,out double dv))
                    continue;

                rb.AddForceAtPosition(new Vector3(imp.X,imp.Y,imp.Z),new Vector3(ap.X,ap.Y,ap.Z),ForceMode.Impulse);
                if(dv>=0.15||p.DetailedLogging.Value)
                    Plugin.Info($"[SHOCKWAVE] {t.Name}: impulse={VM.Len(imp):0} N*s (dv={dv:0.00}m/s, mass={mass:0}kg) from {cal:0}mm {(string.IsNullOrEmpty(kind)?"HE":kind.ToUpperInvariant())}");
            }
            catch(Exception ex)
            {
                if(p.DetailedLogging.Value)Plugin.Warn("[SHOCKWAVE] impulse failed: "+ex.Message);
            }
        }
    }

    private void LinkAddonPlates(Tracked t)
    {
        GameObject? vgo=null,rootVoGo=null;
        try{vgo=t.V.gameObject;}catch{}
        try{rootVoGo=t.V.ObjectReader?.Root?.gameObject;}catch{}

        for(int i=0;i<t.AllPlates.Count;i++)
        {
            var pe=t.AllPlates[i];
            pe.ParentPlateVuid=0;
            pe.IsTurretOrRoot=false;
            var ps=pe.Plate;
            if(ps==null||ps.WasCollected)continue;

            try
            {
                var pgo=ps.gameObject;
                if((vgo!=null&&pgo==vgo)||(rootVoGo!=null&&pgo==rootVoGo))
                {
                    pe.IsTurretOrRoot=true;
                    continue;
                }
                var vo=ps.vehicleObject;
                if(vo?.behaviours!=null)
                {
                    for(int bi=0;bi<vo.behaviours.Count;bi++)
                    {
                        var b=vo.behaviours[bi];
                        if(b==null||b.WasCollected)continue;
                        if(b.TryCast<TurretRing>()!=null||b.TryCast<PartDecoupler>()!=null)
                        {
                            pe.IsTurretOrRoot=true;
                            break;
                        }
                    }
                }
            }catch{}

            try
            {
                var cur=ps.VehicleTransform?.Parent;
                int depth=0;
                while(cur!=null&&depth++<8)
                {
                    var vo=cur.VehicleObject;
                    if(vo?.behaviours!=null)
                    {
                        for(int bi=0;bi<vo.behaviours.Count;bi++)
                        {
                            var pps=vo.behaviours[bi]?.TryCast<PlateStructure>();
                            if(pps==null||pps.WasCollected)continue;
                            int pv=SafeVuid(pps);
                            if(pv!=0&&pv!=pe.Vuid&&t.PlateByVuid.ContainsKey(pv))
                            {
                                pe.ParentPlateVuid=pv;
                                break;
                            }
                        }
                        if(pe.ParentPlateVuid!=0)break;
                    }
                    cur=cur.Parent;
                }
            }catch{}
        }
    }

    private void CheckAddonPlatesAfterPlateDamage(Tracked t,int plateVuid,PlateSide brokenSide,bool plateBroken,Vector3 holeHitW,double holeRadiusM,Vector3 blastPos,bool hasBlast,int depth=0)
    {
        var p=Plugin.Instance;
        if(!p.DetachUnsupportedAddonPlates.Value||!p.BreakEnabled.Value||depth>4)return;

        var shieldPtrs=new HashSet<IntPtr>();
        for(int i=0;i<t.Cannons.Count;i++)
            foreach(var sp in t.Cannons[i].ShieldPlatePtrs)shieldPtrs.Add(sp);

        t.PlateByVuid.TryGetValue(plateVuid,out var parentPe);
        SidePlan? parentPlan=null;
        if(brokenSide!=PlateSide.Whole)Plans.TryGetValue((t.Root,plateVuid),out parentPlan);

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

        Vector3 parentCenterW=holeHitW;
        if(parentPe!=null&&parentPe.Rends.Length>0)
            BoundsDistance(parentPe.Rends,holeHitW,out parentCenterW);

        Span<double> intactD=stackalloc double[5];
        Span<double> survD=stackalloc double[5];

        for(int i=0;i<t.AllPlates.Count;i++)
        {
            var child=t.AllPlates[i];
            if(child.ParentPlateVuid!=plateVuid||child.IsTurretOrRoot)continue;
            if(child.Plate==null||child.Plate.WasCollected)continue;
            if(led.IsGone(t.Root,child.Vuid)||State.IsHidden(t.Root,child.Vuid))continue;
            if(shieldPtrs.Contains(child.Plate.Pointer))continue;

            bool haveCb=false;
            Bounds cb=default;
            for(int ri=0;ri<child.Rends.Length;ri++)
            {
                var r=child.Rends[ri];
                if(r==null||r.WasCollected)continue;
                try
                {
                    if(r.shadowCastingMode==ShadowCastingMode.ShadowsOnly)continue;
                    if(!r.enabled||!r.gameObject.activeInHierarchy)continue;
                    var rb=r.bounds;
                    if(rb.size.sqrMagnitude<1e-6f)continue;
                    if(!haveCb){cb=rb;haveCb=true;}else cb.Encapsulate(rb);
                }catch{}
            }
            if(!haveCb)
            {
                for(int ri=0;ri<child.Rends.Length;ri++)
                {
                    var r=child.Rends[ri];
                    if(r==null||r.WasCollected)continue;
                    try
                    {
                        if(r.shadowCastingMode==ShadowCastingMode.ShadowsOnly)continue;
                        var rb=r.bounds;
                        if(rb.size.sqrMagnitude<1e-6f)continue;
                        if(!haveCb){cb=rb;haveCb=true;}else cb.Encapsulate(rb);
                    }catch{}
                }
            }

            Vector3 childPosW=haveCb?cb.center:child.Plate.transform.position;
            if(plateBroken)
            {
                bool sideMatches=brokenSide==PlateSide.Whole
                    ||(parentPe?.Plate!=null&&SideOfPoint(parentPe.Plate,parentPlan,childPosW)==brokenSide);
                if(sideMatches)
                    DetachAddonPlate(t,child,blastPos,hasBlast,$"parent vuid={plateVuid} broken",depth);
                continue;
            }

            if(!haveCb||plateTg?.Mesh==null||plateTg.Filter==null)continue;
            if((cb.center-holeHitW).magnitude>holeRadiusM+cb.extents.magnitude+0.45)continue;

            var sm=plateTg.Mesh;
            var ptf=plateTg.Filter.transform;
            float sc=Math.Max(plateTg.Scale,1e-4f);
            double maxInitL=0.65/sc,maxSurvL=1.15/sc;

            Vector3 toParent=parentCenterW-cb.center;
            Vector3 ex=cb.extents;
            int ax=0;
            float axAbs=Math.Abs(toParent.x);
            if(Math.Abs(toParent.y)>axAbs){ax=1;axAbs=Math.Abs(toParent.y);}
            if(Math.Abs(toParent.z)>axAbs)ax=2;
            float sign=ax==0?(toParent.x>=0?1f:-1f):(ax==1?(toParent.y>=0?1f:-1f):(toParent.z>=0?1f:-1f));

            Vector3 faceCenter=cb.center;
            Vector3 uAxis,vAxis;
            if(ax==0){faceCenter.x+=sign*ex.x;uAxis=new Vector3(0,ex.y*0.70f,0);vAxis=new Vector3(0,0,ex.z*0.70f);}
            else if(ax==1){faceCenter.y+=sign*ex.y;uAxis=new Vector3(ex.x*0.70f,0,0);vAxis=new Vector3(0,0,ex.z*0.70f);}
            else{faceCenter.z+=sign*ex.z;uAxis=new Vector3(ex.x*0.70f,0,0);vAxis=new Vector3(0,ex.y*0.70f,0);}

            for(int k=0;k<5;k++)
            {
                Vector3 pw=k switch
                {
                    0=>faceCenter,
                    1=>faceCenter+uAxis+vAxis,
                    2=>faceCenter+uAxis-vAxis,
                    3=>faceCenter-uAxis+vAxis,
                    _=>faceCenter-uAxis-vAxis
                };
                var pL3=ptf.InverseTransformPoint(pw);
                var pL=new V3(pL3.x,pL3.y,pL3.z);
                intactD[k]=plateTg.Accel.ClosestTri(sm.FlatBasis,sm.FlatTris,sm.TopologyVersion,pL,maxInitL,null,out var q0,out _)
                    ?VM.Len(VM.Sub(q0,pL))*sc:double.PositiveInfinity;
                survD[k]=plateTg.Accel.ClosestTri(sm.FlatBasis,sm.FlatTris,sm.TopologyVersion,pL,maxSurvL,survivingOk,out var q1,out _)
                    ?VM.Len(VM.Sub(q1,pL))*sc:double.PositiveInfinity;
            }

            if(AddonPlateMath.IsAddonSupportLost(intactD,survD,out int sInit,out int sNow))
                DetachAddonPlate(t,child,blastPos,hasBlast,$"mount support lost on parent vuid={plateVuid} ({sNow}/{sInit})",depth);
        }
    }

    private void DetachAddonPlate(Tracked t,PlateEntry child,Vector3 blastPos,bool hasBlast,string reason,int depth)
    {
        var p=Plugin.Instance;
        long root=t.Root;
        int vuid=child.Vuid;
        if(led.IsGone(root,vuid)||State.IsHidden(root,vuid))return;

        led.ForceBreak(root,vuid,PlateSide.Whole);
        State.SetHidden(root,vuid,true);
        if(p.EnableRouteA.Value)State.SetExcluded(root,vuid,true);

        // Capture visible mesh (including existing dents/holes) before disabling renderers.
        Renderer? debRend=null;
        Mesh? debSrcMesh=null;
        Bounds debWorldB=default;
        bool haveWorldB=false;

        if(dents.TryGetValue((root,vuid),out var cds))
        {
            var ctg=cds.Targets.FirstOrDefault(x=>!x.IsLow&&x.Filter!=null&&(x.Work??x.Filter.sharedMesh)!=null)
                ??cds.Targets.FirstOrDefault(x=>x.Filter!=null&&(x.Work??x.Filter.sharedMesh)!=null);
            if(ctg?.Filter!=null)
            {
                debRend=ctg.Rend??ctg.Filter.GetComponent<Renderer>();
                debSrcMesh=ctg.Work??ctg.Filter.sharedMesh;
                if(debRend!=null&&!debRend.WasCollected)
                {
                    debWorldB=debRend.bounds;
                    haveWorldB=debWorldB.size.sqrMagnitude>1e-6f;
                }
            }
        }
        if(debSrcMesh==null)
        {
            int bestV=-1;
            for(int i=0;i<child.Rends.Length;i++)
            {
                var r=child.Rends[i];
                if(r==null||r.WasCollected)continue;
                try
                {
                    string rnm=r.gameObject.name??"";
                    if(r.shadowCastingMode==ShadowCastingMode.ShadowsOnly||rnm.Contains("Shadow",StringComparison.OrdinalIgnoreCase))continue;
                    if(rnm.Contains("LowDetail",StringComparison.OrdinalIgnoreCase))continue;
                    var mf=r.GetComponent<MeshFilter>();
                    var m=mf?.sharedMesh;
                    if(m!=null&&m.vertexCount>bestV)
                    {
                        bestV=m.vertexCount;
                        debRend=r;debSrcMesh=m;debWorldB=r.bounds;haveWorldB=debWorldB.size.sqrMagnitude>1e-6f;
                    }
                }catch{}
            }
        }

        bool spawnedDebris=false;
        if(p.DebrisEnabled.Value&&debRend!=null&&debSrcMesh!=null&&debSrcMesh.vertexCount>0)
        {
            try
            {
                var debMesh=MeshOps.Clone(debSrcMesh,"PD_addon_debris_"+vuid);
                var item=new DebrisItem{Vuid=vuid,Side="addon-drop"};
                item.Meshes.Add(debMesh);

                var holder=new GameObject("PD_addon_debris_"+vuid);
                holder.layer=debRend.gameObject.layer;
                var ht=holder.transform;
                var rt=debRend.transform;
                ht.position=rt.position;
                ht.rotation=rt.rotation;
                ht.localScale=rt.lossyScale;
                holder.AddComponent<MeshFilter>().sharedMesh=debMesh;
                holder.AddComponent<MeshRenderer>().sharedMaterials=debRend.sharedMaterials;

                Vector3 centre=haveWorldB?debWorldB.center:ht.TransformPoint(debMesh.bounds.center);
                var bOrigin=hasBlast?blastPos:centre-Vector3.up;
                var dir=Ballistics.Direction(new V3(bOrigin.x,bOrigin.y,bOrigin.z),new V3(centre.x,centre.y,centre.z));
                double speed=Math.Clamp(2.2+p.SpeedPerRatio.Value*0.45,2.0,7.5);
                var vel=VM.Mul(dir,speed);
                int seed=unchecked(vuid*7919+Time.frameCount*31+(++addonHideSeq)+(debrisSeq++));
                var sp=Ballistics.Spin(seed,160.0);
                double spinDeg=Math.Clamp(sp.DegPerS,45.0,160.0);

                var pivot=new GameObject("PD_debris");
                pivot.transform.position=centre;
                pivot.transform.rotation=Quaternion.identity;
                ht.SetParent(pivot.transform,true);
                item.Pivot=pivot;
                item.Body=new DebrisBody(new V3(centre.x,centre.y,centre.z),vel){IgnoreFirstS=0.10};
                flyingDebris++;
                item.Axis=new Vector3(sp.Axis.X,sp.Axis.Y,sp.Axis.Z);
                item.SpinDeg=spinDeg;
                foreach(var old in debris.Add(item,Time.time))DestroyDebris(old,"cap");
                DebrisLine($"[DEBRIS] addon vuid={vuid} v0={speed:0.0}m/s spin={spinDeg:0}deg/s vertices={debMesh.vertexCount} live={debris.Count}");
                spawnedDebris=true;
            }
            catch(Exception ex){Plugin.Warn("[ADDON] debris spawn failed: "+ex.Message);}
        }

        // Hide decals & glow rings on the detached addon plate.
        try{if(child.Plate!=null&&!child.Plate.WasCollected)DisposeGlowsUnder(root,child.Plate.transform);}catch{}
        try
        {
            var go=child.Plate?.gameObject;
            if(go!=null&&go!=t.V.gameObject)
            {
                foreach(var tr in go.GetComponentsInChildren<Transform>(true))
                {
                    if(tr==null||tr.gameObject==go||!tr.name.Contains("ProjectileImpactMark")||!tr.gameObject.activeSelf)continue;
                    RetireImpactMark(tr);
                }
            }
        }catch{}

        // Lock all renderers hidden & disable VehicleRendererGroup.
        var hKey=(root,vuid);
        if(!hideRecords.TryGetValue(hKey,out var rec)){rec=new HideRecord();hideRecords[hKey]=rec;}
        int hiddenRends=0;
        for(int i=0;i<child.Rends.Length;i++)
        {
            var r=child.Rends[i];
            if(r==null||r.WasCollected)continue;
            try
            {
                if(!rec.Enabled.Any(x=>x.R!=null&&x.R.Pointer==r.Pointer))
                {
                    rec.Enabled.Add((r,r.enabled));
                    hiddenRends++;
                }
                r.enabled=false;
                HideRendererGroup(rec,r,t.V);
            }catch{}
        }
        keepMeshes.RemoveAll(x=>x.Root==root&&x.K.Vuid==vuid);

        bool colRemoved=p.EnableRouteA.Value&&RemovePartArmourInPlace(t,root,vuid);

        // Cascade to any attached ERA/parts, modules, cannons, and nested child plates on this detached block.
        if(child.Plate!=null&&!child.Plate.WasCollected)
        {
            var attJob=new BreakJob{T=t,Comp=child.Plate,Vuid=vuid,Side=PlateSide.Whole,HasBlast=hasBlast,BlastPos=blastPos,Ratio=1.2};
            Safe("addon attached",()=>HideAttached(attJob,root));
            foreach(int av in attJob.HiddenAttachedVuids)RemovePartArmourInPlace(t,root,av);
        }
        Safe("addon cannon support",()=>CheckCannonSupportAfterPlateDamage(t,vuid,PlateSide.Whole,plateBroken:true,1.5,blastPos,hasBlast));
        Safe("addon module support",()=>CheckModulesAndTurretsAfterPlateDamage(t,vuid,PlateSide.Whole,plateBroken:true,blastPos,1.5,blastPos,hasBlast));
        Safe("addon cascade",()=>CheckAddonPlatesAfterPlateDamage(t,vuid,PlateSide.Whole,plateBroken:true,blastPos,1.5,blastPos,hasBlast,depth+1));

        Plugin.Info($"[ADDON] {t.Name}: detached unsupported plate vuid={vuid} (parent={child.ParentPlateVuid}, {reason}): rends={hiddenRends} debris={spawnedDebris} colRemoved={colRemoved}");
    }
}
