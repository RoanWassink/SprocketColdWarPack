using System.Numerics;

namespace SprocketExpandedBallistics;

// A schematic, independent of the selected vehicle and its native mesh. Local
// X runs along the plate, Y into the armour, Z up. Draw back to front.
internal sealed class ConstructionPreview
{
    internal const int Height=164;
    internal readonly record struct Mode(ComposerApplyChoice Choice,bool BackPlane,bool Parallel)
    {
        internal int Key=>4*(int)Choice+(BackPlane?2:0)+(Parallel?1:0);
        internal static Mode From(CassetteComposerModel? model,bool parallel)
        {
            var choice=model?.ApplyChoice??ComposerApplyChoice.ThicknessOnly;
            if(choice==ComposerApplyChoice.ThicknessOnly&&model?.FillToWall==true)choice=ComposerApplyChoice.FillToWall;
            return new(choice,choice==ComposerApplyChoice.ThicknessOnly&&model?.ToBackPlane==true,
                choice==ComposerApplyChoice.SolidBlock&&parallel);
        }
    }

    // The five bands are illustrative. Their order and colours stay the same
    // through every bend and around the end of the cutaway.
    private const string Rim=CassettePalette.TextHex,Edge="#b8ad94",Gold=CassettePalette.AccentHex;
    private const string Front="#635b43b8",Divider=CassettePalette.SeparatorHex;
    private readonly record struct Band(float End,string Top,string EndFace);
    private static readonly Band[] Stack={
        new(.19f,"#b8ad94","#78705e"),
        new(.37f,"#54513e","#383629"),
        new(.64f,Gold,"#a57a2c"),
        new(.77f,"#615b45","#423d2f"),
        new(1f,"#ded0ad","#978a6d")
    };
    private readonly ISectionSink d;
    private readonly float cx,cy,scale;
    private ConstructionPreview(ISectionSink sink,float w,float h,Mode mode)
    {
        d=sink;
        scale=Math.Min(w/290f,h/Height)*.94f;
        cx=w*.5f-(mode.Choice==ComposerApplyChoice.SolidBlock&&!mode.Parallel?13*scale:0);
        cy=h*(mode.Parallel?.55f:.5f);
    }
    private Vector2 Project(Vector3 p)=>new(cx+scale*(p.X+.76f*p.Y),cy+scale*(.24f*p.X-.43f*p.Y-p.Z));
    private float[] Points(Vector3[] points)
    {
        var xy=new float[points.Length*2];
        for(int i=0;i<points.Length;i++){var p=Project(points[i]);xy[i*2]=p.X;xy[i*2+1]=p.Y;}
        return xy;
    }
    private void Line(Vector3 a,Vector3 b,string colour,float weight=1)
    {
        var p=Project(a);var q=Project(b);
        d.Line(p.X,p.Y,q.X,q.Y,colour,weight);
    }
    private void Glow(Vector3 a,Vector3 b,string colour)
    {
        Line(a,b,colour+"18",7);Line(a,b,colour+"40",3);Line(a,b,colour,1.35f);
    }
    private void Arrow(Vector3 a,Vector3 b)
    {
        var p=Project(a);var q=Project(b);
        d.Arrow(p.X,p.Y,q.X,q.Y,Gold,1.8f,6);
    }
    private void Face(string fill,params Vector3[] points)=>d.Poly(Points(points),fill,null,0);
    private void Loop(string colour,params Vector3[] points)=>d.Outline(Points(points),colour,1);

    // Half-heights can vary through the depth of a wedge. For a casting the
    // front and back curve together. A flat back lets the layers fan out.
    private readonly record struct Station(float X,float Face,float Back,float Half,float? RearHalf=null)
    {
        internal Vector3 At(float t,float z)=>new(X,Face+(Back-Face)*t,z*(Half+((RearHalf??Half)-Half)*t));
    }

    private void Shell(Station[] s,bool highlightBack=false,int sheet=-1)
    {
        var a=s[0];var b=s[^1];
        // An exploded view shows each band as a single sheet.
        int first=sheet<0?0:sheet,last=sheet<0?Stack.Length-1:sheet;
        string rim=sheet==2?Gold:Rim;
        for(int i=1;i<s.Length;i++)
        {
            var l=s[i-1];var r=s[i];
            Face(sheet<0?Front:Stack[sheet].EndFace+"c0",l.At(0,-1),l.At(0,1),r.At(0,1),r.At(0,-1));
            Line(l.At(1,-1),r.At(1,-1),Edge+"38");
            Line(l.At(0,-1),r.At(0,-1),Edge);
            for(int j=1;j<6;j++)Line(l.At(0,j/3f-1),r.At(0,j/3f-1),Rim+"20",.75f);
            if(i<s.Length-1)Line(r.At(0,-1),r.At(0,1),Rim+"40",.85f);

        }
        // Draw each continuous strip in one pass so antialiasing cannot
        // leave cracks between the sections of a curved cheek.
        var strip=new Vector3[s.Length*2];
        float depth=0;
        for(int k=first;k<=last;k++)
        {
            float next=sheet<0?Stack[k].End:1;
            for(int i=0;i<s.Length;i++)
            {
                strip[i]=s[i].At(depth,1);
                strip[strip.Length-1-i]=s[i].At(next,1);
            }
            Face(Stack[k].Top,strip);
            Face(Stack[k].EndFace,b.At(depth,-1),b.At(depth,1),b.At(next,1),b.At(next,-1));
            if(k>first)
            {
                for(int i=1;i<s.Length;i++)Line(strip[i-1],strip[i],Divider,1.15f);
                Line(b.At(depth,1),b.At(depth,-1),Divider,1.15f);
            }
            depth=next;
        }
        for(int i=1;i<s.Length;i++)
        {
            if(sheet>=0)
            {
                // A glow on both edges washes out the thin separated sheets.
                Line(s[i-1].At(1,1),s[i].At(1,1),Edge);
                Line(s[i-1].At(0,1),s[i].At(0,1),rim,1.3f);
            }
            else
            {
                Glow(s[i-1].At(1,1),s[i].At(1,1),highlightBack?Gold:Edge);
                Glow(s[i-1].At(0,1),s[i].At(0,1),rim);
            }
        }
        Loop(Edge,b.At(0,-1),b.At(0,1),b.At(1,1),b.At(1,-1));
        Glow(a.At(0,1),a.At(1,1),rim);
        Glow(a.At(0,1),a.At(0,-1),Edge);
        Glow(b.At(0,1),b.At(0,-1),rim);
        if(highlightBack)Glow(b.At(1,1),b.At(1,-1),Gold);
    }
    private (string Title,string Body,string Detail) Shape(Mode mode)
    {
        switch(mode.Choice)
        {
            case ComposerApplyChoice.Flip:
            case ComposerApplyChoice.Inward:
                bool inward=mode.Choice==ComposerApplyChoice.Inward;
                Shell(new[]{new Station(-68,-12,28,34),new Station(68,-12,28,34)});
                foreach(int x in new[]{-46,0,46})
                    if(inward)Arrow(new(x,-53,0),new(x,-13,0));else Arrow(new(x,-13,0),new(x,-53,0));
                return (inward?"Thicken inward":"Flip faces","Plate","Growth direction");
            case ComposerApplyChoice.FillToWall:
                var fill=new[]{new Station(-76,-30,3,28),new Station(8,-30,55,28),new Station(76,-30,18,28)};
                Shell(fill);
                for(int i=1;i<fill.Length;i++)
                {
                    var l=fill[i-1];var r=fill[i];var gap=new Vector3(0,10,0);
                    Glow(l.At(1,1)+gap,r.At(1,1)+gap,Gold);
                    Line(r.At(1,1)+gap,r.At(1,-1)+gap,Gold);
                }
                return ("Fill to wall","Armour fill","Turret wall");
            case ComposerApplyChoice.CheekPreset:
                Shell(new[]{new Station(-90,0,33,26),new Station(-58,-26,33,32),new Station(-21,-37,33,32)});
                Shell(new[]{new Station(21,-37,33,32),new Station(58,-26,33,32),new Station(90,0,33,26)});
                Glow(new(-20,-38,32),new(-20,-38,-32),Gold);
                Glow(new(20,-38,32),new(20,-38,-32),Gold);
                return ("Paired cheeks","Cheek armour","Gun opening");
            case ComposerApplyChoice.ConformCheek:
            case ComposerApplyChoice.CheekShell:
            case ComposerApplyChoice.SolidBlock:
                if(mode.Parallel)
                {
                    Shell(new[]{new Station(-71,-54,54,5,34),new Station(71,-54,54,5,34)});
                    return ("Solid wedge","Outer shape","Parallel layers");
                }
                bool cast=mode.Choice==ComposerApplyChoice.SolidBlock;
                bool shell=mode.Choice==ComposerApplyChoice.CheekShell;
                var curve=new Station[13];
                for(int i=0;i<curve.Length;i++)
                {
                    float t=(i-6)/6f,front=-47+57*t*t;
                    curve[i]=new(88*t,front,cast?front+62-16*t*t:shell?front+44-10*t*t:46,cast?36-13*t*t:30);
                }
                Shell(curve,!cast);
                return cast?("Cast shape","Outer shape","Curved layers"):
                    shell?("Cheek shell","Curved front","Inner surface"):("Cheek fill","Curved front","Flat back");
            case ComposerApplyChoice.ConvertToLayers:
                for(int i=2;i>=-2;i--)
                {
                    Shell(new[]{new Station(-67,i*26-6,i*26+6,28),new Station(67,i*26-6,i*26+6,28)},sheet:i+2);
                }
                return ("Separate layers","Armour stack","One layer");
            case ComposerApplyChoice.BackToBox:
                Shell(new[]{new Station(-72,-42,42,29),new Station(72,-42,42,29)});
                Loop(Gold,new(-72,-42,-29),new(-72,-42,29),new(72,-42,29),new(72,-42,-29));
                return ("Closed box","Outer walls","Front face");
            default:
                if(mode.BackPlane)
                {
                    Shell(new[]{new Station(-76,0,40,30),new Station(-28,-41,40,30),new Station(76,-23,40,30)},true);
                    return ("Shaped plate","Plate face","Flat back");
                }
                Shell(new[]{new Station(-82,-26,26,35),new Station(82,-26,26,35)});
                return ("Flat plate","Plate face","Parallel layers");
        }
    }
    internal static void Draw(ISectionSink d,Mode mode,float w,float h)
    {
        if(!float.IsFinite(w)||!float.IsFinite(h)||w<80||h<50)return;
        d.ViewBox(w,h);
        d.BeginClip(w,h);
        try
        {
            bool wide=w>=420;
            float split=wide?Math.Min(w-174,w*.62f):w;
            var view=new ConstructionPreview(d,split,h,mode);
            d.Poly(new[]{0f,0,w,0,w,h,0,h},Divider,"#4a4536",1);
            for(int i=-13;i<=13;i++)
            {
                view.Line(new(i*18,-145,-47),new(i*18,145,-47),Edge+"1f",.8f);
                view.Line(new(-215,i*15,-47),new(215,i*15,-47),Edge+"1f",.8f);
            }
            var labels=view.Shape(mode);
            if(wide)
            {
                d.Poly(new[]{split,1,w-1,1,w-1,h-1,split,h-1},"#1b1c15",null,0);
                d.Line(split,17,split,h-17,"#4a4536",1);
                float x=split+18;
                void Label(float y,string s,string colour)=>d.Text(x,y,s,colour,SectionAnchor.MiddleLeft,null);
                Label(h*.29f,labels.Title,"#e9c27a");
                foreach(var (y,text,colour) in new[]{(.52f,labels.Body,Rim),(.69f,labels.Detail,Gold)})
                {
                    d.Line(x,h*y,x+12,h*y,colour,2.4f);
                    d.Text(x+21,h*y,text,Edge,SectionAnchor.MiddleLeft,null);
                }
            }
            foreach(float x in new[]{10f,split-10})foreach(float y in new[]{10f,h-10})
            {
                d.Line(x,y,x+(x==10?9:-9),y,CassettePalette.AirHatchHex,1);
                d.Line(x,y,x,y+(y==10?9:-9),CassettePalette.AirHatchHex,1);
            }
        }
        finally{d.EndClip();}
    }
}
