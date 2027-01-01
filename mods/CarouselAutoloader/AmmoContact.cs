using System.Numerics;

namespace SprocketCarouselAutoloader;

// Only the segment travelled by this fragment can initiate a round.
// The game still decides whether the damage is high enough for ignition.
internal readonly record struct AmmoPath(Vector3 From,Vector3 To)
{
    internal static bool Eligible(bool primary,float massKg,float speed,float minimumGrams=10) =>
        float.IsFinite(massKg)&&float.IsFinite(speed)&&speed>0&&massKg>0&&(primary||massKg*1000>=minimumGrams);

    internal bool Crosses(Vector3 a,Vector3 b,Vector3 c)
    {
        var d=To-From;var e=b-a;var f=c-a;
        var p=Vector3.Cross(d,f);
        float det=Vector3.Dot(e,p);
        if(Math.Abs(det)<1e-10f)return false;
        var t=From-a;
        float u=Vector3.Dot(t,p)/det;
        if(u<0||u>1)return false;
        var q=Vector3.Cross(t,e);
        float v=Vector3.Dot(d,q)/det;
        if(v<0||u+v>1)return false;
        float fraction=Vector3.Dot(f,q)/det;
        return fraction>=0&&fraction<=1;
    }

    internal bool HitsRing(IReadOnlyList<CarouselVisualMesh> groups,int capacity,int pitch,int lift,int stock)
    {
        if(stock<=0||capacity<=0||pitch<=0)return false;
        var ranges=pitch==capacity?CarouselModelGeometry.RingVisibleRanges(capacity,lift,stock)
            :StackedCarouselGeometry.VisibleRanges(capacity,pitch,lift,stock);
        foreach(var mesh in groups)
        {
            if(mesh.Material is not ("Charge" or "Projectile")||mesh.SlotPrefixIndexCounts.Length!=capacity+1)continue;
            Vector3 V(int i)
            {
                var p=mesh.Vertices[mesh.Triangles[i]];
                return new((float)p.X,(float)p.Y,(float)p.Z);
            }
            foreach(var (first,count) in ranges)
                for(int i=mesh.SlotPrefixIndexCounts[first];i<mesh.SlotPrefixIndexCounts[first+count];i+=3)
                    if(Crosses(V(i),V(i+1),V(i+2)))return true;
        }
        return false;
    }

    private bool HitsPiece(MeshPart piece)
    {
        Vector3 V(int i)
        {
            int j=3*piece.Indices[i];var xyz=piece.Vertices;
            return new(xyz[j],xyz[j+1],xyz[j+2]);
        }
        for(int i=0;i<piece.Indices.Count;i+=3)
            if(Crosses(V(i),V(i+1),V(i+2)))return true;
        return false;
    }
    internal bool HitsRack(LoaderModel model,int stock)
    {
        if(stock<=0||!model.Complete)return false;
        foreach(var part in model.Meshes)
            if(part.Role==PartRole.Round&&part.Slot>=0&&part.Slot<stock&&HitsPiece(part))return true;
        return false;
    }

    internal bool HitsBelt(Spec spec,int stock)
    {
        var grid=BeltLayout.Of(spec);
        if(stock<=0||grid.PerLayer<=0)return false;
        // The belt renderer simplifies lower layers to a solid block. Test individual
        // rounds at the same pitch, even for the low-detail model. Exclude links.
        var sample=new LoaderModel();
        AutoloaderModelGeometry.Round(sample,AutoloaderMeshData.Round12,0,0,0,0,grid.Diameter,spec.Charge/1000,grid.Length);
        var lo=Vector3.Min(From,To);var hi=Vector3.Max(From,To);
        for(int slot=0;slot<Math.Min(stock,grid.Capacity);slot++)
        {
            double x=grid.X0+slot%grid.Columns*grid.PitchX;
            double y=grid.Y0+slot/grid.PerLayer*grid.PitchY;
            double z=grid.Z0+slot%grid.PerLayer/grid.Columns*grid.PitchZ;
            if(hi.X<x||lo.X>x+grid.Diameter||hi.Y<y||lo.Y>y+grid.Diameter||hi.Z<z||lo.Z>z+grid.Length)continue;
            var origin=new Vector3((float)(x+grid.Diameter/2),(float)(y+grid.Diameter/2),(float)z);
            if(new AmmoPath(From-origin,To-origin).HitsPiece(sample.Meshes[0]))return true;
        }
        return false;
    }
}
