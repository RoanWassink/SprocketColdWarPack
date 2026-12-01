using System.Globalization;
using HarmonyLib;
using Il2CppInterop.Runtime;
using Sprocket.UI;
using Sprocket.Vehicles;
using Sprocket.Vehicles.Tracks;
using Sprocket.Vehicles.Tracks.Editor;
using UnityEngine;

namespace SprocketHydropneumatic;

[HarmonyPatch]
internal static class EditorHooks
{
    private static readonly string MinimumDateLabel =
        HydroEraPolicy.MinimumDate.ToString("d MMMM yyyy", CultureInfo.InvariantCulture);
    private static readonly Color HintColour = new(.72f, .72f, .72f);
    private static bool expanded = true;

    [HarmonyPostfix, HarmonyPatch(typeof(TrackEditor), nameof(TrackEditor.OnGUI))]
    private static void Draw(TrackEditor __instance, IGUILayout __0)
    {
        if (!Plugin.Enabled.Value || !TrackEditor.suspensionShown) return;
        try
        {
            var track = __instance.Component;
            if (track == null || !HydroPart.Selected(track)) return;
            var ui = __0.TryCast<IGUIElementDrawer>();
            var blueprint = __instance.blueprint;
            if (ui == null || blueprint == null) return;
            var vehicle = track.Vehicle;
            __0.EndAllDropdowns();
            __0.BeginDropdown("Hydropneumatic", expanded,
                DelegateSupport.ConvertDelegate<Il2CppSystem.Action<bool>>((Action<bool>)(v => expanded = v)));
            try
            {
                if (!HydroEraAccess.Allowed(track))
                {
                    ui.InfoField($"Requires a valid vehicle date from {MinimumDateLabel}", 1, HintColour);
                    return;
                }
                var settings = Profiles.Get(blueprint);
                settings.Enabled = true;

                ui.ToggleField("Auto-level pitch", settings.AutoLevel,
                    DelegateSupport.ConvertDelegate<Il2CppSystem.Action<bool>>((Action<bool>)(enabled =>
                    {
                        var current = Profiles.Get(__instance.blueprint);
                        if (enabled == current.AutoLevel) return;
                        var next = current.Copy();
                        next.AutoLevel = enabled;
                        Apply(__instance, vehicle, next, redraw: false);
                    })), "Automatically balances front and rear suspension sag on nose-heavy or tail-heavy vehicles while staying parallel to slopes.");

                ui.ToggleField("Independent front / rear", settings.IndependentControls,
                    DelegateSupport.ConvertDelegate<Il2CppSystem.Action<bool>>((Action<bool>)(enabled =>
                    {
                        var current = Profiles.Get(__instance.blueprint);
                        if (enabled == current.IndependentControls) return;
                        var next = current.Copy();
                        next.IndependentControls = enabled;
                        Apply(__instance, vehicle, next, redraw: true);
                    })), "Off: Raise/Lower adjusts tank height; Tilt forward/back adjusts pitch. On: Raise/Lower controls front; Tilt controls rear. Lean left/right adjusts side roll in both modes. Bindings: Settings -> Controls -> Mod keybinds.");

                foreach (var line in RuntimeHydro.ControlLabels(settings.IndependentControls))
                    ui.InfoField(line, 1, HintColour);

                Slider(ui, __instance, vehicle, "Front lower (mm)", -settings.FrontMin * 1000, 0, 500, (s,v) => s.FrontMin = -v * .001f);
                Slider(ui, __instance, vehicle, "Front raise (mm)", settings.FrontMax * 1000, 0, 500, (s,v) => s.FrontMax = v * .001f);
                Slider(ui, __instance, vehicle, "Rear lower (mm)", -settings.RearMin * 1000, 0, 500, (s,v) => s.RearMin = -v * .001f);
                Slider(ui, __instance, vehicle, "Rear raise (mm)", settings.RearMax * 1000, 0, 500, (s,v) => s.RearMax = v * .001f);
                Slider(ui, __instance, vehicle, "Side lean (mm)", settings.RollMax * 1000, 0, 500, (s,v) => s.RollMax = v * .001f);

                if (TryEstimateArmRange(track, settings.Reserve, out float estMinMm, out float estMaxMm))
                    ui.InfoField($"Estimated arm travel: {estMinMm:0} to +{estMaxMm:0} mm (depends on load)", 1, HintColour);

                Slider(ui, __instance, vehicle, "Wheel travel (mm)", settings.Stroke * 1000, 20, 1000, (s,v) => s.Stroke = v * .001f);
                Slider(ui, __instance, vehicle, "Reserve (mm)", settings.Reserve * 1000, 0, 150, (s,v) => s.Reserve = v * .001f);
                Slider(ui, __instance, vehicle, "Speed (mm/s)", settings.Speed * 1000, 5, 200, (s,v) => s.Speed = v * .001f);
                Slider(ui, __instance, vehicle, "Firmness", settings.Stiffness, .25f, 4, (s,v) => s.Stiffness = v);
                Slider(ui, __instance, vehicle, "Progression", settings.Progression, 0, 3, (s,v) => s.Progression = v);
                Slider(ui, __instance, vehicle, "Damping", settings.Damping, .25f, 4, (s,v) => s.Damping = v);

                var defaultTip = new UITooltip("HPS defaults", "Reset only hydraulic limits and ride settings. Keep the wheels and normal suspension geometry.");
                ui.Button("Reset HPS settings", DelegateSupport.ConvertDelegate<UnityEngine.Events.UnityAction>((Action)(() =>
                    Apply(__instance, vehicle, new HydroSettings { Enabled = true }, redraw: true))), ref defaultTip);
            }
            finally { __0.EndDropdown(); }
        }
        catch (Exception ex) { RuntimeHydro.Warn("Suspension editor", ex); }
    }

    private static bool TryEstimateArmRange(TrackAssembly track, float reserve, out float minMm, out float maxMm)
    {
        minMm = 0; maxMm = 0;
        try
        {
            var mounts = track.Suspensions?.Assemblies;
            if (mounts == null) return false;
            int mountCount = mounts.Cast<Il2CppSystem.Collections.Generic.IReadOnlyCollection<WheelMount>>().Count;
            float commonMin = float.NegativeInfinity, commonMax = float.PositiveInfinity;
            bool found = false;
            for (int m = 0; m < mountCount; m++)
            {
                var arms = mounts[m]?.Suspension?.arms;
                if (arms == null) continue;
                for (int a = 0; a < arms.Length; a++)
                {
                    var arm = arms[a];
                    if (arm == null) continue;
                    float length = arm.ArmLength;
                    if (!float.IsFinite(length) || length <= 0) continue;
                    if (length > 10f) length *= .001f;
                    float targetAngle = arm.lockArmAngle ? -arm.armPreBendAngle : (arm.BlueprintSlot?.Blueprint?.TargetAngle ?? arm.TargetAngle);
                    float reference = (MathF.PI * .5f + targetAngle * MathF.PI / 180f) * (arm.ForwardFacing ? 1 : -1);
                    var results = arm.SpringResults;
                    float up = MathF.Abs(results.MaxUpTravelAngle);
                    float down = MathF.Abs(results.MaxDownTravelAngle);
                    if (!float.IsFinite(up) || !float.IsFinite(down) || up + down <= .01f) continue;
                    float minA = reference - MathF.Max(up, down);
                    float maxA = reference + MathF.Max(up, down);
                    var geom = new SpringGeometry(length, reference, minA, maxA).ConstrainToReferenceBranch();
                    if (!geom.Valid) continue;
                    var range = geom.HeightRange(reserve);
                    if (range.Min > commonMin) commonMin = range.Min;
                    if (range.Max < commonMax) commonMax = range.Max;
                    found = true;
                }
            }
            if (!found || commonMin > commonMax) return false;
            minMm = commonMin * 1000f;
            maxMm = commonMax * 1000f;
            return true;
        }
        catch { return false; }
    }

    private static void Slider(IGUIElementDrawer ui, TrackEditor editor, IVehicleGateway vehicle,
        string label, float value, float min, float max, Action<HydroSettings,float> setter)
    {
        ui.Slider(label, value, min, max, DelegateSupport.ConvertDelegate<Il2CppSystem.Action<float>>((Action<float>)(v =>
        {
            // Read fresh state: several UI callbacks can run before redraw.
            var next = Profiles.Get(editor.blueprint).Copy();
            setter(next, Math.Clamp(v, min, max));
            Apply(editor, vehicle, next, redraw: false);
        })));
    }

    private static void Apply(TrackEditor editor, IVehicleGateway vehicle, HydroSettings settings, bool redraw)
    {
        if (!settings.IsValid()) return;
        var objects = vehicle.ObjectReader.Items;
        int objectCount = objects.Cast<Il2CppSystem.Collections.Generic.IReadOnlyCollection<VehicleObject>>().Count;
        for (int i = 0; i < objectCount; i++)
        {
            var components = objects[i].Components;
            int componentCount = components.Cast<Il2CppSystem.Collections.Generic.IReadOnlyCollection<VehicleComponent>>().Count;
            for (int j = 0; j < componentCount; j++)
            {
                var track = components[j].TryCast<TrackAssembly>();
                if (track?.BlueprintSlot?.Blueprint is not {} blueprint || !HydroPart.Selected(track)) continue;
                Profiles.Set(blueprint, settings.Copy());
                track.BlueprintSlot.MarkModified();
            }
        }
        Profiles.Set(editor.blueprint, settings.Copy());
        editor.blueprint.MarkModified();
        // Only redraw on button/toggle clicks, never during slider drags (replacing
        // the native Property mid-drag makes PropertyFieldSlider.OnSliderEndDrag fail).
        if (redraw) editor.RequestRedraw();
    }
}
