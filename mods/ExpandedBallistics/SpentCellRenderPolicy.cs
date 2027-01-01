namespace SprocketExpandedBallistics;

// Reverse lookup for render notifications. A housing can listen to several units,
// and a unit and its housing can both listen to the same activation.
internal sealed class EraRenderIndex
{
    private readonly Dictionary<(IntPtr Root,int Unit),HashSet<IntPtr>> listeners=new();
    private readonly Dictionary<IntPtr,List<(IntPtr Root,int Unit)>> routes=new();

    internal void Add(IntPtr root,int unit,IntPtr renderer)
    {
        var key=(root,unit);
        if(!listeners.TryGetValue(key,out var targets))listeners[key]=targets=new();
        if(!targets.Add(renderer))return;
        if(!routes.TryGetValue(renderer,out var keys))routes[renderer]=keys=new();
        keys.Add(key);
    }
    internal HashSet<IntPtr>? Targets(IntPtr root,int unit)=>listeners.GetValueOrDefault((root,unit));
    internal void Forget(IntPtr renderer)
    {
        if(!routes.Remove(renderer,out var keys))return;
        foreach(var key in keys)
        {
            var targets=listeners[key];
            targets.Remove(renderer);
            if(targets.Count==0)listeners.Remove(key);
        }
    }
    internal void Clear(){listeners.Clear();routes.Clear();}
}

// Render-only index projection. -1 belongs to the persistent frame; never cut it.
internal static class SpentCellRenderPolicy
{
    internal static bool ExactOwner(int component,int group,int renderer,bool knownMesh)
        =>component==group&&component==renderer&&knownMesh;
    internal static int[] Filter(int[] indices,int[] cells,IReadOnlySet<int> spent)
    {
        if(indices.Length%3!=0||indices.Length/3!=cells.Length)throw new InvalidDataException("Render cell map differs from source triangles.");
        var result=new List<int>(indices.Length);
        for(int t=0;t<cells.Length;t++)
            if(cells[t]<0||!spent.Contains(cells[t]))
            {result.Add(indices[3*t]);result.Add(indices[3*t+1]);result.Add(indices[3*t+2]);}
        return result.ToArray();
    }
}
