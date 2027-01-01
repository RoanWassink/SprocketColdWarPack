using System.Text;
using BepInEx;
using BepInEx.Unity.IL2CPP;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Sprocket;
using Sprocket.GameControl;
using Sprocket.SceneManagement;
using Sprocket.Vehicles;
using Sprocket.Vehicles.Cannons;
using Sprocket.Vehicles.Weapons;
using Sprocket.Vehicles.AmmunitionStorage;
using Sprocket.VehicleDesigner;
using Sprocket.Vehicles.Serialization;
using UnityEngine;
using UnityEngine.Rendering.HighDefinition;
using NativeTask = Il2CppSystem.Threading.Tasks.Task;

namespace SprocketHiddenTest;

/// <summary>Alleen voor de testmap. De schietproef registreert fragmenten en schade via ImpactProbe.</summary>
[BepInPlugin("sprocket.hiddentest", "Sprocket Hidden Test", "0.1.0")]
public class Plugin : BasePlugin
{
    internal static BepInEx.Logging.ManualLogSource Out = null!;
    internal static string Env(string name) => Environment.GetEnvironmentVariable("SPROCKET_TEST_" + name) ?? "";

    public override void Load()
    {
        Out = Log;
        AudioListener.volume = 0f;
        Application.runInBackground = true;
        Application.targetFrameRate = 60;
        Paths("bij laden van de mod");
        if (Env("SAVE") is { Length: > 0 } save)
        {
            // De spelersmap in Documenten wordt voor deze start vervangen door een eigen map.
            Directory.CreateDirectory(Path.Combine(save, "Factions"));
            SprocketIO.sprocketSaveDirectory = save;
            SprocketIO.factionDirectoryPath = Path.Combine(save, "Factions");
            Paths("na omleiden");
        }
        AddComponent<Runner>();
    }

    internal static void Paths(string when) => Out.LogInfo($"mappen {when}: documenten='{SprocketIO.DocumentsDirectory}' facties='{SprocketIO.FactionDirectory}' "
        + $"veld='{SprocketIO.sprocketSaveDirectory}' factie='{SprocketIO.CurrentFactionName}'");
}

public partial class Runner : MonoBehaviour
{
    public Runner(IntPtr p) : base(p) { }

    enum Step { Menu, Editor, Vehicle, Settle, Photo, Play, Range, Overview, Load, Observe, Return, Done }
    ScenarioGameMode Mode()=>FindObjectOfType<GameController>().gamemode.TryCast<ScenarioGameMode>() ?? throw new Exception("Geen scenario");
    Step step;
    float since;
    int frames;
    NativeTask? task;
    Camera? cam;
    RenderTexture? rt;

    void Update()
    {
        AudioListener.volume = 0f;
        if (step == Step.Done) return;
        try { Tick(); }
        catch (Exception e) { Finish(1, "fout bij stap " + step + ": " + e); }
        if (step != Step.Done && Time.realtimeSinceStartup - since > 60f) Finish(1, "stap " + step + " duurde langer dan 60 s");
    }

    void Next(Step s) { Plugin.Out.LogInfo($"stap {step} klaar na {Time.realtimeSinceStartup - since:0.0} s (beeld {Time.frameCount})"); step = s; since = Time.realtimeSinceStartup; frames = 0; }

    void Tick()
    {
        frames++;
        switch (step)
        {
            case Step.Menu:
                var menu = FindObjectOfType<Sprocket.MainMenu>();
                if (menu == null || !menu.sceneStarted || frames < 60) return;
                Plugin.Paths("in het hoofdmenu");
                Plugin.Out.LogInfo($"batchmode={Application.isBatchMode} gpu='{SystemInfo.graphicsDeviceName}' api={SystemInfo.graphicsDeviceType}");
                if (Plugin.Env("SCENARIO") != "vehicle") { Finish(0, "hoofdmenu gehaald"); return; }
                var args = new Il2CppReferenceArray<Il2CppSystem.Object>(new Il2CppSystem.Object[] { new GameSetupContext { Mode = SupportedGameModes.Sandbox } });
                task = ISceneManager.Instance.Load("Sandbox (Low performance)", args, SceneLoadOptions.None, Il2CppSystem.Threading.CancellationToken.None);
                Next(Step.Editor);
                return;

            case Step.Editor:
                Check();
                var core = FindObjectOfType<VehicleDesignerCore>();
                if (core == null || !core.HasEditor || core.Target == null || core.editorState != VehicleDesignerCore.EditorState.Running) return;
                var file = Plugin.Env("BLUEPRINT");
                if (file.Length == 0) file = Path.Combine(Application.streamingAssetsPath, "Starter", "Blueprints", "Vehicles", "Panther.blueprint");
                var blueprint = IVehicleBlueprintSerializer.Serializer.DeserializeJSON(Prepare(File.ReadAllText(file, Encoding.UTF8)));
                if (blueprint == null) throw new InvalidOperationException("blueprint niet te lezen: " + file);
                task = core.Load(blueprint, Il2CppSystem.Threading.CancellationToken.None);
                Plugin.Out.LogInfo("voertuig laden: " + file);
                Next(Step.Vehicle);
                return;

            case Step.Vehicle:
                Check();
                if (task == null || !task.IsCompleted || frames < 60) return;
                if(RearTest&&round==6&&!reloaded)
                {
                    var edited=FindObjectOfType<VehicleDesignerCore>();
                    var saved=SaveVented(edited.Target.TryCast<IVehicleGateway>()!);
                    task=edited.Load(IVehicleBlueprintSerializer.Serializer.DeserializeJSON(saved),Il2CppSystem.Threading.CancellationToken.None);
                    reloaded=true;
                    Next(Step.Vehicle);
                    return;
                }
                if(round>0&&cam!=null){Next(Step.Photo);return;}
                Aim();
                Next(Step.Settle);
                return;

            case Step.Settle:
                // Elke Update één beeld: HDRP regelt de belichting over meerdere beelden bij.
                cam!.Render();
                if (frames < 90) return;
                Next(Step.Photo);
                return;

            case Step.Photo:
                var png = Path.Combine(Plugin.Env("OUT"), "voertuig.png");
                if(round==0)SaveFrame(png);
                if (Plugin.Env("RANGE") != "1") { Finish(0, "foto geschreven: " + png); return; }
                var play = Mode();
                if (play.activeState?.Pointer != play.editor.Pointer) throw new Exception("Geen ontwerper");
                play.editor.ExitEditor();
                Next(Step.Play);
                return;
            case Step.Play:
                var game = Mode();
                if (frames % 120 == 0) Plugin.Out.LogInfo($"Mode {game.activeState?.StateName}, mission={game.mission.missionRunning}");
                if (game.activeState?.Pointer != game.mission.Pointer || !game.mission.Active || !game.mission.missionRunning) return;
                Next(Step.Range);
                return;
            case Step.Range:
                if(frames % 30 != 0) return;
                var meta = FindObjectsOfType<Sprocket.Vehicles.Missions.StageVehicleSpawnEvent>();
                var cmds = meta.Where(e=>e.gameObject.name.StartsWith("EB range ")).ToArray();
                var positions = cmds.SelectMany(e => (e.spawns?.ToArray() ?? Array.Empty<Sprocket.Vehicles.Spawning.VehicleSpawn>()))
                    .Where(s => s != null && s.Spawned && s.Vehicle != null)
                    .Select(s=>s.Vehicle.TryCast<Sprocket.Vehicles.IVehicleGateway>()!.transform.position).ToArray();
                Plugin.Out.LogInfo($"Testdoelen {positions.Length} in {cmds.Length} groepen");
                if(positions.Length!=6||frames<150) return;
                foreach(var group in cmds.Where(e=>e.gameObject.name=="EB range T-72A"&&e.spawns!=null))
                    foreach(var spawn in group.spawns)
                        if(spawn!=null&&spawn.Spawned)InspectStock(spawn.Vehicle.TryCast<IVehicleGateway>()!);
                var start = Mode().sharedState.PlayerVehicle.TryCast<Sprocket.Vehicles.IVehicleGateway>()!.transform.position;
                foreach(var pos in positions)Plugin.Out.LogInfo($"positie {pos} vanaf {start}");
                cam!.transform.position=start+new Vector3(0,38,19);
                cam.transform.LookAt(start+new Vector3(0,0,117));
                cam.fieldOfView=46;
                Next(Step.Overview);
                return;
            case Step.Overview:
                cam!.Render();
                if(frames<90)return;
                SaveFrame(Path.Combine(Plugin.Env("OUT"),"range.png"));
                if(Profiles.Length>0)Next(Step.Load);
                else ReturnToEditor();
                return;
            case Step.Load:
                LoadAndFire();
                return;
            case Step.Observe:
                Observe();
                return;
            case Step.Return:
                var design=Mode();
                if(frames<90||design.activeState?.Pointer!=design.editor.Pointer||!design.editor.Active) return;
                if(FindObjectsOfType<Sprocket.Vehicles.Missions.StageVehicleSpawnEvent>().Any(e=>e.gameObject.name.StartsWith("EB range ")))throw new Exception("Doelgroepen over na terugkeer");
                if(++round<Profiles.Length){shot=0;task=null;Next(Step.Editor);return;}
                Finish(failures.Count==0?0:1,failures.Count>0?string.Join(", ",failures):
                    Profiles.Length==0?"Zes testdoelen geladen en terug naar editor.":$"{Profiles.Sum(p=>Models?1:p=="carousel"?3:2)} schoten gecontroleerd en terug naar editor.");
                return;
        }
    }

    static int Count<T>(Il2CppSystem.Collections.Generic.IReadOnlyList<T> list)=>
        list.Cast<Il2CppSystem.Collections.Generic.IReadOnlyCollection<T>>().Count;
    static void InspectStock(IVehicleGateway tank)
    {
        var storage=AppDomain.CurrentDomain.GetAssemblies().Single(a=>a.GetName().Name=="SprocketCarouselAutoloader")
            .GetType("SprocketCarouselAutoloader.AmmoStorageApi")!.GetMethod("GetStorage")!;
        var items=tank.ObjectReader.Items;
        for(int i=0;i<Count(items);i++)
        {
            var parts=items[i].Components;
            for(int j=0;j<Count(parts);j++)
            {
                if(parts[j].TryCast<Cannon>() is not {} cannon)continue;
                object?[] args={cannon,0,0,null};
                var task=cannon.Behaviour?.LoadTask?.TryCast<LoadTask>();
                if(storage.Invoke(null,args) is int status&&status==1&&args[3] is AmmoRackBehaviour rack)
                    Plugin.Out.LogInfo($"Live {tank.transform.position} stock {rack.AmountStored}/{rack.Capacity} state={task?.State} request={task?.currentRequest}");
            }
        }
    }

    void Check()
    {
        if (task != null && (task.IsFaulted || task.IsCanceled)) throw new InvalidOperationException("taak van het spel mislukt: " + task.Exception?.ToString());
    }

    /// <summary>Eigen camera naar een afbeelding in het geheugen, schuin voor het voertuig.</summary>
    void Aim()
    {
        Bounds? box = null; int n = 0;
        foreach (var r in FindObjectsOfType<MeshRenderer>())
        {
            if (!r.enabled || r.GetComponentInParent<Sprocket.Vehicles.Vehicle>() == null) continue;
            n++;
            if (box == null) box = r.bounds; else { var b = box.Value; b.Encapsulate(r.bounds); box = b; }
        }
        var main = Camera.main;
        Plugin.Out.LogInfo($"onderdelen op het voertuig: {n}, doos: {(box == null ? "geen" : box.Value.ToString())}, hoofdcamera: {(main == null ? "geen" : main.name)}");
        if (box == null) throw new InvalidOperationException("geen voertuig gevonden in de scène");
        var go = new GameObject("testcamera");
        cam = go.AddComponent<Camera>();
        if (main != null) cam.CopyFrom(main);
        // Zonder dit ruimt HDRP de belichtingsgeschiedenis van een uitgeschakelde camera elk beeld op.
        go.AddComponent<HDAdditionalCameraData>().hasPersistentHistory = true;
        rt = new RenderTexture(1600, 900, 24, RenderTextureFormat.ARGB32); cam.targetTexture = rt;
        cam.enabled = false; cam.fieldOfView = 40f;
        var size = box.Value.extents.magnitude;
        go.transform.position = box.Value.center + new Vector3(1f, .55f, 1.3f).normalized * size * 3.2f;
        go.transform.LookAt(box.Value.center);
    }

    void Finish(int code, string text)
    {
        Plugin.Out.LogInfo($"einde ({code}): {text}");
        File.WriteAllText(Path.Combine(Plugin.Env("OUT"), "result.txt"), code + "\n" + text + "\n");
        step = Step.Done;
        if(cam!=null)cam.targetTexture=null;
        if(rt!=null)
        {
            if(RenderTexture.active==rt)RenderTexture.active=null;
            rt.Release();
            Destroy(rt);
        }
        Application.Quit(code);
    }
}
