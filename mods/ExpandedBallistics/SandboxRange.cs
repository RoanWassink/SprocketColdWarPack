namespace SprocketExpandedBallistics;

internal readonly record struct RangeTarget(int Metres,double X,double Z,double Yaw,int Vehicle=-1,int Quarters=-1);

internal static class SandboxRange
{
    internal const string Off="Off",All="All distances",Trials="Ammunition tests";
    internal static readonly int[] Distances={100,500,1000,1500,2000,2500,3000};
    internal static readonly string[] Choices=new[]{Off,All}.Concat(Distances.Select(d=>d+" m")).Append(Trials).ToArray();
    internal const float ExtraLength=1800,ViewDistance=4000;

    // Identify the target station, independent of the rangefinder or the
    // player's current position. Never label the stock copy or a stray hit.
    internal static int? Match(RangeTarget[] targets,double x,double z)
    {
        foreach(var t in targets)
            if((t.X-x)*(t.X-x)+(t.Z-z)*(t.Z-z)<100)return t.Metres;
        return null;
    }

    // The long axis of level21 is world +Z. Positive angles point right.
    // The obstacles near the designer are on the right, starting at x=35.
    internal static IEnumerable<RangeTarget> Layout(string choice,double x,double z)
    {
        if(choice==Trials)
        {
            // Separate bearings leave the stock centre lane free. Unique station
            // distances also identify each comparison in exported reports.
            RangeTarget Place(int metres,int bearing,bool side,int vehicle,int quarters=-1)
            {
                double a=bearing*Math.PI/180;
                return new(metres,x+metres*Math.Sin(a),z+metres*Math.Cos(a),
                    (side?90:180)+bearing,vehicle,quarters);
            }
            yield return Place(100,-24,true,0,0);
            yield return Place(115,-16,true,0,2);
            yield return Place(130,-8,true,0,4);
            yield return Place(145,8,true,1);
            yield return Place(160,16,false,1);
            yield return Place(175,24,false,2);
            yield break;
        }
        for(int i=0;i<Distances.Length;i++)
        {
            if(choice!=All&&choice!=Choices[i+2])continue;
            double angle=choice!=All?0:i==0?-12.5:(i-4)*2.5;
            double a=angle*Math.PI/180;
            yield return new(Distances[i],x+Distances[i]*Math.Sin(a),z+Distances[i]*Math.Cos(a),180+angle);
        }
    }
}
