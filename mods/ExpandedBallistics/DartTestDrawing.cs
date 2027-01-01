namespace SprocketExpandedBallistics;

// Sample when a control changes. Repainting never consults the live gun or the armour registry.
internal sealed class DartReadout
{
    internal static readonly int[] Ranges={0,500,1000,1500,2000,2500,3000};
    internal readonly DartPerformance Dart;
    internal readonly DartRange[] Flight;
    internal readonly DartTrial[] Trials;
    internal readonly int Index,Angle;
    internal readonly string[] Values;
    internal DartReadout(DartPerformance dart,ProtectionFactorTable? plate,int range,int angle,bool adaptive)
    {
        Dart=dart;Index=Array.IndexOf(Ranges,range);Angle=angle;
        Flight=Ranges.Select(r=>dart.At(r)).ToArray();
        Trials=plate==null?Array.Empty<DartTrial>():Ranges.Select(r=>dart.Against(plate,angle,r,adaptive)).ToArray();
        var b=dart.Body;var f=Flight[Index];var p=dart.Package;
        Values=new[]{
            $"{b.Diameter*1000:0.##} × {b.Length*1000:0.#} mm",$"{dart.Ratio:0.#} to 1",$"{dart.LaunchKg:0.00} kg",$"{b.FlightMass:0.00} kg",
            $"{b.Velocity:0} m/s",$"{Flight[0].PenetrationMm:0} mm",$"{dart.LimitMm:0} mm"+(dart.Limited?" (reached)":""),
            $"{p.ProjectileLengthMm:0.#} mm",$"{p.PropellantLengthMm:0.#} mm",$"{p.CombinedLengthMm:0.#} mm",
            $"{f.Speed:0} m/s",$"{f.EnergyMj:0.00} MJ",$"{f.PenetrationMm:0.#} mm",
            Trials.Length==0?"—":Trials[Index].RemainingMm>0?$"{Trials[Index].RemainingMm:0.#} mm left":"Stopped"};
    }
}

internal sealed class DartTestDrawing
{
    internal const int FlightHeight=670,ArmourHeight=506,CompareHeight=664;
    private const string Ink="#14150f",Panel="#1b1c15",Grid="#343327",Muted="#b8ad94",Text="#fff0cc",
        Gold="#edae43",Warm="#e9c27a",Cool="#88c9cd",Green="#94d798",Rust="#eb875a";
    private static readonly string[] Metrics={"Dart width × length","Length / width","Launch weight","Weight in flight",
        "Muzzle speed","Penetration at the muzzle","Penetration limit","Projectile space","Charge space","Complete round",
        "Speed at range","Energy at range","Penetration at range","After the armour"};
    private static readonly int[] Ranges=DartReadout.Ranges;
    private readonly ISectionSink s;
    private readonly float w;
    private readonly DartReadout a;
    private DartTestDrawing(ISectionSink sink,float width,DartReadout data){s=sink;w=width;a=data;}
    internal static void Draw(ISectionSink sink,float width,float height,int tab,DartReadout data,DartReadout? rival,CassettePreset? preset)
    {
        if(width<1||height<1)return;
        var d=new DartTestDrawing(sink,width,data);
        sink.ViewBox(width,height);
        d.Box(0,0,width,height,Ink);
        if(width<810){d.Label(width/2,36,"Widen the window to see the charts",Muted,SectionAnchor.MiddleCenter);return;}
        if(tab==1)
        {
            if(preset!=null&&data.Trials.Length>0)d.Armour(preset);
            return;
        }
        bool compare=tab==2;
        if(!compare)d.Profile();
        float half=(width-12)/2,top=compare?0:188;
        d.Chart(0,top,half,"Speed","m/s",f=>f.Speed,rival);
        d.Chart(half+12,top,half,"Penetration","mm",f=>f.PenetrationMm,rival);
        if(compare)d.Compare(rival);else d.FlightTable();
    }
    private void Label(float x,float y,string t,string colour=Text,SectionAnchor anchor=SectionAnchor.MiddleLeft)
        =>s.Text(x,y,t,colour,anchor,null);
    private void Right(float x,float y,string t,string colour=Text)=>Label(x,y,t,colour,SectionAnchor.MiddleRight);
    private void Mid(float x,float y,string t,string colour=Text)=>Label(x,y,t,colour,SectionAnchor.MiddleCenter);
    private void Box(float x,float y,float width,float height,string colour)
        =>s.Poly(new[]{x,y,x+width,y,x+width,y+height,x,y+height},colour,null,0);
    private void Card(float x,float y,float width,float height,string title,string hint="")
    {
        Box(x,y,width,height,Panel);
        Box(x,y,width,36,"#28271e");Box(x,y,3,36,Gold);
        Label(x+16,y+18,title,Warm);Right(x+width-16,y+18,hint,Muted);
    }
    private void GridLines(float x,float y,float width,float height)
    {
        for(float i=20;i<width;i+=20)s.Line(x+i,y,x+i,y+height,"#29291e",1);
        for(float i=20;i<height;i+=20)s.Line(x,y+i,x+width,y+i,"#29291e",1);
    }
    private void Dart(float x,float y,float len,float r)
    {
        float tail=x+len*.14f,nose=x+len*.86f,end=x+len;
        foreach(int sign in new[]{-1,1})
        {
            float tip=y+sign*r*3.3f;
            s.Poly(new[]{x,y,x-len*.012f,tip,x+len*.03f,tip,tail,y},"#604823",Gold,1);
            s.Line(x+len*.03f,tip,tail-r,y,Warm,1);
        }
        s.Poly(new[]{x,y-r,x+len*.11f,y-r,nose,y-r,end,y,nose,y+r,x,y+r},"#7a5927",Gold,1.3f);
        s.Poly(new[]{x,y-r,nose,y-r,end,y,x,y},"#d89f43",null,0);
        s.Line(x,y-r*.6f,nose,y-r*.6f,Text,1);
        for(int i=1;i<=5;i++)Box(x+len*.014f*i,y-r,2,r*2,Ink);
        s.Poly(new[]{nose,y-r,end,y,nose,y+r},"#e5d7b1",Text,1);
    }
    private void Profile()
    {
        var b=a.Dart.Body;float left=w*.57f,span=left-92;
        Card(0,0,left,176,"DART",$"{b.Diameter*1000:0.#} mm wide");
        GridLines(0,36,left,140);
        float r=Math.Clamp(span/(float)a.Dart.Ratio/2,4,10);
        Dart(46,94,span,r);
        s.Line(46,141,left-46,141,Muted,1);
        foreach(float x in new[]{46,left-46})s.Line(x,134,x,148,Warm,1.5f);
        Box(left/2-53,130,106,22,Panel);Mid(left/2,141,$"{b.Length*1000:0.#} mm",Text);
        float start=left+12,width=w-start;
        Card(start,0,width,176,"LOADER SPACE",a.Values[9]+" overall");
        float x0=start+22,x1=w-22;
        float split=x0+(x1-x0)*(float)(a.Dart.Package.PropellantLengthMm/Math.Max(1,a.Dart.Package.CombinedLengthMm));
        GridLines(start,36,width,140);
        if(split>x0+4)
        {
            Box(x0,78,split-x0,32,"#76643b");Box(x0,79,split-x0,9,"#bd9b54");Box(x0,81,split-x0,2,Warm);
            Box(x0,75,5,38,Warm);
        }
        if(x1>split+4)
        {
            Box(split,78,(x1-split)*.53f,32,"#404e51");
            Box(split,79,(x1-split)*.53f,7,"#7da4a9");
            Dart(split+3,94,x1-split-3,3);
        }
        s.Line(split,55,split,122,Text,1);
        Label(x0,142,"Charge   "+a.Values[8],Warm);Right(x1,142,"Projectile   "+a.Values[7],Cool);
    }
    private void Chart(float x,float y,float width,string title,string unit,Func<DartRange,double> metric,DartReadout? rival)
    {
        var first=a.Flight.Select(metric).ToArray();
        var second=rival?.Flight.Select(metric).ToArray();
        double min=Math.Min(first.Min(),second?.Min()??double.MaxValue),max=Math.Max(first.Max(),second?.Max()??0);
        double step=Math.Max(1,Math.Ceiling((max-min)/4));
        double low=Math.Max(0,Math.Floor(min/step)*step);
        Card(x,y,width,208,title.ToUpperInvariant()+"   /   "+unit,$"{first[0]:0} → {first[^1]:0} {unit}");
        float l=x+66,r=x+width-36,top=y+56,bottom=y+172;
        float X(int i)=>l+(r-l)*i/(Ranges.Length-1);
        float Y(double v)=>bottom-(float)((v-low)/(step*5))*(bottom-top);
        for(int i=0;i<=5;i++)
        {
            double v=low+i*step;
            s.Line(l,Y(v),r,Y(v),Grid,1);Right(l-10,Y(v),$"{v:0}",Muted);
        }
        for(int i=0;i<Ranges.Length;i++)
        {
            s.Line(X(i),top,X(i),bottom,Grid,1);
            Mid(X(i),bottom+18,Ranges[i]+(i==Ranges.Length-1?" m":""),Muted);
        }
        if(second==null)
            for(int i=1;i<first.Length;i++)
                s.Poly(new[]{X(i-1),bottom,X(i-1),Y(first[i-1]),X(i),Y(first[i]),X(i),bottom},"#dc9e3325",null,0);
        void Trace(double[] series,string colour,float size)
        {
            for(int i=0;i<series.Length;i++)
            {
                if(i>0)s.Line(X(i-1),Y(series[i-1]),X(i),Y(series[i]),colour,2);
                Box(X(i)-size,Y(series[i])-size,2*size,2*size,colour);
            }
        }
        if(second!=null)Trace(second,Cool,5);
        Trace(first,Gold,3);
    }
    private void FlightTable()
    {
        float left=w*.57f,start=left+12;
        Card(0,408,left,262,"FLIGHT DATA","Still air, level flight");
        Card(start,408,w-start,262,"DART DETAILS");
        for(int i=-1;i<Ranges.Length;i++)
        {
            float y=490+27*i;
            if(i%2==0)Box(0,y-13,left,26,"#23231b");
            var f=i<0?default:a.Flight[i];string colour=i<0?Muted:Text;
            Label(16,y,i<0?"Distance":Ranges[i]+" m",colour);
            Right(left*.40f,y,i<0?"Speed":$"{f.Speed:0} m/s",colour);
            Right(left*.66f,y,i<0?"Energy":$"{f.EnergyMj:0.00} MJ",colour);
            Right(left-16,y,i<0?"Penetration":$"{f.PenetrationMm:0} mm",i<0?Muted:Gold);
            if(i>=0){Label(start+16,y-18,Metrics[i],Muted);Right(w-16,y-18,a.Values[i]);}
        }
    }
    private void Compare(DartReadout? rival)
    {
        Card(0,220,w,CompareHeight-220,"SAME GUN",$"{Ranges[a.Index]} m   ·   {a.Angle}°");
        static string Short(string name)=>name.Length>30?name[..28]+"…":name;
        Right(w*.65f,276,Short(a.Dart.Profile.Label),Gold);
        Right(w-18,276,rival==null?"Unavailable":Short(rival.Dart.Profile.Label)+(a.Dart.Profile.Id==rival.Dart.Profile.Id?" (saved)":""),Cool);
        for(int i=0;i<Metrics.Length;i++)
        {
            float y=302+i*26;
            if(i%2==0)Box(0,y-13,w,26,"#23231b");
            Label(16,y,Metrics[i],Muted);Right(w*.65f,y,a.Values[i],Gold);Right(w-18,y,rival?.Values[i]??"—",Cool);
        }
    }
    private void Armour(CassettePreset preset)
    {
        float left=w*.57f,start=left+12,width=w-start;
        var hit=a.Trials[a.Index];bool through=hit.RemainingMm>0;
        var colour=through?Green:Rust;
        Card(0,0,left,276,"ARMOUR SECTION",$"{preset.Layers.Length} layers   ·   {a.Angle}°");
        GridLines(0,36,left,240);
        // Rotate a slice through the preset. The normal depth is proportional to each layer's
        // share of the pack. Extend the slice enough to cover the shot at grazing incidence.
        float angle=a.Angle*MathF.PI/180,cos=MathF.Cos(angle),sin=MathF.Sin(angle);
        float centre=left*.56f,y=152,halfPath=Math.Min(96,left*.16f);
        float normal=halfPath*cos,along=halfPath*sin+50;
        float scale=Math.Min(1,90/(normal*sin+along*cos));
        normal*=scale;along*=scale;halfPath*=scale;
        float X(float n,float t)=>centre+n*cos+t*sin;
        float Y(float n,float t)=>y-n*sin+t*cos;
        double depth=preset.Layers.Sum(CassetteSection.Depth);
        float edge=-normal;
        foreach(var layer in preset.Layers)
        {
            float end=edge+2*normal*(float)(CassetteSection.Depth(layer)/Math.Max(.001,depth));
            float[] poly={X(edge,-along),Y(edge,-along),X(end,-along),Y(end,-along),X(end,along),Y(end,along),X(edge,along),Y(edge,along)};
            s.Poly(poly,CassettePalette.Hex(layer.Material),end-edge>2?Ink:null,1);
            edge=end;
        }
        float entry=centre-halfPath,exit=centre+halfPath;
        Dart(24,y,entry-56,4);
        s.Arrow(entry-36,y,entry,y,Gold,2,7);
        // A whole-preset trial cannot locate the stopping layer.
        if(through)
        {
            s.Line(entry,y,exit,y,Ink,5);s.Line(entry,y,exit,y,Gold,2);
            s.Arrow(exit,y,left-26,y,Green,2.5f,8);
        }
        else Box(entry-4,y-4,8,8,Rust);
        Mid(left/2,256,"Layer order and thickness shown schematically",Muted);
        Card(start,0,width,276,through?"PENETRATED":"STOPPED",$"{Ranges[a.Index]} m");
        float l=start+18,r=w-18;
        double incoming=a.Flight[a.Index].PenetrationMm,max=Math.Max(1,Math.Max(incoming,hit.ResistanceMm));
        void Bar(float cy,string label,double value,string tint)
        {
            Label(l,cy,label,Muted);Right(r,cy,$"{value:0.#} mm",tint);
            Box(l,cy+15,r-l,8,Grid);
            if(value>0)Box(l,cy+15,(r-l)*(float)(value/max),8,tint);
        }
        Bar(66,"Incoming penetration",incoming,Gold);
        Bar(123,"Armour resistance",hit.ResistanceMm,Cool);
        Bar(180,"Penetration left",hit.RemainingMm,colour);
        Label(l,243,a.Values[10]+"    ·    "+a.Values[11]);Right(r,243,a.Values[13],colour);
        Card(0,288,w,218,"PENETRATION LEFT BY DISTANCE",$"At {a.Angle}° from straight on");
        double highest=Math.Max(1,a.Trials.Max(t=>t.RemainingMm));
        for(int i=0;i<Ranges.Length;i++)
        {
            var v=a.Trials[i].RemainingMm;float x=w*(i+.5f)/Ranges.Length;
            float size=w/Ranges.Length*.6f,h=(float)(v/highest)*92;
            if(i==a.Index)Box(x-size*.7f,326,size*1.4f,178,"#322d1f");
            Box(x-size/2,460-Math.Max(h,2),size,Math.Max(h,2),v>0?Green:Rust);
            Mid(x,444-h,v>0?$"{v:0.#} mm":"Stopped",v>0?Text:Rust);
            Mid(x,482,$"{Ranges[i]} m",i==a.Index?Gold:Muted);
        }
    }
}
