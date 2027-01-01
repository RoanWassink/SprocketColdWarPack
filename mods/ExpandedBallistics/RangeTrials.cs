using BepInEx.Configuration;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Sprocket;
using Sprocket.Vehicles;
using Sprocket.Vehicles.Cannons;
using Sprocket.Vehicles.Missions;
using Sprocket.Vehicles.Spawning;
using Sprocket.Vehicles.Weapons;
using Sprocket.WeaponFramework;
using UnityEngine;
using Object=UnityEngine.Object;

namespace SprocketExpandedBallistics;

// Each native stage event owns exactly one blueprint. Its own spawner handles
// registration, behaviour and teardown, including when leaving Play early.
internal static class RangeTrials
{
    private sealed record Group(StageVehicleSpawnEvent Event,RangeTarget[] Targets,
        Il2CppStructArray<VehicleSpawnInstance> Positions,string Name,HashSet<int> Ready);
    private static readonly List<Group> groups=new();
    private static ConfigEntry<string> faction=null!;
    private static ConfigEntry<string>[] names=Array.Empty<ConfigEntry<string>>();
    private static Il2CppSystem.Threading.CancellationTokenSource? cancel;
    private static IntPtr player;
    private static int current;
    private static float deadline,nextCheck,waitForFirstLoadUntil;

    internal static void Configure(ConfigFile config)
    {
        faction=config.Bind("Sandbox","Test faction","","Folder containing the test vehicles. Leave blank for the current faction.");
        names=new[]{
            config.Bind("Sandbox","Carousel target","T-72A","One carousel and no spare racks. Use a single ammunition type."),
            config.Bind("Sandbox","Steel target","PZ4","Steel tank shown from the side and front."),
            config.Bind("Sandbox","Composite target","Challenger 1 Mk3","Tank with composite frontal armour.")};
    }

    internal static bool Instances(StageVehicleSpawnEvent source,ref Il2CppStructArray<VehicleSpawnInstance> result)
    {
        foreach(var group in groups)
            if(group.Event.Pointer==source.Pointer){result=group.Positions;return true;}
        return false;
    }

    private static void Resolve(VehicleSource source,string folder,string name)
    {
        foreach(var part in new[]{folder,name})
            if(string.IsNullOrWhiteSpace(part)||part is "." or ".."||part.IndexOfAny(Path.GetInvalidFileNameChars())>=0)
                throw new InvalidOperationException("Choose a faction and vehicle name without a path.");
        var path=Path.GetFullPath(Path.Combine(SprocketIO.FactionDirectory,folder,"Blueprints","Vehicles",name+".blueprint"));
        if(!File.Exists(path))throw new FileNotFoundException("Missing test vehicle "+path);
        source.Mode=SpawnMode.Explicit;
        source.BlueprintName=name;
        foreach(var (location,directory) in new[]{
            (GameDataDirectory.CurrentFaction,""),
            (GameDataDirectory.Factions,"../../"+folder+"/Blueprints/Vehicles"),
            (GameDataDirectory.Factions,folder+"/Blueprints/Vehicles")})
        {
            source.Source=location;source.Subdirectory=directory;
            var actual=source.GetPath();
            if(!string.IsNullOrEmpty(actual)&&string.Equals(Path.GetFullPath(actual),path,StringComparison.OrdinalIgnoreCase))return;
        }
        throw new InvalidOperationException("The game could not resolve "+path);
    }

    internal static void Start(StageVehicleSpawnEvent stock,IVehicleGateway owner,RangeTarget[] targets,
        Il2CppStructArray<VehicleSpawnInstance> positions)
    {
        var folder=string.IsNullOrWhiteSpace(faction.Value)?SprocketIO.CurrentFactionName:faction.Value;
        player=owner.Pointer;
        foreach(var batch in targets.Select((t,i)=>(t,i)).GroupBy(p=>p.t.Vehicle))
        {
            string name=names[batch.Key].Value;
            var points=batch.ToArray();
            var array=new Il2CppStructArray<VehicleSpawnInstance>(points.Length);
            for(int i=0;i<points.Length;i++)array[i]=positions[points[i].i+1];
            var go=Object.Instantiate(stock.gameObject,stock.transform.parent);
            go.name="EB range "+name;
            var clone=go.GetComponent<StageVehicleSpawnEvent>();
            if(clone==null){Object.Destroy(go);throw new InvalidOperationException("Missing vehicle spawn event.");}
            clone.enabled=false;
            groups.Add(new(clone,points.Select(p=>p.t).ToArray(),array,name,new()));
            if(clone.blueprintSource==null||clone.blueprintSource.Pointer==stock.blueprintSource.Pointer)
                throw new InvalidOperationException("No independent vehicle source.");
            Resolve(clone.blueprintSource,folder,name);
            if(stock.register!=null)clone.SetVehicleRegister(stock.register);
        }
        cancel=new();
        Begin();
    }

    private static void Begin()
    {
        nextCheck=Time.realtimeSinceStartup;
        waitForFirstLoadUntil=nextCheck+3;
        deadline=nextCheck+30;
        groups[current].Event.StageStart(cancel!.Token);
    }

    private static void Advance()
    {
        if(++current>=groups.Count)return;
        try{Begin();}
        catch(Exception ex)
        {
            Plugin.ModLog.LogWarning($"[Flat range] Could not start {groups[current].Name}. {ex.GetBaseException().Message}");
            current=groups.Count;
        }
    }

    // Only touch vehicles returned by our own event, never a nearby player or
    // a matching design elsewhere. The rack can become available after Spawn.
    private static int Count<T>(Il2CppSystem.Collections.Generic.IReadOnlyList<T> items)=>
        items.Cast<Il2CppSystem.Collections.Generic.IReadOnlyCollection<T>>().Count;
    private static string? Stock(IVehicleGateway vehicle,int quarters)
    {
        var api=AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(a=>a.GetName().Name=="SprocketCarouselAutoloader")
            ?.GetType("SprocketCarouselAutoloader.AmmoStorageApi")?.GetMethod("PrepareRangeCarousel")
            ??throw new InvalidOperationException("Update Carousel Autoloader for ammunition tests.");
        var items=vehicle.ObjectReader.Items;
        for(int i=0;i<Count(items);i++)
        {
            var parts=items[i].Components;
            for(int j=0;j<Count(parts);j++)
            {
                var cannon=parts[j].TryCast<Cannon>();
                if(cannon==null||cannon.Vehicle.Pointer!=vehicle.Pointer)continue;
                // On a repeat Play the native first load can run after Spawned.
                // Let it debit the rack before setting the trial stock. Give
                // idle designs without an initial load a bounded grace period.
                var task=cannon.Behaviour?.LoadTask?.TryCast<LoadTask>();
                if(task?.State!=LoadState.Loaded&&Time.realtimeSinceStartup<waitForFirstLoadUntil)continue;
                object[] args={cannon,quarters,0,0};
                if(api.Invoke(null,args) is true)return $"carousel {args[2]}/{args[3]}";
                // The native loader may have moved one of the initial rounds
                // to the breech before the first check. Count it separately.
                if(quarters==4&&args[2] is int count&&args[3] is int capacity&&capacity>1&&count==capacity-1)
                {
                    if(task?.State==LoadState.Loaded&&task.currentRequest is LoadRequest.None or LoadRequest.Unused)
                        return $"carousel {count}/{capacity}, 1 chambered";
                }
            }
        }
        return null;
    }

    internal static void Tick()
    {
        if(current>=groups.Count||Time.realtimeSinceStartup<nextCheck)return;
        nextCheck=Time.realtimeSinceStartup+.2f;
        var group=groups[current];
        try
        {
            if(Time.realtimeSinceStartup>deadline)throw new TimeoutException("Timed out waiting for the vehicle or its ammunition.");
            var spawns=group.Event.spawns;
            if(spawns==null||spawns.Length!=group.Targets.Length)return;
            for(int i=0;i<spawns.Length;i++)
            {
                var spawn=spawns[i];
                if(spawn==null||!spawn.Spawned)continue;
                var vehicle=spawn.Vehicle?.TryCast<IVehicleGateway>();
                if(vehicle==null||vehicle.Pointer==player||vehicle.Behaviour?.TryCast<VehicleBehaviour>() is not {initiated:true} body)continue;
                var centre=body.transform.TransformPoint(body.LocalBounds.center);
                var lane=SandboxRange.Match(group.Targets,centre.x,centre.z);
                if(lane==null||group.Ready.Contains(lane.Value))continue;
                var t=group.Targets.Single(t=>t.Metres==lane);
                var detail=t.Quarters<0?"armour":Stock(vehicle,t.Quarters);
                if(detail==null)continue;
                group.Ready.Add(t.Metres);
                Plugin.ModLog.LogInfo($"[Flat range] Ready {t.Metres} m, {group.Name}, {detail}.");
            }
            if(group.Ready.Count==group.Targets.Length)Advance();
        }
        catch(Exception ex)
        {
            Plugin.ModLog.LogWarning($"[Flat range] Could not verify {group.Name}. {ex.GetBaseException().Message}");
            Advance();
        }
    }

    internal static void Reset()
    {
        if(groups.Count==0&&cancel==null)return;
        var previous=cancel;cancel=null;
        var old=groups.ToArray();groups.Clear();current=0;player=IntPtr.Zero;
        try{previous?.Cancel();}catch(Exception ex){Plugin.ModLog.LogWarning(ex.Message);}
        foreach(var group in old)
        {
            if(group.Event==null)continue;
            try{if(group.Event.spawns!=null)group.Event.StageReset();}
            catch(Exception ex){Plugin.ModLog.LogWarning("[Flat range] "+ex.Message);}
            finally{if(group.Event!=null)Object.Destroy(group.Event.gameObject);}
        }
    }
}
