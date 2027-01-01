namespace SprocketSmokeLaunchers;
// Persistent bounded layout; shared by rendering and managed regression checks.
public static class PuffLayout
{
    private static float Open(float age)
    {
        float t=Math.Clamp((age-.54f)/.8f,0,1);
        return t*t*(3-2*t);
    }
    private static float Height(int index,float age)
    {
        float t=index/(SmokeRules.PuffsPerCloud-1f);
        return .003f+Math.Min(2.6f,3.45f*age)*t*t*t;
    }
    public static System.Numerics.Vector3 Center(int index,float age)
    {
        if(index<0 || index>=SmokeRules.PuffsPerCloud) throw new ArgumentOutOfRangeException(nameof(index));
        if(!float.IsFinite(age) || age<0 || age>SmokeRules.CloudSeconds) throw new ArgumentOutOfRangeException(nameof(age));
        float h=Height(index,age);
        float phase=h*4.2f-age*11;
        var jet=new System.Numerics.Vector3(.44f*h/(1+1.2f*h)+.09f*h*MathF.Sin(phase),
            h-SmokeRules.CenterHeight,.09f*h*MathF.Cos(phase));
        float open=Open(age);
        if(open==0) return jet;
        float angle=index*2.39996323f+.14f*MathF.Sin(age*.6f+index);
        float radius=2.95f*MathF.Sqrt((index+.5f)/SmokeRules.PuffsPerCloud)*(1-.8f*MathF.Exp(-age*1.7f));
        float x=MathF.Cos(angle)*radius,z=MathF.Sin(angle)*radius;
        var body=new System.Numerics.Vector3(x*(1+.012f*age),((index%4)-1.5f)*1.05f+.012f*age+.28f*MathF.Sin(index*4.3f+age*.9f),z);
        return System.Numerics.Vector3.Lerp(jet,body,open);
    }
    public static float TextureAlpha(int x,int y,float radiusSquared)
    {
        // Only used without the optional lit renderer. Several quads overlap.
        float detail=MathF.Sin(x*.21f+MathF.Sin(y*.31f))*MathF.Cos(y*.29f-x*.14f)
            +.45f*MathF.Sin(x*.56f+y*.34f)*MathF.Sin(y*.61f-x*.23f);
        float edge=Math.Clamp(1-radiusSquared+.22f*detail,0,1);
        return Math.Clamp(1-radiusSquared,0,1)*edge*(.51f+.16f*detail);
    }
    public static float Size(int index) => SmokeRules.PuffSize*(.75f+.25f*(index%5)/4);
    public static float Size(int index,float age)
    {
        float open=Open(age);
        return (.026f+1.18f*Height(index,age))*(1-open)+Size(index)*open;
    }
    public static System.Numerics.Vector3 Corner(int index,int corner,float age,System.Numerics.Vector3 right,System.Numerics.Vector3 up)
    {
        if(corner<0 || corner>3) throw new ArgumentOutOfRangeException(nameof(corner));
        float half=Size(index,age)*.5f;
        return Center(index,age)+right*(corner is 1 or 2 ? half : -half)+up*(corner>=2 ? half : -half);
    }
}
