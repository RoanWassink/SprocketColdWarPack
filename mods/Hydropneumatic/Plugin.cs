using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using BepInEx.Unity.IL2CPP;
using HarmonyLib;
using SprocketKeybinds;

namespace SprocketHydropneumatic;

[BepInPlugin("sprocket.hydropneumatic", "Sprocket Hydropneumatic", "0.5.2")]
[BepInDependency(Keybinds.PluginGuid, ">=0.1.10 <0.2.0")]
public sealed class Plugin : BasePlugin
{
    internal const string Guid = "sprocket.hydropneumatic";
    internal static ManualLogSource ModLog = null!;
    internal static ConfigEntry<bool> Enabled = null!;
    internal static ConfigEntry<bool> Diagnostics = null!;
    private Harmony? core, editor, icons;
    public override void Load()
    {
        ModLog = Log;
        Enabled = Config.Bind("General", "Enabled", true, "Enable the hydropneumatic suspension system on the independent Hydropneumatic suspension part.");
        Diagnostics = Config.Bind("Diagnostics", "DetailedLogging", false, "Verbose trace lines for testing. Warnings and errors are always logged.");
        RuntimeHydro.Configure(Config);
        try
        {
            Keybinds.RegisterModMetadata(Guid, "Nero", "Hydropneumatic");
            ModSettings.Register(Guid, Enabled, new SettingOptions { Label = "Hydropneumatic enabled" });
            ModSettings.Register(Guid, Diagnostics, new SettingOptions { Label = "Detailed logging" });
        }
        catch (Exception ex)
        {
            Log.LogWarning("[Hydro] Mod settings registration skipped: " + ex.Message);
        }
        try
        {
            core = new Harmony("sprocket.hydropneumatic.core");
            core.CreateClassProcessor(typeof(BlueprintHooks)).Patch();
            core.CreateClassProcessor(typeof(BalanceHooks)).Patch();
            core.CreateClassProcessor(typeof(LayoutMemoryHooks)).Patch();
            core.CreateClassProcessor(typeof(RuntimeHooks)).Patch();
            Log.LogInfo("[Hydro] Core ready. v0.5.2 1967 date floor; heave, pitch, roll, auto-level pitch trim, proportional reset and compact inspector.");
        }
        catch (Exception ex)
        {
            core?.UnpatchSelf();
            Log.LogError("[Hydro] Core disabled: " + ex);
            return;
        }
        try
        {
            icons = new Harmony("sprocket.hydropneumatic.icons");
            icons.CreateClassProcessor(typeof(IconHooks)).Patch();
        }
        catch (Exception ex)
        {
            icons?.UnpatchSelf();
            Log.LogWarning("[Hydro] Custom icon disabled: " + ex.Message);
        }
        try
        {
            editor = new Harmony("sprocket.hydropneumatic.editor");
            editor.CreateClassProcessor(typeof(PartSwitchHooks)).Patch();
            editor.CreateClassProcessor(typeof(EditorHooks)).Patch();
            editor.CreateClassProcessor(typeof(HydroPartAvailability)).Patch();
            Log.LogInfo("[Hydro] Editor ready. Choose the Hydropneumatic part alongside Christie, torsion bar and HVSS.");
        }
        catch (Exception ex)
        {
            editor?.UnpatchSelf();
            Log.LogError("[Hydro] Editor disabled; saved hydro settings remain supported: " + ex);
        }
    }
}

