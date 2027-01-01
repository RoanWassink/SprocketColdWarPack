using BepInEx;
using HarmonyLib;
using Sprocket.DamageModelling;
namespace SprocketExpandedBallistics;
internal sealed class ShellImpactContext
{
    internal string ProfileId = "";
    internal string ThreatClass {get;init;} = "unknown";
    internal ShellProfile? Profile;
    internal ImpactGeometry? Geometry;
    internal ArmourCatalogueSnapshot? ArmourSnapshot;
    internal SprocketExpandedBallistics.ExperimentalArmour.ExperimentalArmourCatalogue? Experimental;
    internal string Behavior => Profile is {} profile ? ShellBalance.ImpactBehavior(profile) : ProfileId;
    internal bool ChemicalInitialized;
    internal bool ChemicalVisualPlayed;
    internal readonly HashSet<IntPtr> PayloadBursts = new();
    internal readonly Dictionary<IntPtr,int> HeatBurstCounts = new();
    internal readonly Dictionary<IntPtr,ApheShotState> ApheStates = new();
    internal ApheShotState GetApheState(IntPtr sim)=>ApheStates.TryGetValue(sim,out var state)?state:ApheStates[sim]=new();
    internal readonly SpacedKineticGate SpacedKineticShots = new();
    internal readonly HashSet<IntPtr> CapStripped = new();
    internal readonly Dictionary<IntPtr,ChemicalLayers> Layers = new();
    internal readonly ChemicalDiagnosticLedger ChemicalDiagnostics = new();
    internal float GunDiameter;
    internal string? FiringEra;
    internal double ChemicalBudget;
    internal bool LiveImpact;
    internal EraCells? SharedPreviewCells;
    internal bool ExplosionPending;
    internal UnityEngine.Vector3 ExplosionPosition;
    internal readonly List<UnityEngine.Vector3> ArmourExplosions=new();
    internal readonly List<PlacedEraActivation> PlacedActivations=new();
    internal bool ArmourEffectPlaying;
    internal bool HeshLogged; // 0.22.78 HESH
}
[HarmonyPatch]
internal static class RuntimeSpall
{
    internal static SpallSettings Settings = new();
    internal static HeshSettings Hesh=HeshSettings.Default; // 0.22.78 HESH
    internal static HeSettings He=HeSettings.Default; // 0.22.86 HE
    internal static ApheSettings Aphe=ApheSettings.Default; // 0.22.104 APHE
    private static ApheSettings EffectiveAphe(ShellImpactContext context)=>ApheRules.Effective(context.Profile,Aphe);
    [ThreadStatic] internal static ShellImpactContext? Impact;
    [ThreadStatic] private static UnityEngine.Vector3? apheAxis;
    [ThreadStatic] private static bool apheExtraBurst;
    [ThreadStatic] private static PenetrationSimulation? layerSimulation;
    [ThreadStatic] private static short layerFragment;
    [ThreadStatic] private static CompoundStructure? layerStructure;
    [ThreadStatic] private static PenetrationSimulation? obliquityArmedSimulation;
    private static int chemicalDiagnosticBudget=80;
    private static int apheProbeWarnings;
    // 0.22.22: the simulation of the fragment now being simulated (set for every impact with a context, unlike layerSimulation),
    // the gap ledger of the current Penetrate call, and the ricochet bookkeeping (chain weight per fragment, children that still owe a thin-gap check).
    [ThreadStatic] private static PenetrationSimulation? activeSimulation;
    [ThreadStatic] private static SpallGapLedger? gapLedger;
    [ThreadStatic] private static Dictionary<(IntPtr,int),int>? ricochetCounts;
    [ThreadStatic] private static HashSet<(IntPtr,int)>? thinGapChildren;
    private static SpallGapLedger GapLedger=>gapLedger??=new();
    private static Dictionary<(IntPtr,int),int> RicochetCounts=>ricochetCounts??=new();
    private static HashSet<(IntPtr,int)> ThinGapChildren=>thinGapChildren??=new();
    private static void ResetShotState(){gapLedger?.Clear();ricochetCounts?.Clear();thinGapChildren?.Clear();}
    private readonly record struct LayerScope(PenetrationSimulation? Simulation,short Index,CompoundStructure? Structure,
        PenetrationSimulation? PreviousArmedSimulation=null,PenetrationSimulation? ChemicalSimulation=null,float? OriginalObliquity=null,
        int RicochetBefore=-1,FragmentFlag RicochetPreFlags=FragmentFlag.None,
        PenetrationSimulation? PreviousActive=null,UnityEngine.Vector3 RicochetPreDirection=default,
        bool ApheTrackOriginal=false,short AphePreMaterial=-1,int ApheCountBefore=0,double ApheAirNextEnterM=double.PositiveInfinity);
    [HarmonyPrefix,HarmonyPatch(typeof(CompoundStructure),nameof(CompoundStructure.SimulateFragment))]
    private static bool BeginLayer(CompoundStructure __instance,PenetrationSimulation sim,short index,out LayerScope __state)
    {
        var previousArmed=obliquityArmedSimulation;
        __state=new(layerSimulation,layerFragment,layerStructure,previousArmed,PreviousActive:activeSimulation);
        activeSimulation=sim;
        var impactContext=Impact;
        if(impactContext is {Behavior:"aphe"}&&index>=0&&index<sim.FragmentCount)
        {
            var f=sim.fragments[index];
            if((f.flags&FragmentFlag.OriginalPenetrator)!=0&&(f.flags&(FragmentFlag.Killed|FragmentFlag.Evaluated))==0)
            {
                var apheState=impactContext.GetApheState(sim.Pointer);
                apheState.PendingBlockRhaMm=0;
                if(f.materialIndex<0&&apheState.FuseArmed&&!apheState.Detonated)
                {
                    var aphe=EffectiveAphe(impactContext);
                    MeasureApheAirAhead(__instance,sim,f,out var nextEnterM,out var nextIsArmour,out var maxExitM);
                    var decision=ApheRules.DecideAirStep(apheState.RemainingDelayM,nextEnterM,nextIsArmour,maxExitM,Settings.MinSpallGapMm,aphe,apheState.JustArmed);
                    if(decision.Action==ApheAirAction.Detonate&&SpawnApheDetonation(sim,index,f,decision.OffsetMeters,decision.Reason,apheState,impactContext))
                    {
                        f=sim.fragments[index];
                        f.travelDistance=(float)decision.OffsetMeters;
                        f.flags|=FragmentFlag.Penetrated;
                        f.hitStructureIndex=-1;
                        sim.fragments[index]=f;
                        return false;
                    }
                    __state=__state with {ApheTrackOriginal=true,AphePreMaterial=f.materialIndex,ApheCountBefore=sim.FragmentCount,ApheAirNextEnterM=nextEnterM};
                }
                else if(!apheState.Detonated)
                {
                    __state=__state with {ApheTrackOriginal=true,AphePreMaterial=f.materialIndex,ApheCountBefore=sim.FragmentCount,ApheAirNextEnterM=double.PositiveInfinity};
                }
            }
        }
        if(BeginObliquity(sim,index,out var originalObliquity))
        {
            __state=__state with {ChemicalSimulation=sim,OriginalObliquity=originalObliquity};
            obliquityArmedSimulation=sim;
        }
        layerStructure=__instance;
        layerSimulation=SpallBalance.FollowsLayers(Impact?.Profile) ? sim : null;
        layerFragment=index;
        try
        {
            var rules=Settings.FragmentRicochet??FragmentRicochetSettings.Default;
            if(Impact is {} context&&FragmentRicochetModel.Applies(rules,true,context.Behavior,context.Profile?.EffectiveKineticKind)&&index>=0&&index<sim.FragmentCount)
            {
                var fragment=sim.fragments[index];
                if((rules.AffectsOriginal||(fragment.flags&FragmentFlag.OriginalPenetrator)==0)&&(fragment.flags&FragmentFlag.Killed)==0)
                    __state=__state with {RicochetBefore=sim.FragmentCount,RicochetPreFlags=fragment.flags,RicochetPreDirection=fragment.direction};
            }
        }
        catch(Exception){/* Fragment ricochet is optional and never changes the native call. */}
        return true;
    }
    [HarmonyFinalizer,HarmonyPatch(typeof(CompoundStructure),nameof(CompoundStructure.SimulateFragment))]
    private static void EndLayer(LayerScope __state,PenetrationSimulation sim,short index,Exception? __exception)
    {
        try { if(__state.ChemicalSimulation is {} chemical&&__state.OriginalObliquity is float original)RestoreObliquity(chemical,original); }
        finally { obliquityArmedSimulation=__state.PreviousArmedSimulation;layerSimulation=__state.Simulation;layerFragment=__state.Index;layerStructure=__state.Structure;activeSimulation=__state.PreviousActive; }
        if(__state.ApheTrackOriginal&&__exception==null)
        {
            try{AfterApheOriginal(sim,index,__state);}
            catch(Exception ex){if(apheProbeWarnings++<3)Plugin.ModLog.LogWarning("[APHE] Post-step update unavailable: "+ex.Message);}
        }
        if(__state.RicochetBefore>=0&&__exception==null)
        {
            try{FragmentRicochet(sim,index,__state.RicochetBefore,__state.RicochetPreFlags,__state.RicochetPreDirection);}
            catch(Exception ex){if(ricochetWarnings++<3)Plugin.ModLog.LogWarning("[Spall] Fragment ricochet unavailable: "+ex.Message);}
        }
    }
    // 0.22.107 APHE: probes exact open Air space along an armed shell's trajectory so detonation always spawns
    // strictly inside empty Air (0 < offset < nextEnterM) and never inside a solid wall or module.
    private static void MeasureApheAirAhead(CompoundStructure structure,PenetrationSimulation sim,Fragment frag,
        out double nextEnterM,out bool nextIsArmour,out double maxExitM)
    {
        nextEnterM=double.PositiveInfinity;nextIsArmour=false;maxExitM=double.PositiveInfinity;
        try
        {
            var hitBuffer=CompoundStructure.HitBuffer;
            if(hitBuffer==null||hitBuffer.Length==0)return;
            var dir=frag.direction.sqrMagnitude>1e-6f?frag.direction.normalized:UnityEngine.Vector3.forward;
            var count=structure.GetAllIntersections(frag.spawnPoint,dir,float.PositiveInfinity,hitBuffer);
            if(count<=0)return;
            var n=Math.Min(count,hitBuffer.Length);
            var objects=sim.objects;
            var materials=structure.materials;
            double bestEnter=double.PositiveInfinity,furthestHit=-1;
            bool bestIsArmour=false;
            for(int i=0;i<n;i++)
            {
                var hit=hitBuffer[i];
                if(!float.IsFinite(hit.distance)||hit.distance<0f)continue;
                if(hit.objectIndex<0||hit.objectIndex>=objects.Length)continue;
                var matIdx=objects[hit.objectIndex].materialIndex;
                if(matIdx<0)continue;
                var d=(double)hit.distance;
                if(d>furthestHit)furthestHit=d;
                if((hit.flags&IntersectionFlags.Enter)!=0&&d<bestEnter)
                {
                    bestEnter=d;
                    bestIsArmour=materials!=null&&matIdx<materials.Length&&materials[matIdx].rhaFactor>=0.30f;
                }
            }
            nextEnterM=bestEnter;
            nextIsArmour=bestIsArmour;
            if(furthestHit>=0)maxExitM=furthestHit;
        }
        catch(Exception ex){if(apheProbeWarnings++<3)Plugin.ModLog.LogWarning("[APHE] Forward air probe unavailable: "+ex.Message);}
    }
    private static void AfterApheOriginal(PenetrationSimulation sim,short index,LayerScope scope)
    {
        var context=Impact;
        if(context is not {Behavior:"aphe"}||index<0||index>=sim.FragmentCount)return;
        var state=context.GetApheState(sim.Pointer);
        if(state.Detonated)return;
        var aphe=EffectiveAphe(context);
        var f=sim.fragments[index];
        bool deflectedAncestor=scope.AphePreMaterial>=0&&ApheRules.HasDeflectedSolidAncestor(f.parentIndex,
            idx=>idx>=0&&idx<sim.FragmentCount ? (sim.fragments[idx].parentIndex,sim.fragments[idx].materialIndex,(ushort)sim.fragments[idx].flags) : null);
        var pendingRha=state.PendingBlockRhaMm;
        state.PendingBlockRhaMm=0;
        if(pendingRha>0&&ApheRules.ShouldCommitBlockRha((ushort)f.flags,deflectedAncestor))
            state.AccumulatedRhaMm+=pendingRha;
        if(!state.FuseArmed)
        {
            if(scope.AphePreMaterial>=0)
            {
                bool exitedToAir=false;
                for(int i=scope.ApheCountBefore;i<sim.FragmentCount;i++)
                {
                    var c=sim.fragments[i];
                    if(c.parentIndex==index
                        &&(c.flags&FragmentFlag.OriginalPenetrator)!=0
                        &&(c.flags&(FragmentFlag.Killed|FragmentFlag.Embedded|FragmentFlag.Deflected))==0
                        &&c.materialIndex<0)
                    {exitedToAir=true;break;}
                }
                if(ApheRules.CanArmFuseOnSolidExit(scope.AphePreMaterial,(ushort)f.flags,deflectedAncestor,exitedToAir,state.AccumulatedRhaMm,aphe))
                {
                    state.FuseArmed=true;
                    state.RemainingDelayM=Math.Max(0,aphe.FuseDelayMeters);
                    state.AirTravelSinceArmedM=0;
                    state.JustArmed=true;
                    if(ReleaseDiagnostics.Enabled)
                        Plugin.ModLog.LogInfo($"[APHE] Fuse armed after {state.AccumulatedRhaMm:0.0} mm RHA (>= {aphe.FuseSensitivityRhaMm:0.#} mm); delay={state.RemainingDelayM:0.00} m");
                }
            }
            return;
        }
        var travelled=float.IsFinite(f.travelDistance)&&f.travelDistance>0?(double)f.travelDistance:0;
        if(travelled>0)
        {
            state.RemainingDelayM=Math.Max(0,state.RemainingDelayM-travelled);
            if(scope.AphePreMaterial<0)
            {
                state.AirTravelSinceArmedM+=travelled;
                if(state.AirTravelSinceArmedM>=0.06)state.JustArmed=false;
            }
        }
        if(aphe.DetonateOnStop&&scope.AphePreMaterial<0&&(f.flags&FragmentFlag.ModelExit)==0&&(f.flags&FragmentFlag.Killed)==0)
        {
            bool hasLiveOriginalChild=false;
            for(int i=scope.ApheCountBefore;i<sim.FragmentCount;i++)
            {
                var c=sim.fragments[i];
                if(c.parentIndex==index
                    &&(c.flags&FragmentFlag.OriginalPenetrator)!=0
                    &&(c.flags&(FragmentFlag.Killed|FragmentFlag.Embedded))==0)
                {hasLiveOriginalChild=true;break;}
            }
            if(!hasLiveOriginalChild)
            {
                var stopOffset=ApheRules.StopDetonationOffset(travelled,scope.ApheAirNextEnterM);
                if(stopOffset>0)SpawnApheDetonation(sim,index,f,stopOffset,"stopped-interior",state,context);
            }
        }
    }
    // 0.22.107 APHE: spawns true Air-space detonation fragments (materialIndex=-1, depthLookup=null,
    // projectileProfileIndex=0 AP steel, flags=PenetrationPrecomputed) in a uniform 360-degree Fibonacci sphere
    // combined with residual shell velocity. Native SimulateFragment then runs every splinter cleanly through Air.
    private static bool SpawnApheDetonation(PenetrationSimulation sim,short parentIndex,Fragment parent,
        double detOffsetM,string reason,ApheShotState state,ShellImpactContext context)
    {
        try
        {
            var aphe=EffectiveAphe(context);
            var calibre=context.GunDiameter>0?context.GunDiameter*1000.0:parent.diameter*1000.0;
            var tuning=Settings.ApheSpallMultiplier/4.0;
            var plan=ApheRules.Plan(calibre,tuning,aphe,context.Geometry?.MassKg);
            var batches=ApheRules.BatchCounts(plan.TotalCount);
            var axis=parent.direction.sqrMagnitude>1e-6f?parent.direction.normalized:UnityEngine.Vector3.forward;
            var detPoint=parent.spawnPoint+axis*(float)detOffsetM;
            var helper=Math.Abs(axis.y)<0.9f?UnityEngine.Vector3.up:UnityEngine.Vector3.right;
            var tangent=UnityEngine.Vector3.Cross(helper,axis).normalized;
            var bitangent=UnityEngine.Vector3.Cross(axis,tangent);
            var shellSpeed=float.IsFinite(parent.speed)&&parent.speed>0?(double)parent.speed:0.0;
            var azimuthPhase=System.Random.Shared.NextDouble()*Math.PI*2.0;
            var countBefore=sim.FragmentCount;
            var shrapnelEnd=countBefore;
            var termIdx=-1;
            var prevExtra=apheExtraBurst;var prevAxis=apheAxis;
            apheExtraBurst=true;apheAxis=null;
            try
            {
                var pathIdx=(byte)Math.Min(254,parent.pathIndex+1);
                foreach(var batchCount in batches)
                {
                    var burst=new CompoundStructure.SpallSpawnBurst
                    {
                        volume=(float)(plan.TotalVolumeM3*batchCount/plan.TotalCount),
                        density=(float)ApheRules.SteelDensity,
                        speed=(float)plan.FragmentSpeedMetersPerSecond,
                        spread=0f,
                        spallFactor=1f,
                        crossectionalArea=batchCount,
                        direction=axis,
                        planeNormal=UnityEngine.Vector3.zero,
                        spawnPoint=detPoint,
                        depthLookup=null,
                        materialIndex=-1,
                        parentIndex=parentIndex,
                        pathIndex=pathIdx
                    };
                    CompoundStructure.CreateSpallBurst(sim,ref burst);
                }
                shrapnelEnd=sim.FragmentCount;
                if(shrapnelEnd>countBefore)
                {
                    // 0.22.108: append one invisible zero-length terminal OriginalPenetrator (Killed) at the end of
                    // sim.fragments so PenetrationSimulation.FinalOriginalPenetrator has PenetrationFragmentFlag.Killed (0x20),
                    // making ArmourPiercingProjectileFunction.HitDamageModel destroy the physical projectile immediately
                    // while leaving the detonating Air segment (#parentIndex) green/visible in the Armour Simulator.
                    var termBurst=new CompoundStructure.SpallSpawnBurst
                    {
                        volume=(float)(plan.TotalVolumeM3/plan.TotalCount),
                        density=(float)ApheRules.SteelDensity,
                        speed=(float)plan.FragmentSpeedMetersPerSecond,
                        spread=0f,
                        spallFactor=1f,
                        crossectionalArea=1f,
                        direction=axis,
                        planeNormal=UnityEngine.Vector3.zero,
                        spawnPoint=detPoint,
                        depthLookup=null,
                        materialIndex=-1,
                        parentIndex=parentIndex,
                        pathIndex=pathIdx
                    };
                    CompoundStructure.CreateSpallBurst(sim,ref termBurst);
                    if(sim.FragmentCount>shrapnelEnd)termIdx=shrapnelEnd;
                }
            }
            finally{apheExtraBurst=prevExtra;apheAxis=prevAxis;}
            var spawned=shrapnelEnd-countBefore;
            if(spawned<=0)return false;
            for(int i=0;i<spawned;i++)
            {
                var idx=countBefore+i;
                var local=ApheRules.FibonacciSphereDirection(i,spawned,aphe.ConeHalfAngleDegrees,azimuthPhase);
                var (velDir,velSpeed)=ApheRules.CombineVelocity(local,plan.FragmentSpeedMetersPerSecond,shellSpeed,aphe.ForwardMomentumBlend);
                var worldDir=(axis*velDir.Z+tangent*velDir.X+bitangent*velDir.Y).normalized;
                var frag=sim.fragments[idx];
                var pieceMass=ApheRules.PieceMass(plan,i,spawned);
                frag.mass=(float)pieceMass;
                frag.diameter=(float)Math.Cbrt(6*pieceMass/(Math.PI*ApheRules.SteelDensity));
                frag.spawnPoint=detPoint;
                frag.direction=worldDir;
                frag.speed=velSpeed;
                frag.materialIndex=-1;
                frag.depthLookup=null;
                frag.projectileProfileIndex=0;
                frag.flags=FragmentFlag.PenetrationPrecomputed;
                sim.fragments[idx]=frag;
            }
            if(termIdx>=0&&termIdx<sim.FragmentCount)
            {
                var term=sim.fragments[termIdx];
                term.spawnPoint=detPoint;
                term.direction=axis;
                term.speed=0f;
                term.travelDistance=0f;
                term.materialIndex=-1;
                term.depthLookup=null;
                term.projectileProfileIndex=0;
                term.parentIndex=parentIndex;
                term.hitStructureIndex=-1;
                term.flags=FragmentFlag.OriginalPenetrator|FragmentFlag.Penetrated|FragmentFlag.Killed;
                sim.fragments[termIdx]=term;
            }
            else
            {
                var p=sim.fragments[parentIndex];
                p.speed=0f;
                p.flags|=FragmentFlag.Killed;
                sim.fragments[parentIndex]=p;
            }
            state.Detonated=true;
            state.DetonationFragments=spawned;
            state.DetonationOffsetM=detOffsetM;
            context.PayloadBursts.Add(sim.Pointer);
            if(context.LiveImpact&&!context.ExplosionPending)
            {
                context.ExplosionPosition=sim.SimToWorldSpacePoint(detPoint);
                context.ExplosionPending=true;
            }
            if(context.LiveImpact)
            {
                RuntimeDamageFeed.RecordArmourInteraction(sim,parentIndex,"materialNote",
                    ApheRules.DetonationReportText(reason,state.AccumulatedRhaMm,detOffsetM,spawned));
            }
            if(ReleaseDiagnostics.Enabled)
            {
                Plugin.ModLog.LogInfo($"[APHE detonation] reason={reason} rha={state.AccumulatedRhaMm:0.0}mm offset={detOffsetM:0.00}m shellSpeed={shellSpeed:0}m/s totalCount={spawned} ({batches.Length}x) mass={plan.TotalMassKg:0.00}kg blastSpeed={plan.FragmentSpeedMetersPerSecond:0}m/s");
                var sampleFrag=sim.fragments[countBefore];
                var pen0Mm=sampleFrag.projectileProfileIndex<sim.projectileProfiles.Length
                    ?sampleFrag.GetBasePenetration(sim.projectileProfiles[sampleFrag.projectileProfileIndex].penetratorConstant)*1000f:0f;
                Plugin.ModLog.LogInfo($"[APHE sample] spawned={spawned} firstFrag diam={sampleFrag.diameter*1000:0.0}mm mass={sampleFrag.mass*1000:0}g speed={sampleFrag.speed:0}m/s mat={sampleFrag.materialIndex} profile={sampleFrag.projectileProfileIndex} flags={sampleFrag.flags} pen0={pen0Mm:0.0}mm");
            }
            return true;
        }
        catch(Exception ex)
        {
            Plugin.ModLog.LogWarning("[APHE] Detonation skipped: "+ex.Message);
            return false;
        }
    }
    private static int ricochetWarnings;
    private static bool probeChild,probeInPlace,probeEmbedded,probeGapKill,probeGapSuppress;
    // 0.22.17 point 7 + 0.22.22: children that a ricocheting non-original fragment spawned in this very call carry
    // sqrt(1-loss) of its speed; beyond the maximum number of ricochets they are killed. A ricochet at a grazing incidence
    // counts double (FragmentRicochetModel.Weight). A ricochet that made no child (in place, Deflected and not Embedded) is scaled and counted the
    // same way, through the per-shot side table RicochetCounts (the native Fragment has no spare field for a counter).
    private static void FragmentRicochet(PenetrationSimulation sim,short index,int countBefore,FragmentFlag preFlags,UnityEngine.Vector3 preDirection)
    {
        var rules=Settings.FragmentRicochet??FragmentRicochetSettings.Default;
        if(index<0||index>=sim.FragmentCount)return;
        var parent=sim.fragments[index];
        const FragmentFlag bounce=FragmentFlag.Deflected|FragmentFlag.GougeDeflect;
        if((parent.flags&bounce)==0||(parent.flags&FragmentFlag.Killed)!=0)return;
        // A flag copied from an earlier ricochet must not turn a penetration into one.
        if((preFlags&bounce)!=0&&(parent.flags&FragmentFlag.Penetrated)!=0)return;
        var chain=FragmentRicochetModel.CountChain(j=>sim.fragments[j].parentIndex,j=>(sim.fragments[j].flags&bounce)!=0,index,sim.FragmentCount);
        var prior=RicochetCounts.TryGetValue((sim.Pointer,(int)index),out var known)?known:chain-1;
        var factor=(float)FragmentRicochetModel.SpeedFactor(rules.EnergyLoss);
        int children=0,killed=0,count=chain;
        for(int i=countBefore;i<sim.FragmentCount;i++)
        {
            var child=sim.fragments[i];
            if(child.parentIndex!=index||(child.flags&FragmentFlag.Killed)!=0||(child.flags&FragmentFlag.Embedded)!=0)continue;
            if(!rules.AffectsOriginal&&(child.flags&FragmentFlag.OriginalPenetrator)!=0)continue;
            children++;
            var weight=FragmentRicochetModel.Weight(rules,preDirection.x,preDirection.y,preDirection.z,child.direction.x,child.direction.y,child.direction.z);
            count=prior+weight;
            if(FragmentRicochetModel.Next(count,rules.MaxRicochets)==RicochetOutcome.Kill){child.speed=0;child.flags|=FragmentFlag.Killed;killed++;}
            else
            {
                child.speed*=factor;
                RicochetCounts[(sim.Pointer,i)]=count;
                if(rules.ThinGapKillMm>0)ThinGapChildren.Add((sim.Pointer,i));
            }
            sim.fragments[i]=child;
        }
        var kind=InPlaceKind.None;
        if(children==0&&sim.FragmentCount==countBefore&&(preFlags&bounce)==0)
        {
            kind=FragmentRicochetModel.ClassifyInPlace((parent.flags&FragmentFlag.Deflected)!=0,(parent.flags&FragmentFlag.GougeDeflect)!=0,(parent.flags&FragmentFlag.Embedded)!=0);
            if(kind==InPlaceKind.Ricochet&&(parent.flags&FragmentFlag.Penetrated)==0)
            {
                var weight=FragmentRicochetModel.Weight(rules,preDirection.x,preDirection.y,preDirection.z,parent.direction.x,parent.direction.y,parent.direction.z);
                count=prior+weight;
                if(FragmentRicochetModel.Next(count,rules.MaxRicochets)==RicochetOutcome.Kill){parent.speed=0;parent.flags|=FragmentFlag.Killed;killed++;}
                else parent.speed*=factor;
                RicochetCounts[(sim.Pointer,(int)index)]=count;
                sim.fragments[index]=parent;
                RuntimeArmourResponses.NotifyParentSpeedChange(sim,index);
            }
        }
        if(!ReleaseDiagnostics.Enabled)return;
        // One probe per kind of outcome: does a ricochet spawn a child, or does the fragment change in place?
        if(children>0&&!probeChild)
        {
            probeChild=true;
            var first=sim.fragments[countBefore];
            Plugin.ModLog.LogInfo($"[Spall probe] ricochet SPAWNS a child: parent {index} flags {preFlags}->{parent.flags} speed {parent.speed:0.0}; children {children} (killed {killed}) from {countBefore} to {sim.FragmentCount}; first child flags {first.flags} parent {first.parentIndex} speed {first.speed:0.0}; chain {count}/{rules.MaxRicochets}; factor {factor:0.000}");
        }
        else if(kind==InPlaceKind.Ricochet&&!probeInPlace){probeInPlace=true;Plugin.ModLog.LogInfo(FragmentRicochetModel.InPlaceProbeText(kind,index,preFlags.ToString(),parent.flags.ToString(),parent.speed,count,rules.MaxRicochets,factor));}
        else if(kind==InPlaceKind.Embedded&&!probeEmbedded){probeEmbedded=true;Plugin.ModLog.LogInfo(FragmentRicochetModel.InPlaceProbeText(kind,index,preFlags.ToString(),parent.flags.ToString(),parent.speed,count,rules.MaxRicochets,factor));}
    }
    // 0.22.22: records, for every solid block a fragment of a chemical or APFSDS shot leaves, the gap to the next solid block along its path, and gives a
    // fragment that is the child of a ricochet its one thin-gap check at the first solid block it meets (the distance from where it bounced to that block).
    [HarmonyPostfix,HarmonyPatch(typeof(StructureIntersection),nameof(StructureIntersection.GetNextMaterialBlock))]
    private static void GapLookahead(MaterialBlock __result,
        Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<StructureIntersection> __0,int __1)
    {
        try
        {
            var sim=activeSimulation;var context=Impact;
            if(sim==null||context==null||!__result.Valid||__result.MaterialIndex<0||layerFragment<0||layerFragment>=sim.FragmentCount)return;
            var entry=__result.EnterIntersectionIndex;var exit=__result.ExitIntersectionIndex;
            if(entry<0||exit<0||entry>=__1||exit>=__1||entry>=__0.Length||exit>=__0.Length)return;
            var key=(sim.Pointer,(int)layerFragment);
            var rules=Settings.FragmentRicochet??FragmentRicochetSettings.Default;
            if(ThinGapChildren.Remove(key)&&rules.ThinGapKillMm>0)
            {
                var gapMm=Math.Max(0,__0[entry].distance*1000.0);
                if(SpallGapModel.KillThinGap(rules.ThinGapKillMm,gapMm))
                {
                    var fragment=sim.fragments[layerFragment];
                    fragment.speed=0;fragment.flags|=FragmentFlag.Killed;
                    sim.fragments[layerFragment]=fragment;
                    RuntimeArmourResponses.NotifyParentSpeedChange(sim,layerFragment);
                    if(ReleaseDiagnostics.Enabled&&!probeGapKill){probeGapKill=true;Plugin.ModLog.LogInfo($"[Spall probe] ricochet child {layerFragment} killed in a thin gap: next solid block {gapMm:0.0} mm ahead < {rules.ThinGapKillMm:0.#} mm.");}
                }
            }
            bool recordGap=(SpallGapModel.Applies(context.Behavior)&&Settings.MinSpallGapMm>0)||context.Behavior=="aphe";
            if(!recordGap)return;
            var n=Math.Min(__1,__0.Length);
            var exitDist=__0[exit].distance;
            var bestGapMm=double.PositiveInfinity;
            if(float.IsFinite(exitDist))
            {
                var objCount=sim.objects.Length;
                for(int k=0;k<n;k++)
                {
                    if(k==exit||k==entry)continue;
                    var hit=__0[k];
                    if((hit.flags&IntersectionFlags.Enter)==0||!float.IsFinite(hit.distance)||hit.distance<exitDist-1e-6f)continue;
                    if(hit.objectIndex<0||hit.objectIndex>=objCount||sim.objects[hit.objectIndex].materialIndex<0)continue;
                    var gapMm=Math.Max(0,(hit.distance-exitDist)*1000.0);
                    if(gapMm<bestGapMm)bestGapMm=gapMm;
                }
            }
            GapLedger.Record(sim.Pointer,layerFragment,exitDist,bestGapMm);
        }
        catch(Exception ex){if(ricochetWarnings++<3)Plugin.ModLog.LogWarning("[Spall] Gap lookahead unavailable: "+ex.Message);}
    }
    // The gap in front of a burst that is about to spawn: null when this fragment's blocks were not recorded.
    private static double? BurstGapMm(PenetrationSimulation simulation,CompoundStructure.SpallSpawnBurst o,out bool byDistance)
    {
        byDistance=false;
        if(o.parentIndex<0||o.parentIndex>=simulation.FragmentCount)return null;
        var parent=simulation.fragments[o.parentIndex];
        double? spawn=null;
        var direction=parent.direction;
        if(direction.sqrMagnitude>.5f){var d=UnityEngine.Vector3.Dot(o.spawnPoint-parent.spawnPoint,direction.normalized);if(float.IsFinite(d))spawn=d;}
        var direct=GapLedger.Match(simulation.Pointer,o.parentIndex,spawn,out byDistance);
        if(direct==null&&parent.parentIndex>=0&&parent.parentIndex<simulation.FragmentCount&&parent.parentIndex!=o.parentIndex)
        {
            var grandParent=simulation.fragments[parent.parentIndex];
            double? parentSpawn=null;
            var grandDir=grandParent.direction;
            if(grandDir.sqrMagnitude>.5f){var gd=UnityEngine.Vector3.Dot(o.spawnPoint-grandParent.spawnPoint,grandDir.normalized);if(float.IsFinite(gd))parentSpawn=gd;}
            return GapLedger.Match(simulation.Pointer,parent.parentIndex,parentSpawn,out byDistance);
        }
        return direct;
    }
    // Native Penetrate reserves profile zero for the original core (source=-1, AP).
    // Its default AP exponent1.33 is wrong for fast sub-calibre and chemical kinds.
    // Change only that profile during an identified custom original call, then
    // restore it before the native outer loop evaluates any following original or spall.
    private static bool BeginObliquity(PenetrationSimulation sim,short index,out float original)
    {
        original=0;
        var context=Impact;
        if(context?.Profile is not {} profile)return false;
        if(context.Behavior=="heat"&&(!context.ChemicalInitialized||!double.IsFinite(context.ChemicalBudget)||context.ChemicalBudget<=0))return false;
        if(index<0||index>=sim.FragmentCount||index>=sim.fragments.Length||sim.projectileProfiles.Length==0)return false;
        var fragment=sim.fragments[index];
        if((fragment.flags&FragmentFlag.OriginalPenetrator)==0||fragment.projectileProfileIndex!=0)return false;
        var projectile=sim.projectileProfiles[0];
        if(projectile.sourceMaterialIndex!=-1||(byte)projectile.flags!=1)return false; // Native AP=1; avoid duplicate interop enum types.
        if(!float.IsFinite(projectile.obliquityExponent)||projectile.obliquityExponent<=0)return false;
        if(!ShellObliquity.Applies(profile))return false;
        var target=SpacedKineticModel.KineticObliquityExponent(profile,Settings,context.CapStripped.Contains(sim.Pointer));
        if(!double.IsFinite(target)||target<0||target>2||Math.Abs(target-projectile.obliquityExponent)<=1e-6)return false;
        original=projectile.obliquityExponent;
        projectile.obliquityExponent=(float)target;
        sim.projectileProfiles[0]=projectile; // Il2Cpp value-array requires explicit writeback and read-back.
        if(sim.projectileProfiles[0].obliquityExponent!=(float)target)
        {
            RestoreObliquity(sim,original);
            if(obliquityWarnings++<4)Plugin.ModLog.LogWarning("[Spall] ProjectileProfile exponent write-back mismatch.");
            return false;
        }
        return true;
    }
    private static int obliquityWarnings;
    private static void RestoreObliquity(PenetrationSimulation sim,float original)
    {
        if(sim.projectileProfiles.Length==0)return;
        var profile=sim.projectileProfiles[0];
        if(profile.sourceMaterialIndex!=-1||(byte)profile.flags!=1)return;
        profile.obliquityExponent=original;
        sim.projectileProfiles[0]=profile;
        if(sim.projectileProfiles[0].obliquityExponent!=original&&obliquityWarnings++<4)
            Plugin.ModLog.LogWarning("[Spall] ProjectileProfile exponent restore read-back mismatch.");
    }
    [HarmonyPostfix,HarmonyPatch(typeof(StructureIntersection),nameof(StructureIntersection.GetNextMaterialBlock))]
    private static void MaterialLayer(MaterialBlock __result,
        Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<StructureIntersection> __0,int __1,
        Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<MaterialInfo> __5)
    {
        var sim=layerSimulation;var context=Impact;
        if(sim==null || context?.Profile is not {} profile || !__result.Valid || layerFragment<0 || layerFragment>=sim.FragmentCount)return;
        var fragment=sim.fragments[layerFragment];
        if((fragment.flags & FragmentFlag.OriginalPenetrator)==0)return;
        var entry=__result.EnterIntersectionIndex;var exit=__result.ExitIntersectionIndex;
        if(entry<0||exit<0||entry>=__1||exit>=__1||entry>=__0.Length||exit>=__0.Length)return;
        var length=Math.Max(0,(__0[exit].distance-__0[entry].distance)*1000);
        var solid=__result.MaterialIndex>=0;
        if(solid){if(__result.MaterialIndex>=__5.Length)return;length*=Math.Max(0,__5[__result.MaterialIndex].rhaFactor);}
        if(solid&&context.Behavior=="aphe"&&length>0)
            context.GetApheState(sim.Pointer).PendingBlockRhaMm+=length;
        var chemical=SpallBalance.IsChemicalLayerBehavior(context.Behavior);
        if(chemical&&ReleaseDiagnostics.Enabled&&solid&&layerStructure is {} structure&&chemicalDiagnosticBudget>0)
        {
            try
            {
            var first=__0[entry];
            var normal=structure.GetIntersectionNormal(ref first).normalized;
            var cosine=Math.Clamp(Math.Abs(UnityEngine.Vector3.Dot(fragment.direction.normalized,normal)),0,1);
            var losMm=Math.Max(0,(__0[exit].distance-__0[entry].distance)*1000);
            var diagnosticConstant=sim.projectileProfiles[fragment.projectileProfileIndex].penetratorConstant;
            var inputMm=fragment.GetBasePenetration(diagnosticConstant)*1000;
            chemicalDiagnosticBudget--;
            Plugin.ModLog.LogInfo($"[Chemical plate] profile={profile.Id} live={context.LiveImpact} angleFromNormal={Math.Acos(cosine)*180/Math.PI:0.0}deg normalThickness={losMm*cosine:0.0}mm pathThickness={losMm:0.0}mm pathRHA={length:0.0}mm incomingBaseBudget={inputMm:0.0}mm; native armour consumption follows (session trace capped80).");
            }
            catch(Exception ex){chemicalDiagnosticBudget=0;Plugin.ModLog.LogWarning("[Chemical plate] Optional trace disabled: "+ex.Message);}
        }
        var diagnosticKey=new ChemicalDiagnosticKey(sim.Pointer,layerFragment,entry,exit);
        if(chemical&&context.LiveImpact&&solid&&context.ChemicalDiagnostics.Geometry(diagnosticKey))
        ChemicalDiagnosticLedger.Observe(()=>
        {
            var first=__0[entry];var last=__0[exit];var passive=__5[__result.MaterialIndex];
            var grouped=first.objectIndex!=last.objectIndex||__result.IntersectedObjectIndices?.Length>1;
            double? incoming=fragment.projectileProfileIndex<sim.projectileProfiles.Length?fragment.GetBasePenetration(sim.projectileProfiles[fragment.projectileProfileIndex].penetratorConstant)*1000:null;
            var entryId=first.objectIndex>=0&&first.objectIndex<sim.objects.Length?sim.objects[first.objectIndex].ID:-1;
            var exitId=last.objectIndex>=0&&last.objectIndex<sim.objects.Length?sim.objects[last.objectIndex].ID:-1;
            double? nativeAngle=null;
            try
            {
                if(layerStructure is {} nativeStructure)
                {
                    var nativeNormal=nativeStructure.GetIntersectionNormal(ref first).normalized;
                    var axis=fragment.direction.normalized;
                    var dot=UnityEngine.Vector3.Dot(axis,nativeNormal);
                    if(float.IsFinite(dot)&&axis.sqrMagnitude>.5f&&nativeNormal.sqrMagnitude>.5f)
                        nativeAngle=Math.Acos(Math.Clamp(Math.Abs(dot),0,1))*180/Math.PI;
                }
            }
            catch(Exception){/* Entry/exit diagnostics remain useful when the optional normal is unavailable. */}
            RuntimeDamageFeed.RecordArmourInteraction(sim,layerFragment,"chemicalGeometry",
                ChemicalDiagnosticLedger.GeometryText($"{sim.Pointer}:{layerFragment}:{entry}:{exit}",__result.MaterialIndex,
                    entryId,first.flags.ToString(),exitId,last.flags.ToString(),first.distance*1000,last.distance*1000,
                    passive.rhaFactor,passive.density,length,nativeAngle,grouped),incoming,hitId:ChemicalDiagnosticLedger.HitKey(diagnosticKey));
        });
        if(!context.Layers.TryGetValue(sim.Pointer,out var layers))context.Layers[sim.Pointer]=layers=new();
        var transition=layers.ObserveBlock(solid,length);
        if(transition is not {} gap)return;
        var constant=sim.projectileProfiles[fragment.projectileProfileIndex].penetratorConstant;
        var remaining=fragment.GetBasePenetration(constant)*1000;
        if(!float.IsFinite(remaining)||remaining<=0)return;
        var retention=1d;string? spacedReport=null;
        if(chemical)
        {
            retention=ShellBalance.SpacedRetention(profile,context.GunDiameter*1000,gap.PlateRhaMm,gap.GapMm);
        }
        else
        {
            var spaced=Settings.SpacedKinetic??SpacedKineticSettings.Default;
            var calibre=context.GunDiameter*1000;
            var effect=SpacedKineticModel.Evaluate(spaced,profile.Behavior,profile.EffectiveKineticKind,calibre,gap.PlateRhaMm,gap.GapMm);
            // A seam below the minimum scale has no effect and must not consume
            // the once-per-shot gate; TryClaim refuses such an effect.
            if(!SpacedKineticModel.TryClaim(context.SpacedKineticShots,sim.Pointer,effect))return;
            var kindText=profile.Behavior=="aphe"?"APHE":profile.Behavior=="apfsds"?"APFSDS":profile.EffectiveKineticKind switch
            {"apc"=>"APC","apcbc"=>"APCBC","apcr"=>"APCR","apds"=>"APDS",_=>"AP"};
            if(effect.CapStrip)
            {
                var applied=false;
                if(layerFragment<sim.FragmentCount&&sim.projectileProfiles.Length>0)
                {
                    var kineticFragment=sim.fragments[layerFragment];var index=kineticFragment.projectileProfileIndex;
                    var projectile=sim.projectileProfiles[0];
                    if(index==0&&projectile.sourceMaterialIndex==-1&&(byte)projectile.flags==1)
                    {
                        var armedHere=obliquityArmedSimulation is {} armed&&armed.Pointer==sim.Pointer;
                        var apExponent=(float)Settings.ApObliquityExponent;
                        var alreadyAp=float.IsFinite(projectile.obliquityExponent)&&Math.Abs(projectile.obliquityExponent-apExponent)<=1e-6;
                        if(armedHere||alreadyAp)
                        {
                            if(!alreadyAp){projectile.obliquityExponent=apExponent;sim.projectileProfiles[0]=projectile;}
                        if(sim.projectileProfiles[0].obliquityExponent!=apExponent)return;
                            context.CapStripped.Add(sim.Pointer);
                            applied=true;
                        }
                    }
                }
                if(applied)spacedReport=$"Spaced plate: cap stripped ({kindText} \u2192 AP)";
                else
                {
                    var scale=SpacedKineticModel.Scale(calibre,gap.PlateRhaMm,gap.GapMm);
                    retention=SpacedKineticModel.Flat(spaced,profile.EffectiveKineticKind,scale);
                    spacedReport=$"Spaced plate: \u2212{(1-retention)*100:0.#} % (cap fallback)";
                }
            }
            else
            {
                retention=effect.Retention;
                spacedReport=$"Spaced plate: \u2212{(1-retention)*100:0.#} % (yaw)";
            }
        }
        var budget=remaining*retention;
        var speed=PenetrationUtils.ComputeRequiredPenetrationSpeed(fragment.diameter*1000,fragment.mass,(float)budget,constant);
        if(!float.IsFinite(speed)||speed<=0)return;
        fragment.speed=Math.Min(fragment.speed,speed);
        sim.fragments[layerFragment]=fragment;
        RuntimeArmourResponses.NotifyParentSpeedChange(sim,layerFragment);
        if(spacedReport!=null&&(context.LiveImpact||RuntimeArmourComparisonRunner.IsProbing))
            RuntimeDamageFeed.RecordArmourInteraction(sim,layerFragment,"materialReaction",spacedReport,remaining,budget);
        if(chemical&&context.LiveImpact&&context.ChemicalDiagnostics.Gap(diagnosticKey))
        ChemicalDiagnosticLedger.Observe(()=>
        {
            var actualAfter=fragment.GetBasePenetration(constant)*1000;
            RuntimeDamageFeed.RecordArmourInteraction(sim,layerFragment,"chemicalGap",
                $"Observed solid-air-solid disruption: previous solid path-RHA proxy {gap.PlateRhaMm:0.###} mm; air gap {gap.GapMm:0.###} mm; retention {retention:0.######}. Separate from native passive resistance and ERA; not added again to the block total.",remaining,actualAfter,hitId:ChemicalDiagnosticLedger.HitKey(diagnosticKey));
        });
        if(ReleaseDiagnostics.Enabled)
        {
            if(chemical)Plugin.ModLog.LogInfo($"[Chemical layers] {context.Behavior} plate={gap.PlateRhaMm:0.0}mm RHA gap={gap.GapMm:0.0}mm retention={retention:0.000}: {remaining:0.0} -> {budget:0.0}mm");
            else if(spacedReport!=null)Plugin.ModLog.LogInfo($"[Spaced kinetic] {context.Behavior} plate={gap.PlateRhaMm:0.0}mm RHA gap={gap.GapMm:0.0}mm report=\"{spacedReport}\": {remaining:0.0} -> {budget:0.0}mm");
        }
    }
    internal static void Configure()
    {
        var path=Path.Combine(Paths.ConfigPath,"sprocket.expandedballistics.spall.json");
        if(!File.Exists(path)) File.WriteAllText(path,SpallBalance.ToJson(new SpallSettings{SpacedKinetic=SpacedKineticSettings.Default,FragmentRicochet=FragmentRicochetSettings.Default}));
        else
        {
            // 0.22.17/0.22.22: add only the keys that are missing (fragmentRicochet, minSpallGapMm, thinGapKillMm ...), after one backup of the user's file.
            var text=File.ReadAllText(path);var merged=FragmentRicochetModel.MergeMissing(text);
            if(merged!=text)
            {
                var backup=path+".bak-0.22.25";
                if(!File.Exists(backup))File.WriteAllText(backup,text);
                File.WriteAllText(path,merged);
                Plugin.ModLog.LogInfo("[Spall] Added the missing spall settings; backup "+backup);
            }
        }
        // 0.22.78 HESH begin
        // The optional "hesh" object is read here and left out of the strict spall parser; without it the lines below run exactly as in 0.22.77.
        var heshText=File.ReadAllText(path);Hesh=HeshRules.Read(heshText,line=>Plugin.ModLog.LogWarning(line),out var heshFree);
        // 0.22.86 HE begin
        // The optional "he" object is read the same way and left out of the strict spall parser too; without both keys the 0.22.77 lines below run unchanged.
        He=HeRules.Read(heshFree,line=>Plugin.ModLog.LogWarning(line),out var heFree);heshFree=heFree;
        if(ReleaseDiagnostics.Enabled)Plugin.ModLog.LogInfo(HeRules.Describe(He));
        // 0.22.86 HE end
        // 0.22.104 APHE begin
        Aphe=ApheRules.Read(heshFree,line=>Plugin.ModLog.LogWarning(line),out var apheFree);heshFree=apheFree;
        if(ReleaseDiagnostics.Enabled)Plugin.ModLog.LogInfo(ApheRules.Describe(Aphe));
        // 0.22.104 APHE end
        if(ReleaseDiagnostics.Enabled)Plugin.ModLog.LogInfo(HeshRules.Describe(Hesh));
        if(!ReferenceEquals(heshFree,heshText))
        {
            Settings=SpallBalance.Parse(heshFree);
            Plugin.ModLog.LogInfo("[Spall] APFSDS remaining-penetration/cone and APHE post-penetration detonation enabled. "+path);
            return;
        }
        // 0.22.78 HESH end
        Settings=SpallBalance.Parse(File.ReadAllText(path));
        Plugin.ModLog.LogInfo("[Spall] APFSDS remaining-penetration/cone and APHE post-penetration detonation enabled. "+path);
    }
    private readonly record struct BurstState(int CountBefore,bool Custom,bool Aphe,UnityEngine.Vector3 ExplosionPosition=default,UnityEngine.Vector3? PreviousAxis=null,short ParentIndex=-1);
    [HarmonyPrefix,HarmonyPatch(typeof(CompoundStructure),nameof(CompoundStructure.Penetrate))]
    [HarmonyPriority(Priority.Last)]
    private static void ExperimentalNormalization(ref PenetratorInfo penetrator)
    {
        ResetShotState();
        var context=Impact;
        // 0.22.86 HE begin
        if(context is {Behavior:"he"}){HePenetrator(ref penetrator,context);return;}
        // 0.22.86 HE end
        if(context is {LiveImpact:true,ChemicalInitialized:false} && context.Behavior is "heat" or "hesh")
        {
            var p=context.Profile!;
            var diameter=context.Behavior=="heat" ? context.GunDiameter*.05f : penetrator.Diameter;
            var mass=context.Behavior=="heat" ? penetrator.Mass*.05f : penetrator.Mass;
            var budget=context.ChemicalBudget;
            var speed=PenetrationUtils.ComputeRequiredPenetrationSpeed(diameter*1000,mass,(float)budget,penetrator.PenetratorConstant);
            if(!float.IsFinite(speed)||speed<=0)return;
            penetrator=new PenetratorInfo(mass,diameter,penetrator.Density,0,penetrator.PenetratorConstant,penetrator.Position,penetrator.Velocity.normalized*speed);
            context.ChemicalInitialized=true;
            if(ReleaseDiagnostics.Enabled)Plugin.ModLog.LogInfo($"[Chemical] profile={p.Id} firingEra={context.FiringEra} equivalent penetrator {budget:0}mm RHA; impact-speed-independent proxy");
            return;
        }
        if(context?.Behavior is "heat" or "hesh")
        {
            penetrator=new PenetratorInfo(penetrator.Mass,penetrator.Diameter,penetrator.Density,0,penetrator.PenetratorConstant,penetrator.Position,penetrator.Velocity);
            return;
        }
        // APCR/HVAP flies as its light full-bore carrier. At the plate the native
        // penetrator becomes the dense sub-calibre core, with speed and direction
        // unchanged; native drag already acted on the carrier during flight.
        if(context?.Profile is {Behavior:"ap",Settings:{HasCarrier:true}} carrier&&context.GunDiameter>0)
        {
            var core=ShellBallistics.CoreGeometry(context.GunDiameter*1000,carrier.Settings);
            var carrierDiameter=penetrator.Diameter;var carrierMass=penetrator.Mass;
            penetrator=new PenetratorInfo((float)core.Mass,(float)core.Diameter,(float)carrier.Settings.Density,
                penetrator.MaxNormalizationAngle,penetrator.PenetratorConstant,penetrator.Position,penetrator.Velocity);
            if(ReleaseDiagnostics.Enabled)Plugin.ModLog.LogInfo($"[Carrier] profile={carrier.Id} carrier {carrierDiameter*1000:0.0}mm/{carrierMass:0.000}kg -> core {core.Diameter*1000:0.0}mm/{core.Mass:0.000}kg; speed and direction retained");
            return;
        }
        penetrator=ApfsdsInput(penetrator,context,Settings.ApfsdsDisableClassicNormalization);
    }
    // Native AP constructs density from a shared native default, even for a custom
    // definition with explicitly calculated rod mass/geometry. Keep both adapters
    // on the actual selected rod material without changing its energy or RHA budget.
    internal static PenetratorInfo ApfsdsInput(PenetratorInfo input,ShellImpactContext? context,bool disableNormalization)
    {
        if(context?.Behavior!="apfsds")return input;
        var density=input.Density;
        if(context.Profile is {} profile&&double.IsFinite(profile.Settings.Density)&&profile.Settings.Density>0&&
            float.IsFinite((float)profile.Settings.Density))density=(float)profile.Settings.Density;
        return new PenetratorInfo(input.Mass,input.Diameter,density,disableNormalization?0:input.MaxNormalizationAngle,
            input.PenetratorConstant,input.Position,input.Velocity);
    }
    [HarmonyPrefix,HarmonyPatch(typeof(CompoundStructure),nameof(CompoundStructure.CreateSpallBurst))]
    private static bool Burst(PenetrationSimulation simulation,ref CompoundStructure.SpallSpawnBurst o,out BurstState __state)
    {
        __state=new(simulation.FragmentCount,false,false,PreviousAxis:apheAxis);
        if(apheExtraBurst)return true;
        try
        {
            var context=Impact;
            // 0.22.86 HE begin
            if(context is {Behavior:"he"})return HeBurst(simulation,ref o,ref __state,context);
            // 0.22.86 HE end
            if(context==null || context.Behavior is not ("apfsds" or "aphe" or "heat" or "hesh")) return true;
            if(o.parentIndex<0 || o.parentIndex>=simulation.FragmentCount) return true;
            var parent=simulation.fragments[o.parentIndex];
            // 0.22.22: no HEAT/HESH/APFSDS/APHE fragments from a plate exit that is followed by solid armour within minSpallGapMm (native bursts included).
            var forwardGapMm=BurstGapMm(simulation,o,out var byDistance);
            if(SpallGapModel.Applies(context.Behavior)&&Settings.MinSpallGapMm>0&&forwardGapMm is {} gap&&SpallGapModel.SuppressBurst(Settings.MinSpallGapMm,gap))
            {
                if(ReleaseDiagnostics.Enabled&&!probeGapSuppress){probeGapSuppress=true;Plugin.ModLog.LogInfo($"[Spall probe] {context.Behavior} burst suppressed: next solid armour {gap:0.0} mm ahead < {Settings.MinSpallGapMm:0.#} mm (gap matched {(byDistance?"by exit distance":"by latest block")}; parent {o.parentIndex}).");}
                return false;
            }
            // 0.22.107 APHE: detonation happens cleanly in Air inside BeginLayer/AfterApheOriginal;
            // suppress secondary spall cascades after detonation and weak plate-exit spall once the fuse will arm.
            if(context.Behavior=="aphe")
            {
                var apheState=context.GetApheState(simulation.Pointer);
                if(apheState.Detonated)return false;
                if((parent.flags&FragmentFlag.OriginalPenetrator)==0)return true;
                var aphe=EffectiveAphe(context);
                if(ApheRules.IsFuseArmed(apheState.AccumulatedRhaMm,aphe))return false;
                if(Settings.MinSpallGapMm>0&&forwardGapMm is {} apheThinGap&&SpallGapModel.SuppressBurst(Settings.MinSpallGapMm,apheThinGap))return false;
                if(ReleaseDiagnostics.Enabled)Plugin.ModLog.LogInfo($"[APHE] Fuse not armed yet ({apheState.AccumulatedRhaMm:0.0} < {aphe.FuseSensitivityRhaMm:0.#} mm RHA); shell continues intact.");
                return true;
            }
            if(context.Behavior is "heat" or "hesh" && ShellBalance.SuppressPayloadBurst(context.Behavior,
                (parent.flags & FragmentFlag.OriginalPenetrator)!=0,context.PayloadBursts.Contains(simulation.Pointer)))return false;
            if((parent.flags & FragmentFlag.OriginalPenetrator)==0 || parent.materialIndex<0) return true;
            var s=Settings;
            var payload=context.Behavior is "heat" or "hesh";
            if(payload)
            {
                // Keep native AP origin, material occupancy and fragment profile.
                // The same native loop evaluates both the original projectile and its fragments.
                var calibre=context.GunDiameter*1000;
                if(!float.IsFinite(o.spallFactor)||o.spallFactor<=0)return true;
                var tuning=context.Profile!.SpallMultiplier/(context.Behavior=="hesh"?8:1.5);
                o.volume=(float)(ShellBalance.FragmentVolume(context.Behavior,calibre)*tuning);
                var rawCount=ShellBalance.FragmentTarget(context.Behavior,calibre)*tuning;
                double count;
                if(context.Behavior=="heat")
                {
                    context.HeatBurstCounts.TryGetValue(simulation.Pointer,out var priorHeat);
                    count=ShellBalance.HeatBurstTarget(rawCount,priorHeat);
                    if(count<=0)return false;
                    o.volume*=(float)ShellBalance.JetDebrisFraction(priorHeat);
                }
                else count=Math.Clamp(rawCount,4,32);
                // 0.22.78 HESH begin
                if(context.Behavior=="hesh"&&HeshRules.ScabApplies(Hesh,(ushort)parent.flags))
                {
                    var scab=HeshRules.Scab(calibre,tuning,Hesh,RuntimeArmourResponses.ScabThickness(simulation,o.parentIndex));
                    o.volume=(float)scab.VolumeM3;count=scab.Count;
                }
                // 0.22.78 HESH end
                o.crossectionalArea=(float)(o.spallFactor*count);
                o.speed=(float)ShellBalance.PayloadFragmentSpeed(context.Behavior,calibre,o.speed);
                if(ReleaseDiagnostics.Enabled)Plugin.ModLog.LogInfo($"[Payload burst] {context.Behavior} targetCount={count:0} fragmentSpeed={o.speed:0}m/s volume={o.volume:0.000000}m3");
                var axis=o.direction.normalized;
                if(context.Behavior=="hesh"&&o.planeNormal.sqrMagnitude>.5f)
                {
                    var normal=o.planeNormal.normalized;
                    axis=UnityEngine.Vector3.Dot(normal,axis)<0?-normal:normal;
                }
                apheAxis=axis;
                __state=__state with {Custom=true,Aphe=true,ParentIndex=o.parentIndex,
                    ExplosionPosition=context.LiveImpact?simulation.SimToWorldSpacePoint(o.spawnPoint):default};
            }
            else
            {
                var original=simulation.Penetrator;
                var initialPen=PenetrationUtils.ComputePenetration(original.Diameter*1000,original.Mass,original.Velocity.magnitude,original.PenetratorConstant);
                var remainingPen=parent.GetBasePenetration(simulation.projectileProfiles[parent.projectileProfileIndex].penetratorConstant)*1000;
                if(!float.IsFinite(initialPen) || initialPen<=0 || !float.IsFinite(remainingPen)) return true;
                var remainingFraction=Math.Clamp(remainingPen/initialPen,0,1);
                var ratio=SpallBalance.RemainingPenetrationRatio(remainingFraction,s);
                o.volume=(float)(SpallBalance.ReferenceApVolume(context.GunDiameter,context.GunDiameter)*ratio);
                o.crossectionalArea=(float)(Math.PI*context.GunDiameter*context.GunDiameter*.25*ratio);
                var energyFraction=original.Mass>0 && original.Velocity.sqrMagnitude>0
                    ? parent.mass*parent.speed*parent.speed/(original.Mass*original.Velocity.sqrMagnitude):0;
                var cone=SpallBalance.ConeFactor(energyFraction,s);
                o.spread*=(float)(cone*ShellBalance.RodCone(context.Profile!.Settings));
                __state=__state with {Custom=true};
                if(ReleaseDiagnostics.Enabled)Plugin.ModLog.LogInfo($"[Spall] APFSDS remaining={remainingPen:0.0}/{initialPen:0.0}mm fraction={remainingFraction:0.000} massAndCountRatioToAP={ratio:0.000} coneFactor={cone:0.000}");
            }
        }
        catch(Exception ex){Plugin.ModLog.LogError("[Spall] Burst tuning failed: "+ex);}
        return true;
    }
    [HarmonyFinalizer,HarmonyPatch(typeof(CompoundStructure),nameof(CompoundStructure.CreateSpallBurst))]
    private static void EndBurst(BurstState __state){apheAxis=__state.PreviousAxis;}
    [HarmonyPrefix,HarmonyPatch(typeof(CompoundStructure),nameof(CompoundStructure.GetFragmentDirection))]
    private static bool ConeDirection(ref UnityEngine.Vector3 __result)
    {
        if(apheAxis is not {} axis)return true;
        var helper=Math.Abs(axis.y)<.9f?UnityEngine.Vector3.up:UnityEngine.Vector3.right;
        var tangent=UnityEngine.Vector3.Cross(helper,axis).normalized;
        var bitangent=UnityEngine.Vector3.Cross(axis,tangent);
        var angle=Impact?.Profile?.ConeHalfAngleDegrees ?? Settings.ApheConeHalfAngleDegrees;
        var sample=SpallBalance.Cone(System.Random.Shared.NextDouble(),System.Random.Shared.NextDouble(),angle);
        __result=axis*sample.Z+tangent*sample.X+bitangent*sample.Y;
        return false;
    }
    [HarmonyPostfix,HarmonyPatch(typeof(CompoundStructure),nameof(CompoundStructure.CreateSpallBurst))]
    private static void BurstDone(PenetrationSimulation simulation,BurstState __state)
    {
        if(apheExtraBurst||!__state.Custom)return;
        var count=simulation.FragmentCount-__state.CountBefore;
        if(count>0 && __state.Aphe && Impact is {} impact)
        {
            impact.PayloadBursts.Add(simulation.Pointer);
            if(impact.Behavior=="heat")impact.HeatBurstCounts[simulation.Pointer]=impact.HeatBurstCounts.GetValueOrDefault(simulation.Pointer)+1;
        }
        // 0.22.78 HESH begin
        if(count>0&&__state.Aphe&&__state.ParentIndex>=0&&Impact?.Behavior=="hesh")HeshScabDone(simulation,__state.ParentIndex,count);
        // 0.22.78 HESH end
        // 0.22.86 HE begin
        if(count>0&&__state.Aphe&&__state.ParentIndex>=0&&Impact?.Behavior=="he")HeFragmentsDone(simulation,__state.ParentIndex,count);
        // 0.22.86 HE end
        if(ReleaseDiagnostics.Enabled)Plugin.ModLog.LogInfo($"[Spall] {Impact?.Behavior} spawned={count}; calibre={(Impact?.GunDiameter??0)*1000:0}mm");
        if(__state.Aphe && count>0 && Impact is {LiveImpact:true,ExplosionPending:false} context&&context.Behavior is not ("heat" or "hesh"))
        {
            context.ExplosionPosition=__state.ExplosionPosition;
            context.ExplosionPending=true;
        }
    }
    // 0.22.78 HESH begin
    private static int heshProbes;private static bool heshWarned;
    // The scab is made from the rear face; the body that carried it is consumed (speed 0, Killed, written back). The finalizer of
    // RuntimeArmourResponses sees the absorbed parent and stops every original continuation of this call; the air continuation the game
    // copies from it afterwards already starts at speed 0. An exception keeps the native continuation and logs once per session.
    private static void HeshScabDone(PenetrationSimulation simulation,short parentIndex,int count)
    {
        try
        {
            if(!HeshRules.StopBody(new NativeHeshFragments(simulation),parentIndex,Hesh))return;
            RuntimeArmourResponses.NotifyParentSpeedChange(simulation,parentIndex);
            if(ReleaseDiagnostics.Enabled&&heshProbes++<24)Plugin.ModLog.LogInfo($"[HESH] scab: {count} fragments from the rear face; projectile body (fragment {parentIndex}) consumed, no residual projectile.");
        }
        catch(Exception ex){if(!heshWarned){heshWarned=true;Plugin.ModLog.LogWarning("[HESH] Scab end unavailable; the native continuation is kept: "+ex.Message);}}
    }
    // 0.22.78 HESH end
    // 0.22.86 HE begin
    private static int heProbes;private static bool heWarned;
    // The perforating part of an HE round (its AP function): a fixed budget of perforationMmAt100 x (calibre/100)^perforationExponent mm RHA, independent
    // of the impact speed, with the diameter and mass of the round itself (as HESH). Every later Penetrate of the same impact only loses the classic
    // normalization. An exception leaves a part without penetration (as the game's HE, which never penetrates): it can only stop or graze.
    private static void HePenetrator(ref PenetratorInfo penetrator,ShellImpactContext context)
    {
        try
        {
            if(!context.LiveImpact||context.ChemicalInitialized)
            {penetrator=new PenetratorInfo(penetrator.Mass,penetrator.Diameter,penetrator.Density,0,penetrator.PenetratorConstant,penetrator.Position,penetrator.Velocity);return;}
            var budget=HeRules.PerforationMm(He,context.GunDiameter*1000d);
            var speed=PenetrationUtils.ComputeRequiredPenetrationSpeed(penetrator.Diameter*1000,penetrator.Mass,(float)budget,penetrator.PenetratorConstant);
            if(!float.IsFinite(speed)||speed<=0)throw new InvalidOperationException("no speed for "+budget.ToString("0.#",System.Globalization.CultureInfo.InvariantCulture)+" mm");
            penetrator=new PenetratorInfo(penetrator.Mass,penetrator.Diameter,penetrator.Density,0,penetrator.PenetratorConstant,penetrator.Position,penetrator.Velocity.normalized*speed);
            context.ChemicalInitialized=true;
            if(ReleaseDiagnostics.Enabled&&heProbes++<48)Plugin.ModLog.LogInfo($"[HE] perforating part: budget {budget:0.0} mm RHA at {context.GunDiameter*1000:0.#} mm; d {penetrator.Diameter*1000:0.0} mm, mass {penetrator.Mass:0.000} kg, speed {speed:0} m/s (impact-speed-independent).");
        }
        catch(Exception ex)
        {
            try{penetrator=new PenetratorInfo(penetrator.Mass,penetrator.Diameter,penetrator.Density,0,penetrator.PenetratorConstant,penetrator.Position,penetrator.Velocity.normalized);}catch(Exception){}
            if(!heWarned){heWarned=true;Plugin.ModLog.LogWarning("[HE] Perforating part unavailable; it does not penetrate (as the game's HE): "+ex.Message);}
        }
    }
    // The fragments of a perforation: one burst per shot, from the rear face of the perforated plate (the continuation of the part, 0x181), shell and plug
    // fragments of HeRules.Fragments, spread over the half space behind the plate. Another burst of the part (a second one, or one without a perforation)
    // makes no fragments; the spall of fragments, and a burst whose material the game does not give, stay as the game makes them (as for APHE and HESH).
    private static bool HeBurst(PenetrationSimulation simulation,ref CompoundStructure.SpallSpawnBurst o,ref BurstState state,ShellImpactContext context)
    {
        if(!He.Perforation)return true;
        if(o.parentIndex<0||o.parentIndex>=simulation.FragmentCount)return true;
        var parent=simulation.fragments[o.parentIndex];
        if((parent.flags&FragmentFlag.OriginalPenetrator)==0)return true;
        if(!HeRules.FragmentsApply((ushort)parent.flags)||context.PayloadBursts.Contains(simulation.Pointer))return false;
        if(parent.materialIndex<0||!float.IsFinite(o.spallFactor)||o.spallFactor<=0)return true;
        var calibre=context.GunDiameter*1000d;var fragments=HeRules.Fragments(calibre);
        o.volume=(float)fragments.VolumeM3;
        o.crossectionalArea=(float)(o.spallFactor*fragments.Count);
        o.speed=(float)ShellBalance.PayloadFragmentSpeed("he",calibre,o.speed);
        apheAxis=o.planeNormal.sqrMagnitude>.5f?o.planeNormal.normalized:o.direction.normalized;
        state=state with {Custom=true,Aphe=true,ParentIndex=o.parentIndex,ExplosionPosition=context.LiveImpact?simulation.SimToWorldSpacePoint(o.spawnPoint):default};
        if(ReleaseDiagnostics.Enabled&&heProbes++<48)Plugin.ModLog.LogInfo($"[HE] fragments behind the plate: target {fragments.Count:0}, {fragments.MassKg:0.0} kg of steel, {o.speed:0} m/s.");
        return true;
    }
    // After the burst the body is consumed (speed 0, Killed, written back; the finalizer of RuntimeArmourResponses also stops every continuation), and
    // the report line of the perforation is recorded with the number of fragments.
    private static void HeFragmentsDone(PenetrationSimulation simulation,short parentIndex,int count)
    {
        try
        {
            var fragments=new NativeHeshFragments(simulation);
            if(HeRules.FragmentsApply(fragments.Flags(parentIndex))){fragments.Stop(parentIndex);RuntimeArmourResponses.NotifyParentSpeedChange(simulation,parentIndex);}
            HeBlast.Fragments(simulation,count);
            if(ReleaseDiagnostics.Enabled&&heProbes++<48)Plugin.ModLog.LogInfo($"[HE] {count} fragments from the rear face; the body (fragment {parentIndex}) is consumed.");
        }
        catch(Exception ex){if(!heWarned){heWarned=true;Plugin.ModLog.LogWarning("[HE] Fragment end unavailable; the finalizer still stops the body: "+ex.Message);}}
    }
    // 0.22.86 HE end
}
// 0.22.78 HESH begin
/// <summary>The native fragment array for the HESH rules: every read takes a fresh element and every write goes back to the array (Fragment is a boxed IL2CPP value).</summary>
internal readonly struct NativeHeshFragments:IHeshFragments
{
    private readonly PenetrationSimulation sim;
    internal NativeHeshFragments(PenetrationSimulation simulation)=>sim=simulation;
    public int Count=>sim.FragmentCount;
    public ushort Flags(int index)=>(ushort)sim.fragments[index].flags;
    public int Parent(int index)=>sim.fragments[index].parentIndex;
    public void SetFlags(int index,ushort flags){var f=sim.fragments[index];f.flags=(FragmentFlag)flags;sim.fragments[index]=f;}
    public void Stop(int index){var f=sim.fragments[index];f.speed=0;f.flags|=FragmentFlag.Killed;sim.fragments[index]=f;}
}
// 0.22.78 HESH end
