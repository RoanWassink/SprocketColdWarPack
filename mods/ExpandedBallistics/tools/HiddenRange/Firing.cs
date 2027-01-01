using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using Sprocket.Vehicles;
using Sprocket.Vehicles.Cannons;
using Sprocket.Vehicles.Missions;
using Sprocket.WeaponFramework;
using Sprocket.DamageModelling;
using Sprocket.TurretBaskets;
using Sprocket.Vehicles.Turrets;
using Sprocket.Vehicles.AmmunitionStorage;
using UnityEngine;

namespace SprocketHiddenTest;

public partial class Runner
{
    static readonly string[] Profiles=Plugin.Env("TRIAL") switch
    {
        "visuals" or "backing"=>new[]{"apfsds_gen4","heat"},
        "turret"=>new[]{"heat"},
        "separation"=>new[]{"apfsds_gen4","apds","apfsds_short","apds_late","apcr","heat","heat"},
        "shells"=>new[]{"aphe","he","hesh","apcbc","apcr","test_ap","test_apc","heat_tandem"},
        "rods"=>new[]{"apfsds_gen4","apfsds_short","apfsds_gen2","apfsds_long","apds","apds_late","heat"},
        "full"=>new[]{"aphe","hesh","heat","carousel"},
        "carousel"=>new[]{"carousel"},
        "all"=>new[]{"aphe","hesh","heat"},
        "plumes"=>new[]{"aphe","hesh"},
        "aphe" or "hesh" or "heat"=>new[]{Plugin.Env("TRIAL")},
        _=>Array.Empty<string>()
    };
    int round,shot;
    static readonly bool Turret=Plugin.Env("TRIAL")=="turret";
    static readonly bool Backing=Plugin.Env("TRIAL")=="backing";
    static readonly bool Plumes=Plugin.Env("TRIAL")=="plumes";
    static readonly bool Visuals=Turret||Backing||Plumes||Plugin.Env("TRIAL")=="visuals";
    static readonly bool Separation=Plugin.Env("TRIAL")=="separation";
    static readonly bool Models=Plugin.Env("TRIAL") is "shells" or "rods" or "separation";
    string ExpectedModel=>Profile switch
    {
        "apfsds_gen4" or "apfsds_short" or "apfsds_gen2" or "apfsds_long"=>"APFSDS",
        "heat"=>"HEAT-FS","heat_tandem"=>"Tandem HEAT","apds_late"=>"Late APDS",
        "test_ap"=>"AP","test_apc"=>"APC",_=>Profile.ToUpperInvariant()
    };
    static readonly float[] ExposureTimes={.01f,.04f,.08f,.16f,.32f,.65f,1.2f,2.4f,4f};
    int exposure;
    Vector3 sight;
    float sequenceStart;
    float previousCaptureStep;
    bool MuzzleView=>Visuals&&!Turret&&!Backing&&!Plumes&&round==0&&shot==0;
    IVehicleGateway? target;
    string Profile=>Carousel?"aphe":Profiles[round];
    bool Carousel=>Profiles[round]=="carousel";
    int ShotsPerRound=>Models?1:Carousel?3:2;
    int Station=>Turret||Backing&&round==0?175:Carousel?100+15*shot:Profile=="aphe"?(shot==0?145:160):(shot==0?160:175);
    string Tag=>(Backing&&round==0?$"shot{shot+1}-":Turret?(shot==0?"mirror-":"original-"):RearTest?(round==6?"vented-":"standard-"):"")+Profile+"-"+Station;
    readonly List<string> failures=new();
    float firedAt,impactAt;
    int previousCount;
    string Output(string suffix)=>Path.Combine(Plugin.Env("OUT"),Tag+suffix);
    static Type Ballistics(string name)=>AppDomain.CurrentDomain.GetAssemblies()
        .Single(a=>a.GetName().Name=="SprocketExpandedBallistics").GetType("SprocketExpandedBallistics."+name,true)!;

    string Prepare(string json)
    {
        if(Profiles.Length==0)return json;
        if(!Application.isBatchMode||string.IsNullOrEmpty(Plugin.Env("SAVE"))||
            !Path.GetFullPath(Sprocket.SprocketIO.sprocketSaveDirectory).Equals(Path.GetFullPath(Plugin.Env("SAVE")),StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Geen geïsoleerde testmap.");
        if(round==0)ImpactProbe.Install();
        var doc=JsonNode.Parse(json)!;
        var gun=doc["blueprints"]!.AsArray().Single(p=>p!["type"]!.GetValue<string>()=="cannon")!["blueprint"]!;
        gun["sprocketShellProfile"]=Profile;
        gun["sprocketAmmoLoadoutV1"]=Profile+"=12";
        if(RearTest)
        {
            // Raise only the isolated test gun so the rear vent is in view.
            var mount=doc["objects"]!.AsArray().Single(o=>o!["cannon"]!=null)!;
            mount["transform"]!["pos"]![1]=2.2;
        }
        Plugin.Out.LogInfo("Testlading "+Profile);
        return doc.ToJsonString();
    }

    static Cannon MainGun(IVehicleGateway vehicle)
    {
        var items=vehicle.ObjectReader.Items;
        for(int i=0;i<Count(items);i++)
        {
            var parts=items[i].Components;
            for(int j=0;j<Count(parts);j++)
                if(parts[j].TryCast<Cannon>() is {} c&&c.Blueprint.Caliber==120)return c;
        }
        throw new Exception("120 mm kanon ontbreekt");
    }

    static System.Collections.IList Impacts()
    {
        var history=Ballistics("RuntimeDamageFeed").GetField("History",BindingFlags.Static|BindingFlags.NonPublic)!.GetValue(null)!;
        var flags=BindingFlags.Instance|BindingFlags.NonPublic|BindingFlags.Public;
        if(history.GetType().GetProperty("Playing",flags)!.GetValue(history) is not true)
            throw new Exception("Geen actief gevechtsverslag");
        return (System.Collections.IList)history.GetType().GetProperty("Shots",flags)!.GetValue(history)!;
    }

    void ReturnToEditor()
    {
        var game=Mode();
        game.RequestStateChange(game.editor);
        Next(Step.Return);
    }

    AmmoRackBehaviour? observedRack;
    TurretBasket? observedBasket;
    int basketId,stock;
    Vector3 BasketPoint(IVehicleGateway vehicle)
    {
        var storage=AppDomain.CurrentDomain.GetAssemblies().Single(a=>a.GetName().Name=="SprocketCarouselAutoloader")
            .GetType("SprocketCarouselAutoloader.AmmoStorageApi")!.GetMethod("GetStorage")!;
        var items=vehicle.ObjectReader.Items;
        var baskets=new List<TurretBasket>();
        observedRack=null;
        for(int i=0;i<Count(items);i++)
        {
            var parts=items[i].Components;
            for(int j=0;j<Count(parts);j++)
            {
                if(parts[j].TryCast<TurretBasket>() is {} basket)baskets.Add(basket);
                if(parts[j].TryCast<Cannon>() is not {} gun)continue;
                object?[] args={gun,0,0,null};
                if(storage.Invoke(null,args) is int status&&status==1&&args[3] is AmmoRackBehaviour rack)
                {
                    observedRack=rack;basketId=(int)args[1]!;stock=rack.AmountStored;
                }
            }
        }
        if(observedRack==null||stock!=9*shot)throw new Exception("Carrousel niet klaar bij "+Station);
        observedBasket=baskets.Single(b=>b.VUID.Value==basketId);
        var gen=observedBasket.generator.TryCast<BasketGenerator>()!;
        var bounds=gen.LocalBounds;
        // Burst above the ammunition. A direct hit can exhaust the basket's
        // health before the first secondary fragment is evaluated.
        var aim=gen.transform.TransformPoint(new Vector3(bounds.center.x,bounds.min.y+.56f,bounds.center.z));
        Plugin.Out.LogInfo($"Basket {Tag} id={basketId} stock={stock} local={vehicle.transform.InverseTransformPoint(aim)} bounds={bounds}");
        return aim;
    }

    void LoadAndFire()
    {
        var player=Mode().sharedState.PlayerVehicle.TryCast<IVehicleGateway>()!;
        var gun=MainGun(player);
        var weapon=gun.Behaviour;
        if(frames==1)
        {
            var targets=FindObjectsOfType<StageVehicleSpawnEvent>().Where(e=>e.gameObject.name==
                (Carousel?"EB range T-72A":Station==175?"EB range Challenger 1 Mk3":"EB range PZ4")).Single().spawns;
            var tank=targets.Select(s=>s.Vehicle.TryCast<IVehicleGateway>()!).Single(t=>
                Mathf.Abs(Vector3.Distance(t.transform.position,player.transform.position)-Station)<6);
            target=tank;
            aimPoint=Carousel?BasketPoint(tank):tank.transform.TransformPoint(Turret?new Vector3(shot==0?.62f:-.74f,shot==0?1.74f:1.55f,0):
                Station==175?new Vector3(.86f,1.66f,0):
                Station==145?new Vector3(0,1.08f,-.5f):new Vector3(.57f,1.08f,2.4f));
            // STRV-122A, 2027-01-01 20:38. Recorded entry coordinates in Sandbox Flat.
            if(Backing&&Station==175)
                aimPoint=round==1?new Vector3(69.64f,2.15f,-183.04f):
                    shot==0?new Vector3(69.70f,2.10f,-183.25f):new Vector3(69.65f,2.15f,-183.07f);
            cam!.transform.position=aimPoint+(player.transform.position-aimPoint).normalized*14+Vector3.up*2.7f;
            cam.transform.LookAt(aimPoint);
            cam.fieldOfView=29;
        }
        if(frames<=65)cam!.Render();
        if(frames<65||frames%5!=0)return;
        object?[] args={gun,null};
        var ok=Ballistics("BallisticsAmmoApi").GetMethod("TryGetState")!.Invoke(null,args);
        var state=args[1];
        object? Value(string name)=>state?.GetType().GetProperty(name)?.GetValue(state);
        var loaded=Value("ChamberedProfileId") as string;
        if(frames==65||frames%120==0)Plugin.Out.LogInfo($"{Tag} state={weapon.LoadState} ready={weapon.CanFire} actual={loaded} confirmed={Value("ChamberedConfirmed")} {Value("FailureReason")}");
        if(Time.realtimeSinceStartup-since>22){failures.Add(Tag+" niet gereed");ReturnToEditor();return;}
        if(ok is not true||Value("ChamberedConfirmed") is not true||!weapon.CanFire||weapon.LoadState!=LoadState.Loaded)return;
        if(loaded!=Profile)throw new Exception($"Geladen {loaded} in plaats van {Profile}");
        if(Separation&&!RearTest&&!primed)
        {
            // Drain the old physics accumulator before the timed sequence.
            originalStep=Time.fixedDeltaTime;Time.fixedDeltaTime=.001f;
            primed=true;return;
        }
        previousCount=Impacts().Count;
        SaveFrame(Output("-before.png"));
        impactAt=-1;
        // Use the real chamber and Fire path. Point only the newly launched
        // projectile at the fixture once, before the first physics step.
        var register=weapon.projectileFactory.TryCast<ProjectileRegister>()??throw new Exception("Geen projectielregister");
        firedAt=Time.time;
        if(Visuals||Models)
        {
            previousCaptureStep=Time.captureDeltaTime;
            Time.captureDeltaTime=1f/60;
            if(Separation)BeginCapture();
        }
        ImpactProbe.Start(target!,observedBasket,stock);
        ImpactProbe.FirstBlast=null;
        var id=weapon.Fire().ProjectileID;
        if(!register.activeIdMap.TryGetValue(id,out var index))throw new Exception("Geen projectiel na Fire");
        var p=register.pool[index];
        // The fixture fires with the barrel parked sideways. For the two
        // recorded darts restore the firing line through the centre of the
        // player vehicle rather than firing across it from that parked muzzle.
        if(Backing&&round==0)
        {
            var origin=new Vector3(0,3.05f,-345.4f);
            p.position=origin+(aimPoint-origin).normalized*7.5f;
        }
        var direction=aimPoint-p.position;
        float speed=p.velocity.magnitude;
        if(p.ID!=id||!float.IsFinite(speed)||speed<=0||direction.magnitude<90||direction.magnitude>210)
            throw new Exception($"Onverwacht projectiel {id} positie={p.position} snelheid={speed}");
        direction.y+=4.905f*Mathf.Pow(direction.magnitude/speed,2);
        Plugin.Out.LogInfo($"Fire {Tag} id={id} spawn={p.position} aim={aimPoint} velocity={p.velocity} speed={speed}");
        if(Separation)FirstFrame(gun,p);
        if(Visuals)
        {
            exposure=0;
            sight=p.position+Vector3.up*.45f;
            sequenceStart=MuzzleView?firedAt:float.PositiveInfinity;
            if(MuzzleView)
            {
                var axis=p.velocity.normalized;
                var side=Vector3.Cross(axis,Vector3.up).normalized;
                cam!.transform.position=p.position+side*15-axis*4+Vector3.up*2;
                cam.transform.LookAt(p.position+axis*1.1f+Vector3.up*.45f);
                cam.fieldOfView=33;
            }
        }
        p.velocity=direction.normalized*speed;
        register.pool[index]=p;
        if(Models||(Visuals&&Profile=="heat"))
        {
            photoRegister=register;photoId=id;
        }
        Next(Step.Observe);
    }

    Vector3 aimPoint;
    ProjectileRegister? photoRegister;
    int photoId;
    void Observe()
    {
        float elapsed=Time.time-firedAt;
        if(Separation&&photoRegister!=null)FollowShot(elapsed);
        if(photoRegister!=null&&elapsed>.04f)
        {
            var reg=photoRegister;
            photoRegister=null;
            if(reg.activeIdMap.TryGetValue(photoId,out int slot))
            {
                var p=reg.pool[slot];
                var dir=p.velocity.normalized;
                var body=GameObject.Find(ExpectedModel+" in flight");
                var meshes=body?.GetComponentsInChildren<MeshRenderer>();
                if(body==null||Vector3.Distance(body.transform.position,p.position)>.01f||
                    Vector3.Dot(body.transform.forward,dir)<.999f||
                    meshes==null||meshes.Length<(Profile=="heat"?6:3)||meshes.Any(m=>!m.enabled)||
                    (ExpectedModel=="APFSDS"&&(Mathf.Abs(body.transform.localScale.z*5.4f-p.Definition.Length)>.0001f||
                        Mathf.Abs(body.transform.localScale.x-p.Definition.Diameter)>.0001f))||
                    (p.transform!=null&&p.transform.GetComponentsInChildren<MeshRenderer>(true).Any(m=>m.enabled)))
                    failures.Add(Tag+" onjuist projectielmodel");
                else Plugin.Out.LogInfo($"Flight {Tag} {(Models?ExpectedModel:"HEAT")} model aligned, native shell hidden, sections={meshes.Length}");
                var tr=cam!.transform;
                var pos=tr.position;var rot=tr.rotation;var zoom=cam.fieldOfView;
                try
                {
                    float distance=Models?ExpectedModel switch
                    {
                        "APFSDS" or "APDS" or "Late APDS"=>Mathf.Max(.55f,p.Definition.Length*2.35f),
                        "HEAT-FS" or "Tandem HEAT"=>1.65f,"HE" or "APCBC"=>1.25f,_=>1.03f
                    }:1.65f;
                    tr.position=p.position+(Vector3.Cross(dir,Vector3.up).normalized+Vector3.up*.212f-dir*.273f)*distance;
                    tr.LookAt(p.position);cam.fieldOfView=24;
                    cam.Render();SaveFrame(Output("-flight.png"));
                }
                finally{tr.SetPositionAndRotation(pos,rot);cam.fieldOfView=zoom;}
            }
        }
        if(Models&&elapsed>=.08f)Time.captureDeltaTime=previousCaptureStep;
        if(RearTest)RearFrames(elapsed);
        if(elapsed<1f||Visuals)cam!.Render();
        var impacts=Impacts();
        if(impacts.Count>previousCount&&impactAt<0)
        {
            impactAt=elapsed;
            if(Visuals&&!MuzzleView)sequenceStart=Time.time;
            SaveFrame(Output("-impact.png"));
        }
        if(impactAt>=0&&elapsed>=impactAt+.12f)
        {
            SaveFrame(Output("-burst.png"));
            impactAt=float.PositiveInfinity;
        }
        if(Visuals&&exposure<ExposureTimes.Length&&Time.time-sequenceStart>=ExposureTimes[exposure])
        {
            SaveFrame(Output($"-vfx-{exposure}.png"));
            if(Plumes||((Station==175||Backing)&&Profile=="heat"&&ImpactProbe.FirstBlast.HasValue))
            {
                var point=ImpactProbe.FirstBlast??aimPoint;
                var tr=cam!.transform;
                var pos=tr.position;var rot=tr.rotation;var zoom=cam.fieldOfView;
                try
                {
                    tr.position=sight;tr.LookAt(point);cam.fieldOfView=3;
                    cam.Render();SaveFrame(Output($"-sight-{exposure}.png"));
                    if(Backing||Plumes)
                    {
                        var forward=(point-sight).normalized;
                        var centre=point+forward*1.6f;
                        tr.position=centre+Vector3.Cross(forward,Vector3.up).normalized*17+Vector3.up*2;
                        tr.LookAt(centre);cam.fieldOfView=31;
                        cam.Render();SaveFrame(Output($"-side-{exposure}.png"));
                        if(Plumes&&exposure is 4 or 6 or 8)
                        {
                            var dirt=FindObjectsOfType<UnityEngine.VFX.VisualEffect>().Where(g=>
                                g.visualEffectAsset?.name=="LargeDirtExplosion"&&Vector3.Distance(g.transform.position,point)<4).ToArray();
                            var visible=dirt.Select(g=>g.GetComponent<Renderer>()).Where(r=>r!=null&&r.enabled).ToArray();
                            Plugin.Out.LogInfo($"{Tag} dirt frame={exposure} local={dirt.Length} visible={visible.Length}");
                            if(visible.Length>0)
                            {
                                try
                                {
                                    foreach(var renderer in visible)renderer.enabled=false;
                                    cam.Render();SaveFrame(Output($"-no-dirt-{exposure}.png"));
                                }
                                finally{foreach(var renderer in visible)renderer.enabled=true;}
                            }
                            if(exposure==6)
                            {
                                tr.position=centre+Vector3.up*17;
                                tr.LookAt(centre,Vector3.Cross(forward,Vector3.up).normalized);
                                cam.Render();SaveFrame(Output("-top.png"));
                            }
                        }
                        if(Backing&&Station==175&&exposure==6)
                        {
                            // Hold the frame and remove one local VFX renderer at a time.
                            // Never stop/restart the simulation or change remote vehicle fires.
                            int sample=0;
                            foreach(var graph in FindObjectsOfType<UnityEngine.VFX.VisualEffect>())
                            {
                                if(graph.visualEffectAsset==null||Vector3.Distance(graph.transform.position,point)>12||
                                   graph.GetComponent<Renderer>() is not {enabled:true} renderer)continue;
                                Plugin.Out.LogInfo($"{Tag} isolate {sample} graph={graph.visualEffectAsset.name} at={graph.transform.position} bounds={renderer.bounds} alive={graph.aliveParticleCount}");
                                if(graph.aliveParticleCount==0)continue;
                                try
                                {
                                    renderer.enabled=false;
                                    cam.Render();SaveFrame(Output($"-omit-{sample++}.png"));
                                }
                                finally{renderer.enabled=true;}
                                if(sample>=12)break;
                            }
                            tr.position=centre+Vector3.up*17;
                            tr.LookAt(centre,Vector3.Cross(forward,Vector3.up).normalized);
                            cam.Render();SaveFrame(Output("-top.png"));
                        }
                    }
                    if(exposure==ExposureTimes.Length-1)
                    {
                        tr.position=point+(sight-point).normalized*3;tr.LookAt(point);cam.fieldOfView=23;
                        cam.Render();SaveFrame(Output("-face.png"));
                        if(Turret)
                        {
                            var details=FindObjectsOfType<MeshRenderer>().Where(r=>(r.name=="Scorch"||r.name=="Glow")&&r.enabled&&
                                r.transform.parent.name.StartsWith("PD_heat_contact_")&&Vector3.Distance(r.bounds.center,point)<.1f).ToArray();
                            int marks=details.Count(r=>r.name=="Scorch");
                            foreach(var mesh in details)
                            {
                                var n=mesh.transform.TransformDirection(mesh.GetComponent<MeshFilter>().sharedMesh.normals[0]);
                                Plugin.Out.LogInfo($"{Tag} {mesh.name} {mesh.bounds} normal={n} shader={mesh.sharedMaterial.shader.name} camera={tr.position} layer={mesh.gameObject.layer}");
                            }
                            if(details.Length>0)
                            {
                                foreach(var mesh in details)mesh.enabled=false;
                                try{cam.Render();SaveFrame(Output("-without.png"));}
                                finally{foreach(var mesh in details)mesh.enabled=true;}
                            }
                            Plugin.Out.LogInfo($"{Tag} contact marks={marks} point={point}");
                            if(marks!=1)failures.Add(Tag+" geen unieke schroeiplek op het inslagpunt");
                        }
                    }
                }
                finally{tr.SetPositionAndRotation(pos,rot);cam.fieldOfView=zoom;}
            }
            Plugin.Out.LogInfo($"Exposure {Tag} {exposure} {Mathf.RoundToInt((Time.time-sequenceStart)*1000)} ms");
            exposure++;
            // Hold the 60 Hz clock through the 600 ms volume expiry. Otherwise
            // saving the 333 ms frame can delay expiry by an entire readback.
            if(exposure==6)Time.captureDeltaTime=previousCaptureStep;
        }
        if((Visuals?exposure<ExposureTimes.Length:elapsed<(Carousel?4f:RearTest?2f:1.6f))&&Time.realtimeSinceStartup-since<14f)return;
        if(Separation)CheckEffectsGone();
        if(Visuals||Models)
        {
            Time.captureDeltaTime=previousCaptureStep;
            if(GameObject.Find(ExpectedModel+" in flight")!=null)failures.Add(Tag+" projectielmodel achtergebleven");
            if(Models&&!File.Exists(Output("-flight.png")))failures.Add(Tag+" ontbrekend vluchtbeeld");
        }
        cam!.Render();SaveFrame(Output("-after.png"));
        ImpactProbe.Save(Output("-trace.json"));
        if(Carousel)
        {
            int after=observedRack!.AmountStored;
            File.WriteAllText(Output("-rack.json"),JsonSerializer.Serialize(new{Basket=basketId,Before=stock,After=after}));
            Plugin.Out.LogInfo($"Basket {Tag} id={basketId} before={stock} after={after}");
            observedRack=null;observedBasket=null;
        }
        target=null;
        var actual=impacts.Cast<object>().Skip(previousCount).ToArray();
        var json=JsonSerializer.Serialize(actual,new JsonSerializerOptions{WriteIndented=true});
        File.WriteAllText(Output(".json"),json);
        using var doc=JsonDocument.Parse(json);
        bool hit=doc.RootElement.EnumerateArray().Any(s=>s.GetProperty("Direction").GetString()=="Outgoing"&&
            s.GetProperty("Profile").GetString()!.StartsWith(Profile switch
                {"apds_late"=>"APDS","heat_tandem"=>"HEAT","test_ap"=>"AP","test_apc"=>"APC",_ when Profile.StartsWith("apfsds_")=>"APFSDS",_=>Profile},StringComparison.OrdinalIgnoreCase)&&
            s.GetProperty("TargetStationMetres").ToString()==Station.ToString()&&s.GetProperty("Events").GetArrayLength()>0);
        Plugin.Out.LogInfo($"{Tag} impacts={actual.Length} expected hit={hit}");
        if(!hit)failures.Add(Tag+" geen bevestigde treffer");
        if(++shot==ShotsPerRound)ReturnToEditor();
        else Next(Step.Load);
    }

    void SaveFrame(string path)
    {
        var tex=new Texture2D(rt!.width,rt.height,TextureFormat.RGB24,false);
        var old=RenderTexture.active;
        try
        {
            RenderTexture.active=rt;
            tex.ReadPixels(new Rect(0,0,rt.width,rt.height),0,0);tex.Apply();
            File.WriteAllBytes(path,ImageConversion.EncodeToPNG(tex).ToArray());
        }
        finally{RenderTexture.active=old;Destroy(tex);}
    }
}
