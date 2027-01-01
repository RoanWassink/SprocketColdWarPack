using System.Diagnostics;
using Sprocket.DamageModelling;
using Sprocket.Vehicles;
using Sprocket.Vehicles.Cannons;
using UnityEngine;
using Object=UnityEngine.Object;
namespace PlateDestructionP0;

// 1.0.3: Cannon barrel mesh damage — see-through kinetic/HEAT holes, ricochet gouges, and HE/HESH blast gashes/dents.
public sealed partial class Runtime
{
    private sealed class BarrelEntry
    {
        internal Cannon? Cannon;
        internal int CannonVuid;
        internal CannonBarrelSegment Segment=null!;
        internal int SegmentVuid;
        internal bool Severed;
        internal MeshFilter Filter=null!;
        internal Renderer? Rend;
        internal double WallThicknessMm=25.0;
        internal double OuterRadiusM=0.075;
        internal bool NonReadableWarned;
        internal IntPtr OccMeshPtr;
        internal V3[]? OccVerts;
        internal int[]? OccTris;
        internal TriAccel? OccAccel;
    }

    private readonly Dictionary<(long Root,IntPtr FilterPtr),DentTarget> barrelDents=new();

    private void DiscoverBarrels(Tracked t)
    {
        t.Barrels.Clear();
        t.BarrelVuids.Clear();
        var seenFilters=new HashSet<IntPtr>();
        var segments=new List<CannonBarrelSegment>();
        var seenSegs=new HashSet<IntPtr>();

        void AddSeg(CannonBarrelSegment? seg)
        {
            if(seg==null||seg.WasCollected)return;
            if(seenSegs.Add(seg.Pointer))segments.Add(seg);
        }
        void WalkVtBarrels(VehicleTransform? vt,int depth)
        {
            if(vt==null||depth>10)return;
            try
            {
                var vo=vt.VehicleObject;
                if(vo?.behaviours!=null)
                {
                    for(int bi=0;bi<vo.behaviours.Count;bi++)
                        AddSeg(vo.behaviours[bi]?.TryCast<CannonBarrelSegment>());
                }
                var ch=vt.Children;int n=ChildCount(ch);
                for(int k=0;k<n;k++)WalkVtBarrels(ch![k],depth+1);
            }catch{}
        }

        try
        {
            foreach(var seg in t.V.gameObject.GetComponentsInChildren<CannonBarrelSegment>(true))AddSeg(seg);
        }catch{}

        var cannonsList=new List<Cannon>();
        foreach(var kv in t.Map)
        {
            var c=kv.Value;if(c==null||c.WasCollected)continue;
            var cannon=c.TryCast<Cannon>();
            if(cannon==null)continue;
            cannonsList.Add(cannon);
            try
            {
                foreach(var seg in cannon.gameObject.GetComponentsInChildren<CannonBarrelSegment>(true))AddSeg(seg);
            }catch{}
            try{WalkVtBarrels(cannon.VehicleTransform,0);}catch{}
            try
            {
                var bm=cannon.Barrel?.TryCast<CannonBarrelModel>();
                var segs=bm?.segments;
                if(segs!=null)
                {
                    for(int i=0;i<segs.Length;i++)AddSeg(segs[i]);
                }
                var trs=bm?.BarrelTransforms;
                if(trs!=null)
                {
                    for(int i=0;i<trs.Length;i++)
                    {
                        var tr=trs[i];if(tr==null)continue;
                        foreach(var seg in tr.GetComponentsInChildren<CannonBarrelSegment>(true))AddSeg(seg);
                    }
                }
            }catch{}
        }

        foreach(var seg in segments)
        {
            MeshFilter? bestFilter=null;
            int bestVerts=-1;
            bool BelongsToSeg(Component c)
            {
                try
                {
                    var owner=c.GetComponentInParent<CannonBarrelSegment>();
                    return owner==null||owner.Pointer==seg.Pointer;
                }catch{return true;}
            }
            try
            {
                var direct=seg.GetComponent<MeshFilter>();
                if(direct!=null&&direct.sharedMesh!=null&&direct.sharedMesh.vertexCount>0)
                {
                    bestFilter=direct;bestVerts=direct.sharedMesh.vertexCount;
                }
                else
                {
                    foreach(var mf in seg.GetComponentsInChildren<MeshFilter>(true))
                    {
                        if(mf==null||mf.sharedMesh==null)continue;
                        if(!BelongsToSeg(mf))continue;
                        string gnm=mf.gameObject.name??"";
                        if(gnm.Contains("Shadow",StringComparison.OrdinalIgnoreCase))continue;
                        int vc=mf.sharedMesh.vertexCount;
                        if(vc>bestVerts){bestVerts=vc;bestFilter=mf;}
                    }
                }
            }catch{}
            if(bestFilter==null)
            {
                try
                {
                    var tmpR=new List<Renderer>();
                    AddVehicleModelRenderers(seg.model,r=>{if(r!=null)tmpR.Add(r);},t.V);
                    for(int ri=0;ri<tmpR.Count;ri++)
                    {
                        var r=tmpR[ri];if(r==null||r.WasCollected)continue;
                        if(!BelongsToSeg(r))continue;
                        string gnm=r.gameObject.name??"";
                        if(gnm.Contains("Shadow",StringComparison.OrdinalIgnoreCase))continue;
                        var mf=r.GetComponent<MeshFilter>();
                        if(mf?.sharedMesh!=null&&mf.sharedMesh.vertexCount>bestVerts)
                        {
                            bestVerts=mf.sharedMesh.vertexCount;
                            bestFilter=mf;
                        }
                    }
                }catch{}
            }
            if(bestFilter==null||!seenFilters.Add(bestFilter.Pointer))continue;

            Renderer? rend=null;
            try{rend=bestFilter.GetComponent<Renderer>();}catch{}
            Cannon? cannon=null;
            try{cannon=seg.GetComponentInParent<Cannon>();}catch{}
            if(cannon==null)
            {
                try
                {
                    var cur=seg.VehicleTransform?.Parent;
                    int depth=0;
                    while(cur!=null&&depth++<10&&cannon==null)
                    {
                        var vo=cur.VehicleObject;
                        if(vo?.behaviours!=null)
                        {
                            for(int bi=0;bi<vo.behaviours.Count;bi++)
                            {
                                var cc=vo.behaviours[bi]?.TryCast<Cannon>();
                                if(cc!=null&&!cc.WasCollected){cannon=cc;break;}
                            }
                        }
                        cur=cur.Parent;
                    }
                }catch{}
            }
            if(cannon==null)
            {
                for(int ci=0;ci<cannonsList.Count&&cannon==null;ci++)
                {
                    var cc=cannonsList[ci];
                    try
                    {
                        var segs=cc.Barrel?.TryCast<CannonBarrelModel>()?.segments;
                        if(segs==null)continue;
                        for(int si=0;si<segs.Length;si++)
                        {
                            if(segs[si]!=null&&segs[si].Pointer==seg.Pointer){cannon=cc;break;}
                        }
                    }catch{}
                }
            }
            int cannonVuid=0,segVuid=0;
            try{cannonVuid=cannon?.TryCast<VehicleComponent>()?.VUID.Value??0;}catch{}
            try{segVuid=seg.TryCast<VehicleComponent>()?.VUID.Value??0;}catch{}

            double wallMm=ReadBarrelWallThicknessMm(seg);
            double outerR=EstimateBarrelOuterRadiusM(bestFilter);
            t.Barrels.Add(new BarrelEntry
            {
                Cannon=cannon,CannonVuid=cannonVuid,Segment=seg,SegmentVuid=segVuid,
                Filter=bestFilter,Rend=rend,WallThicknessMm=wallMm,OuterRadiusM=outerR
            });
            if(cannonVuid>0)t.BarrelVuids.Add(cannonVuid);
            if(segVuid>0)t.BarrelVuids.Add(segVuid);
        }

        if(t.Barrels.Count>0&&(Plugin.Instance.DetailedLogging.Value||Plugin.Instance.BarrelDamageEnabled.Value))
        {
            double avgWall=t.Barrels.Average(b=>b.WallThicknessMm);
            Plugin.Info($"[BARREL] {t.Name}: {t.Barrels.Count} barrel segment(s) tracked (avg wall ~{avgWall:0.0}mm)");
        }
    }

    private static double ReadBarrelWallThicknessMm(CannonBarrelSegment seg)
    {
        try
        {
            var bp=seg.BuiltBlueprint;
            if(bp!=null)
            {
                var segs=bp.Segments;
                if(segs!=null&&segs.Length>0)
                {
                    double sum=0;int n=0;
                    for(int i=0;i<segs.Length;i++)
                    {
                        var sb=segs[i];if(sb==null)continue;
                        double sMm=sb.StartThicknessMetres*1000.0;
                        double eMm=sb.EndThicknessMetres*1000.0;
                        if(sMm>0.5||eMm>0.5){sum+=0.5*(sMm+eMm);n++;}
                    }
                    if(n>0)return PenetrationHoleMath.BarrelWallThicknessMm(sum/n,sum/n,25.0);
                }
                return PenetrationHoleMath.BarrelWallThicknessMm(bp.StartThickness,bp.EndThickness,25.0);
            }
        }catch{}
        return 25.0;
    }

    private static double EstimateBarrelOuterRadiusM(MeshFilter f)
    {
        try
        {
            var m=f.sharedMesh;if(m==null)return 0.075;
            var sz=m.bounds.size;
            float sc=MeanScale(f.transform);
            float a=Mathf.Min(sz.x,Mathf.Min(sz.y,sz.z));
            float b=Mathf.Max(Mathf.Min(sz.x,sz.y),Mathf.Min(Mathf.Max(sz.x,sz.y),sz.z));
            double diam=0.5*(a+b)*sc;
            return Math.Clamp(diam*0.5,0.025,0.22);
        }catch{return 0.075;}
    }

    private bool EnsureBarrelAccel(Tracked t,BarrelEntry be,out V3[] verts,out int[] tris,out int ver,out TriAccel acc,out Func<int,bool>? ok)
    {
        verts=Array.Empty<V3>();tris=Array.Empty<int>();ver=0;acc=null!;ok=null;
        if(be.Filter==null||be.Filter.WasCollected)return false;
        if(barrelDents.TryGetValue((t.Root,be.Filter.Pointer),out var tg)&&tg.Mesh!=null)
        {
            verts=tg.Mesh.FlatBasis;tris=tg.Mesh.FlatTris;ver=tg.Mesh.TopologyVersion;acc=tg.Accel;
            if(tg.AppliedBroken.Count>0&&tg.Mesh.FlatTriCell!=null)
            {
                var tcl=tg.Mesh.FlatTriCell;var ab=tg.AppliedBroken;
                ok=ti=>!(ti<tcl.Length&&ab.Contains(tcl[ti]));
            }
            return true;
        }
        Mesh? m=null;
        try{m=be.Filter.sharedMesh;}catch{}
        if(m==null||m.vertexCount==0)return false;
        if(!m.isReadable)
        {
            if(!be.NonReadableWarned){be.NonReadableWarned=true;Plugin.Warn($"[BARREL] mesh '{m.name}' ({m.vertexCount} verts) is not readable; barrel deformation skipped.");}
            return false;
        }
        IntPtr mPtr=m.Pointer;
        if(be.OccAccel==null||be.OccMeshPtr!=mPtr||be.OccVerts==null||be.OccTris==null)
        {
            be.OccMeshPtr=mPtr;
            be.OccVerts=MeshOps.Verts(m);
            be.OccTris=MeshOps.Tris(m);
            be.OccAccel=new TriAccel();
        }
        verts=be.OccVerts;tris=be.OccTris;ver=0;acc=be.OccAccel;
        return true;
    }

    private DentTarget? EnsureBarrelTarget(Tracked t,BarrelEntry be)
    {
        if(be.Filter==null||be.Filter.WasCollected)return null;
        var key=(t.Root,be.Filter.Pointer);
        if(barrelDents.TryGetValue(key,out var existing)&&existing.Work!=null&&existing.Mesh!=null)return existing;
        Mesh? cur=null;
        try{cur=be.Filter.sharedMesh;}catch{}
        if(cur==null||cur.vertexCount==0)return null;
        if(!cur.isReadable)
        {
            if(!be.NonReadableWarned){be.NonReadableWarned=true;Plugin.Warn($"[BARREL] mesh '{cur.name}' ({cur.vertexCount} verts) is not readable; barrel deformation skipped.");}
            return null;
        }
        float sc=MeanScale(be.Filter.transform);
        double maxDepthLocal=Math.Min(0.08,Plugin.Instance.MaxDepthMm.Value/1000.0)/sc;
        var sm=MeshOps.FromUnityMesh(cur,null,null,maxDepthLocal,null);
        // Keep the original inward vectors through subdivision and later dents.
        // The rim and the inside face must meet at the same displaced vertices.
        double wall=Math.Min(be.OuterRadiusM*0.85,be.WallThicknessMm/1000)/sc;
        sm.ThickVec=sm.Normals.ConvertAll(n=>VM.Mul(VM.Norm(n,default),-wall));
        var work=MeshOps.Clone(cur,"PD_barrel_"+cur.name);
        var tg=new DentTarget
        {
            Name="barrel",BarrelShell=true,Filter=be.Filter,Rend=be.Rend,Original=cur,Base=cur,Work=work,Mesh=sm,
            Scale=sc,ThicknessMm=be.WallThicknessMm
        };
        be.Filter.sharedMesh=work;
        int kvuid=be.SegmentVuid!=0?be.SegmentVuid:be.CannonVuid;
        KeepFor(t.Root,kvuid,be.Filter,work,"barrel");
        barrelDents[key]=tg;
        return tg;
    }

    private void HandleBarrelKinetic(Tracked t,bool haveSeg,Vector3 seg0,Vector3 seg1,List<PathHit> path)
    {
        var p=Plugin.Instance;
        if(!p.BarrelDamageEnabled.Value||t.Barrels.Count==0)return;

        PathHit? directHit=null;
        for(int i=0;i<path.Count;i++)
        {
            var ph=path[i];
            if(t.BarrelVuids.Contains(ph.Vuid)){directHit=ph;break;}
            string cn=ClassName(ph.Comp);
            if(cn=="Cannon"||cn=="CannonBarrelSegment"){directHit=ph;break;}
        }

        if(directHit==null&&!haveSeg)return;

        Vector3 rayStart,rayEnd,dirW;
        int cal;float mass,speed;FragmentFlag flags;
        if(directHit!=null)
        {
            dirW=directHit.Dir.sqrMagnitude>1e-8f?directHit.Dir.normalized:Vector3.down;
            Vector3 anchor=IsFinite(directHit.End)?directHit.End:directHit.Spawn;
            rayStart=IsFinite(directHit.Spawn)&&(directHit.End-directHit.Spawn).sqrMagnitude>1e-4f
                ?directHit.Spawn-dirW*0.15f:anchor-dirW*0.40f;
            rayEnd=anchor+dirW*0.45f;
            cal=directHit.CalibreMm;mass=directHit.Mass;speed=directHit.Speed;flags=directHit.Flags;
        }
        else
        {
            var seg=seg1-seg0;float len=seg.magnitude;if(len<1e-4f)return;
            dirW=seg/len;
            rayStart=seg0-dirW*0.10f;
            rayEnd=seg1+dirW*0.20f;
            var p0=path.Count>0?path[0]:null;
            cal=p0?.CalibreMm??30;mass=p0?.Mass??0.5f;speed=p0?.Speed??800f;
            flags=p0?.Flags??FragmentFlag.Penetrated;
        }

        var delta=rayEnd-rayStart;
        float segLen=delta.magnitude;
        if(segLen<1e-4f)return;
        var segBounds=new Bounds((rayStart+rayEnd)*0.5f,new Vector3(Mathf.Abs(delta.x)+0.16f,Mathf.Abs(delta.y)+0.16f,Mathf.Abs(delta.z)+0.16f));

        double energy=DamageFormula.KineticMJ(mass,speed);
        bool penetrated=(flags&FragmentFlag.Penetrated)!=0;
        bool deflected=(flags&FragmentFlag.Deflected)!=0;
        bool embedded=(flags&FragmentFlag.Embedded)!=0;

        int hitsApplied=0;
        for(int bi=0;bi<t.Barrels.Count&&hitsApplied<2;bi++)
        {
            var be=t.Barrels[bi];
            if(be.Filter==null||be.Filter.WasCollected||be.Segment==null||be.Segment.WasCollected||IsBarrelDetached(t,be))continue;
            if(be.Rend!=null)
            {
                bool hitB=false;
                try{hitB=be.Rend.bounds.Intersects(segBounds);}catch{}
                if(!hitB)continue;
            }
            if(!EnsureBarrelAccel(t,be,out var ov,out var ot,out int over,out var oacc,out var ook))continue;

            var tf=be.Filter.transform;float sc=MeanScale(tf);
            var oL=tf.InverseTransformPoint(rayStart);
            var dL=tf.InverseTransformDirection(dirW).normalized;
            var shotDirL=VM.Norm(new V3(dL.x,dL.y,dL.z),new V3(0,0,1));
            var origV=new V3(oL.x,oL.y,oL.z);
            if(!oacc.RayFirst(ov,ot,over,origV,shotDirL,(segLen+0.15)/sc,ook,out double dist,out var faceNorm,out _))continue;

            var center=VM.Add(origV,VM.Mul(shotDirL,dist));
            var tg=EnsureBarrelTarget(t,be);
            if(tg==null||tg.Mesh==null)continue;

            bool shouldPunch=PenetrationHoleMath.ShouldPunchKineticHole(penetrated,deflected,embedded,cal,energy)
                ||(directHit==null&&!deflected&&energy>=0.04);

            if(shouldPunch&&p.PenetrationHolesEnabled.Value)
            {
                PunchBarrelHole(t,be,tg,center,faceNorm,shotDirL,cal,energy,isBlast:false,blastHoleRadiusM:0);
            }
            else if(p.DentEnabled.Value)
            {
                var style=deflected?DentStyle.Ricochet:embedded?DentStyle.Embedded:DentStyle.Kinetic;
                DentBarrel(t,be,tg,center,faceNorm,shotDirL,cal,energy,style,isBlast:false,blastDepthMm:0,blastRadiusM:0);
            }
            hitsApplied++;
        }
    }

    private void HandleBarrelBlast(BlastEvent e,double cal,double effBase,double moduleScale)
    {
        var p=Plugin.Instance;
        if(!p.BarrelDamageEnabled.Value||!p.BreakEnabled.Value)return;
        string kind=(e.Kind??"").Trim().ToLowerInvariant();
        if(kind is "era" or "aphe" or "heat")return;

        double reach=BlastMath.Reach(p.BlastRadiusPer100mm.Value,cal);
        if(reach<=0)return;
        double tntEq=BlastBreachMath.TntEquivalent(cal,e.EbHasData,e.EbPower);
        double destrFactor=p.BlastDestructionFactor.Value;
        double destrScale=BlastBreachMath.DestructionScale(destrFactor,tntEq);
        double barrelReach=reach*Math.Max(1.0,BlastBreachMath.BlastReachBoost(tntEq,destrFactor));
        double vehicleCutoffSq=(barrelReach+45.0)*(barrelReach+45.0);
        double contactBreachMm=BlastBreachMath.EffectiveBreachMm(e.Kind,cal,e.EbHasData,e.EbBreachMm,p.BreachMmAt100.Value)*destrScale;

        int severed=0;
        foreach(var t in tracked.Values)
        {
            if(t.Barrels.Count==0)continue;
            try{if((t.V.transform.position-e.Pos).sqrMagnitude>vehicleCutoffSq)continue;}catch{}

            for(int bi=0;bi<t.Barrels.Count;bi++)
            {
                var be=t.Barrels[bi];
                if(be.Filter==null||be.Filter.WasCollected||be.Segment==null||be.Segment.WasCollected||IsBarrelDetached(t,be))continue;
                if(be.Rend!=null)
                {
                    float bd=float.MaxValue;
                    try{bd=(be.Rend.bounds.ClosestPoint(e.Pos)-e.Pos).magnitude;}catch{}
                    if(bd>barrelReach+0.25f)continue;
                }
                if(!EnsureBarrelAccel(t,be,out var ov,out var ot,out int over,out var oacc,out var ook))continue;

                var tf=be.Filter.transform;float sc=MeanScale(tf);
                var bL=tf.InverseTransformPoint(e.Pos);
                var blastLocal=new V3(bL.x,bL.y,bL.z);
                if(!oacc.Closest(ov,ot,over,blastLocal,ook,out var center,out var faceNorm))continue;
                double actualDistM=VM.Len(VM.Sub(center,blastLocal))*sc;
                if(actualDistM>barrelReach)continue;
                var centerW=tf.TransformPoint(new Vector3(center.X,center.Y,center.Z));
                if(actualDistM>0.08&&IsBlastOccluded(t,be.SegmentVuid,e.Pos,centerW))continue;

                double capMm=BlastBreachMath.BreachCapacityAtDistanceMm(contactBreachMm,cal,actualDistM,tntEq,destrFactor);
                var pushDirL=VM.Norm(VM.Sub(center,blastLocal),new V3(0,-1,0));
                if(VM.Len(VM.Sub(center,blastLocal))*sc<0.02)
                {
                    var pw=BlastPushDir(e);
                    var pl=tf.InverseTransformDirection(pw).normalized;
                    pushDirL=VM.Norm(new V3(pl.x,pl.y,pl.z),new V3(0,-1,0));
                }

                if(capMm>=be.WallThicknessMm)
                {
                    var tg=EnsureBarrelTarget(t,be);if(tg==null)continue;
                    double rHole=BlastBreachMath.BreachHoleRadiusM(capMm,be.WallThicknessMm,cal,Math.Min(p.BlastHoleMaxRadiusM.Value,Math.Max(0.22,be.OuterRadiusM*1.8)),tntEq,destrFactor);
                    rHole=Math.Min(rHole,CannonMountMath.GashRadius(be.OuterRadiusM,actualDistM));
                    double cut=PunchBarrelHole(t,be,tg,center,faceNorm,pushDirL,(int)Math.Round(cal),0,isBlast:true,blastHoleRadiusM:rHole);
                    if(cut<=0&&p.DentEnabled.Value)
                        DentBarrel(t,be,tg,center,faceNorm,pushDirL,(int)Math.Round(cal),0,DentStyle.Blast,true,Math.Min(15,be.WallThicknessMm*0.4),rHole);
                    if(cut>0&&p.CannonDetachEnabled.Value&&severed<CannonMountMath.MaxCannonsPerBlast)
                    {
                        double dmg=CannonMountMath.CannonBlastDamage(effBase,cal,actualDistM,p.BlastRadiusPer100mm.Value,p.MinCalibreMm.Value,moduleScale);
                        if(TrySeverBarrel(t,be,e.Pos,actualDistM,cut,dmg))severed++;
                    }
                }
                else if(p.DentEnabled.Value)
                {
                    double rawDmg=BlastMath.Damage(p.BlastBase.Value,cal,actualDistM,p.BlastRadiusPer100mm.Value,p.MinCalibreMm.Value);
                    if(rawDmg<=0)continue;
                    double depthMm=BlastBreachMath.RealisticBlastDentDepthMm(rawDmg,be.WallThicknessMm,p.BlastStrengthPerMm.Value,p.DefaultPlateStrength.Value,1.0,Math.Min(40.0,p.BlastMaxDepthMm.Value),out _);
                    if(depthMm<2.0)continue;
                    var tg=EnsureBarrelTarget(t,be);if(tg==null)continue;
                    double rDent=Math.Clamp(DentMath.BlastRadiusM(BlastMath.Radius(p.BlastRadiusPer100mm.Value,cal),p.BlastRadiusFactor.Value),0.05,0.22);
                    DentBarrel(t,be,tg,center,faceNorm,pushDirL,(int)Math.Round(cal),0,DentStyle.Blast,isBlast:true,blastDepthMm:depthMm,blastRadiusM:rDent);
                }
            }
        }
    }

    private double PunchBarrelHole(Tracked t,BarrelEntry be,DentTarget tg,V3 center,V3 faceNormal,V3 shotDirL,int cal,double energyMJ,bool isBlast,double blastHoleRadiusM)
    {
        var sw=Stopwatch.StartNew();
        var p=Plugin.Instance;
        var sm=tg.Mesh!;
        var tf=be.Filter.transform;float sc=tg.Scale;

        double maxBarrelR=Math.Max(0.055,be.OuterRadiusM*0.92);
        double rHoleM=isBlast
            ?Math.Min(blastHoleRadiusM,maxBarrelR)
            :Math.Min(maxBarrelR,PenetrationHoleMath.ComputeHoleRadiusM(cal,energyMJ,be.WallThicknessMm,isExit:false,scale:p.PenetrationHoleScale.Value));
        double rHoleLocal=rHoleM/sc;

        // Measure full cylinder chord along shotDirL so kinetic shots punch clean through both sides of the barrel tube.
        double channelFrontM=Math.Max(0.18,be.OuterRadiusM*2.4+0.06);
        if(isBlast)shotDirL=VM.Norm(DentMath.Orient(faceNormal,shotDirL),shotDirL);
        else if(tg.Accel.RayFarthest(sm.FlatBasis,sm.FlatTris,sm.TopologyVersion,VM.Add(center,VM.Mul(shotDirL,0.003/sc)),shotDirL,0.65/sc,null,out double chord,out _))
            channelFrontM=Math.Clamp(chord*sc+0.05,0.08,0.55);
        double frontLocal=(isBlast?CannonMountMath.GashDepth(be.OuterRadiusM,be.WallThicknessMm/1000):channelFrontM)/sc;

        // Grazing hits can reverse the chosen normal. Use the same short reach on
        // either side of the nearest surface so the cut still meets the curved wall.
        double backLocal=isBlast?frontLocal:0.05/sc;
        double coreEdgeLocal=PenetrationHoleMath.ComputeSubdivCoreEdgeM(rHoleLocal,p.SubdivCoreEdgeM.Value/sc);
        double outerEdgeLocal=Math.Max(coreEdgeLocal*2.0,Math.Min(0.045/sc,rHoleLocal*1.6));
        double raggedAmp=isBlast?0.10:0.06;
        double curlDepthLocal=(isBlast?Math.Min(0.009,rHoleM*0.16):0.0)/sc;
        double curlWidthLocal=Math.Min(0.060,rHoleM*1.35)/sc;
        var blastLocal=VM.Sub(center,VM.Mul(shotDirL,0.18/sc));

        int holeId=HoleMath.HoleIdBase+(++holeSeq);
        uint seed=unchecked((uint)(be.SegmentVuid!=0?be.SegmentVuid:be.CannonVuid)*7919u+(uint)holeSeq*2654435761u);

        Func<int,bool>? isBrk=tg.AppliedBroken.Count>0?c=>tg.AppliedBroken.Contains(c):null;
        if(p.SubdivEnabled.Value)
        {
            double rSub=rHoleLocal*(isBlast?1.20:1.90)+curlWidthLocal*0.5;
            var midCenter=VM.Add(center,VM.Mul(shotDirL,(frontLocal-backLocal)*0.5));
            double halfLen=(frontLocal+backLocal)*0.5+0.03/sc;
            int passes=sm.Basis.Count<1200?9:8;
            int added=LocalSubdiv.RefineGraded(sm,midCenter,rSub,shotDirL,halfLen,outerEdgeLocal,coreEdgeLocal,passes,p.SubdivMaxVertices.Value,PlateSide.Whole,isBrk);
            if(added>0)tg.Accel.Invalidate();
        }

        int punched=HolePunch.PunchChannel(sm,center,shotDirL,rHoleLocal,backLocal,frontLocal,raggedAmp,PlateSide.Whole,holeId,tg.AppliedBroken,seed,out int remTris,out int totTris);
        if(punched==0)
            punched=HolePunch.PunchChannel(sm,center,shotDirL,rHoleLocal*1.32,backLocal,frontLocal,0.0,PlateSide.Whole,holeId,tg.AppliedBroken,seed,out remTris,out totTris);
        if(punched==0)
        {
            DLine($"[BARREL] no new cut cal={cal}mm blast={isBlast} R={rHoleM:0.000}m");
            return 0;
        }

        tg.AppliedBroken.Add(holeId);
        sm.Alive=new List<bool>(CellMask.AliveVertices(sm.FlatBasis.Length,sm.FlatTris,sm.FlatTriCell!,c=>tg.AppliedBroken.Contains(c)));
        var movedVerts=new List<int>(64);
        if(!isBlast)HolePunch.SnapBoundaryToCircle(sm,center,shotDirL,rHoleLocal,raggedAmp,holeId,tg.AppliedBroken,seed,Math.Max(rHoleLocal*0.65,coreEdgeLocal*1.6),movedVerts);
        if(curlDepthLocal>0&&curlWidthLocal>0)
            TearCurl.Apply(sm,new HashSet<int>{holeId},c=>tg.AppliedBroken.Contains(c),blastLocal,curlDepthLocal,curlWidthLocal,be.WallThicknessMm/1000.0,sm.MaxDepthM,seed,movedVerts);
        if(movedVerts.Count>0)
            SmartNormals.Compute(sm,movedVerts,p.SmoothAngleDeg.Value,c=>tg.AppliedBroken.Contains(c));

        MeshOps.Upload(tg,true);
        tg.Accel.Invalidate();

        if(p.HideDecalsOnHoles.Value)
        {
            var hitW=tf.TransformPoint(new Vector3(center.X,center.Y,center.Z));
            double hideR=Math.Max(rHoleM*2.2,0.12);
            var rootGo=t.V.gameObject;
            HideImpactMarksNear(rootGo,hitW,hideR);
            QueueHoleDecalSweep(rootGo,hitW,hideR);
        }

        sw.Stop();
        Plugin.Info($"[BARREL] {(isBlast?"blast":"kinetic")} hole: cal={cal}mm{(isBlast?"":$" E={energyMJ:0.00}MJ")} R={rHoleM:0.000}m wall={be.WallThicknessMm:0.0}mm rim={tg.HasRimCaps} punched={punched} tris rem={remTris}/{totTris} ms={sw.Elapsed.TotalMilliseconds:0.0}");
        return rHoleM;
    }

    private void DentBarrel(Tracked t,BarrelEntry be,DentTarget tg,V3 center,V3 faceNormal,V3 shotDirL,int cal,double energyMJ,DentStyle style,bool isBlast,double blastDepthMm,double blastRadiusM)
    {
        var p=Plugin.Instance;
        var sm=tg.Mesh!;
        float sc=tg.Scale;
        var normal=DentMath.Orient(faceNormal,shotDirL);

        double depthMm=isBlast?blastDepthMm:Math.Min(28.0,DentMath.KineticDepthMm(p.KineticDepthMm.Value,energyMJ,be.WallThicknessMm,style,1.0));
        double radiusM=isBlast?blastRadiusM:Math.Clamp(DentMath.KineticRadiusM(p.KineticRadiusM.Value,cal,energyMJ,style)*0.65,0.04,0.16);
        if(depthMm<1.0)return;

        double radiusLocal=radiusM/sc;
        double depthLocal=depthMm/1000.0/sc;
        double thickLocal=be.WallThicknessMm/1000.0/sc;
        uint seed=unchecked((uint)(be.SegmentVuid!=0?be.SegmentVuid:be.CannonVuid)*7919u+(uint)(++dentSeq)*2654435761u);
        double reach=isBlast?Math.Min(DentMath.NormalReach(radiusLocal),be.OuterRadiusM/sc):DentMath.NormalReach(radiusLocal);
        var ev=new DentEvent(center,normal,depthLocal,radiusLocal,PlateSide.Whole,style,shotDirL,thickLocal,p.CraterLipRatio.Value,p.BlastBuckling.Value,seed,reach);

        bool topoChanged=false;
        Func<int,bool>? isBrk=tg.AppliedBroken.Count>0?c=>tg.AppliedBroken.Contains(c):null;
        if(p.SubdivEnabled.Value)
        {
            SubdivStretch(ev,out var sDir,out double sLen);
            int added=LocalSubdiv.RefineGraded(sm,center,radiusLocal,normal,reach,Math.Min(0.035/sc,p.SubdivTargetEdgeM.Value/sc),Math.Min(0.016/sc,p.SubdivCoreEdgeM.Value/sc),p.SubdivMaxPasses.Value,p.SubdivMaxVertices.Value,PlateSide.Whole,isBrk,sDir,sLen);
            if(added>0){topoChanged=true;tg.Accel.Invalidate();}
        }

        var movedVerts=new List<int>(64);
        int moved=DentField.ApplyRich(ev,sm,movedVerts);
        if(moved>0)
        {
            SmartNormals.Compute(sm,movedVerts,p.SmoothAngleDeg.Value,isBrk);
            MeshOps.Upload(tg,topoChanged);
            DLine($"[BARREL] {(isBlast?"blast":"kinetic")} dent ({style}): cal={cal}mm depth={depthMm:0.0}mm R={radiusM:0.000}m verts={moved}");
        }
    }

    private int DisposeBarrelDents(Func<long,bool> pickRoot)
    {
        int n=0;
        foreach(var key in barrelDents.Keys.Where(k=>pickRoot(k.Root)).ToArray())
        {
            var tg=barrelDents[key];
            try{if(tg.Filter!=null&&!tg.Filter.WasCollected&&tg.Original!=null)tg.Filter.sharedMesh=tg.Original;}catch{}
            try{if(tg.Work!=null){Object.Destroy(tg.Work);n++;}}catch{}
            tg.Work=null;tg.Mesh=null;tg.VertBuf=null;tg.NormBuf=null;tg.TanBuf=null;
            barrelDents.Remove(key);
        }
        return n;
    }
}
