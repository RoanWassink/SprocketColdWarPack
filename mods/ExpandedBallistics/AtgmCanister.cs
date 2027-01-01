using System.Numerics;

namespace SprocketExpandedBallistics;

// Local +Z points out of the tube. Distances along the body are measured from the front seal.
internal sealed class AtgmCanister
{
    internal const int Graphite=0, Steel=1, Rubber=2, Amber=3, Ivory=4;
    internal readonly List<Vector3> Points=new();
    internal readonly List<int>[] Faces={new(),new(),new(),new(),new()};
    private const int Sides=48;

    // Separate profile strips keep the rim edges sharp and the curved faces smooth.
    private void Strip(int material,float a,float ra,float b,float rb)
    {
        var start=Points.Count;
        for(int i=0;i<Sides;i++)
        {
            float angle=i*2*MathF.PI/Sides, x=MathF.Cos(angle), y=MathF.Sin(angle);
            Points.Add(new(x*ra,y*ra,-a));
            Points.Add(new(x*rb,y*rb,-b));
        }
        var indices=Faces[material];
        for(int i=0;i<Sides;i++)
        {
            int p=start+i*2,q=start+((i+1)%Sides)*2;
            if(ra>0)indices.AddRange(new[]{p,p+1,q});
            if(rb>0)indices.AddRange(new[]{q,p+1,q+1});
        }
    }

    private void Box(int material,float x,float y,float d,float w,float h,float length)
    {
        var centre=new Vector3(x,y,-d);
        var half=new Vector3(w,h,length)*.5f;
        void Face(Vector3 n,Vector3 u,Vector3 v)
        {
            int i=Points.Count;
            Points.Add(centre+(n-u-v)*half); Points.Add(centre+(n+u-v)*half);
            Points.Add(centre+(n+u+v)*half); Points.Add(centre+(n-u+v)*half);
            Faces[material].AddRange(new[]{i,i+1,i+2,i,i+2,i+3});
        }
        var X=Vector3.UnitX; var Y=Vector3.UnitY; var Z=Vector3.UnitZ;
        foreach(int s in new[]{-1,1}){Face(s*X,s*Y,Z);Face(s*Y,s*Z,X);Face(s*Z,s*X,Y);}
    }

    internal static float Length(float tubeLength)=>Math.Max(.3f,tubeLength-.02f);

    internal AtgmCanister(float calibreMm,float tubeLength)
    {
        float l=Length(tubeLength), r=Math.Clamp(calibreMm*.000575f,.04f,.085f);
        float rear=r*1.12f, joint=.39f*l, unit=Math.Min(1,l/.95f);
        Strip(Graphite,.023f*unit,r,joint-.02f*unit,r);
        Strip(Steel,joint-.02f*unit,r,joint,rear);
        Strip(Graphite,joint,rear,l-.023f*unit,rear);

        void Band(float d,float radius,float width,float height,int finish)
        {
            float a=d-width*unit/2,b=d+width*unit/2;
            Strip(finish,a,radius,a,radius+height);
            Strip(finish,a,radius+height,b,radius+height);
            Strip(finish,b,radius+height,b,radius);
        }
        foreach(bool back in new[]{false,true})
        {
            float radius=back?rear:r;
            float D(float depth)=>(back?l:0)+(back?-1:1)*unit*depth;
            void Edge(int m,float a,float x,float b,float y)
            {
                if(back)Strip(m,D(b),y,D(a),x);else Strip(m,D(a),x,D(b),y);
            }
            Edge(Rubber,.012f,0,.012f,radius*.64f);
            Edge(Graphite,.012f,radius*.64f,.009f,radius*.7f);
            Edge(Rubber,.009f,radius*.7f,.009f,radius*.89f);
            Edge(Steel,.009f,radius*.89f,0,radius*.91f);
            Edge(Steel,0,radius*.91f,0,radius+.004f);
            Edge(Steel,0,radius+.004f,.005f,radius+.008f);
            Edge(Graphite,.005f,radius+.008f,.023f,radius+.008f);
            Edge(Steel,.023f,radius+.008f,.023f,radius);
            for(int i=0;i<3;i++)Band(D(.032f+i*.009f),radius,.005f,.003f,Rubber);

            float d=D(.12f);
            Band(d,radius,.06f,.003f,Rubber);
            Band(d,radius+.003f,.044f,.004f,Steel);
            Box(Graphite,0,-(.105f+radius)/2,d,.072f,.111f-radius,.048f*unit);
            foreach(int s in new[]{-1,1})
            {
                Box(Graphite,s*(radius+.006f),0,d,.012f,.04f,.058f*unit);
                Box(Steel,s*(radius+.013f),0,d,.006f,.018f,.038f*unit);
                foreach(int t in new[]{-1,1})
                    Box(Rubber,s*(radius+.017f),0,d+t*.012f*unit,.003f,.007f,.007f*unit);
            }
        }
        Band(.207f*l,r,.026f,.0007f,Amber);
        Band(.207f*l+.024f*unit,r,.006f,.0007f,Amber);
        Band(joint+.016f*unit,rear,.032f,.004f,Steel);
        Band(.79f*l,rear,.016f,.002f,Rubber);
        Box(Graphite,0,rear,.62f*l,.037f,.014f,.39f*l);
        foreach(float d in new[]{.5f,.69f})
            Box(Steel,0,rear+.01f,d*l,.042f,.009f,.025f*unit);
        Box(Rubber,0,rear+.019f,.595f*l,.028f,.010f,.22f*l);
        foreach(int s in new[]{-1,1})
        {
            Box(Rubber,s*rear,0,.57f*l,.006f,.045f,.149f*unit);
            for(int i=0;i<3;i++)
                Box(Ivory,s*(rear+.0035f),.011f-i*.01f,(.57f*l)+i*.009f*unit,.001f,.004f,(.114f-i*.018f)*unit);
        }
    }
}
