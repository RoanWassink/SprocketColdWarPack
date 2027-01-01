using BepInEx;
using HarmonyLib;
using Sprocket;
using Sprocket.DamageModelling;
using Sprocket.Vehicles;
using Sprocket.Vehicles.AmmunitionStorage;
using UnityEngine;

namespace SprocketCarouselAutoloader;

// 0.2.57.2. ApplyFragmentHits (0x1D87CA0) issues one indexed HealthDelta
// (0x1FE23D0) per hitObjects entry, even for zero damage. Match in that
// order, lazily reading the simulation only when an autoloader takes damage.
internal static class LoaderIgnition
{
    internal static bool Ready { get; private set; }
    private sealed class Shot
    {
        internal readonly PenetrationSimulation Simulation;
        internal int Calls,Depth,Entity,FragmentIndex,Skipped;
        internal readonly IntPtr Register;
        internal Shot(PenetrationSimulation sim){Simulation=sim;Register=sim.damageApplier?.Pointer??IntPtr.Zero;}
        internal bool Segment(int entity,out Vector3 from,out Vector3 to)
        {
            from=to=default;
            if(Depth!=1||Calls<=0||Entity!=entity)return false;
            var fragments=Simulation.fragments;
            int count=Math.Min(Simulation.FragmentCount,fragments.Length);
            while(FragmentIndex<count)
            {
                var f=fragments[FragmentIndex];var hits=f.hitObjects;
                int n=hits?.Length??0;
                if(Skipped+n<Calls){Skipped+=n;FragmentIndex++;continue;}
                int index=hits![Calls-Skipped-1];
                var objects=Simulation.objects;
                if(index<0||index>=objects.Length||objects[index].ID!=entity)return false;
                if(!AmmoPath.Eligible((f.flags&FragmentFlag.OriginalPenetrator)!=0,f.mass,f.speed,Plugin.MinimumSpallGrams.Value))return false;
                from=Simulation.SimToWorldSpacePoint(f.spawnPoint);
                to=Simulation.SimToWorldSpacePoint(f.EndPoint);
                return (to-from).sqrMagnitude>0;
            }
            return false;
        }
    }
    [ThreadStatic] private static Shot? current;
    private static int warnings;
    private static void Warn(Exception e)
    {
        if(warnings++<4)Plugin.ModLog.LogWarning("[Loader ignition] Cannot confirm ammunition contact. "+e.Message);
    }
    internal static void Install()
    {
        var harmony=new Harmony("sprocket.carousel.ignition");
        try
        {
            using var stream=File.OpenRead(System.IO.Path.Combine(Paths.GameRootPath,"GameAssembly.dll"));
            using var sha=System.Security.Cryptography.SHA256.Create();
            if(Convert.ToHexString(sha.ComputeHash(stream))!="3715839904BBC520C11F1BEB9DCFEDF06CC50ADAA7F5D1D005C21855F462D0F3")
                throw new NotSupportedException("Only Sprocket 0.2.57.2 verified.");
            harmony.PatchAll(typeof(LoaderIgnition));
            Ready=true;
            Plugin.ModLog.LogInfo("[Loader ignition] Occupied ammunition checks enabled.");
        }
        catch(Exception ex)
        {
            harmony.UnpatchSelf();Ready=false;
            Plugin.ModLog.LogWarning("[Loader ignition] Native behaviour retained. "+ex.Message);
        }
    }
    [HarmonyPrefix,HarmonyPatch(typeof(PenetrationSimulation),nameof(PenetrationSimulation.ApplyFragmentHits))]
    private static void Start(PenetrationSimulation __instance,out Shot? __state)
    {
        __state=current;
        try{current=new(__instance);}catch(Exception ex){current=null;Warn(ex);}
    }
    [HarmonyFinalizer,HarmonyPatch(typeof(PenetrationSimulation),nameof(PenetrationSimulation.ApplyFragmentHits))]
    private static void End(Shot? __state)=>current=__state;

    [HarmonyPrefix,HarmonyPatch(typeof(VehicleHealthRegister),nameof(VehicleHealthRegister.Sprocket_DamageModelling_IDamageApplier_HealthDelta),
        new[]{typeof(int),typeof(float),typeof(DamageModelDamageModifiers)})]
    private static void Damage(VehicleHealthRegister __instance,int __0,out bool __state)
    {
        __state=current is {} shot&&shot.Register==__instance.Pointer;
        if(__state&&current!.Depth++==0){current.Calls++;current.Entity=__0;}
    }
    [HarmonyFinalizer,HarmonyPatch(typeof(VehicleHealthRegister),nameof(VehicleHealthRegister.Sprocket_DamageModelling_IDamageApplier_HealthDelta),
        new[]{typeof(int),typeof(float),typeof(DamageModelDamageModifiers)})]
    private static void Done(bool __state,float __1,DamageModelDamageModifiers __2,float __result,Exception? __exception)
    {
        if(!__state||current is not {} shot)return;
        try
        {
            if(shot.Depth==1&&__exception==null&&__result==0&&__1<0)
                CarouselNativeDamage.RemainingAmmoHit(shot.Register,shot.Entity,__1,__2,__result);
        }
        catch(Exception ex){Warn(ex);}
        finally{shot.Depth--;}
    }
    internal static AmmoPath Path(Vector3 a,Vector3 b)=>new(new(a.x,a.y,a.z),new(b.x,b.y,b.z));
    internal static bool HitBasket(BasketState state,IntPtr register,int stock)
    {
        try
        {
            return stock>0&&current!=null&&current.Register==register&&current.Segment(state.Basket.VUID.Value,out var a,out var b)
                &&CarouselVisuals.HitOccupied(state,stock,a,b);
        }
        catch(Exception ex){Warn(ex);return false;}
    }
    // OnHealthChanged (0x1C9E860) inlines ApplyDamage. A rejected ignition
    // still updates the model from the damaged pool. Stock and health are independent.
    [HarmonyPrefix,HarmonyPatch(typeof(AmmoRack),"OnHealthChanged",new[]{typeof(IDurable),typeof(HealthChangeInfo)})]
    private static bool Rack(AmmoRack __instance,IDurable __0,HealthChangeInfo __1)
    {
        try
        {
            if(__1.Delta>=0||!BustleRuntime.IsPart(__instance))return true;
            int amount=__instance.behaviour?.AmountStored??0;
            if(amount>0&&current!=null&&current.Register==__instance.Vehicle?.Behaviour?.TryCast<VehicleBehaviour>()?.healthRegister?.Pointer
                &&current.Segment(__instance.VUID.Value,out var a,out var b)
                &&AutoloaderVisuals.HitOccupied(__instance,amount,a,b))return true;
            if(__instance.model is {} model)
            {
                var hp=__0.HealthInfo;
                model.HealthFraction=hp.Max>0?hp.Current/hp.Max:0;
            }
        }
        catch(Exception ex){Warn(ex);}
        return false;
    }
}
