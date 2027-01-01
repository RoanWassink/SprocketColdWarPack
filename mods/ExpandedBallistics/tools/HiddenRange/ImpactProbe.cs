using System.Security.Cryptography;
using System.Text.Json;
using System.Reflection;
using Sprocket.TurretBaskets;
using Sprocket.Vehicles.Turrets;
using HarmonyLib;
using Sprocket;
using Sprocket.DamageModelling;
using Sprocket.Vehicles;
using Sprocket.Vehicles.Weapons;
using Sprocket.Vehicles.AmmunitionStorage;
using UnityEngine;

namespace SprocketHiddenTest;

// Test DLL only. Copy scalars while the simulation and its pooled data are
// valid. Never edit a fragment or substitute a return value.
internal static class ImpactProbe
{
    internal static Vector3? FirstBlast;
    internal static void Install()
    {
        if(!Application.isBatchMode||Plugin.Env("SAVE").Length==0)
            throw new InvalidOperationException("The impact probe requires the isolated test runner.");
        using var stream=File.OpenRead(Path.Combine(BepInEx.Paths.GameRootPath,"GameAssembly.dll"));
        using var sha=SHA256.Create();
        if(Convert.ToHexString(sha.ComputeHash(stream))!="3715839904BBC520C11F1BEB9DCFEDF06CC50ADAA7F5D1D005C21855F462D0F3")
            throw new NotSupportedException("Recheck the native test callbacks after a game update.");
        new Harmony("sprocket.hiddentest.observer").PatchAll(typeof(ImpactProbe));
        if(Plugin.Env("TRIAL")=="separation")
            new Harmony("sprocket.hiddentest.launch").PatchAll(typeof(LaunchObserver));
    }
    // Unique 0x1EF83C0, checked against the gated 0.2.57.2 build above.
    internal static class LaunchObserver
    {
        internal static float Impulse,Energy;
        internal static Action<ProjectileInstance>? AtMuzzle;
        [HarmonyPostfix,HarmonyPriority(Priority.Last),HarmonyPatch(typeof(ProjectileRegister),nameof(ProjectileRegister.Launch))]
        private static void Fired(ProjectileRegister __instance,ref ProjectileFireInfo fireInfo)
        {
            Impulse=fireInfo.Impulse;Energy=fireInfo.KineticEnergy;
            var capture=AtMuzzle;AtMuzzle=null;
            if(capture!=null&&__instance.activeIdMap.TryGetValue(fireInfo.ProjectileID,out int index))
                capture(__instance.pool[index]);
        }
    }

    private sealed record Segment(int Index,int Parent,int Path,bool Original,string Flags,
        float[] From,float[]? To,float[] Direction,float Grams,float SpeedMps,int Material,int[] Entities,
        AmmoContact? Ammo);
    private sealed record AmmoContact(int Basket,int Stock,float MinimumGrams,bool Eligible,bool Occupied);
    // Sample the occupied mesh before damage drains the rack or moves its ring.
    // Read the existing loader binding only. Do not call the ignition handler.
    private sealed class Ring
    {
        const BindingFlags Flags=BindingFlags.NonPublic|BindingFlags.Static;
        readonly object state;
        readonly int stock;
        internal readonly int Id;
        readonly float minimum;
        readonly MethodInfo eligible,occupied;
        internal Ring(TurretBasket basket,int amount)
        {
            var dll=AppDomain.CurrentDomain.GetAssemblies().Single(a=>a.GetName().Name=="SprocketCarouselAutoloader");
            Type Mod(string name)=>dll.GetType("SprocketCarouselAutoloader."+name,true)!;
            var map=(System.Collections.IDictionary)Mod("CarouselRuntime").GetField("States",Flags)!.GetValue(null)!;
            state=map[basket.Pointer]??throw new InvalidOperationException("Geen bestaande carrousel");
            Id=basket.VUID.Value;stock=amount;
            minimum=((BepInEx.Configuration.ConfigEntry<float>)Mod("Plugin").GetField("MinimumSpallGrams",Flags)!.GetValue(null)!).Value;
            eligible=Mod("AmmoPath").GetMethod("Eligible",Flags)!;
            occupied=Mod("CarouselVisuals").GetMethod("HitOccupied",Flags)!;
        }
        internal AmmoContact Inspect(bool original,float mass,float speed,Vector3 start,Vector3 end)
        {
            bool enough=eligible.Invoke(null,new object[]{original,mass,speed,minimum}) is true;
            bool crosses=stock>0&&(end-start).sqrMagnitude>0&&occupied.Invoke(null,new object[]{state,stock,start,end}) is true;
            return new(Id,stock,minimum,enough,crosses);
        }
    }
    private sealed record Hit(int Segment,int Entity,string Component,float Requested,float Result,float? Before,float? After);
    private sealed class Batch
    {
        internal IntPtr Register;
        internal int Depth;
        internal readonly List<(int Segment,int Entity)> Order=new();
        internal readonly Dictionary<int,(string Label,IDurable Pool)> Owners=new();
        public List<Segment> Segments {get;}=new();
        public List<Hit> Hits {get;}=new();
    }
    private sealed class Capture
    {
        internal Matrix4x4 ToLocal;
        internal IntPtr Target;
        internal Ring? Basket;
        public List<Batch> Batches {get;}=new();
        public List<object> Effects {get;}=new();
        public List<object> Fires {get;}=new();
        public List<string> Errors {get;}=new();
    }
    [ThreadStatic] private static Capture? capture;
    [ThreadStatic] private static Batch? batch;
    internal static void Start(IVehicleGateway target,TurretBasket? basket,int stock)
    {
        var reg=target.Behaviour.TryCast<VehicleBehaviour>()!.healthRegister;
        batch=null;
        capture=new(){ToLocal=target.transform.worldToLocalMatrix,Target=reg.Pointer,
            Basket=basket==null?null:new Ring(basket,stock)};
    }
    internal static void Save(string path)
    {
        var data=capture??throw new InvalidOperationException("No shot observation");
        capture=null;batch=null;
        File.WriteAllText(path,JsonSerializer.Serialize(data,new JsonSerializerOptions {
            NumberHandling=System.Text.Json.Serialization.JsonNumberHandling.AllowNamedFloatingPointLiterals }));
        Plugin.Out.LogInfo($"Trace {Path.GetFileName(path)} simulations={data.Batches.Count}, segments={data.Batches.Sum(b=>b.Segments.Count)}, contacts={data.Batches.Sum(b=>b.Hits.Count)}, effects={data.Effects.Count}, errors={data.Errors.Count}");
    }
    private static float[] Point(Matrix4x4 space,Vector3 position)
    {
        var p=space.MultiplyPoint3x4(position);
        return new[]{p.x,p.y,p.z};
    }

    // 0.2.57.2, unique RVA 0x1D87CA0. ApplyFragmentHits iterates hitObjects
    // in order, issuing an indexed health call even for a zero damage entry.
    [HarmonyPrefix,HarmonyPatch(typeof(PenetrationSimulation),nameof(PenetrationSimulation.ApplyFragmentHits))]
    private static void Before(PenetrationSimulation __instance,out Batch? __state)
    {
        __state=batch;batch=null;
        if(capture is not {} data)return;
        try
        {
            var reg=__instance.damageApplier?.TryCast<VehicleHealthRegister>();
            if(reg==null||reg.Pointer!=data.Target)return;
            var b=new Batch{Register=reg.Pointer};data.Batches.Add(b);
            foreach(var e in reg.entries)
                if(e?.Owner is {} owner&&e.HealthPool is {} pool)
                    b.Owners[owner.VUID.Value]=(owner.ComponentID.ToString(),pool);
            var fragments=__instance.fragments;
            var objects=__instance.objects;
            for(int i=0;i<__instance.FragmentCount;i++)
            {
                var f=fragments[i];
                var entries=f.hitObjects;
                var entities=new int[entries?.Length??0];
                for(int j=0;j<entities.Length;j++)
                {
                    int id=objects[entries![j]].ID;
                    entities[j]=id;b.Order.Add((i,id));
                }
                var start=__instance.SimToWorldSpacePoint(f.spawnPoint);
                var end=__instance.SimToWorldSpacePoint(f.EndPoint);
                var from=Point(data.ToLocal,start);
                var to=Point(data.ToLocal,end);
                var dir=data.ToLocal.MultiplyVector(__instance.SimToWorldSpaceDirection(f.direction)).normalized;
                // The game can leave an unbounded ray after exiting the model.
                // Preserve its heading separately, without inventing a hit point.
                bool original=(f.flags&FragmentFlag.OriginalPenetrator)!=0;
                var ammo=data.Basket is {} ring&&entities.Contains(ring.Id)
                    ?ring.Inspect(original,f.mass,f.speed,start,end):null;
                b.Segments.Add(new(i,f.parentIndex,f.pathIndex,original,
                    f.flags.ToString(),from,to.All(float.IsFinite)?to:null,new[]{dir.x,dir.y,dir.z},
                    1000*f.mass,f.speed,f.materialIndex,entities,ammo));
            }
            batch=b;
        }
        catch(Exception ex){data.Errors.Add("Snapshot "+ex.Message);}
    }
    [HarmonyFinalizer,HarmonyPatch(typeof(PenetrationSimulation),nameof(PenetrationSimulation.ApplyFragmentHits))]
    private static void After(Batch? __state)
    {
        if(batch is {} b)
        {
            if(b.Order.Count!=b.Hits.Count)capture?.Errors.Add($"Contacts {b.Hits.Count}/{b.Order.Count}");
            b.Owners.Clear();
        }
        batch=__state;
    }

    private sealed record Call(int Entity,string Name,IDurable? Pool,float? Before);
    // 0x1FE23D0, indexed overload only. Ignore nested secondary damage.
    [HarmonyPrefix,HarmonyPatch(typeof(VehicleHealthRegister),nameof(VehicleHealthRegister.Sprocket_DamageModelling_IDamageApplier_HealthDelta),
        new[]{typeof(int),typeof(float),typeof(DamageModelDamageModifiers)})]
    private static void Enter(VehicleHealthRegister __instance,int __0,out Call? __state)
    {
        __state=null;
        if(batch is not {} b||b.Register!=__instance.Pointer)return;
        __state=new(__0,"Unknown",null,null);
        if(b.Depth++!=0)return;
        try
        {
            if(b.Owners.TryGetValue(__0,out var owner))
                __state=new(__0,owner.Label,owner.Pool,owner.Pool.HealthInfo.Current);
        }
        catch(Exception ex){capture?.Errors.Add("Health before "+ex.Message);}
    }
    [HarmonyFinalizer,HarmonyPatch(typeof(VehicleHealthRegister),nameof(VehicleHealthRegister.Sprocket_DamageModelling_IDamageApplier_HealthDelta),
        new[]{typeof(int),typeof(float),typeof(DamageModelDamageModifiers)})]
    private static void Leave(Call? __state,float __1,float __result)
    {
        if(__state==null||batch is not {} b||--b.Depth!=0)return;
        try
        {
            int n=b.Hits.Count;
            bool matches=n<b.Order.Count&&b.Order[n].Entity==__state.Entity;
            if(!matches)capture?.Errors.Add("Mismatched contact "+n);
            b.Hits.Add(new(matches?b.Order[n].Segment:-1,__state.Entity,__state.Name,__1,__result,
                __state.Before,__state.Pool?.HealthInfo.Current));
        }
        catch(Exception ex){capture?.Errors.Add("Health after "+ex.Message);}
    }

    // 0x2116340. Inspect the graph actually assigned to this pooled instance.
    [HarmonyPostfix,HarmonyPatch(typeof(ProjectileImpactEffect),nameof(ProjectileImpactEffect.PlayEffect))]
    private static void Effect(ProjectileImpactEffect __instance,ProjectileEffectInfo __0)
    {
        if(capture is not {} data||__0.Type!=ProjectileEffectType.Explosion)return;
        FirstBlast??=__0.Position;
        try
        {
            var v=__instance.visualEffect;
            int velocity=Shader.PropertyToID("Inherited Velocity"),calibre=Shader.PropertyToID("Calibre");
            data.Effects.Add(new{Asset=v.visualEffectAsset.name,Scale=__instance.transform.localScale.x,
                Lifetime=__instance.lifeTime,Audio=__instance.audioSource.clip?.name,
                CalibreMm=__0.Calibre,HasVelocity=v.HasVector3(velocity),HasCalibre=v.HasFloat(calibre),
                Position=Point(data.ToLocal,__instance.transform.position)});
        }
        catch(Exception ex){data.Errors.Add("Effect "+ex.Message);}
    }

    // 0x211B090, native ammunition fire after a successful ignition.
    [HarmonyPostfix,HarmonyPatch(typeof(FireEffect),nameof(FireEffect.PlayEffect),
        new[]{typeof(Transform),typeof(Vector3),typeof(Vector3),typeof(IFireIntensitySource),typeof(bool)})]
    private static void Fire(FireEffect __instance,Vector3 __1)
    {
        if(capture is not {Basket:not null} data)return;
        try
        {
            var v=__instance.visualEffect;
            var fire=new{Asset=v.visualEffectAsset.name,HasDetail=v.HasBool(Shader.PropertyToID("High Detail")),
                Offset=Vector3.Distance(__1,__instance.transform.position),Lifetime=__instance.lifeTime,
                Audio=__instance.audioSource?.clip?.name,Bound=__instance.intensitySource!=null};
            data.Fires.Add(fire);
            Plugin.Out.LogInfo($"Brand {fire}");
        }
        catch(Exception ex){data.Errors.Add("Fire "+ex.Message);}
    }
}
