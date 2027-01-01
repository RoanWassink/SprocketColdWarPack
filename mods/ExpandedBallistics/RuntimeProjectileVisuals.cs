using Sprocket.DamageModelling;
using UnityEngine;
using UnityEngine.Rendering.HighDefinition;
using Object=UnityEngine.Object;

namespace SprocketExpandedBallistics;

// The registered projectile describes the damage model. Draw the whole carrier
// in bore diameters without changing its definition, hit point or colliders.
internal static partial class RuntimeAtgmTrail
{
    private sealed record ShellFlightVisual(IntPtr Owner,int Id,float Spawn,IntPtr Definition,IntPtr Native,
        GameObject Body,List<Hidden> Originals)
    {
        internal bool Matches(ProjectileInstance p)=>p.ID==Id&&p.spawnTime==Spawn&&
            p.Definition.Pointer==Definition&&(p.transform?.Pointer??IntPtr.Zero)==Native;
    }
    private static readonly List<ShellFlightVisual> shellFlights=new();
    // Only the visual family is cached. Scale comes from each fired round, even
    // when the designer changes a custom dart without changing the profile ID.
    private static readonly Dictionary<string,GameObject> shellTemplates=new();
    private static readonly List<Object> shellAssets=new();

    private static string? BodyStyle(ShellProfile profile)=>profile.Behavior switch
    {
        "heat"=>profile.TandemPrecursorPenetrationMm>0?"Tandem HEAT":"HEAT-FS",
        "he"=>"HE", "hesh"=>"HESH", "aphe"=>"APHE",
        "apfsds"=>"APFSDS",
        "ap"=>profile.EffectiveKineticKind switch
        {
            "apds"=>profile.Id=="apds_late"?"Late APDS":"APDS",
            "apcr"=>"APCR","apcbc"=>"APCBC","apc"=>"APC",_=>"AP"
        },
        _=>null
    };

    private static GameObject ShellTemplate(string style)
    {
        if(shellTemplates.TryGetValue(style,out var cached)&&cached!=null)return cached;
        var root=new GameObject(style);
        root.SetActive(false);
        var first=shellAssets.Count;
        try
        {
            BuildBody(root,style);
            shellTemplates[style]=root;
            return root;
        }
        catch
        {
            for(int i=shellAssets.Count-1;i>=first;i--){Object.Destroy(shellAssets[i]);shellAssets.RemoveAt(i);}
            Object.Destroy(root);
            throw;
        }
    }

    private static void BuildBody(GameObject root,string style)
    {
        var shader=Shader.Find("HDRP/Lit")??throw new InvalidOperationException("HDRP/Lit unavailable");
        bool dart=style=="APFSDS";
        void Section(string name,Color colour,float gloss,float metal,bool fins,params (float Z,float R)[] rings)
        {
            const int sides=32;
            var vertices=new List<Vector3>();var indices=new List<int>();
            foreach(var ring in rings)
            {
                int start=vertices.Count;
                for(int i=0;i<sides;i++)
                {
                    float a=2*MathF.PI*i/sides;
                    vertices.Add(new(MathF.Cos(a)*ring.R,MathF.Sin(a)*ring.R,ring.Z));
                    if(start==0)continue;
                    int b=start+i,c=start+(i+1)%sides;
                    indices.AddRange(new[]{b-sides,c-sides,b,b,c-sides,c});
                }
            }
            if(fins)for(int i=0;i<6;i++)
            {
                var turn=Quaternion.Euler(0,0,i*60);
                var points=new Vector3[8];
                for(int j=0;j<2;j++)
                {
                    float y=(j==0?-1:1)*(dart?.043f:.019f);
                    float rootRadius=dart?.38f:.13f,span=dart?1.64f:.49f;
                    points[j*4]=turn*new Vector3(rootRadius,y,-2.62f);
                    points[j*4+1]=turn*new Vector3(span,y,-2.69f);
                    points[j*4+2]=turn*new Vector3(span,y,-2.11f);
                    points[j*4+3]=turn*new Vector3(rootRadius,y,-1.69f);
                }
                void Face(int a,int b,int c,int d)
                {
                    int n=vertices.Count;
                    vertices.AddRange(new[]{points[a],points[b],points[c],points[d]});
                    indices.AddRange(new[]{n,n+1,n+2,n,n+2,n+3});
                }
                Face(0,1,2,3);Face(7,6,5,4);
                for(int k=0;k<4;k++)Face(k,k+4,(k+1)%4+4,(k+1)%4);
            }
            var mesh=new Mesh{name=name,hideFlags=HideFlags.HideAndDontSave};
            shellAssets.Add(mesh);
            mesh.vertices=vertices.ToArray();mesh.triangles=indices.ToArray();
            mesh.RecalculateNormals();mesh.RecalculateBounds();
            var mat=metal<0?MakeMaterial(ResolveShader(),colour):
                new Material(shader){name=name,hideFlags=HideFlags.HideAndDontSave};
            shellAssets.Add(mat);
            if(metal>=0)
            {
                mat.SetColor("_BaseColor",colour);mat.SetFloat("_Smoothness",gloss);mat.SetFloat("_Metallic",metal);
                HDMaterial.ValidateMaterial(mat);
            }
            var part=new GameObject(name);
            part.transform.SetParent(root.transform,false);
            part.AddComponent<MeshFilter>().sharedMesh=mesh;
            SetRenderer(part.AddComponent<MeshRenderer>(),mat);
        }
        var steel=new Color(.32f,.35f,.37f);
        var graphite=new Color(.115f,.135f,.15f);
        var aluminium=new Color(.54f,.56f,.56f);
        var copper=new Color(.73f,.39f,.14f);
        var yellow=new Color(.93f,.67f,.12f);
        var olive=new Color(.22f,.26f,.135f);
        void Band(string name,Color colour,float z,float width,float radius,float metal=.23f)
            =>Section(name,colour,.48f,metal,false,(z-.012f,radius-.026f),(z,radius),(z+width,radius),(z+width+.012f,radius-.026f));
        void Base(float z,Color paint,float shoulder)
        {
            Section("Casing",paint,.38f,.26f,false,(z,0),(z,.405f),(z+.045f,.428f),
                (z+.235f,.475f),(z+.26f,.478f),(shoulder,.478f));
            Band("Driving band",copper,z+.29f,.125f,.5f,.69f);
            Band("Rear lip",steel,z+.475f,.038f,.486f,.59f);
        }
        void Light(float z,float radius)=>Section("Tracer",new(15,3,.32f),0,-1,false,
            (z-.013f,0),(z-.013f,radius),(z,radius+.014f));

        if(dart)
        {
            // The finned rod is 5.4 model units long and one unit wide.
            // The sabot has its own short-lived flight after muzzle exit.
            Section("Tail and fins",graphite,.48f,.46f,true,
                (-2.7f,0),(-2.7f,.38f),(-2.67f,.43f),(-1.72f,.43f),(-1.65f,.48f));
            Section("Rod",steel,.55f,.65f,false,(-1.69f,.45f),(-1.63f,.5f),(-1.4f,.5f),
                (-1.38f,.475f),(-.57f,.475f),(-.55f,.5f),(1.99f,.5f),(2.03f,.47f));
            Band("Tail collar",copper,-1.62f,.075f,.525f,.63f);
            Band("Identification stripe",yellow,1.58f,.065f,.51f);
            Section("Windshield",graphite,.44f,.45f,false,(2f,.49f),(2.07f,.49f),(2.25f,.416f),
                (2.53f,.21f),(2.69f,.034f),(2.7f,0));
            // RuntimeDartVisuals already provides the selectable rear light.
            return;
        }
        if(style is "APDS" or "Late APDS")
        {
            bool late=style=="Late APDS";
            Section("Core jacket",late?graphite:steel,.49f,.65f,false,
                (-2,0),(-2,.37f),(-1.83f,.466f),(-1.46f,.466f),(-1.39f,.5f),(.56f,.5f),(.61f,.48f));
            Band("Base ring",late?aluminium:copper,-1.77f,.18f,.49f,.62f);
            Band("Shoulder ring",copper,.4f,.105f,.513f,.65f);
            if(late)Section("Ballistic nose",steel,.52f,.52f,false,(.57f,.5f),(.84f,.47f),(1.25f,.35f),(1.96f,.035f),(2,0));
            else Section("Short nose",graphite,.52f,.51f,false,(.57f,.5f),(1.01f,.49f),(1.38f,.416f),(1.8f,.225f),(1.96f,.105f),(2,0));
            Light(-2,.2f);
            return;
        }
        if(style is "HEAT-FS" or "Tandem HEAT")
        {
            Section("Tail and fins",new(.16f,.18f,.19f),.51f,.62f,true,
                (-2.67f,0),(-2.67f,.14f),(-2.61f,.17f),(-1.68f,.17f),(-1.55f,.29f),(-1.24f,.32f));
            Section("Shell",new(.23f,.25f,.14f),.38f,.25f,false,
                (-1.35f,.29f),(-1.26f,.45f),(-1.2f,.482f),(-1.1f,.482f),(-1.06f,.46f),
                (.53f,.46f),(.57f,.475f),(.65f,.475f),(.69f,.46f),(.92f,.43f),(1.28f,.33f),(1.76f,.135f),(1.8f,.12f));
            Section("Driving band",new(.73f,.39f,.14f),.55f,.69f,false,
                (-1.08f,.45f),(-1.06f,.5f),(-.91f,.5f),(-.89f,.45f));
            Section("Marking",new(.93f,.67f,.12f),.33f,.08f,false,
                (.36f,.459f),(.36f,.464f),(.47f,.464f),(.47f,.459f));
            if(style=="Tandem HEAT")
            {
                Section("Precursor housing",olive,.38f,.25f,false,(1.75f,.14f),(1.89f,.224f),(2.4f,.224f),
                    (2.57f,.183f),(2.82f,.091f),(2.84f,0));
                Band("Precursor marking",yellow,2.24f,.064f,.232f);
                Section("Probe tip",aluminium,.57f,.65f,false,(2.75f,.112f),(2.89f,.09f),(2.92f,0));
            }
            else Section("Nose probe",new(.5f,.52f,.51f),.61f,.65f,false,
                (1.74f,.143f),(1.82f,.144f),(1.87f,.091f),(2.49f,.091f),(2.51f,.122f),(2.62f,.122f),(2.66f,.096f),(2.66f,0));
            Light(-2.67f,.115f);
            return;
        }
        switch(style)
        {
            case "HE":
                Base(-2.15f,olive,.42f);
                Band("Payload marking",yellow,.235f,.099f,.486f);
                Section("Ogive",olive,.38f,.26f,false,(.42f,.478f),(.68f,.47f),(1.08f,.398f),(1.54f,.245f),(1.6f,.214f));
                Section("Nose fuze",aluminium,.54f,.6f,false,(1.54f,.244f),(1.57f,.251f),(1.67f,.251f),
                    (1.72f,.209f),(2.02f,.131f),(2.075f,.085f),(2.075f,0));
                Band("Fuze collar",copper,1.61f,.04f,.264f,.66f);
                break;
            case "HESH":
                Base(-1.68f,new(.26f,.285f,.31f),.63f);
                Band("Payload marking",yellow,.34f,.13f,.486f);
                Section("Blunt head",new(.32f,.35f,.35f),.31f,.18f,false,(.63f,.478f),(.88f,.462f),
                    (1.19f,.412f),(1.38f,.336f),(1.51f,.228f),(1.56f,.125f),(1.57f,0));
                Band("Seam",graphite,.604f,.041f,.484f);
                break;
            case "APCR":
                Base(-1.51f,aluminium,-.68f);
                Section("Light alloy carrier",aluminium,.58f,.69f,false,(-.68f,.478f),(-.55f,.34f),
                    (.14f,.34f),(.27f,.478f),(.49f,.478f),(.52f,.442f));
                Band("Front guide",copper,.306f,.087f,.493f,.58f);
                Section("Core cover",graphite,.48f,.38f,false,(.48f,.476f),(.72f,.396f),(1.53f,.045f),(1.57f,0));
                Light(-1.51f,.139f);
                break;
            case "APCBC":
                Base(-1.92f,graphite,.38f);
                Section("Cap",steel,.47f,.48f,false,(.38f,.478f),(.47f,.482f),(.79f,.445f),(.915f,.377f));
                Section("Ballistic cap",new(.20f,.23f,.25f),.45f,.46f,false,(.69f,.47f),(.87f,.443f),
                    (1.27f,.339f),(1.73f,.155f),(2,.024f),(2.03f,0));
                Band("Cap joint",aluminium,.65f,.05f,.481f,.64f);
                Light(-1.92f,.145f);
                break;
            case "APC":
                Base(-1.51f,graphite,.54f);
                Section("Armour piercing cap",steel,.44f,.52f,false,(.54f,.478f),(.58f,.488f),
                    (.75f,.488f),(1.22f,.36f),(1.46f,.17f),(1.5f,.09f),(1.5f,0));
                Light(-1.51f,.145f);
                break;
            case "APHE":
                Base(-1.74f,graphite,.37f);
                Section("Hardened nose",graphite,.44f,.26f,false,(.37f,.478f),(.57f,.463f),
                    (.99f,.375f),(1.37f,.232f),(1.62f,.089f),(1.7f,0));
                Band("Filler marking",new(.8f,.21f,.095f),-.83f,.116f,.487f);
                Band("Head marking",yellow,.19f,.065f,.484f);
                Light(-1.74f,.137f);
                break;
            default:
                Base(-1.48f,steel,.26f);
                Section("Point",steel,.51f,.46f,false,(.26f,.478f),(.5f,.45f),(.91f,.304f),(1.44f,.038f),(1.48f,0));
                Light(-1.48f,.143f);
                break;
        }
    }

    internal static void TrackShell(ProjectileRegister owner,ProjectileInstance p,ShellProfile profile,float bore)
    {
        if(!OnVisualThread||shellFlights.Count>=24||!float.IsFinite(bore)||bore<=0)return;
        GameObject? body=null;
        var hidden=new List<Hidden>();
        try
        {
            if(!Finite(p.position)||!Finite(p.velocity)||p.velocity.sqrMagnitude<1)return;
            var style=BodyStyle(profile);
            if(style==null)return;
            var size=Vector3.one*bore;
            if(style is "APFSDS" or "APDS" or "Late APDS")
            {
                float width=p.Definition.Diameter;
                size=new(width,width,p.Definition.Length/(style=="APFSDS"?5.4f:4f));
            }
            else if(style=="APCR"&&profile.Settings.HasCarrier)size=Vector3.one*p.Definition.Diameter;
            if(!Finite(size)||size.x<=0||size.z<=0)return;
            body=Object.Instantiate(ShellTemplate(style));
            body.name=style+" in flight";
            body.transform.localScale=size;
            body.transform.SetPositionAndRotation(p.position,Quaternion.LookRotation(p.velocity));
            body.SetActive(true);
            if(p.transform!=null)foreach(var m in p.transform.GetComponentsInChildren<MeshRenderer>(true))
            {
                hidden.Add(new(m,m.enabled));m.enabled=false;
            }
            shellFlights.Add(new(owner.Pointer,p.ID,p.spawnTime,p.Definition.Pointer,p.transform?.Pointer??IntPtr.Zero,body,hidden));
        }
        catch(Exception ex)
        {
            foreach(var item in hidden)if(item.Renderer!=null)item.Renderer.enabled=item.Enabled;
            if(body!=null)Object.Destroy(body);
            if(shellFlights.Count==0)ClearShells(IntPtr.Zero);
            Plugin.ModLog.LogWarning("[Shell model] Kept original projectile. "+ex.Message);
            return;
        }
        if(profile.Behavior=="apfsds"||profile is {Behavior:"ap",EffectiveKineticKind:"apds"})
            LaunchSabot(owner,p,bore,profile.Behavior=="apfsds");
    }
    private static void EndShell(int i)
    {
        var shot=shellFlights[i];shellFlights.RemoveAt(i);
        if(shot.Body!=null){shot.Body.SetActive(false);Object.Destroy(shot.Body);}
        foreach(var item in shot.Originals)if(item.Renderer!=null)item.Renderer.enabled=item.Enabled;
    }
    internal static void ShellContact(ProjectileInstance p)
    {
        if(!OnVisualThread)return;
        for(int i=shellFlights.Count-1;i>=0;i--)
            if(shellFlights[i].Matches(p)){EndShell(i);return;}
    }
    private static void UpdateShells(ProjectileRegister owner)
    {
        if(!OnVisualThread)return;
        for(int i=shellFlights.Count-1;i>=0;i--)
        {
            var shot=shellFlights[i];
            if(shot.Owner!=owner.Pointer)continue;
            try
            {
                if(shot.Body==null||!owner.activeIdMap.TryGetValue(shot.Id,out int index)){EndShell(i);continue;}
                var p=owner.pool[index];
                if(((int)p.flags&15)!=1||!shot.Matches(p)||!Finite(p.position)||!Finite(p.velocity)||p.velocity.sqrMagnitude<1)
                {EndShell(i);continue;}
                shot.Body.transform.SetPositionAndRotation(p.position,Quaternion.LookRotation(p.velocity));
            }
            catch(Exception ex){Plugin.ModLog.LogWarning("[Shell model] Flight visual stopped. "+ex.Message);ClearShells(owner.Pointer);return;}
        }
    }
    private static void ClearShells(IntPtr owner,int? id=null)
    {
        if(id==null)ClearMuzzleEffects(owner);
        for(int i=shellFlights.Count-1;i>=0;i--)
        {
            var shot=shellFlights[i];
            if((owner==IntPtr.Zero||owner==shot.Owner)&&(id==null||shot.Id==id))EndShell(i);
        }
        if(id!=null||shellFlights.Count>0)return;
        foreach(var template in shellTemplates.Values)if(template!=null)Object.Destroy(template);
        shellTemplates.Clear();
        foreach(var asset in shellAssets)if(asset!=null)Object.Destroy(asset);
        shellAssets.Clear();
    }
}
