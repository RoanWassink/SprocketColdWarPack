#if !EB_PURE_SOLID_MARK
using HarmonyLib;
using Sprocket.DamageModelling;
using Sprocket.Vehicles.Weapons;
using Sprocket.Vehicles.AmmunitionStorage;
#endif
namespace SprocketExpandedBallistics;

public static class BallisticsEffectApi
{
    // Valid only during a dedicated launcher FireInternal call on this thread.
    [field: ThreadStatic]
    public static float CurrentAtgmLauncherLength { get; internal set; }
    [field: ThreadStatic]
    public static float CurrentRearVentDistance { get; internal set; }

    public static string CurrentExplosionKind { get; internal set; } = "";
    public static bool CurrentExplosionVisualOnly { get; internal set; }
    public static bool CurrentExplosionHasData { get; internal set; }
    public static double CurrentExplosionCalibreMm { get; internal set; }
    public static double CurrentExplosionPower { get; internal set; }
    public static double CurrentExplosionBreachMm { get; internal set; }
    public static bool CurrentExplosionPerforated { get; internal set; }
    public static bool CurrentExplosionSpaced { get; internal set; }
    public static long CurrentExplosionPerforatedRegister { get; internal set; }
    public static int CurrentExplosionSeq { get; internal set; }
#if !EB_PURE_SOLID_MARK
    // The optional overlay acknowledges this one synchronous PlayEffect call.
    // Keep the graph attached: the game continues to set Wind for its lifetime.
    [ThreadStatic] internal static UnityEngine.VFX.VisualEffect? ArmourFallback;
    private static readonly Dictionary<IntPtr,UnityEngine.Renderer> hiddenDirt=new();
    public static void ConfirmHeatVisual()
    {
        if(CurrentExplosionKind=="heat")ConfirmArmourVisual();
    }
    public static void ConfirmArmourVisual()
    {
        var fallback=ArmourFallback;
        // HESH also carries real blast damage. Only replace its terrain graphic.
        if(CurrentExplosionKind is not ("heat" or "aphe" or "hesh")||
            (CurrentExplosionKind!="hesh"&&!CurrentExplosionVisualOnly)||fallback==null||
            fallback.visualEffectAsset?.name!="LargeDirtExplosion")return;
        var renderer=fallback.GetComponent<UnityEngine.Renderer>();
        if(renderer==null||!renderer.enabled)return;
        foreach(var key in hiddenDirt.Where(pair=>pair.Value==null).Select(pair=>pair.Key).ToArray())
            hiddenDirt.Remove(key);
        hiddenDirt[fallback.Pointer]=renderer;
        renderer.enabled=false;
        ArmourFallback=null;
    }
    internal static void ReuseImpact(ProjectileImpactEffect effect)
    {
        // The same pool also serves other shells, terrain and ordinary steel hits.
        if(hiddenDirt.Count!=0&&effect.visualEffect is {} graph&&
           hiddenDirt.Remove(graph.Pointer,out var renderer)&&renderer!=null)renderer.enabled=true;
    }
#endif
    internal static Action<int, CombatReportEvent, int?, int?>? ReportSink { get; set; }

    internal static void Set(BlastTelemetry telemetry)
    {
        CurrentExplosionKind = telemetry.Kind;
        CurrentExplosionVisualOnly = telemetry.VisualOnly;
        CurrentExplosionHasData = true;
        CurrentExplosionCalibreMm = telemetry.CalibreMm;
        CurrentExplosionPower = telemetry.Power;
        CurrentExplosionBreachMm = telemetry.BreachMm;
        CurrentExplosionPerforated = telemetry.Perforated;
        CurrentExplosionSpaced = telemetry.Spaced;
        CurrentExplosionPerforatedRegister = telemetry.PerforatedRegister;
        CurrentExplosionSeq++;
    }

    internal static void Clear()
    {
        CurrentExplosionKind = "";
        CurrentExplosionVisualOnly = false;
        CurrentExplosionHasData = false;
        CurrentExplosionCalibreMm = 0;
        CurrentExplosionPower = 0;
        CurrentExplosionBreachMm = 0;
        CurrentExplosionPerforated = false;
        CurrentExplosionSpaced = false;
        CurrentExplosionPerforatedRegister = 0;
    }

    private static void DispatchReport(int seq, CombatReportEvent evt, int? crewAliveAfter = null, int? crewTotal = null)
    {
        var sink = ReportSink;
        if (sink != null) { sink(seq, evt, crewAliveAfter, crewTotal); return; }
#if !EB_PURE_SOLID_MARK
        RuntimeDamageFeed.AcceptBlastEvent(seq, evt, crewAliveAfter, crewTotal);
#endif
    }

    public static void ReportBlastPlate(int seq, int plateVuid, double localThicknessMm, double breachCapacityMm, bool breached, double holeRadiusM, bool isSolidBlock, bool isDirect)
    {
        try
        {
            if (seq <= 0) return;
            var evt = CombatBlastReport.PlateEvent(plateVuid, localThicknessMm, breachCapacityMm, breached, holeRadiusM, isSolidBlock, isDirect);
            DispatchReport(seq, evt);
        }
        catch (Exception) { }
    }

    public static void ReportBlastEraStripped(int seq, int count, double radiusM)
    {
        try
        {
            if (seq <= 0 || count <= 0) return;
            var evt = CombatBlastReport.EraStrippedEvent(count, radiusM);
            if (evt != null) DispatchReport(seq, evt);
        }
        catch (Exception) { }
    }

    public static void ReportBlastBreachDamage(int seq, int plateVuid, int entityVuid, string componentType, double distM, double damageFraction, bool alive, int crewAliveAfter, int crewTotal)
    {
        try
        {
            if (seq <= 0) return;
            var evt = CombatBlastReport.BreachDamageEvent(entityVuid, componentType, alive);
            DispatchReport(seq, evt, crewTotal > 0 ? crewAliveAfter : null, crewTotal > 0 ? crewTotal : null);
        }
        catch (Exception) { }
    }
}

#if !EB_PURE_SOLID_MARK
// Only installed for the verified 0.2.57.2 build. The fire stage uses
// SetBool("High Detail") on every graph, including the explosion graph
// which lacks that input. Match FireEffect.PlayEffect at 0x211B090.
internal static class RuntimeTurretPop
{
    [HarmonyPrefix,HarmonyPatch(typeof(FireEffect),nameof(FireEffect.PlayEffect),
        new[]{typeof(UnityEngine.Transform),typeof(UnityEngine.Vector3),typeof(UnityEngine.Vector3),typeof(IFireIntensitySource),typeof(bool)})]
    private static bool Play(FireEffect __instance,UnityEngine.Transform __0,UnityEngine.Vector3 __1,
        UnityEngine.Vector3 __2,IFireIntensitySource __3)
    {
        bool started=false;
        try
        {
            var fx=__instance;
            var graph=fx.visualEffect;
            if(graph==null||graph.visualEffectAsset?.name!="TurretPopExplosion"||
                graph.HasBool(UnityEngine.Shader.PropertyToID("High Detail")))return true;
            if(fx.windPropertyID==-1)fx.windPropertyID=UnityEngine.Shader.PropertyToID(fx.windPropertyReference);
            if(fx.intensityPropertyID==-1)fx.intensityPropertyID=UnityEngine.Shader.PropertyToID(fx.intensityPropertyReference);
            if(fx.inheritedVelocityPropertyID==-1)fx.inheritedVelocityPropertyID=UnityEngine.Shader.PropertyToID(fx.inheritedVelocityPropertyReference);
            if(fx.alphaPropertyID==-1)fx.alphaPropertyID=UnityEngine.Shader.PropertyToID(fx.alphaPropertyReference);
            var t=fx.transform;
            t.SetParent(__0,false);
            t.SetPositionAndRotation(__1,UnityEngine.Quaternion.LookRotation(__2));
            fx.intensitySource=__3;
            graph.Play();
            started=true;
            fx.lifeTime=-1;
            if(fx.audioSource!=null)fx.audioSource.Play();
            return false;
        }
        catch(Exception ex)
        {
            Plugin.ModLog.LogWarning("[Fire graph] "+ex.Message);
            return !started;
        }
    }
}

[HarmonyPatch]
internal static class RuntimeShellEffects
{
    private sealed record ScaleState(ProjectileImpactEffect Owner,ProjectileImpactEffect.ShellImpactEffectAssets? Assets,float Minimum,float Maximum,bool ClearTelemetry);
    [HarmonyPrefix,HarmonyPatch(typeof(ProjectileImpactEffect),nameof(ProjectileImpactEffect.PlayEffect))]
    private static bool Scale(ProjectileImpactEffect __instance,ProjectileEffectInfo __0,out ScaleState? __state)
    {
        __state=null;
        BallisticsEffectApi.ReuseImpact(__instance);
        var context=RuntimeSpall.Impact;
        if(context?.ArmourEffectPlaying==true)return true;
        if(context is not {LiveImpact:true} || context.Behavior is not ("aphe" or "heat" or "hesh" or "he") || (__0.Type & ProjectileEffectType.Explosion)==0)return true;
        var clearTelemetry=false;
        if(context.Behavior=="he" && !BallisticsEffectApi.CurrentExplosionHasData)
        {
            var telemetry=BlastTelemetryMath.ForExplosion("he",context.Profile,context.GunDiameter*1000.0,RuntimeSpall.He);
            BallisticsEffectApi.Set(telemetry);
            RuntimeDamageFeed.RecordBlastTelemetry(BallisticsEffectApi.CurrentExplosionSeq,telemetry);
            clearTelemetry=true;
        }
        var assets=__instance.explosionAssets;
        if(assets==null)
        {
            if(clearTelemetry)__state=new(__instance,null,0,0,true);
            return true;
        }
        __state=new(__instance,assets,assets.MinScale,assets.MaxScale,clearTelemetry);
        var scale=ShellBalance.Visual(context.Behavior=="aphe" ? ApheRules.Effective(context.Profile,RuntimeSpall.Aphe).ExplosionVisualScale : context.Profile!.ExplosionScale,context.GunDiameter*1000);
        assets.MinScale*=(float)scale;
        assets.MaxScale*=(float)scale;
        __instance.explosionAssets=assets;
        Plugin.ModLog.LogInfo($"[APHE Effect] {context.Behavior} asset scale bounds multiplied by {scale:0.00}");
        return !PlayDirtExplosion(__instance,__0,assets);
    }

    // On 0.2.57.2 the stock PlayEffect (0x2116340) blindly sets two
    // properties on LargeDirtExplosion that this graph does not expose.
    // Mirror just its explosion branch. Leave all other graphs and the
    // surrounding effect register, pooling, audio mix and overlays native.
    private static bool PlayDirtExplosion(ProjectileImpactEffect effect,ProjectileEffectInfo info,
        ProjectileImpactEffect.ShellImpactEffectAssets assets)
    {
        if(GameBuildGate.Hash!=GameBuildGate.Build02572||info.Type!=ProjectileEffectType.Explosion)return false;
        bool started=false;
        try
        {
            var graph=effect.visualEffect;
            var audio=effect.audioSource;
            if(graph==null||audio==null||effect.calibreReference<=0||assets.VisualEffect==null||
                assets.VisualEffect.name!="LargeDirtExplosion")return false;
            if(effect.windPropertyID==-1)effect.windPropertyID=UnityEngine.Shader.PropertyToID(effect.windPropertyName);
            var t=effect.transform;
            bool heat=BallisticsEffectApi.CurrentExplosionKind=="heat"&&BallisticsEffectApi.CurrentExplosionVisualOnly;
            // This local dirt graph used to point into the vehicle even when
            // the directional overlay was already facing the shooter.
            var forward=info.HitVelocity.normalized;
            if(heat)forward=-forward;
            var rotation=forward.sqrMagnitude>0 ? UnityEngine.Quaternion.LookRotation(forward,info.HitNormal) : UnityEngine.Quaternion.identity;
            t.SetPositionAndRotation(info.Position,rotation);
            t.localScale=UnityEngine.Vector3.one*UnityEngine.Mathf.Clamp(info.Calibre/effect.calibreReference,assets.MinScale,assets.MaxScale);
            // The stock terrain blast otherwise fills the space behind the tank
            // with a rectangular wall of soot. Keep a small local burst and its
            // audio even without the optional armour impact overlay.
            if(heat)
                t.localScale*=.14f;
            var listener=Sprocket.AudioSystems.GlobalAudioSettings.ActiveAudioListener;
            float delay=listener!=null?UnityEngine.Vector3.Distance(listener.transform.position,info.Position)/343f:0;
            graph.visualEffectAsset=assets.VisualEffect;
            int velocity=UnityEngine.Shader.PropertyToID("Inherited Velocity");
            int calibre=UnityEngine.Shader.PropertyToID("Calibre");
            if(graph.HasVector3(velocity)&&info.Parent!=null&&info.Parent.GetComponentInParent<UnityEngine.Rigidbody>() is {} body)
                graph.SetVector3(velocity,body.linearVelocity);
            if(graph.HasFloat(calibre))graph.SetFloat(calibre,info.Calibre);
            effect.lifeTime=assets.Duration;
            audio.clip=assets.AudioEffect;
            graph.Play();
            started=true;
            if(delay>0)audio.PlayDelayed(delay);else audio.Play();
            if(heat||BallisticsEffectApi.CurrentExplosionKind is "aphe" or "hesh")
                BallisticsEffectApi.ArmourFallback=graph;
            return true;
        }
        catch(Exception ex)
        {
            Plugin.ModLog.LogWarning("[Impact graph] "+ex.Message);
            return started;
        }
    }
    [HarmonyFinalizer,HarmonyPatch(typeof(ProjectileImpactEffect),nameof(ProjectileImpactEffect.PlayEffect))]
    private static void RestoreScale(ScaleState? __state)
    {
        if(__state==null)return;
        if(__state.Assets!=null)
        {
            __state.Assets.MinScale=__state.Minimum;__state.Assets.MaxScale=__state.Maximum;
            __state.Owner.explosionAssets=__state.Assets;
        }
        if(__state.ClearTelemetry)BallisticsEffectApi.Clear();
    }
    [HarmonyPostfix,HarmonyPatch(typeof(ProjectileEffectConfig),nameof(ProjectileEffectConfig.PlayEffect))]
    private static void Play(ProjectileEffectConfig __instance,ProjectileEffectInfo __0)
    {
        var context=RuntimeSpall.Impact;
        if(context?.ArmourEffectPlaying==true)return;
        if(context is {LiveImpact:true} && context.ArmourExplosions.Count>0)
        {
            var positions=context.ArmourExplosions.ToArray();context.ArmourExplosions.Clear();
            context.ArmourEffectPlaying=true;
            try
            {
                BallisticsEffectApi.Set(BlastTelemetryMath.ForExplosion("era",null,35));
                foreach(var position in positions)
                    __instance.PlayEffect(new ProjectileEffectInfo {Type=ProjectileEffectType.Explosion,Position=position,
                        HitNormal=__0.HitNormal,HitVelocity=__0.HitVelocity,Parent=__0.Parent,Calibre=35});
            }
            catch(Exception ex){Plugin.ModLog.LogWarning("[ERA] Visual unavailable: "+ex.Message);}
            finally{BallisticsEffectApi.Clear();context.ArmourEffectPlaying=false;}
        }
        if(context is {LiveImpact:true,ChemicalVisualPlayed:false} && context.Behavior is "heat" or "hesh")
        {
            // Only the strike face flashes. A ricochet or a native explosion needs
            // no extra blast, and later plate exits must not replay the charge.
            context.ChemicalVisualPlayed=true;
            if((__0.Type&(ProjectileEffectType.Explosion|ProjectileEffectType.Ricochet))!=0)return;
            context.ExplosionPending=true;context.ExplosionPosition=__0.Position;
        }
        if(context is not {LiveImpact:true,ExplosionPending:true} || context.Behavior is not ("aphe" or "heat" or "hesh"))return;
        context.ExplosionPending=false; // Also guards the nested visual-only PlayEffect call.
        if(context.Behavior=="aphe" && !RuntimeSpall.Settings.ApheExplosionEffect)return;
        try
        {
            var calibreMm=context.GunDiameter*1000.0;
            var telemetry=BlastTelemetryMath.ForExplosion(context.Behavior,context.Profile,calibreMm,RuntimeSpall.He,perforated:context.Behavior=="aphe");
            BallisticsEffectApi.Set(telemetry);
            if(context.Behavior=="hesh")RuntimeDamageFeed.RecordBlastTelemetry(BallisticsEffectApi.CurrentExplosionSeq,telemetry);
            __instance.PlayEffect(new ProjectileEffectInfo {
                Type=ProjectileEffectType.Explosion,Position=context.ExplosionPosition,
                HitNormal=__0.HitNormal,HitVelocity=__0.HitVelocity,Parent=__0.Parent,
                Calibre=(ushort)Math.Clamp(Math.Round(calibreMm),1,ushort.MaxValue)
            });
            Plugin.ModLog.LogInfo("[APHE Effect] Native explosion visual requested; no added blast damage.");
        }
        catch(Exception ex){Plugin.ModLog.LogError("[APHE Effect] Visual unavailable: "+ex);}
        finally{BallisticsEffectApi.ArmourFallback=null;BallisticsEffectApi.Clear();}
    }
}
#endif
