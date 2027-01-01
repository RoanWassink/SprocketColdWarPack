using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;
using UnityEngine.Rendering;
using Object=UnityEngine.Object;
namespace PlateDestructionP0;

// 1.0.5: Open 3D molten-glow and dark scorch rings draped over penetration splash crowns, with realistic thermal cooling.
public sealed partial class Runtime
{
    private const int MaxGlowRings=64;
    private const int MaxBoreMeshes=96;

    // The effect objects are children of the plate transform. Replay the same local dent
    // history on creation, then update vertices only when another dent reaches the detail.
    private sealed class PlateDetail
    {
        internal readonly DentTarget Target;
        internal readonly V3 Center;
        internal readonly PlateSide Side;
        internal readonly DentField Field;
        internal PlateDetail(DentTarget target,V3 center,PlateSide side,GlowRingMeshData data)
        {
            Target=target;Center=center;Side=side;
            Field=DentField.ForDetail(data.Verts,side,target.Mesh!.MaxDepthM,target.Events);
        }

        internal void Dent(Mesh mesh,DentEvent ev)
        {
            if(mesh==null||mesh.WasCollected||Field.ApplyRich(ev)==0)return;
            var vertices=new Il2CppStructArray<Vector3>(Field.Basis.Length);
            for(int i=0;i<Field.Basis.Length;i++)
            {
                var v=Field.Position(i);
                vertices[i]=new Vector3(v.X,v.Y,v.Z);
            }
            mesh.vertices=vertices;
            mesh.RecalculateBounds();
        }
    }

    private void DentDetails(DentTarget target,DentEvent ev)
    {
        foreach(var ring in glowRings)
        {
            if(ring.Glow.Target!=target)continue;
            ring.Glow.Dent(ring.GlowMesh,ev);
            ring.Scorch.Dent(ring.ScorchMesh,ev);
        }
        foreach(var bore in boreMeshes)
            if(bore.Detail.Target==target)bore.Detail.Dent(bore.BoreMesh,ev);
    }

    private void RemoveDetailsInTear(DentTarget target,PlateSide side,V3 center,double radius)
    {
        bool Inside(PlateDetail d)=>d.Target==target&&(side==PlateSide.Whole||d.Side==side||d.Side==PlateSide.Whole)
            &&VM.Len(VM.Sub(d.Center,center))<radius;
        for(int i=glowRings.Count-1;i>=0;i--)
        {
            if(!Inside(glowRings[i].Glow))continue;
            DestroyGlowItem(glowRings[i]);
            glowRings.RemoveAt(i);
        }
        for(int i=boreMeshes.Count-1;i>=0;i--)
        {
            var bore=boreMeshes[i];
            if(!Inside(bore.Detail))continue;
            if(bore.Holder!=null)Object.Destroy(bore.Holder);
            if(bore.BoreMesh!=null)Object.Destroy(bore.BoreMesh);
            boreMeshes.RemoveAt(i);
        }
    }

    private sealed class GlowRingItem
    {
        internal long Root;
        internal GameObject Holder=null!;
        internal Mesh GlowMesh=null!;
        internal Mesh ScorchMesh=null!;
        internal PlateDetail Glow=null!,Scorch=null!;
        internal MeshRenderer GlowRend=null!;
        internal Material? GlowMat;
        internal double BornSimTime;
        internal double DurationS;
        internal double IntensityScale;
        internal bool Cooled;
    }

    private sealed class BoreMeshItem
    {
        internal long Root;
        internal GameObject Holder=null!;
        internal Mesh BoreMesh=null!;
        internal PlateDetail Detail=null!;
    }

    private readonly List<GlowRingItem> glowRings=new();
    private readonly List<BoreMeshItem> boreMeshes=new();
    private Texture2D? sharedGlowTex,sharedScorchTex,sharedBoreTex;
    private Material? sharedGlowTemplate,sharedCooledRimMat,sharedScorchSubtle,sharedScorchMed,sharedScorchHeavy,sharedBoreMat;
    private bool glowAssetsFailed,boreAssetsFailed;
    private double glowSimTime;
    private int glowSeq;

    private static void TintGlowMaterial(Material mat,Color color)
    {
        if(mat.HasProperty("_UnlitColor"))mat.SetColor("_UnlitColor",color);
        if(mat.HasProperty("_BaseColor"))mat.SetColor("_BaseColor",color);
        if(mat.HasProperty("_Color"))mat.SetColor("_Color",color);
    }

    private static Material MakeUnlitRingMaterial(Shader shader,Texture2D tex,Color color,int renderQueue)
    {
        var mat=new Material(shader){hideFlags=HideFlags.HideAndDontSave};
        TintGlowMaterial(mat,color);
        if(mat.HasProperty("_UnlitColorMap"))mat.SetTexture("_UnlitColorMap",tex);
        if(mat.HasProperty("_BaseMap"))mat.SetTexture("_BaseMap",tex);
        if(mat.HasProperty("_MainTex"))mat.SetTexture("_MainTex",tex);
        mat.EnableKeyword("_UNLIT_COLOR_MAP");
        if(mat.HasProperty("_SurfaceType"))mat.SetFloat("_SurfaceType",1f);
        if(mat.HasProperty("_BlendMode"))mat.SetFloat("_BlendMode",0f);
        if(mat.HasProperty("_ZWrite"))mat.SetFloat("_ZWrite",0f);
        if(mat.HasProperty("_SrcBlend"))mat.SetFloat("_SrcBlend",5f);
        if(mat.HasProperty("_DstBlend"))mat.SetFloat("_DstBlend",10f);
        if(mat.HasProperty("_AlphaSrcBlend"))mat.SetFloat("_AlphaSrcBlend",1f);
        if(mat.HasProperty("_AlphaDstBlend"))mat.SetFloat("_AlphaDstBlend",10f);
        if(mat.HasProperty("_AlphaCutoffEnable"))mat.SetFloat("_AlphaCutoffEnable",0f);
        mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
        mat.renderQueue=renderQueue;
        return mat;
    }

    private static Material MakeOpaqueBoreMaterial(Shader shader,Texture2D tex)
    {
        var mat=new Material(shader){hideFlags=HideFlags.HideAndDontSave};
        TintGlowMaterial(mat,Color.white);
        if(mat.HasProperty("_UnlitColorMap"))mat.SetTexture("_UnlitColorMap",tex);
        if(mat.HasProperty("_BaseMap"))mat.SetTexture("_BaseMap",tex);
        if(mat.HasProperty("_MainTex"))mat.SetTexture("_MainTex",tex);
        mat.EnableKeyword("_UNLIT_COLOR_MAP");
        if(mat.HasProperty("_SurfaceType"))mat.SetFloat("_SurfaceType",0f);
        if(mat.HasProperty("_ZWrite"))mat.SetFloat("_ZWrite",1f);
        mat.renderQueue=2000;
        return mat;
    }

    private static Texture2D CreateDarkBoreTexture()
    {
        const int W=128,H=64;
        var tex=new Texture2D(W,H,TextureFormat.RGBA32,false){hideFlags=HideFlags.HideAndDontSave};
        tex.wrapModeU=TextureWrapMode.Repeat;
        tex.wrapModeV=TextureWrapMode.Clamp;
        tex.filterMode=FilterMode.Bilinear;
        for(int y=0;y<H;y++)
        {
            double v=y/(double)(H-1);
            double endDist=Math.Min(v,1.0-v);
            double mouthT=endDist<0.14?Math.Pow(1.0-endDist/0.14,1.6):0.0;
            for(int x=0;x<W;x++)
            {
                double ang=2.0*Math.PI*x/W;
                double streak=0.82+0.18*Math.Sin(ang*13.0)*Math.Cos(ang*23.0);
                double r=(0.015+(0.120-0.015)*mouthT)*streak;
                double g=(0.014+(0.105-0.014)*mouthT)*streak;
                double b=(0.014+(0.095-0.014)*mouthT)*streak;
                tex.SetPixel(x,y,new Color((float)r,(float)g,(float)b,1f));
            }
        }
        tex.Apply(false,false);
        return tex;
    }

    private static Texture2D CreateGlowTexture()
    {
        const int W=128,H=32;
        var tex=new Texture2D(W,H,TextureFormat.RGBA32,false){hideFlags=HideFlags.HideAndDontSave};
        tex.wrapModeU=TextureWrapMode.Repeat;
        tex.wrapModeV=TextureWrapMode.Clamp;
        tex.filterMode=FilterMode.Bilinear;
        for(int y=0;y<H;y++)
        {
            float v=y/(float)(H-1);
            for(int x=0;x<W;x++)
            {
                float u=x/(float)W;
                double ang=2.0*Math.PI*u;
                double mottle=0.55+0.25*Math.Sin(ang*5.0+0.4)+0.13*Math.Sin(ang*11.0+1.7)+0.07*Math.Cos(ang*19.0-0.6);
                double tongue=Math.Clamp(0.68+0.32*Math.Sin(ang*7.0+0.9)+0.16*Math.Cos(ang*13.0),0.28,1.15);
                double edge=Math.Clamp(1.0-v/tongue,0.0,1.0);
                float alpha=(float)(Math.Pow(edge,1.75)*Math.Clamp(mottle+0.25,0.45,1.0));
                if(y==H-1)alpha=0f;

                float r,g,b;
                if(v<0.30f)
                {
                    float t=v/0.30f;
                    r=1.0f;
                    g=Mathf.Lerp(0.94f,0.72f,t);
                    b=Mathf.Lerp(0.76f,0.32f,t);
                }
                else
                {
                    float t=(v-0.30f)/0.70f;
                    r=Mathf.Lerp(1.0f,0.75f,t);
                    g=Mathf.Lerp(0.72f,0.22f,t);
                    b=Mathf.Lerp(0.32f,0.05f,t);
                }
                float grain=(float)Math.Clamp(0.85+0.20*mottle,0.70,1.05);
                tex.SetPixel(x,y,new Color(Mathf.Min(1f,r*grain),Mathf.Min(1f,g*grain),Mathf.Min(1f,b*grain),alpha));
            }
        }
        tex.Apply(false,false);
        return tex;
    }

    private static Texture2D CreateScorchTexture()
    {
        const int W=128,H=64;
        var tex=new Texture2D(W,H,TextureFormat.RGBA32,false){hideFlags=HideFlags.HideAndDontSave};
        tex.wrapModeU=TextureWrapMode.Repeat;
        tex.wrapModeV=TextureWrapMode.Clamp;
        tex.filterMode=FilterMode.Bilinear;
        for(int y=0;y<H;y++)
        {
            float v=y/(float)(H-1);
            for(int x=0;x<W;x++)
            {
                float u=x/(float)W;
                double ang=2.0*Math.PI*u;
                double streak=Math.Clamp(0.68+0.22*Math.Sin(ang*7.0+0.3)+0.14*Math.Cos(ang*17.0+1.1)+0.08*Math.Sin(ang*29.0),0.25,1.15);
                double innerRamp=v<0.18f?Math.Clamp(v/0.18,0.0,1.0):1.0;
                double outerFade=v<=0.34f?1.0:Math.Pow(Math.Clamp(1.0-(v-0.34)/0.66,0.0,1.0),1.55);
                float alpha=(float)(innerRamp*outerFade*0.95*Math.Clamp(streak,0.35,1.05));
                if(y==0||y==H-1)alpha=0f;
                tex.SetPixel(x,y,new Color(0.06f,0.055f,0.05f,Mathf.Clamp01(alpha)));
            }
        }
        tex.Apply(false,false);
        return tex;
    }

    private bool EnsureSharedGlowAssets()
    {
        if(sharedGlowTemplate!=null&&sharedCooledRimMat!=null&&sharedScorchMed!=null)return true;
        if(glowAssetsFailed)return false;
        try
        {
            var shader=Shader.Find("HDRP/Unlit")??Shader.Find("Unlit/Transparent")??Shader.Find("Unlit/Color");
            if(shader==null)
            {
                glowAssetsFailed=true;
                Plugin.Warn("[GLOW] No HDRP/Unlit or Unlit/Transparent shader found; penetration glow rings disabled.");
                return false;
            }
            sharedGlowTex=CreateGlowTexture();
            sharedScorchTex=CreateScorchTexture();
            var hot=PenetrationGlowMath.EvalGlowColor(1.0,1.0);
            var cold=PenetrationGlowMath.EvalGlowColor(0.0,1.0);
            sharedGlowTemplate=MakeUnlitRingMaterial(shader,sharedGlowTex,new Color(hot.R,hot.G,hot.B,hot.A),3001);
            sharedCooledRimMat=MakeUnlitRingMaterial(shader,sharedGlowTex,new Color(cold.R,cold.G,cold.B,cold.A),3001);
            sharedScorchSubtle=MakeUnlitRingMaterial(shader,sharedScorchTex,new Color(1f,1f,1f,0.42f),3000);
            sharedScorchMed=MakeUnlitRingMaterial(shader,sharedScorchTex,new Color(1f,1f,1f,0.72f),3000);
            sharedScorchHeavy=MakeUnlitRingMaterial(shader,sharedScorchTex,new Color(1f,1f,1f,0.92f),3000);
            return true;
        }
        catch(Exception ex)
        {
            glowAssetsFailed=true;
            Plugin.Warn("[GLOW] Failed to create shared glow materials: "+ex.Message);
            return false;
        }
    }

    private bool EnsureSharedBoreAsset()
    {
        if(sharedBoreMat!=null)return true;
        if(boreAssetsFailed)return false;
        try
        {
            var shader=Shader.Find("HDRP/Unlit")??Shader.Find("Unlit/Texture")??Shader.Find("Unlit/Color");
            if(shader==null)
            {
                boreAssetsFailed=true;
                return false;
            }
            sharedBoreTex=CreateDarkBoreTexture();
            sharedBoreMat=MakeOpaqueBoreMaterial(shader,sharedBoreTex);
            return true;
        }
        catch(Exception ex)
        {
            boreAssetsFailed=true;
            Plugin.Warn("[GLOW] Failed to create shared dark bore material: "+ex.Message);
            return false;
        }
    }

    private bool SpawnDarkBoreTunnel(long root,DentTarget target,PlateSide side,Transform parentTf,ChannelTunnelSpec spec)
    {
        if(!Plugin.Instance.RimCapsEnabled.Value)return false;
        if(parentTf==null||parentTf.WasCollected)return false;
        if(!EnsureSharedBoreAsset())return false;

        var data=ChannelTunnelBuilder.BuildDarkBoreMesh(spec,28);
        if(data==null)return false;

        int id=++glowSeq;
        var detail=new PlateDetail(target,spec.OuterCenter,side,data);
        var boreMesh=BuildUnityRingMesh(data,"PD_bore_mesh_"+id,detail.Field);
        var holder=new GameObject("PD_bore_"+id);
        holder.layer=parentTf.gameObject.layer;
        var ht=holder.transform;
        ht.SetParent(parentTf,false);
        ht.localPosition=Vector3.zero;
        ht.localRotation=Quaternion.identity;
        ht.localScale=Vector3.one;
        holder.AddComponent<MeshFilter>().sharedMesh=boreMesh;
        var rend=holder.AddComponent<MeshRenderer>();
        rend.sharedMaterial=sharedBoreMat!;
        rend.shadowCastingMode=ShadowCastingMode.Off;
        rend.receiveShadows=false;

        while(boreMeshes.Count>=MaxBoreMeshes)
        {
            var oldest=boreMeshes[0];
            boreMeshes.RemoveAt(0);
            try{if(oldest.Holder!=null)Object.Destroy(oldest.Holder);}catch{}
            try{if(oldest.BoreMesh!=null)Object.Destroy(oldest.BoreMesh);}catch{}
        }

        boreMeshes.Add(new BoreMeshItem{Root=root,Holder=holder,BoreMesh=boreMesh,Detail=detail});
        return true;
    }

    private static Mesh BuildUnityRingMesh(GlowRingMeshData data,string name,DentField field)
    {
        var m=new Mesh{name=name,hideFlags=HideFlags.HideAndDontSave};
        int vc=data.Verts.Length;
        var vv=new Il2CppStructArray<Vector3>(vc);
        var nn=new Il2CppStructArray<Vector3>(vc);
        var uuv=new Il2CppStructArray<Vector2>(vc);
        for(int i=0;i<vc;i++)
        {
            var p=field.Position(i);vv[i]=new Vector3(p.X,p.Y,p.Z);
            var n=data.Normals[i];nn[i]=new Vector3(n.X,n.Y,n.Z);
            var uv=data.UV[i];uuv[i]=new Vector2(uv.X,uv.Y);
        }
        m.vertices=vv;
        m.normals=nn;
        m.uv=uuv;
        m.SetTriangles(data.Tris,0,false);
        m.RecalculateBounds();
        return m;
    }

    private void SpawnPenetrationGlowRing(
        long root,
        DentTarget target,
        PlateSide side,
        Transform parentTf,
        float scale,
        V3 faceCenter,
        V3 shotDir,
        V3 outwardNormal,
        double rHoleLocal,
        double raggedAmp,
        SplashCrownSpec crown,
        PenetrationHoleKind kind,
        double energyMJ,bool closed=false)
    {
        var p=Plugin.Instance;
        if(!p.PenetrationGlowEnabled.Value)return;
        if(parentTf==null||parentTf.WasCollected)return;
        if(!EnsureSharedGlowAssets())return;
        double dDotOut=Math.Abs(VM.Dot(VM.Norm(shotDir,new V3(0,0,1)),VM.Norm(outwardNormal,new V3(0,1,0))));
        if(dDotOut<0.18||(rHoleLocal*Math.Max(0.05,scale))/dDotOut>0.45)return;

        double biasLocal=(closed?.009:.0028)/Math.Max(0.05,scale);
        var glowData=GlowRingMeshBuilder.BuildGlowRing(faceCenter,shotDir,outwardNormal,rHoleLocal,raggedAmp,crown,PenetrationGlowMath.GlowOuterMult(kind),biasLocal);
        var scorchData=closed?GlowRingMeshBuilder.BuildContactScorch(faceCenter,shotDir,outwardNormal,rHoleLocal,biasLocal)
            :GlowRingMeshBuilder.BuildScorchRing(faceCenter,shotDir,outwardNormal,rHoleLocal,raggedAmp,crown,PenetrationGlowMath.ScorchOuterMult(kind),biasLocal);

        int id=++glowSeq;
        var glow=new PlateDetail(target,faceCenter,side,glowData);
        var scorch=new PlateDetail(target,faceCenter,side,scorchData);
        var glowMesh=BuildUnityRingMesh(glowData,"PD_glow_mesh_"+id,glow.Field);
        var scorchMesh=BuildUnityRingMesh(scorchData,"PD_scorch_mesh_"+id,scorch.Field);

        var holder=new GameObject((closed?"PD_heat_contact_":"PD_glow_")+id);
        holder.layer=parentTf.gameObject.layer;
        var ht=holder.transform;
        ht.SetParent(parentTf,false);
        ht.localPosition=Vector3.zero;
        ht.localRotation=Quaternion.identity;
        ht.localScale=Vector3.one;

        var scorchGo=new GameObject("Scorch");
        scorchGo.layer=holder.layer;
        scorchGo.transform.SetParent(ht,false);
        scorchGo.AddComponent<MeshFilter>().sharedMesh=scorchMesh;
        var scorchRend=scorchGo.AddComponent<MeshRenderer>();
        double scorchStr=PenetrationGlowMath.ScorchStrength(kind,energyMJ);
        scorchRend.sharedMaterial=scorchStr>=0.84?sharedScorchHeavy:scorchStr>=0.55?sharedScorchMed:sharedScorchSubtle;
        scorchRend.shadowCastingMode=ShadowCastingMode.Off;
        scorchRend.receiveShadows=false;

        var glowGo=new GameObject("Glow");
        glowGo.layer=holder.layer;
        glowGo.transform.SetParent(ht,false);
        glowGo.AddComponent<MeshFilter>().sharedMesh=glowMesh;
        var glowRend=glowGo.AddComponent<MeshRenderer>();
        var glowMat=new Material(sharedGlowTemplate!){hideFlags=HideFlags.HideAndDontSave};
        double intensity=PenetrationGlowMath.GlowIntensityScale(kind,energyMJ);
        var c0=PenetrationGlowMath.EvalGlowColor(1.0,intensity);
        TintGlowMaterial(glowMat,new Color(c0.R,c0.G,c0.B,c0.A));
        glowRend.sharedMaterial=glowMat;
        glowRend.shadowCastingMode=ShadowCastingMode.Off;
        glowRend.receiveShadows=false;

        while(glowRings.Count>=MaxGlowRings)
        {
            var oldest=glowRings[0];
            glowRings.RemoveAt(0);
            DestroyGlowItem(oldest);
        }

        glowRings.Add(new GlowRingItem
        {
            Root=root,
            Holder=holder,
            GlowMesh=glowMesh,
            ScorchMesh=scorchMesh,
            Glow=glow,Scorch=scorch,
            GlowRend=glowRend,
            GlowMat=glowMat,
            BornSimTime=glowSimTime,
            DurationS=Math.Clamp(p.PenetrationGlowDurationS.Value,5f,120f),
            IntensityScale=intensity,
            Cooled=false
        });
    }

    private static void DestroyGlowItem(GlowRingItem item)
    {
        try{if(item.Holder!=null)Object.Destroy(item.Holder);}catch{}
        try{if(item.GlowMesh!=null)Object.Destroy(item.GlowMesh);}catch{}
        try{if(item.ScorchMesh!=null)Object.Destroy(item.ScorchMesh);}catch{}
        try{if(item.GlowMat!=null)Object.Destroy(item.GlowMat);}catch{}
        item.GlowMat=null;
    }

    private void StepGlowRings()
    {
        if(!inPhotomode&&Time.deltaTime>0f)
            glowSimTime+=Math.Min(Time.deltaTime,0.1);
        if(glowRings.Count==0||inPhotomode||Time.deltaTime<=0f||Time.frameCount%3!=0)return;

        for(int i=glowRings.Count-1;i>=0;i--)
        {
            var item=glowRings[i];
            if(item.Holder==null||item.GlowRend==null)
            {
                glowRings.RemoveAt(i);
                DestroyGlowItem(item);
                continue;
            }
            if(item.Cooled||item.GlowMat==null)continue;

            double heat=PenetrationGlowMath.CoolingHeat(glowSimTime-item.BornSimTime,item.DurationS);
            if(heat<=0.0)
            {
                if(sharedCooledRimMat!=null)item.GlowRend.sharedMaterial=sharedCooledRimMat;
                try{Object.Destroy(item.GlowMat);}catch{}
                item.GlowMat=null;
                item.Cooled=true;
            }
            else
            {
                var c=PenetrationGlowMath.EvalGlowColor(heat,item.IntensityScale);
                TintGlowMaterial(item.GlowMat,new Color(c.R,c.G,c.B,c.A));
            }
        }
    }

    private void DisposeGlowsUnder(long root,Transform? rootTf)
    {
        if(rootTf==null||rootTf.WasCollected)return;
        for(int i=glowRings.Count-1;i>=0;i--)
        {
            var item=glowRings[i];
            if(item.Root!=root)continue;
            bool match=false;
            try{match=item.Holder!=null&&!item.Holder.WasCollected&&item.Holder.transform.IsChildOf(rootTf);}catch{}
            if(!match)continue;
            DestroyGlowItem(item);
            glowRings.RemoveAt(i);
        }
        for(int i=boreMeshes.Count-1;i>=0;i--)
        {
            var bm=boreMeshes[i];
            if(bm.Root!=root)continue;
            bool match=false;
            try{match=bm.Holder!=null&&!bm.Holder.WasCollected&&bm.Holder.transform.IsChildOf(rootTf);}catch{}
            if(!match)continue;
            try{if(bm.Holder!=null)Object.Destroy(bm.Holder);}catch{}
            try{if(bm.BoreMesh!=null)Object.Destroy(bm.BoreMesh);}catch{}
            boreMeshes.RemoveAt(i);
        }
    }

    private int DisposeGlowRings(Func<long,bool> pickRoot)
    {
        int n=0;
        for(int i=glowRings.Count-1;i>=0;i--)
        {
            if(!pickRoot(glowRings[i].Root))continue;
            DestroyGlowItem(glowRings[i]);
            glowRings.RemoveAt(i);
            n++;
        }
        for(int i=boreMeshes.Count-1;i>=0;i--)
        {
            if(!pickRoot(boreMeshes[i].Root))continue;
            try{if(boreMeshes[i].Holder!=null)Object.Destroy(boreMeshes[i].Holder);}catch{}
            try{if(boreMeshes[i].BoreMesh!=null)Object.Destroy(boreMeshes[i].BoreMesh);}catch{}
            boreMeshes.RemoveAt(i);
            n++;
        }
        return n;
    }

    private void DisposeSharedGlowAssets()
    {
        DisposeGlowRings(_=>true);
        try{if(sharedGlowTemplate!=null)Object.Destroy(sharedGlowTemplate);}catch{}
        try{if(sharedCooledRimMat!=null)Object.Destroy(sharedCooledRimMat);}catch{}
        try{if(sharedScorchSubtle!=null)Object.Destroy(sharedScorchSubtle);}catch{}
        try{if(sharedScorchMed!=null)Object.Destroy(sharedScorchMed);}catch{}
        try{if(sharedScorchHeavy!=null)Object.Destroy(sharedScorchHeavy);}catch{}
        try{if(sharedBoreMat!=null)Object.Destroy(sharedBoreMat);}catch{}
        try{if(sharedGlowTex!=null)Object.Destroy(sharedGlowTex);}catch{}
        try{if(sharedScorchTex!=null)Object.Destroy(sharedScorchTex);}catch{}
        try{if(sharedBoreTex!=null)Object.Destroy(sharedBoreTex);}catch{}
        sharedGlowTemplate=sharedCooledRimMat=sharedScorchSubtle=sharedScorchMed=sharedScorchHeavy=sharedBoreMat=null;
        sharedGlowTex=sharedScorchTex=sharedBoreTex=null;
    }
}
