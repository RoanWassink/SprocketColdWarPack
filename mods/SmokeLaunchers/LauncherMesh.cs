using System.Numerics;

namespace SprocketSmokeLaunchers;

// Local coordinates are in metres. Only the cylindrical walls share normals.
// Separate rings keep the shoulders sharp after Unity recalculates normals.
internal sealed class LauncherMesh
{
    private readonly List<Vector3> vertices;
    private readonly List<int> indices;
    private static readonly Vector3 Up = Vector3.UnitY, X = Launcher.Right, Z = Launcher.Forward;
    private const int N = Launcher.Segments;
    private static readonly Vector2[] Circle = Enumerable.Range(0,N).Select(i =>
        new Vector2(MathF.Cos(2*MathF.PI*i/N),MathF.Sin(2*MathF.PI*i/N))).ToArray();

    internal LauncherMesh(List<Vector3> vertices,List<int> indices)
    {
        this.vertices=vertices;
        this.indices=indices;
    }

    private void Triangle(int a,int b,int c)
    {
        indices.Add(a); indices.Add(b); indices.Add(c);
    }

    private void Quad(Vector3 a,Vector3 b,Vector3 c,Vector3 d)
    {
        int k=vertices.Count;
        vertices.Add(a); vertices.Add(b); vertices.Add(c); vertices.Add(d);
        Triangle(k,k+1,k+2); Triangle(k,k+2,k+3);
    }

    private void Box(Vector3 center,Vector3 x,Vector3 y,Vector3 z)
    {
        // x,y,z are right-handed half-extent vectors.
        for(int sign=-1;sign<=1;sign+=2)
        {
            var a=x*sign; var b=z*sign;
            Quad(center+a-y-b,center+a+y-b,center+a+y+b,center+a-y+b);
            Quad(center+b-a-y,center+b+a-y,center+b+a+y,center+b-a+y);
            var h=y*sign;
            Quad(center+h-a-z,center+h-a+z,center+h+a+z,center+h+a-z);
        }
    }

    private static Vector3 Side(Vector3 axis) =>
        Math.Abs(axis.Y)>.99999f ? Vector3.Normalize(Vector3.Cross(axis,Z)) :
            Vector3.Normalize(Vector3.Cross(Up,axis));

    private int Ring(Vector3 center,Vector3 axis,float radius,int sides)
    {
        int k=vertices.Count;
        var u=Side(axis)*radius; var v=Vector3.Cross(axis,u);
        for(int i=0;i<sides;i++)
        {
            var p=Circle[i*N/sides];
            vertices.Add(center+u*p.X+v*p.Y);
        }
        return k;
    }

    private void Strip(Vector3 from,float r0,Vector3 to,float r1,Vector3 axis,int sides=N)
    {
        int a=Ring(from,axis,r0,sides), b=Ring(to,axis,r1,sides);
        for(int i=0;i<sides;i++)
        {
            int j=(i+1)%sides;
            Triangle(a+i,a+j,b+j); Triangle(a+i,b+j,b+i);
        }
    }

    private void Cap(Vector3 center,Vector3 axis,float radius,int sides=N)
    {
        int k=Ring(center,axis,radius,sides);
        for(int i=1;i<sides-1;i++) Triangle(k,k+i,k+i+1);
    }

    private void Band(Vector3 start,Vector3 axis,float length,float inner,float outer)
    {
        var end=start+axis*length;
        Strip(start,inner,start,outer,axis);
        Strip(start,outer,end,outer,axis);
        Strip(end,outer,end,inner,axis);
    }

    internal void Barrel(Vector3 start,Vector3 axis,float length,float radius,float bore)
    {
        var end=start+axis*length;
        var floor=end-axis*MathF.Min(.07f,length*.5f);
        Strip(start,radius,end,radius,axis);
        Strip(end,radius,end,bore,axis);
        Strip(end,bore,floor,bore,axis);
        Cap(floor,axis,bore);
        Cap(start,-axis,radius);
        // Rolled lip and rear reinforcement remain on free-standing tubes.
        float lip=MathF.Min(.012f,radius*.24f);
        Band(end-axis*(lip+.003f),axis,lip,radius,radius*1.055f);
        Band(start+axis*.003f,axis,lip*1.4f,radius,radius*1.065f);
        // Recessed rear service plug with a raised bezel and hexagonal head.
        Band(start+axis*.0005f,-axis,lip*.55f,radius*.48f,radius*.76f);
        Bolt(start,-axis,MathF.Min(.010f,radius*.31f));
    }

    private void Bolt(Vector3 foot,Vector3 axis,float size)
    {
        var washer=foot+axis*(size*.28f);
        var head=washer+axis*(size*.69f);
        Strip(foot,size*1.28f,washer,size*1.28f,axis,16);
        Cap(washer,axis,size*1.28f,16);
        var x=Side(axis)*size; var y=Vector3.Cross(axis,x);
        Vector3 Corner(int i) => x*MathF.Cos(i*MathF.PI/3)+y*MathF.Sin(i*MathF.PI/3);
        int k=vertices.Count;
        for(int i=0;i<6;i++) vertices.Add(head+Corner(i));
        for(int i=1;i<5;i++) Triangle(k,k+i,k+i+1);
        for(int i=0;i<6;i++)
        {
            var a=Corner(i); var b=Corner((i+1)%6);
            Quad(washer+a,washer+b,head+b,head+a);
        }
    }

    internal void Frame(Launcher bank,float across,float depth)
    {
        float halfWidth=(Math.Min(bank.Columns,bank.Count)-1)*across*.5f+bank.Radius+.023f;
        float halfDepth=(bank.Rows-1)*depth*.5f;
        // Two mounting skids with flanged feet and four exposed fasteners.
        for(int sign=-1;sign<=1;sign+=2)
        {
            var side=X*(halfWidth*sign);
            Box(side+Up*.006f,X*.017f,Up*.006f,Z*(halfDepth+.064f));
            Box(side+Up*.017f,X*.012f,Up*.005f,Z*(halfDepth+.028f));
            for(int end=-1;end<=1;end+=2)
                Bolt(side+Z*(end*(halfDepth+.046f))+Up*.012f,Up,.009f);
        }
        for(int row=0;row<bank.Rows;row++)
        {
            var center=Z*(halfDepth-row*depth);
            Box(center+Up*.019f,X*(halfWidth+.014f),Up*.006f,Z*.019f);
            Box(center+Up*.011f,X*(halfWidth-.012f),Up*.005f,Z*.009f);
        }
    }

    internal void Holder(Vector3 start,Vector3 axis,float length,float radius)
    {
        var side=Side(axis);
        var forward=Vector3.Cross(side,Up);
        float offset=MathF.Min(radius*.55f,length*.28f);
        var pivot=start+axis*offset;
        float halfBand=MathF.Min(radius*.23f,length*.09f);
        Band(pivot-axis*halfBand,axis,2*halfBand,radius,radius*1.10f);
        float height=pivot.Y-.024f;
        var center=pivot-Up*(height*.5f);
        // Offset pedestal overlaps the cross rail even at shallow launch angles.
        var foot=start-Up*(start.Y-.025f);
        var run=pivot-Up*pivot.Y-(foot-Up*foot.Y);
        Box(foot+run*.5f+Up*.003f,side*(radius*1.04f),Up*.004f,forward*(run.Length()*.5f+radius*.42f));
        Box(center,side*(radius*.52f),Up*(height*.5f),forward*(radius*.35f));
        for(int sign=-1;sign<=1;sign+=2)
        {
            var outward=side*sign;
            var cheek=center+outward*(radius*.91f);
            Box(cheek,side*(radius*.12f),Up*(height*.5f),forward*(radius*.31f));
            Bolt(pivot+outward*(radius*1.093f),outward,MathF.Min(.012f,radius*.25f));
        }
    }
}
