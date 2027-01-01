using System.Numerics;
using SprocketCarouselAutoloader;

internal static class AmmoContactTests
{
    internal static void Run(Action<bool,string> check)
    {
        check(!AmmoPath.Eligible(false,.009f,2000)&&AmmoPath.Eligible(false,.010f,300),"spall mass threshold");
        check(!AmmoPath.Eligible(false,.020f,2000,25)&&AmmoPath.Eligible(false,.025f,500,25),"custom threshold");
        check(AmmoPath.Eligible(true,.005f,1000)&&!AmmoPath.Eligible(true,.1f,0),"direct projectile and stopped fragment");
        check(!AmmoPath.Eligible(false,float.NaN,200)&&!AmmoPath.Eligible(false,1,float.NaN),"invalid inputs");
        check(CarouselDamagePolicy.RemainingAmmoDamage(-300,0,0,100)==100,"cap a fresh contact on a destroyed basket");
        check(CarouselDamagePolicy.RemainingAmmoDamage(-5,0,0,100)==5,"keep sub-threshold damage small");
        check(CarouselDamagePolicy.RemainingAmmoDamage(-300,-100,0,100)==0,"do not repeat the normal health event");
        check(CarouselDamagePolicy.RemainingAmmoDamage(-300,0,40,100)==0,"do not bypass an intact basket");
        check(CarouselDamagePolicy.RemainingAmmoDamage(float.NegativeInfinity,0,0,100)==0&&
              CarouselDamagePolicy.RemainingAmmoDamage(5,0,0,100)==0,"ignore invalid and healing requests");
        static AmmoPath Surface(Vector3 a,Vector3 b,Vector3 c)
        {
            var centre=(a+b+c)/3;
            var step=Vector3.Normalize(Vector3.Cross(b-a,c-a))*.001f;
            return new(centre-step,centre+step);
        }
        foreach(var entry in VisualSpecs.Viewer)
        {
            var model=AutoloaderModelGeometry.Create(entry.Spec);
            if(!model.Complete)continue;
            foreach(var part in model.Meshes.Where(p=>p.Role==PartRole.Round))
            {
                Vector3 V(int i){int j=3*part.Indices[i];return new(part.Vertices[j],part.Vertices[j+1],part.Vertices[j+2]);}
                var path=Surface(V(0),V(1),V(2));
                check(path.HitsRack(model,part.Slot+1),entry.Id+" loaded "+part.Name);
                check(!path.HitsRack(model,0)&&!path.HitsRack(model,part.Slot),entry.Id+" vacant "+part.Name);
            }
        }
        foreach(int kind in new[]{0,1,2})
        {
            int pitch=kind==2?12:22,n=kind==2?24:22;
            var meshes=kind==2?StackedCarouselGeometry.Build(1.6,.45,n,pitch,.057,.519)
                :CarouselVisualGeometry.Build(3,1.2,n,.125,.68,.408,kind==1);
            foreach(var mesh in meshes.Where(m=>m.Material is "Projectile" or "Charge"))
            {
                Vector3 V(int i){var v=mesh.Vertices[mesh.Triangles[i]];return new((float)v.X,(float)v.Y,(float)v.Z);}
                for(int slot=0;slot<n;slot++)
                {
                    int i=mesh.SlotPrefixIndexCounts[slot];
                    var path=Surface(V(i),V(i+1),V(i+2));
                    check(path.HitsRing(meshes,n,pitch,0,n),$"full {kind}/{slot}");
                    check(!path.HitsRing(meshes,n,pitch,0,0),"empty");
                    if(kind!=2)
                    {
                        foreach(int lift in new[]{0,7,n-1})
                        foreach(int stock in new[]{1,n/2})
                        {
                            bool occupied=(slot-lift+n)%n>=n-stock;
                            bool contact=path.HitsRing(meshes,n,pitch,lift,stock);
                            check(contact==occupied,$"ring {kind}, {mesh.Material}, lift {lift}, stock {stock}, slot {slot}");
                            var damage=new CarouselDamagePolicy();
                            bool Ignites(float mass)=>AmmoPath.Eligible(false,mass,500)&&contact&&
                                damage.ShouldApply(stock,100,100)&&damage.CommitIgnition(stock);
                            check(!Ignites(.005f)&&Ignites(.020f)==occupied&&!Ignites(.020f),"small, large and repeat hit");
                        }
                    }
                    check(path.HitsRing(meshes,n,pitch,0,n-1)==(slot!=n-pitch),$"partial {kind}/{slot}");
                }
            }
            check(!new AmmoPath(new(0,-1,0),new(0,2,0)).HitsRing(meshes,n,pitch,0,n),"central gap");
        }
        var belt=new Spec("Belt",ModelKind.Bustle,.12,.08,.2,40,100,100,6);
        var hit=new AmmoPath(new(0,-.06f,-.05f),new(0,-.02f,-.05f));
        check(!hit.HitsBelt(belt,0)&&!hit.HitsBelt(belt,1)&&hit.HitsBelt(belt,2),"belt individual round");
    }
}
