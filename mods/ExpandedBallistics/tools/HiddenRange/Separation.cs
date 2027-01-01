using System.Reflection;
using System.Text.Json.Nodes;
using Sprocket.DamageModelling;
using Sprocket.Vehicles;
using Sprocket.Vehicles.Cannons;
using Sprocket.Vehicles.Serialization;
using Sprocket.Vehicles.Weapons.Cannons;
using UnityEngine;

namespace SprocketHiddenTest;

public partial class Runner
{
    bool RearTest=>Separation&&Profile=="heat";
    bool reloaded,primed;
    float originalStep,normalImpulse,normalEnergy,normalSpeed,lastSpread;
    int captured;
    Vector3 rearCentre,rearAxis;
    static readonly float[] snapshots={.0015f,.0045f,.0095f,.0195f,.0375f};
    static readonly float[] rearTimes={.01f,.044f,.095f,.27f,.68f};
    string SaveVented(IVehicleGateway vehicle)
    {
        var gun=MainGun(vehicle);
        var setter=Ballistics("RuntimeShellSelection").GetMethod("SetRecoilless",BindingFlags.Static|BindingFlags.NonPublic)!;
        setter.Invoke(null,new object[]{gun.Blueprint,true});
        var serial=IVehicleBlueprintSerializer.Serializer;
        var path=Output("-saved.blueprint");
        File.WriteAllText(path,serial.SerializeToJSON(serial.ToBlueprint(vehicle),false));
        setter.Invoke(null,new object[]{gun.Blueprint,false});
        string saved=File.ReadAllText(path);
        var entry=JsonNode.Parse(saved)!["blueprints"]!.AsArray().Single(n=>n!["type"]!.GetValue<string>()=="cannon")!;
        if(entry["blueprint"]!["sprocketRecoillessV1"]?.GetValue<bool>()!=true)
            throw new Exception("Terugstootloze instelling ontbreekt na opslaan.");
        Plugin.Out.LogInfo("Saved recoilless gun, cleared original, reloading from file");
        return saved;
    }
    void BeginCapture()
    {
        captured=0;lastSpread=0;
        if(!RearTest)
        {
            Time.captureDeltaTime=.001f;
            // At Launch return the round is visible and the gun hasn't
            // emitted its flash yet. Do not mask, move or disable the flash.
            if(Profile!="apcr")ImpactProbe.LaunchObserver.AtMuzzle=p=>Photograph(p,0);
        }
        ImpactProbe.LaunchObserver.Impulse=float.NaN;
    }
    void FirstFrame(Cannon gun,ProjectileInstance p)
    {
        var vent=(float)Ballistics("BallisticsEffectApi").GetProperty("CurrentRearVentDistance")!.GetValue(null)!;
        if(vent!=0)failures.Add("Achterwaartse uitstoot blijft actief na schot");
        if(RearTest)
        {
            var impulse=ImpactProbe.LaunchObserver.Impulse;
            var energy=ImpactProbe.LaunchObserver.Energy;
            var speed=p.velocity.magnitude;
            bool animation=gun.Behaviour.TryCast<CannonBehaviour>()!.recoilRoutine!=null;
            rearAxis=p.velocity.normalized;
            var barrel=gun.Barrel.TryCast<CannonBarrelModel>()!;
            var muzzle=barrel.transform.TransformPoint(barrel.FireLocalPosition);
            rearCentre=muzzle-rearAxis*(gun.Blueprint.BoreLength*.001f);
            Plugin.Out.LogInfo(FormattableString.Invariant($"Recoil {Tag} impulse={impulse:F3} energy={energy:F2} speed={speed:F3} animation={animation} muzzle={muzzle} rear={rearCentre} load={gun.breechModel.TryCast<CannonBreech>()!.LoadPosition}"));
            if(!(impulse>0&&energy>0))failures.Add("Geen schotimpuls");
            if(round==5)
            {
                normalImpulse=impulse;normalEnergy=energy;normalSpeed=speed;
                if(!animation)failures.Add("Onjuist normaal kanon");
            }
            else
            {
                if(!reloaded||animation||Mathf.Abs(impulse/normalImpulse-.04f)>.001f||
                    Mathf.Abs(energy/normalEnergy-1)>.001f||Mathf.Abs(speed-normalSpeed)>1)
                    failures.Add("Controleer de monding, animatie en terugslag");
            }
            return;
        }
        if(Profile=="apcr")
        {
            if(GameObject.Find("Discarding sabot")!=null)failures.Add("APCR verliest mantel");
            return;
        }
        if(!File.Exists(Output("-split-0.png")))failures.Add(Tag+" startbeeld ontbreekt");
    }
    void FollowShot(float elapsed)
    {
        if(RearTest)return;
        if(Profile!="apcr"&&captured<snapshots.Length&&elapsed>=snapshots[captured]&&
           photoRegister!.activeIdMap.TryGetValue(photoId,out int slot))
        {
            Photograph(photoRegister.pool[slot],elapsed);captured++;
        }
        if(elapsed>=.04f)Time.fixedDeltaTime=originalStep;
    }
    void Photograph(ProjectileInstance p,float elapsed)
    {
        var root=GameObject.Find("Discarding sabot");
        if(root==null){failures.Add(Tag+" ontbrekende sabot");return;}
        var tr=root.transform;
        int n=tr.childCount;
        float spread=tr.GetChild(0).localPosition.x;
        float lag=Vector3.Dot(p.position-tr.position,p.velocity.normalized);
        if(n!=(Profile.StartsWith("apfsds")?3:4)||spread<lastSpread||elapsed==0&&spread!=0||
            elapsed>.03f&&(spread<.1f||lag<=0))failures.Add(Tag+" onjuiste scheiding");
        lastSpread=spread;
        float distance=2.2f*Mathf.Max(.32f,p.Definition.Length+Mathf.Abs(lag)+spread*1.72f);
        var direction=p.velocity.normalized;
        var centre=(p.position+tr.position)*.5f;
        Plugin.Out.LogInfo(FormattableString.Invariant($"Sabot test {Tag} ms={elapsed*1000:F1} pieces={n} spread={spread:F4} lag={lag:F4}"));
        CaptureFrom(centre,direction,distance,Output($"-split-{(elapsed==0?0:captured+1)}.png"));
    }
    void RearFrames(float elapsed)
    {
        if(captured>=rearTimes.Length||elapsed<rearTimes[captured])return;
        CaptureFrom(rearCentre-rearAxis*.85f,rearAxis,15,Output($"-rear-{captured++}.png"));
    }
    void CaptureFrom(Vector3 centre,Vector3 direction,float distance,string file)
    {
        var tr=cam!.transform;
        var pos=tr.position;var rot=tr.rotation;var zoom=cam.fieldOfView;
        try
        {
            var side=Vector3.Cross(direction,Vector3.up).normalized;
            tr.position=centre+(RearTest?side+Vector3.up*.29f-direction*.17f:
                side*.82f+Vector3.up*.055f-direction*.73f)*distance;
            tr.LookAt(centre);cam.fieldOfView=24;
            cam.Render();SaveFrame(file);
        }
        finally{tr.SetPositionAndRotation(pos,rot);cam.fieldOfView=zoom;}
    }
    void CheckEffectsGone()
    {
        if(primed){Time.fixedDeltaTime=originalStep;primed=false;}
        if(captured!=(Profile=="apcr"?0:5)||GameObject.Find("Discarding sabot")!=null)
            failures.Add(Tag+" beeldreeks of opruiming mislukt");
    }
}
