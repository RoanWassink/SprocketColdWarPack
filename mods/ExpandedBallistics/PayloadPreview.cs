namespace SprocketExpandedBallistics;

// A schematic of a successful hit, not a penetration prediction.
internal static class PayloadPreview
{
    internal static void Draw(ISectionSink s,float width,ShellProfile p,ApheSettings settings)
    {
        if(width<220)return;
        const string gold="#edae43",light="#fff0cc",hot="#ec8752",steel="#81909c";
        const float y=67;
        float face=width*.33f,back=face+22;
        bool aphe=p.Behavior=="aphe",heat=p.Behavior=="heat";
        var fuse=aphe?ApheRules.Effective(p,settings):settings;
        s.ViewBox(width,134);
        s.Poly(new[]{0f,0,width,0,width,134,0,134},"#181911",null,0);
        for(float x=12;x<width;x+=16)s.Line(x,27,x,107,"#2c2d22",1);
        for(float h=27;h<=107;h+=16)s.Line(0,h,width,h,"#2c2d22",1);
        s.Text(12,14,aphe?"APHE   /   Delayed burst":heat?"HEAT   /   Focused jet":"HESH   /   Rear plate fragments",
            gold,SectionAnchor.MiddleLeft,null);
        s.Poly(new[]{face,30,back,30,back,104,face,104},"#48525a",steel,1);
        s.Line(face+5,31,face+5,103,steel,1);
        s.Arrow(12,y,face-2,y,gold,2,6);
        float origin=aphe?width*.68f:back;
        if(aphe||heat)s.Line(face,y,aphe?origin:width-20,y,light,heat?3:2);
        if(!aphe)
        {
            for(int i=-3;i<=3;i++)
                s.Line(face,y,face-(heat?28:12),y+i*(heat?5:10),hot,2);
        }
        float angle=(float)(aphe?fuse.ConeHalfAngleDegrees:p.ConeHalfAngleDegrees)*MathF.PI/180;
        int rays=aphe?18:9;
        for(int i=0;i<rays;i++)
        {
            float theta=angle*(2f*(i+.5f)/rays-1);
            float r=.66f+.32f*(i*7%5)/4;
            float dx=MathF.Cos(theta)*(aphe?width*.22f:width-origin-16);
            float dy=MathF.Sin(theta)*Math.Min(heat?width*.4f:50,36/Math.Max(.01f,Math.Abs(MathF.Sin(theta))));
            s.Line(origin,y,origin+r*dx,y+r*dy,i%3==0?hot:gold,i%3==0?2:1);
            s.Line(origin+r*dx,y+r*dy,origin+r*dx+3,y+r*dy,light,2);
        }
        if(aphe)s.Poly(new[]{origin-7,y,origin,y-7,origin+7,y,origin,y+7},light,gold,2);
        string note=aphe?$"Arms at {fuse.FuseSensitivityRhaMm:0.#} mm   ·   Delay {fuse.FuseDelayMeters:0.##} m":
            heat?(p.TandemPrecursorPenetrationMm>0?"Two charges in sequence":"Spaced armour weakens the jet"):
            "The back of the plate breaks away";
        s.Text(12,119,note,light,SectionAnchor.MiddleLeft,null);
    }
}
