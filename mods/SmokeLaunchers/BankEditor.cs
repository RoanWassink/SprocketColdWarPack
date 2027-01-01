using HarmonyLib;
using Il2CppInterop.Runtime;
using Sprocket.UI;
using Sprocket.VehicleDesigner.Modules;
using Sprocket.Vehicles;
using UnityEngine;

namespace SprocketSmokeLaunchers;

internal static partial class Runtime
{
    internal static void DrawBank(VehicleObjectEditor editor, VehicleObject target, IGUIElementDrawer ui)
    {
        if (Session.Active || !Banks.TryGetValue(target.GetInstanceID(), out var bank)) return;
        var current = bank.Settings;

        void Change(Func<Launcher,Launcher> change)
        {
            if (Session.Active || target == null) return;
            Apply(target);
            var mirror = target.VehicleTransform?.Mirror?.VehicleObject;
            if (mirror != null && mirror.Pointer != target.Pointer) Apply(mirror);
            void Apply(VehicleObject obj)
            {
                if (!Banks.TryGetValue(obj.GetInstanceID(), out var b)) return;
                var next = change(b.Settings);
                if (!next.Valid || b.Settings == next) return;
                b.Settings = next;
                b.Model.ForceRebuild();
            }
        }

        void Slider(string label, float value, int min, int max, Func<Launcher,int,Launcher> change)
        {
            void Edit(float input)
            {
                try
                {
                    if (!float.IsFinite(input)) return;
                    int n = (int)MathF.Round(Math.Clamp(input,min,max));
                    Change(s=>change(s,n));
                }
                catch (Exception ex) { Warn("Editing launcher",ex); }
            }
            ui.Slider(label,value,min,max,DelegateSupport.ConvertDelegate<Il2CppSystem.Action<float>>((Action<float>)Edit)!);
        }

        void Choice(string label,int selected,int count,string prefix,Action<int> change,string tip,string[]? names=null)
        {
            var labels = new Il2CppSystem.Collections.Generic.List<string>();
            for (int i=1; i<=count; i++) labels.Add(names==null ? prefix+i : names[i-1]);
            void Select(int index)
            {
                try
                {
                    if (index<0 || index>=count || target==null || Session.Active || index==selected) return;
                    change(index);
                    editor.RequestRedraw();
                }
                catch (Exception ex) { Warn("Selecting tube",ex); }
            }
            ui.Dropdown(label,labels.Cast<Il2CppSystem.Collections.Generic.IReadOnlyList<string>>(),selected,
                DelegateSupport.ConvertDelegate<UnityEngine.Events.UnityAction<int>>((Action<int>)Select)!,tip);
        }

        Choice("Tubes",current.Count-1,Launcher.MaxTubes,"",i=>Change(s=>s with { Count=i+1 }),
            "Hidden tubes retain their individual angles.");
        Choice("Settings",bank.EditorPage,3,"",i=>bank.EditorPage=i,"Select a group of settings.",
            new[]{"Salvo","Layout","Individual tubes"});
        if (bank.EditorPage==0)
        {
            Slider("Total spread (deg)",current.Spread,0,120,(s,n)=>s with { Spread=n });
            Slider("Interval (ms)",current.IntervalMs,0,1000,(s,n)=>s with { IntervalMs=n });
            Slider("Launch speed (m/s)",current.Speed,5,22,(s,n)=>s with { Speed=n });
            Slider("Bank elevation (deg)",current.Elevation,20,65,(s,n)=>s with { Elevation=n });
            return;
        }
        if (bank.EditorPage==1)
        {
            Choice("Tubes per row",current.Columns-1,Launcher.MaxTubes,"",i=>Change(s=>s with { Columns=i+1 }),
                "Start a new row after this many tubes. The last row is centred.");
            Slider("Tube gap (mm)",current.GapMm,0,300,(s,n)=>s with { GapMm=n });
            Slider("Row gap (mm)",current.RowGapMm,0,300,(s,n)=>s with { RowGapMm=n });
            Slider("Tube length (mm)",current.LengthMm,100,800,(s,n)=>s with { LengthMm=n });
            Slider("Outer diameter (mm)",current.DiameterMm,30,200,(s,n)=>s with { DiameterMm=n });
            Choice("Mounting frame",current.HidePlate ? 1 : 0,2,"",i=>Change(s=>s with { HidePlate=i==1 }),
                "Hide the frame, holders and mounting bolts. Tube collars remain visible.",new[]{"Visible","Hidden"});
            return;
        }

        int tube = bank.SelectedTube = Math.Clamp(bank.SelectedTube,0,current.Count-1);
        Choice("Physical tube",tube,current.Count,"Tube ",i=>bank.SelectedTube=i,
            "Numbered by row, from left to right before mirroring.");
        Slider("Tube elevation (deg)",current.Pitch(tube),0,90,
            (s,n)=>s.WithAim(tube,s.GetAim(tube) with { Pitch=n }));
        Slider("Tube direction (deg)",current.Heading(tube),-180,180,
            (s,n)=>s.WithAim(tube,s.GetAim(tube) with { Yaw=n }));
        Choice("Firing position",current.PositionOf(tube),current.Count,"Shot ",i=>Change(s=>
            tube<s.Count && i<s.Count ? s.SwapInto(tube,i) : s),
            "Swap this tube with the tube in the chosen slot. Zero wait fires together.");
        Slider("Wait before shot (ms)",current.WaitBefore(tube),0,5000,
            (s,n)=>s.WithAim(tube,s.GetAim(tube) with { WaitMs=n }));
        var timingTip = new UITooltip("Use bank interval","Clear this wait override. The first shot defaults to zero.");
        void ResetTiming()
        {
            try { Change(s=>s.WithAim(tube,s.GetAim(tube) with { WaitMs=null })); editor.RequestRedraw(); }
            catch (Exception ex) { Warn("Resetting timing",ex); }
        }
        ui.Button("Use bank interval",DelegateSupport.ConvertDelegate<UnityEngine.Events.UnityAction>((Action)ResetTiming)!,ref timingTip);
        var tip = new UITooltip("Use bank angles","Restore automatic spread and elevation for this tube.");
        void Reset()
        {
            try { Change(s=>s.WithAim(tube,new Launcher.Aim(WaitMs:s.GetAim(tube).WaitMs))); editor.RequestRedraw(); }
            catch (Exception ex) { Warn("Resetting tube",ex); }
        }
        ui.Button("Reset tube angles",DelegateSupport.ConvertDelegate<UnityEngine.Events.UnityAction>((Action)Reset)!,ref tip);
    }

    private static void ApplyMesh(Bank bank)
    {
        var model = bank.Model;
        var native = model.Model;
        if (native == null) return;
        model.MarkDynamic();
        var mesh = bank.Mesh;
        var previous = mesh;
        if (mesh == null || bank.Geometry != bank.Settings)
        {
            var points = new List<System.Numerics.Vector3>();
            var indices = new List<int>();
            bank.Settings.Build(points,indices);
            mesh = new Mesh { name="Smoke launcher", hideFlags=HideFlags.HideAndDontSave };
            mesh.vertices = points.Select(p=>new Vector3(p.X,p.Y,p.Z)).ToArray();
            mesh.triangles = indices.ToArray();
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
        }
        if (native.InteractionMesh != mesh)
        {
            native.SetMesh(mesh);
            native.SetShadowProxy(mesh);
            native.SetCollisionMesh(mesh);
            native.SetInteractionMesh(mesh);
        }
        bank.Mesh = mesh;
        bank.Geometry = bank.Settings;
        if (previous != null && previous != mesh) UnityEngine.Object.Destroy(previous);
    }
}

[HarmonyPatch(typeof(VehicleObjectEditor), nameof(VehicleObjectEditor.OnGUI), new[] {typeof(IGUILayout)})]
internal static class BankEditor
{
    private static bool open = true;
    private static void Postfix(VehicleObjectEditor __instance, IGUILayout __0)
    {
        try
        {
            var obj = __instance.target;
            if (obj == null || !obj.HasTag(Runtime.Tag)) return;
            var ui = __0.TryCast<IGUIElementDrawer>();
            if (ui == null) return;
            __0.EndAllDropdowns();
            __0.BeginDropdown("Smoke launcher",open,DelegateSupport.ConvertDelegate<Il2CppSystem.Action<bool>>((Action<bool>)(v=>open=v))!);
            try { Runtime.DrawBank(__instance,obj,ui); }
            finally { __0.EndAllDropdowns(); }
        }
        catch (Exception ex) { Runtime.Warn("Launcher inspector",ex); }
    }
}
