using BepInEx;
using BepInEx.Logging;
using BepInEx.Unity.IL2CPP;
using HarmonyLib;
using Il2CppInterop.Runtime.Injection;
using UnityEngine;

namespace SprocketTacticalAI;

[BepInPlugin(PluginGuid, PluginName, PluginVersion)]
[BepInDependency("sprocket.keybinds", BepInDependency.DependencyFlags.SoftDependency)]
[BepInDependency("sprocket.aiorders", BepInDependency.DependencyFlags.SoftDependency)]
[BepInDependency("sprocket.expedition", BepInDependency.DependencyFlags.SoftDependency)]
[BepInDependency("sprocket.expandedballistics", BepInDependency.DependencyFlags.SoftDependency)]
[BepInDependency("sprocket.carousel", BepInDependency.DependencyFlags.SoftDependency)]
[BepInDependency("sprocket.smokelaunchers", BepInDependency.DependencyFlags.SoftDependency)]
[BepInDependency("sprocket.wheeledvehicles", BepInDependency.DependencyFlags.SoftDependency)]
[BepInDependency("sprocket.stabilization", BepInDependency.DependencyFlags.SoftDependency)]
[BepInDependency("sprocket.hydropneumatic", BepInDependency.DependencyFlags.SoftDependency)]
public sealed class Plugin : BasePlugin
{
    public const string PluginGuid = "sprocket.tacticalai";
    public const string PluginName = "Sprocket Tactical AI";
    public const string PluginVersion = "0.1.5";

    internal static ManualLogSource ModLog = null!;
    private Harmony? harmony;
    private TacticalAiHost? host;

    public override void Load()
    {
        ModLog = Log;
        TacticalAiConfig.Bind(Config);
        ModSettingsBridge.TryRegister(PluginGuid, Warn, Info);

        if (!GameBuildGate.Verify(Paths.GameRootPath, TacticalAiConfig.TrustUnknownGameBuild.Value, out _, out var gateReason))
        {
            Log.LogError($"[TacticalAI] Disabled: {gateReason}");
            return;
        }

        try
        {
            if (!ClassInjector.IsTypeRegisteredInIl2Cpp<TacticalAiHost>())
                ClassInjector.RegisterTypeInIl2Cpp<TacticalAiHost>();

            harmony = new Harmony(PluginGuid);
            harmony.PatchAll(typeof(Plugin).Assembly);
            host = AddComponent<TacticalAiHost>();
            Log.LogInfo($"{PluginName} {PluginVersion} ready ({gateReason}): 6 tank archetypes, hull-down & flank tactics, suppressing fire, and soft mod bridges.");
        }
        catch (Exception ex)
        {
            TacticalAiController.Shutdown();
            harmony?.UnpatchSelf();
            harmony = null;
            if (host != null) UnityEngine.Object.Destroy(host);
            host = null;
            Log.LogError($"[TacticalAI] Startup failed; unpatched cleanly: {ex}");
            throw;
        }
    }

    public override bool Unload()
    {
        TacticalAiController.Shutdown();
        ModSettingsBridge.TryUnregister();
        if (host != null) UnityEngine.Object.Destroy(host);
        host = null;
        harmony?.UnpatchSelf();
        harmony = null;
        return true;
    }

    internal static void Info(string message) => ModLog?.LogInfo(message);
    internal static void Warn(string message) => ModLog?.LogWarning(message);
    internal static void Detail(string message)
    {
        if (TacticalAiConfig.IsDetailedLogging)
            ModLog?.LogInfo(message);
    }
}
