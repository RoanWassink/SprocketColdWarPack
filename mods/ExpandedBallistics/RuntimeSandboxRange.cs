using BepInEx.Configuration;
using HarmonyLib;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Sprocket;
using Sprocket.GameControl;
using Sprocket.Gameplay;
using Sprocket.Vehicles;
using Sprocket.Vehicles.Missions;
using Sprocket.Vehicles.Spawning;
using UnityEngine;
using Object=UnityEngine.Object;

namespace SprocketExpandedBallistics;

internal static class RuntimeSandboxRange
{
    private const string Owner="sprocket.expandedballistics.flatrange";
    private const string Scene="Assets/Scenes/Game Scenes/Sandbox (Low performance).unity";
    private static ConfigEntry<string>? setting;
    private static MapExtension? active;
    private static RangeTarget[] lanes=Array.Empty<RangeTarget>();
    private static IntPtr source;
    internal static bool Running=>lanes.Length>0;
    internal static int? Lane(Vector3 root)=>SandboxRange.Match(lanes,root.x,root.z);
    private static Harmony? patches;

    internal static void Install(ConfigFile config)
    {
        // Only this scene layout and this build's three native methods have been checked.
        if(GameBuildGate.Hash!=GameBuildGate.Build02572)return;
        try
        {
            setting=config.Bind("Sandbox","Flat range",SandboxRange.Off,new ConfigDescription(
                "Choose a distance, all seven copies, or six ammunition test vehicles. Restart the flat sandbox test to apply.",
                new AcceptableValueList<string>(SandboxRange.Choices)));
            RangeTrials.Configure(config);
            patches=new Harmony(Owner);
            patches.PatchAll(typeof(RuntimeSandboxRange));
        }
        catch(Exception ex){Unload();Warn(ex.Message);}
    }

    private static void Warn(string message)=>Plugin.ModLog.LogWarning("[Flat range] "+message);
    internal static void Unload()
    {
        Clear();
        try{patches?.UnpatchSelf();}catch(Exception ex){Warn(ex.Message);}
        patches=null;
    }
    private static void Clear()
    {
        lanes=Array.Empty<RangeTarget>();source=IntPtr.Zero;
        RangeTrials.Reset();
        var old=active;active=null;
        try{old?.Restore();}catch(Exception ex){Warn("Could not restore the flat sandbox. "+ex.Message);}
    }

    [HarmonyPatch(typeof(MissionScenarioGameState),nameof(MissionScenarioGameState.Exit)),HarmonyPrefix]
    private static void Exit()=>Clear();

    [HarmonyPatch(typeof(StageVehicleSpawnEvent),nameof(StageVehicleSpawnEvent.StageReset)),HarmonyPostfix]
    private static void Reset(StageVehicleSpawnEvent __instance)
    {
        if(source!=IntPtr.Zero&&source==__instance.Pointer)Clear();
    }

    // Let the same native event build and reset the copies. Preserve its team,
    // group and normal spawn, and never take over a custom target list.
    [HarmonyPatch(typeof(StageVehicleSpawnEvent),nameof(StageVehicleSpawnEvent.GetSpawnInstances)),HarmonyPostfix,HarmonyPriority(Priority.Last)]
    private static void Spawn(StageVehicleSpawnEvent __instance,ref Il2CppStructArray<VehicleSpawnInstance> __result)
    {
        try
        {
            if(RangeTrials.Instances(__instance,ref __result))return;
            if(setting==null||setting.Value==SandboxRange.Off||__result==null||__result.Length!=1||
                __instance.gameObject.scene.path!=Scene||__instance.blueprintSource==null||
                __instance.blueprintSource.Mode!=SpawnMode.EditorExitSave||__instance.gameObject.name!="Vehicle Spawner")return;
            Clear();
            source=__instance.Pointer;
            var mode=Object.FindObjectOfType<GameController>()?.gamemode?.TryCast<ScenarioGameMode>();
            var player=mode?.sharedState?.PlayerVehicle?.TryCast<IVehicleGateway>();
            var body=player?.Behaviour?.TryCast<VehicleBehaviour>();
            if(player==null||body==null||!body.initiated){Warn("Player tank is still loading. Kept the standard target.");return;}
            var centre=body.transform.TransformPoint(body.LocalBounds.center);
            var offset=Quaternion.Inverse(player.transform.rotation)*(centre-player.transform.position);
            var targets=SandboxRange.Layout(setting.Value,centre.x,centre.z).ToArray();
            if(targets.Length==0)return;
            var stock=__result[0];
            var ground=GameObject.Find("Environment/Terrain")?.GetComponent<BoxCollider>();
            if(ground==null||ground.gameObject.scene.path!=Scene||!Surface(ground,stock.position,out float y))
            {Warn("Could not identify the flat sandbox floor. Kept the standard target.");return;}
            if(targets.Any(t=>t.Z>ground.bounds.max.z-20))
            {
                active=new MapExtension(ground);
                active.Extend();
            }
            var result=new Il2CppStructArray<VehicleSpawnInstance>(targets.Length+1);
            result[0]=stock;
            for(int i=0;i<targets.Length;i++)
            {
                var target=targets[i];
                var copy=stock;
                copy.rotation=Quaternion.Euler(0,(float)target.Yaw,0);
                var root=new Vector3((float)target.X,0,(float)target.Z);
                if(target.Vehicle<0)root-=copy.rotation*offset;
                if(!Surface(ground,root,out var height))
                    throw new InvalidOperationException($"No clear ground at {target.Metres} m.");
                root.y=height+(stock.position.y-y);
                copy.position=root;
                result[i+1]=copy;
            }
            if(setting.Value==SandboxRange.Trials)
            {
                Plugin.ModLog.LogInfo("[Flat range] Starting ammunition tests.");
                RangeTrials.Start(__instance,player,targets,result);
                lanes=targets;
                return;
            }
            __result=result;
            lanes=targets;
            Plugin.ModLog.LogInfo("[Flat range] Added targets at "+string.Join(", ",targets.Select(t=>t.Metres+" m"))+".");
        }
        catch(Exception ex){Clear();Warn("Could not add targets. "+ex.Message);}
    }

    private static bool Surface(BoxCollider floor,Vector3 position,out float y)
    {
        y=0;
        var bounds=floor.bounds;
        if(!(Mathf.Abs(position.x-bounds.center.x)<bounds.extents.x-10&&
             Mathf.Abs(position.z-bounds.center.z)<bounds.extents.z-10))return false;
        foreach(var hit in Physics.RaycastAll(new Vector3(position.x,2000,position.z),Vector3.down,4000,~0,QueryTriggerInteraction.Ignore))
        {
            if(hit.collider!=floor||hit.normal.y<.99f)continue;
            y=hit.point.y;return true;
        }
        return false;
    }

    // The stock mesh is statically batched. Extend the existing flat collider
    // and add a separate visible surface so the driving surface has no seam.
    private sealed class MapExtension
    {
        private readonly BoxCollider floor;
        private readonly WorldBounds walls;
        private readonly Transform outline;
        private readonly Camera? camera;
        private readonly Vector3 floorSize,floorCentre,wallSize,wallPosition,outlineSize;
        private readonly float far;
        private UnityEngine.Rendering.MinFloatParameter? visibility;
        private float originalVisibility;
        private readonly List<(BoxCollider Wall,Vector3 Centre,Vector3 Size)> sides=new();
        private GameObject? apron;

        internal MapExtension(BoxCollider terrain)
        {
            floor=terrain;
            walls=GameObject.Find("GameController/World Bounds")?.GetComponent<WorldBounds>()
                ??throw new InvalidOperationException("The sandbox boundary is missing.");
            outline=walls.graphicTransform;
            var view=GameObject.Find("Player/Camera")?.GetComponent<Camera>()??Camera.main;
            camera=view!=null&&view.gameObject.scene.path==Scene?view:null;
            if(walls.gameObject.scene.path!=Scene||
               outline==null||walls.colliders.Length!=4||Mathf.Abs(floor.bounds.max.z-1250)>1||
               Mathf.Abs(floor.bounds.size.z-2000)>1||Mathf.Abs(walls.size.z-2000)>1)
                throw new InvalidOperationException("The sandbox layout has changed.");
            floorSize=floor.size;floorCentre=floor.center;wallSize=walls.size;
            wallPosition=walls.transform.position;outlineSize=outline.localScale;far=camera!=null?camera.farClipPlane:0;
            foreach(var wall in walls.colliders)sides.Add((wall,wall.center,wall.size));
        }

        internal void Extend()
        {
            const float length=SandboxRange.ExtraLength;
            var add=Vector3.forward*length;
            var bounds=floor.bounds;
            apron=GameObject.CreatePrimitive(PrimitiveType.Cube);
            apron.name="Flat sandbox range";
            apron.GetComponent<Collider>().enabled=false;
            apron.layer=floor.gameObject.layer;
            apron.transform.SetParent(floor.transform.parent,false);
            apron.transform.localScale=new Vector3(bounds.size.x,1,length);
            apron.transform.position=new Vector3(bounds.center.x,bounds.max.y-.5f,bounds.max.z+length/2);
            apron.GetComponent<Renderer>().sharedMaterial=floor.GetComponent<Renderer>().sharedMaterial;
            floor.size=floorSize+add/floor.transform.lossyScale.z;
            floor.center=floorCentre+add/(2*floor.transform.lossyScale.z);
            walls.transform.position=wallPosition+add*.5f;
            walls.size=wallSize+add;
            outline.localScale=outlineSize+add;
            foreach(var (wall,centre,size) in sides)
                if(size.z>1000)wall.size=size+add;
                else wall.center=centre+add*(centre.z>0?.5f:-.5f);
            if(camera!=null)camera.farClipPlane=Mathf.Max(far,SandboxRange.ViewDistance);
            else Warn("The player camera is still loading. The farthest target may be hard to see.");
            Physics.SyncTransforms();
            // The scene fades distant targets into the sky at the original 1 km fog setting.
            // Use this volume's runtime instance, never the shared profile.
            try
            {
                var sky=GameObject.Find("Environment/Sky and Fog Volume");
                if(sky==null||sky.scene.path!=Scene)return;
                var volume=sky.GetComponent<UnityEngine.Rendering.Volume>();
                if(volume==null)return;
                var components=volume.profile.components;
                for(int i=0;i<components.Count;i++)
                {
                    var fog=components[i].TryCast<UnityEngine.Rendering.HighDefinition.Fog>();
                    if(fog==null)continue;
                    var distance=fog.meanFreePath;
                    originalVisibility=distance.value;
                    visibility=distance;
                    distance.value=Mathf.Max(originalVisibility,8000);
                    break;
                }
            }
            catch(Exception ex){Warn("Kept the original fog. "+ex.Message);}
        }

        internal void Restore()
        {
            if(apron!=null){apron.SetActive(false);Object.Destroy(apron);}
            if(camera!=null)camera.farClipPlane=far;
            if(floor!=null){floor.size=floorSize;floor.center=floorCentre;}
            if(walls!=null){walls.size=wallSize;walls.transform.position=wallPosition;}
            if(outline!=null)outline.localScale=outlineSize;
            foreach(var (wall,centre,size) in sides)
                if(wall!=null){wall.center=centre;wall.size=size;}
            Physics.SyncTransforms();
            if(visibility!=null)visibility.value=originalVisibility;
        }
    }
}
