using BepInEx.Configuration;
using Sprocket.DamageModelling;
using UnityEngine;
using Object=UnityEngine.Object;
namespace SprocketExpandedBallistics;

// Share the existing projectile lifecycle and depth-tested billboard helpers.
// No native projectile references are held across frames. One slot per dart, including its first contact.
internal static partial class RuntimeAtgmTrail
{
    private static ConfigEntry<bool> dartTracer=null!,dartImpact=null!;
    private static int visualThread,activeDarts;
    private static Material? amber,core;
    private static readonly List<DartSlot> darts=new();
    private sealed class DartSlot
    {
        internal IntPtr Register,Definition,Native;
        internal int Id;
        internal float Spawn,ContactTime,TailOffset;
        internal bool Hit;
        internal Vector3 Point;
        internal GameObject? Root,Halo,LightSpot,Dust;
        internal Material? DustTint;
        internal void Hide()
        {
            if(Register!=IntPtr.Zero)activeDarts--;
            Register=IntPtr.Zero;
            if(Root!=null)Root.SetActive(false);
        }
        internal void Dispose()
        {
            Hide();
            if(Root!=null)Object.Destroy(Root);
            if(DustTint!=null)Object.Destroy(DustTint);
        }
        internal bool Matches(ProjectileInstance p)=>p.ID==Id&&p.spawnTime==Spawn&&
            p.Definition.Pointer==Definition&&(p.transform?.Pointer??IntPtr.Zero)==Native;
        internal void PrepareLight()
        {
            if(Root!=null)return;
            Material Glow(Color colour)
            {
                var m=MakeMaterial(ResolveShader(),colour);
                AssignTexture(m,GeneratedTexture());SetupTransparent(m);
                if(m.HasProperty("_ZTest"))m.SetFloat("_ZTest",4);
                if(m.HasProperty("_ZTestTransparent"))m.SetFloat("_ZTestTransparent",4);
                return m;
            }
            if(amber==null)amber=Glow(new(6,1.3f,.14f,1));
            if(core==null)core=Glow(new(12,8,3,1));
            Root=new GameObject("APFSDS light");Root.SetActive(false);
            Halo=Part(PrimitiveType.Quad,Root.transform,Vector3.zero,Vector3.one,amber);
            LightSpot=Part(PrimitiveType.Quad,Root.transform,Vector3.zero,Vector3.one,core);
            Dust=null;
        }
        internal void Draw(Camera camera,Vector3 position,float distance,float rear,float age)
        {
            float width=DartLight.Width(distance,camera.fieldOfView,camera.pixelHeight,age,rear,Hit);
            if(!Hit&&width<=0){if(Root!=null)Root.SetActive(false);return;}
            PrepareLight();
            Root!.transform.position=position;Face(Root.transform,camera);
            Halo!.SetActive(width>0);LightSpot!.SetActive(width>0);
            Halo.transform.localScale=Vector3.one*width;
            LightSpot.transform.localScale=Vector3.one*(width*.38f);
            if(Hit)
            {
                if(Dust==null)
                {
                    PrepareImpact();
                    if(DustTint==null)DustTint=new Material(impactDustMaterial!){hideFlags=HideFlags.HideAndDontSave};
                    Dust=Part(PrimitiveType.Quad,Root.transform,Vector3.zero,Vector3.one,DustTint);
                }
                float t=age/DartLight.Fade;
                Dust.SetActive(true);
                Dust.transform.localPosition=new(0,t*.53f,.05f);
                Dust.transform.localScale=new Vector3(1.1f,1,1)*(.6f+2.2f*MathF.Sqrt(t));
                Tint(DustTint!,new(.69f,.62f,.5f,.65f*(1-t)));
            }
            else if(Dust!=null)Dust.SetActive(false);
            Root.SetActive(true);
        }
    }
    internal static void EnableDarts()=>visualThread=Environment.CurrentManagedThreadId;
    private static bool OnVisualThread=>visualThread==Environment.CurrentManagedThreadId;
    internal static void TrackDart(ProjectileRegister owner,ProjectileInstance p)
    {
        if(!OnVisualThread||(!dartTracer.Value&&!dartImpact.Value))return;
        try
        {
            var slot=darts.Find(d=>d.Register==IntPtr.Zero);
            if(slot==null)
            {
                if(darts.Count>=24)return;
                darts.Add(slot=new());
            }
            slot.Id=p.ID;slot.Spawn=p.spawnTime;slot.Hit=false;
            slot.Definition=p.Definition.Pointer;slot.Native=p.transform?.Pointer??IntPtr.Zero;
            slot.TailOffset=Math.Clamp(p.Definition.Length*.5f,.05f,1f);
            slot.Register=owner.Pointer;activeDarts++;
        }
        catch(Exception ex){DisableDarts(ex);}
    }
    internal static void DartContact(ProjectileInstance p,ProjectileDamageModelHit hit)
    {
        if(activeDarts==0||!OnVisualThread)return;
        try
        {
            foreach(var d in darts)
            {
                if(d.Register==IntPtr.Zero||d.Hit||!d.Matches(p))continue;
                if(!dartImpact.Value){d.Hide();return;}
                d.Point=hit.HitPoint;
                if(!Finite(d.Point)){d.Hide();return;}
                d.ContactTime=Time.time;d.Hit=true;
                return;
            }
        }
        catch(Exception ex){DisableDarts(ex);}
    }
    private static void UpdateDarts(ProjectileRegister owner)
    {
        if(activeDarts==0||!OnVisualThread)return;
        try
        {
            var camera=Camera.main;float now=Time.time;
            foreach(var d in darts)
            {
                if(d.Register!=owner.Pointer)continue;
                float age=now-(d.Hit?d.ContactTime:d.Spawn);
                if(!float.IsFinite(age)||age<0||age>=(d.Hit?DartLight.Fade:DartLight.Lifetime)){d.Hide();continue;}
                if(camera==null){if(d.Root!=null)d.Root.SetActive(false);continue;}
                var eye=camera.transform.position;
                if(d.Hit)
                {
                    var ray=d.Point-eye;
                    float distance=ray.magnitude;
                    if(!dartImpact.Value||distance is <=700 or >4000){d.Hide();continue;}
                    d.Draw(camera,d.Point-ray.normalized*.14f,distance,1,age);
                    continue;
                }
                if(!owner.activeIdMap.TryGetValue(d.Id,out int index)){d.Hide();continue;}
                var p=owner.pool[index];
                if(((int)p.flags&15)!=1||!d.Matches(p)){d.Hide();continue;}
                if(!dartTracer.Value){if(d.Root!=null)d.Root.SetActive(false);continue;}
                var direction=p.velocity.normalized;
                var tail=p.position-direction*d.TailOffset;
                if(!Finite(tail)){d.Hide();continue;}
                var view=tail-eye;
                d.Draw(camera,tail,view.magnitude,Vector3.Dot(view.normalized,direction),age);
            }
        }
        catch(Exception ex){DisableDarts(ex);}
    }
    private static void ClearDarts(IntPtr owner,int? id=null)
    {
        if(darts.Count==0||!OnVisualThread)return;
        try
        {
            foreach(var d in darts)
                if(d.Register==owner&&(id==null||(!d.Hit&&d.Id==id)))d.Hide();
            if(id==null&&activeDarts==0)ReleaseLights();
        }
        catch(Exception ex){DisableDarts(ex);}
    }
    private static void ReleaseLights()
    {
        foreach(var d in darts)d.Dispose();
        darts.Clear();activeDarts=0;
        if(amber!=null)Object.Destroy(amber);
        if(core!=null)Object.Destroy(core);
        amber=core=null;
    }
    internal static void UnloadDarts()
    {
        ClearShells(IntPtr.Zero);
        visualThread=0;
        try{ReleaseLights();}catch(Exception ex){Plugin.ModLog.LogWarning("[APFSDS] Light cleanup failed. "+ex.Message);}
    }
    private static void DisableDarts(Exception ex)
    {
        UnloadDarts();
        Plugin.ModLog.LogWarning("[APFSDS] Tracer and distant flash disabled. "+ex.Message);
    }
}
