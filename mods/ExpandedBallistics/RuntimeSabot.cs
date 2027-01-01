using Sprocket.DamageModelling;
using UnityEngine;
using UnityEngine.Rendering.HighDefinition;
using Object=UnityEngine.Object;

namespace SprocketExpandedBallistics;

internal static partial class RuntimeAtgmTrail
{
    // The flight model already excludes the sabot. All parts here are visual
    // only, without colliders, damage callbacks, rigidbodies or extra ammo.
    private sealed record Discard(IntPtr Owner,int Id,float Spawn,Vector3 Origin,Vector3 Velocity,
        float Width,float Length,GameObject Root,Transform[] Pieces)
    {
        internal float Age;
        internal Vector3 Axis=Velocity.normalized;
        internal bool Aligned;
    }
    private static readonly List<Discard> discards=new();
    private static readonly Dictionary<(bool Dart,int Inner),GameObject> shoes=new();
    private static readonly List<Object> shoeAssets=new();

    // Sweep a closed section around a fraction of a circle. Separate flat
    // faces on the ends make the split visible even before the petals open.
    private static GameObject Shoe(bool dart,float ratio)
    {
        int key=Math.Clamp(Mathf.CeilToInt(ratio*100),1,94);
        if(shoes.TryGetValue((dart,key),out var cached)&&cached!=null)return cached;
        float inner=key*.005f,neck=inner+(.48f-inner)*.32f;
        float half=MathF.PI/(dart?3:4)-.017f;
        var root=new GameObject(dart?"Sabot petal":"Sabot shoe");
        root.SetActive(false);
        int first=shoeAssets.Count;
        try
        {
            var shader=Shader.Find("HDRP/Lit")??throw new InvalidOperationException("No lit shader");
            void Arc(string name,Color colour,params (float Z,float R)[] rings)
            {
                var vertices=new List<Vector3>();var indices=new List<int>();
                Vector3 Point(float angle,float r,float z)=>new(MathF.Cos(angle)*r,MathF.Sin(angle)*r,z);
                void Quad(Vector3 a,Vector3 b,Vector3 c,Vector3 d)
                {
                    int n=vertices.Count;vertices.Add(a);vertices.Add(b);vertices.Add(c);vertices.Add(d);
                    indices.AddRange(new[]{n,n+1,n+2,n,n+2,n+3});
                }
                float core=name=="Sleeve"?inner:.478f;
                for(int k=1;k<rings.Length;k++)
                {
                    var (z0,r0)=rings[k-1];var (z1,r1)=rings[k];
                    for(int j=0;j<14;j++)
                    {
                        float a=half*(j/7f-1),b=half*((j+1)/7f-1);
                        Quad(Point(a,r0,z0),Point(b,r0,z0),Point(b,r1,z1),Point(a,r1,z1));
                        Quad(Point(a,core,z0),Point(a,core,z1),Point(b,core,z1),Point(b,core,z0));
                        if(k==1)Quad(Point(a,core,z0),Point(b,core,z0),Point(b,r0,z0),Point(a,r0,z0));
                        if(k==rings.Length-1)Quad(Point(a,core,z1),Point(a,r1,z1),Point(b,r1,z1),Point(b,core,z1));
                    }
                    Quad(Point(-half,core,z0),Point(-half,r0,z0),Point(-half,r1,z1),Point(-half,core,z1));
                    Quad(Point(half,core,z0),Point(half,core,z1),Point(half,r1,z1),Point(half,r0,z0));
                }
                var mesh=new Mesh{name=name,hideFlags=HideFlags.HideAndDontSave};
                shoeAssets.Add(mesh);
                mesh.vertices=vertices.ToArray();mesh.triangles=indices.ToArray();mesh.RecalculateNormals();mesh.RecalculateBounds();
                var mat=new Material(shader){hideFlags=HideFlags.HideAndDontSave};
                shoeAssets.Add(mat);mat.SetColor("_BaseColor",colour);mat.SetFloat("_Metallic",.52f);
                mat.SetFloat("_Smoothness",.44f);HDMaterial.ValidateMaterial(mat);
                var part=new GameObject(name);part.transform.SetParent(root.transform,false);
                part.AddComponent<MeshFilter>().sharedMesh=mesh;
                SetRenderer(part.AddComponent<MeshRenderer>(),mat);
            }
            if(dart)Arc("Sleeve",new(.32f,.35f,.38f),(-.5f,.48f),(-.34f,.489f),(-.19f,neck),
                (.24f,neck),(.40f,.48f),(.49f,.495f),(.50f,.486f));
            else Arc("Sleeve",new(.52f,.54f,.56f),(-.50f,.44f),(-.41f,.49f),(-.24f,.49f),
                (-.19f,.478f),(.32f,.478f),(.35f,.49f),(.455f,.49f),(.50f,.414f));
            Arc("Seal",dart?new(.11f,.12f,.125f):new(.75f,.39f,.14f),(-.409f,.501f),(-.346f,.501f));
            shoes[(dart,key)]=root;
            return root;
        }
        catch
        {
            Object.Destroy(root);
            for(int i=shoeAssets.Count-1;i>=first;i--){Object.Destroy(shoeAssets[i]);shoeAssets.RemoveAt(i);}
            throw;
        }
    }
    private static void LaunchSabot(ProjectileRegister owner,ProjectileInstance p,float bore,bool dart)
    {
        if(discards.Count>=16)return;
        GameObject? root=null;
        try
        {
            var ratio=p.Definition.Diameter/bore;
            if(!(ratio>0&&ratio<.94f))return;
            var length=p.Definition.Length*(dart?.44f:.60f);
            var template=Shoe(dart,ratio);
            root=new GameObject("Discarding sabot");
            var pieces=new Transform[dart?3:4];
            for(int j=0;j<pieces.Length;j++)
            {
                var go=Object.Instantiate(template);
                var tr=go.transform;tr.SetParent(root.transform,false);
                tr.localScale=new(bore,bore,length);
                go.SetActive(true);pieces[j]=tr;
            }
            var shot=new Discard(owner.Pointer,p.ID,p.spawnTime,p.position,p.velocity,bore,length,root,pieces);
            DrawSabot(shot,0);
            discards.Add(shot);
        }
        catch(Exception ex)
        {
            if(root!=null)Object.Destroy(root);
            Plugin.ModLog.LogWarning("[Sabot] "+ex.Message);
        }
    }

    private static void DrawSabot(Discard s,float t)
    {
        // Start on the projectile at the muzzle. Air resistance slows the
        // light sections immediately. Each then peels away and tumbles.
        float k=s.Pieces.Length==3?2.9f:4f;
        float distance=s.Velocity.magnitude*MathF.Log(1+k*t)/k;
        s.Root.transform.SetPositionAndRotation(s.Origin+s.Axis*distance+Vector3.down*(4.905f*t*t),Quaternion.LookRotation(s.Axis));
        float spread=s.Width*(1-MathF.Exp(-180*t))*.48f+s.Length*MathF.Log(1+24*t)*4.6f;
        for(int j=0;j<s.Pieces.Length;j++)
        {
            var tr=s.Pieces[j];
            var angle=Quaternion.Euler(0,0,17+j*360f/s.Pieces.Length);
            float spin=(1+.09f*j)*t;
            tr.localPosition=angle*new Vector3(spread*(1+.035f*j),0,-j*spread*.055f);
            tr.localRotation=angle*Quaternion.Euler(spin*(j%2==0?410:-340),spin*2350,spin*215);
        }
    }
    private static void RetireSabot(int i)
    {
        var root=discards[i].Root;discards.RemoveAt(i);
        if(root!=null){root.SetActive(false);Object.Destroy(root);}
    }
    private static void UpdateMuzzleEffects(ProjectileRegister owner)
    {
        if(!OnVisualThread)return;
        for(int i=discards.Count-1;i>=0;i--)
        {
            var s=discards[i];if(s.Owner!=owner.Pointer)continue;
            try
            {
                s.Age+=Time.fixedDeltaTime;
                if(s.Root==null||s.Age>.32f){RetireSabot(i);continue;}
                // Use the first actual displacement, including dispersion and
                // vehicle velocity. Never steer detached petals on ricochet.
                if(!s.Aligned&&owner.activeIdMap.TryGetValue(s.Id,out int index))
                {
                    var p=owner.pool[index];var delta=p.position-s.Origin;
                    if(p.ID==s.Id&&p.spawnTime==s.Spawn&&Finite(delta)&&delta.sqrMagnitude>.00001f)
                    {
                        s.Axis=delta.normalized;s.Age=delta.magnitude/s.Velocity.magnitude;
                        s.Aligned=true;
                    }
                }
                DrawSabot(s,s.Age);
            }
            catch(Exception ex){RetireSabot(i);Plugin.ModLog.LogWarning("[Sabot] "+ex.Message);}
        }
    }
    private static void ClearMuzzleEffects(IntPtr owner)
    {
        for(int i=discards.Count-1;i>=0;i--)
            if(owner==IntPtr.Zero||discards[i].Owner==owner)RetireSabot(i);
        if(discards.Count!=0)return;
        foreach(var shoe in shoes.Values)if(shoe!=null)Object.Destroy(shoe);
        shoes.Clear();
        foreach(var asset in shoeAssets)if(asset!=null)Object.Destroy(asset);
        shoeAssets.Clear();
    }
}
