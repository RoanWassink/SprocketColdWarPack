using System.Reflection;
namespace SprocketVisualEffects;

// Reflection-only optional reader for SprocketExpandedBallistics.BallisticsEffectApi.
// Allows Visual Effects to distinguish ERA, HEAT, HESH and internal APHE impacts
// without any compile-time or hard assembly dependency on ExpandedBallistics.
internal static class BallisticsApiClient
{
    private static Func<float>? readLength;
    private static Func<float>? readVent;
    internal static float RearVentDistance()
    {
        try
        {
            Resolve();
            var distance=readVent?.Invoke()??0;
            return float.IsFinite(distance)&&distance>0?distance:0;
        }
        catch{return 0;}
    }
    private static Func<string>? readKind;
    private static Action? confirmArmourVisual;
    internal static void ConfirmArmourVisual()
    {
        try{confirmArmourVisual?.Invoke();}
        catch{ /* Keep the native fallback if the optional bridge is unavailable. */ }
    }
    internal static float LauncherLength()
    {
        try
        {
            Resolve();
            var length=readLength?.Invoke()??0;
            return float.IsFinite(length)&&length>0?length:0;
        }
        catch { return 0; }
    }
    private static long nextSearchMs = long.MinValue;

    private static void Resolve()
    {
        if (readKind != null) return;
        var ticks = Environment.TickCount64;
        if (ticks < nextSearchMs) return;
        nextSearchMs = ticks + 2000;
        foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
        {
            var api = asm.GetType("SprocketExpandedBallistics.BallisticsEffectApi", false);
            if (api == null) continue;
            var length = api.GetProperty("CurrentAtgmLauncherLength", BindingFlags.Public | BindingFlags.Static)?.GetGetMethod();
            if (length != null)
                readLength = (Func<float>)Delegate.CreateDelegate(typeof(Func<float>), length);
            var vent=api.GetProperty("CurrentRearVentDistance",BindingFlags.Public | BindingFlags.Static)?.GetGetMethod();
            if(vent!=null)readVent=(Func<float>)Delegate.CreateDelegate(typeof(Func<float>),vent);
            var getter = api.GetProperty("CurrentExplosionKind", BindingFlags.Public | BindingFlags.Static)?.GetGetMethod();
            if (getter != null)
                readKind = (Func<string>)Delegate.CreateDelegate(typeof(Func<string>), getter);
            var confirm=api.GetMethod("ConfirmArmourVisual",BindingFlags.Public|BindingFlags.Static,null,Type.EmptyTypes,null)
                ?? api.GetMethod("ConfirmHeatVisual",BindingFlags.Public|BindingFlags.Static,null,Type.EmptyTypes,null);
            if(confirm?.ReturnType==typeof(void))confirmArmourVisual=confirm.CreateDelegate<Action>();
            break;
        }
    }

    internal static string ReadExplosionKind()
    {
        try
        {
            Resolve();
            return readKind != null ? (readKind() ?? "").Trim().ToLowerInvariant() : "";
        }
        catch
        {
            return "";
        }
    }
}
