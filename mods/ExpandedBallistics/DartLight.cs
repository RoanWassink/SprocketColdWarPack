namespace SprocketExpandedBallistics;

// Widths are for the whole soft-edged texture. Only its centre is bright.
internal static class DartLight
{
    internal const float Lifetime=4,Fade=.68f;
    internal static float Width(float distance,float fov,int pixels,float age,float rear,bool impact)
    {
        if(!float.IsFinite(distance)||!float.IsFinite(fov)||!float.IsFinite(age)||!float.IsFinite(rear)||
            distance is <=1 or >4000||fov is <=0 or >=180||pixels<=0||age<0)return 0;
        float metrePerPixel=2*distance*MathF.Tan(fov*MathF.PI/360)/pixels;
        if(impact)return distance<=700||age>=.14f?0:Math.Clamp(18*metrePerPixel,1.35f,4f)*(1-age/.14f);
        if(age<.025f||age>=Lifetime||rear<=.18f)return 0;
        float intensity=Math.Clamp((rear-.18f)/.65f,0,1)*Math.Min(1,(Lifetime-age)*4);
        return Math.Clamp(10*metrePerPixel,.13f,2.4f)*intensity;
    }
}
