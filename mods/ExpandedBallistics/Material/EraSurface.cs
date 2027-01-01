using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Sprocket.Vehicles;
using Sprocket.Vehicles.AssetManagement;
using UnityEngine;
using Object = UnityEngine.Object;

namespace SprocketExpandedBallistics.Materials;

// Native material register/painter owns paint changes and material lifetime.
// No fixed-colour shader, shared vehicle mutation, or extra rendering hooks.
internal static class EraSurface
{
    private const int MaxSurfaces = 4096;

    private sealed class Surface
    {
        internal VehicleObjectModel Model { get; }
        internal IVehicleGateway Vehicle { get; }
        internal VehicleTransform Transform { get; }
        internal IntPtr VehiclePtr { get; }
        internal IntPtr TransformPtr { get; }
        internal VehicleMaterial Material { get; }
        internal VehicleMaterial? Dark { get; }

        internal Surface(VehicleObjectModel model, IVehicleGateway vehicle, VehicleTransform transform, VehicleMaterial material, VehicleMaterial? dark)
        {
            Model = model;
            Vehicle = vehicle;
            Transform = transform;
            VehiclePtr = ((Il2CppInterop.Runtime.InteropTypes.Il2CppObjectBase)vehicle).Pointer;
            TransformPtr = transform.Pointer;
            Material = material;
            Dark = dark;
        }
    }

    private sealed class PendingEntry
    {
        internal int Checks;
        internal int Settled;
    }

    private static readonly int PaintConditionId = Shader.PropertyToID("_PaintCondition");
    private static readonly int PaintTextureId = Shader.PropertyToID("_PaintTexture");
    private static readonly int PaintTintId = Shader.PropertyToID("_PaintTint");

    private static readonly Dictionary<IntPtr, Surface> Surfaces = new();
    private static readonly Dictionary<IntPtr, PendingEntry> PendingSync = new();
    private static readonly HashSet<IntPtr> EraMaterialPointers = new();
    private static readonly List<Texture2D> OwnedTextures = new();
    private static readonly List<IntPtr> TickBuffer = new();
    private static readonly Dictionary<IntPtr, (EraPaintSnapshot? Reference, bool Loading)> TickRefCache = new();

    private static VehicleMaterialConfiguration? factory, darkFactory;
    private static int appliedLogs;
    private static int tickFrame;

    internal static void Apply(VehicleObjectModel model, bool cassette)
    {
        var native = model.Model;
        var vehicle = model.Vehicle;
        var transform = model.VehicleTransform;
        if (native == null || vehicle == null || transform == null || vehicle.Materials == null) return;

        var vehiclePtr = ((Il2CppInterop.Runtime.InteropTypes.Il2CppObjectBase)vehicle).Pointer;
        if (!Surfaces.TryGetValue(model.Pointer, out var current)
            || current.VehiclePtr != vehiclePtr
            || current.TransformPtr != transform.Pointer
            || current.Material.Material == null
            || (current.Dark != null && current.Dark.Material == null))
        {
            if (current != null) RemoveSurfacePointers(current);
            if (!Surfaces.ContainsKey(model.Pointer) && Surfaces.Count >= MaxSurfaces)
            {
                PruneDeadSurfaces();
                if (Surfaces.Count >= MaxSurfaces)
                    throw new InvalidOperationException("ERA paint cache limit reached; native fallback retained.");
            }

            EnsureFactory();
            var material = vehicle.Materials.NewMaterial(factory!.Cast<IVehicleMaterialFactory>(), transform);
            if (material == null) throw new InvalidOperationException("Native ERA paint material unavailable.");
            material.Flags = VehicleMaterialFlags.None;
            material.PaintSlot = VehicleMaterialSlot.Exterior;

            VehicleMaterial? dark = null;
            if (model.ComponentID == SprocketExpandedBallistics.CompositeModule.ComponentId)
            {
                EnsureDarkFactory();
                dark = vehicle.Materials.NewMaterial(darkFactory!.Cast<IVehicleMaterialFactory>(), transform);
                if (dark == null) throw new InvalidOperationException("Composite dark material unavailable");
            }

            current = new Surface(model, vehicle, transform, material, dark);
            Surfaces[model.Pointer] = current;
            AddSurfacePointers(current);

            if (appliedLogs++ < 6 && SprocketExpandedBallistics.ReleaseDiagnostics.Enabled)
                MaterialFeature.ModLog.LogInfo($"[ERA vehicle paint] component={model.ComponentID} vuid={model.VUID.Value} shader={material.Material?.shader?.name} slot={material.PaintSlot} flags={material.Flags}; native linked exterior material");
        }

        var materials = native.Materials;
        if (materials == null
            || materials.Length != (current.Dark == null ? 1 : 2)
            || materials[0]?.Pointer != current.Material.Pointer
            || (current.Dark != null && materials[1]?.Pointer != current.Dark.Pointer))
        {
            native.SetMaterials(new Il2CppReferenceArray<VehicleMaterial>(
                current.Dark==null?new[]{current.Material}:new[]{current.Material,current.Dark}));
            PaintMaterialSafe(vehicle, transform, current.Material);
            if (current.Dark != null) PaintMaterialSafe(vehicle, transform, current.Dark);
        }

        EnqueuePending(model.Pointer);
    }

    internal static void OnVehicleBuilt(Vehicle? vehicle)
    {
        if (vehicle == null || Surfaces.Count == 0) return;

        var gateway = vehicle.TryCast<IVehicleGateway>();
        if (gateway == null) return;

        EraPaintSnapshot? refState = null;
        bool refLoaded = false;
        bool loading = IsVehicleLoading(gateway);
        var vehiclePtr = ((Il2CppInterop.Runtime.InteropTypes.Il2CppObjectBase)gateway).Pointer;

        foreach (var pair in Surfaces)
        {
            var surface = pair.Value;
            if (surface.VehiclePtr != vehiclePtr && surface.VehiclePtr != vehicle.Pointer) continue;
            if (surface.Model == null || surface.Vehicle == null || surface.Transform == null || surface.Material.Material == null)
                continue;

            if (!refLoaded)
            {
                refState = FindReferenceExterior(gateway);
                refLoaded = true;
            }

            var eraState = ReadPaintState(surface.Material);
            if (EraSurfaceSyncPolicy.NeedsSync(eraState, refState))
            {
                PaintMaterialSafe(gateway, surface.Transform, surface.Material);
                if (surface.Dark != null && surface.Dark.Material != null)
                    PaintMaterialSafe(gateway, surface.Transform, surface.Dark);
                EnqueuePending(pair.Key);
            }
            else if (loading || (refState is { IsPainted: false } && !eraState.IsPainted))
            {
                EnqueuePending(pair.Key);
            }
        }
    }

    internal static void TickPending()
    {
        if (PendingSync.Count == 0) return;
        if ((++tickFrame & 3) != 0) return;

        TickBuffer.Clear();
        foreach (var key in PendingSync.Keys) TickBuffer.Add(key);
        TickRefCache.Clear();

        for (int i = 0; i < TickBuffer.Count; i++)
        {
            var key = TickBuffer[i];
            if (!PendingSync.TryGetValue(key, out var entry)) continue;
            if (!Surfaces.TryGetValue(key, out var surface)
                || surface.Model == null
                || surface.Vehicle == null
                || surface.Transform == null
                || surface.Vehicle.Materials == null
                || surface.Material.Material == null)
            {
                PendingSync.Remove(key);
                if (surface != null)
                {
                    RemoveSurfacePointers(surface);
                    Surfaces.Remove(key);
                }
                continue;
            }

            var vehicle = surface.Vehicle;
            if (!TickRefCache.TryGetValue(surface.VehiclePtr, out var state))
            {
                state = (FindReferenceExterior(vehicle), IsVehicleLoading(vehicle));
                TickRefCache[surface.VehiclePtr] = state;
            }

            var (refState, loading) = state;
            var eraState = ReadPaintState(surface.Material);
            var step = EraSurfaceSyncPolicy.EvaluatePending(eraState, refState, loading, entry.Checks, entry.Settled);
            entry.Checks++;

            if (step == EraSyncStepResult.Complete)
            {
                PendingSync.Remove(key);
                continue;
            }

            if (step == EraSyncStepResult.RepaintNow)
            {
                entry.Settled = 0;
                PaintMaterialSafe(vehicle, surface.Transform, surface.Material);
                if (surface.Dark != null && surface.Dark.Material != null)
                    PaintMaterialSafe(vehicle, surface.Transform, surface.Dark);
                continue;
            }

            if (!loading && !EraSurfaceSyncPolicy.NeedsSync(eraState, refState))
                entry.Settled++;
            else
                entry.Settled = 0;
        }

        TickRefCache.Clear();
    }

    internal static void Forget(VehicleObjectModel model)
    {
        if (model == null) return;
        PendingSync.Remove(model.Pointer);
        if (Surfaces.Remove(model.Pointer, out var removed))
            RemoveSurfacePointers(removed);
    }

    internal static void Clear()
    {
        Surfaces.Clear();
        PendingSync.Clear();
        EraMaterialPointers.Clear();
        TickBuffer.Clear();
        TickRefCache.Clear();
        appliedLogs = 0;
        tickFrame = 0;

        if (factory != null) Object.Destroy(factory);
        factory = null;
        if (darkFactory != null) Object.Destroy(darkFactory);
        darkFactory = null;

        for (int i = 0; i < OwnedTextures.Count; i++)
        {
            var tex = OwnedTextures[i];
            if (tex != null) Object.Destroy(tex);
        }
        OwnedTextures.Clear();
    }

    private static void PaintMaterialSafe(IVehicleGateway vehicle, VehicleTransform transform, VehicleMaterial mat)
    {
        if (vehicle.Materials == null || mat == null || mat.Material == null) return;

        var processor = vehicle.MaterialProcessor;
        bool hadPending = processor != null && processor.RequiresProcess;

        if (processor != null)
            processor.Process(mat, transform);

        var currentState = ReadPaintState(mat);
        bool loading = IsVehicleLoading(vehicle);
        if (processor == null || EraSurfaceSyncPolicy.ShouldPreservePending(hadPending, currentState, loading))
            vehicle.Materials.MarkMaterialModified(mat);
    }

    private static void EnqueuePending(IntPtr key)
    {
        if (PendingSync.TryGetValue(key, out var existing))
        {
            existing.Checks = 0;
            existing.Settled = 0;
            return;
        }

        if (PendingSync.Count >= MaxSurfaces) return;
        PendingSync[key] = new PendingEntry();
    }

    private static EraPaintSnapshot? FindReferenceExterior(IVehicleGateway vehicle)
    {
        try
        {
            var reader = vehicle.MaterialReader;
            if (reader == null) return null;

            var register = reader.TryCast<VehicleMaterialRegister>();
            if (register != null)
                return FindReferenceFromList(register.Materials);

            return FindReferenceFromList(reader.Materials);
        }
        catch
        {
            return null;
        }
    }

    private static EraPaintSnapshot? FindReferenceFromList(Il2CppSystem.Collections.Generic.IReadOnlyList<VehicleMaterial>? list)
    {
        if (list == null) return null;

        var concreteList = list.TryCast<Il2CppSystem.Collections.Generic.List<VehicleMaterial>>();
        if (concreteList != null)
            return ScanReferenceLoop(concreteList.Count, i => concreteList[i]);

        var collection = list.TryCast<Il2CppSystem.Collections.Generic.IReadOnlyCollection<VehicleMaterial>>();
        if (collection != null)
            return ScanReferenceLoop(collection.Count, i => list[i]);

        return null;
    }

    private static EraPaintSnapshot? ScanReferenceLoop(int count, Func<int, VehicleMaterial?> itemAt)
    {
        EraPaintSnapshot? fallback = null;
        for (int i = 0; i < count; i++)
        {
            var vm = itemAt(i);
            if (vm == null || vm.Material == null) continue;
            if (EraMaterialPointers.Contains(vm.Pointer) || EraMaterialPointers.Contains(vm.Material.Pointer))
                continue;
            if (vm.PaintSlot != VehicleMaterialSlot.Exterior) continue;
            if ((vm.Flags & (VehicleMaterialFlags.Unpainted | VehicleMaterialFlags.CustomShader)) != 0)
                continue;

            var snap = ReadPaintState(vm);
            if (!snap.HasPaintProperties) continue;
            if (snap.IsPainted && snap.PaintTextureId != 0) return snap;
            if (snap.IsPainted || fallback == null) fallback = snap;
        }

        return fallback;
    }

    private static EraPaintSnapshot ReadPaintState(VehicleMaterial vm)
    {
        var mat = vm?.Material;
        if (mat == null || !mat.HasProperty(PaintConditionId))
            return new EraPaintSnapshot(false, -1f, 0, 1f, 1f, 1f, 1f);

        float cond = mat.GetFloat(PaintConditionId);
        Texture? tex = mat.HasProperty(PaintTextureId) ? mat.GetTexture(PaintTextureId) : null;
        nint texId = tex != null ? (nint)tex.Pointer : 0;
        Color tint = mat.HasProperty(PaintTintId) ? mat.GetColor(PaintTintId) : Color.white;
        return new EraPaintSnapshot(true, cond, texId, tint.r, tint.g, tint.b, tint.a);
    }

    private static bool IsVehicleLoading(IVehicleGateway vehicle)
    {
        try
        {
            var task = vehicle.TryCast<Vehicle>()?.CurrentLoadTask;
            return task != null && !task.IsCompleted;
        }
        catch
        {
            return false;
        }
    }

    private static void EnsureFactory()
    {
        if (factory != null) return;
        var maps = EraSurfaceTextureData.Generate();
        factory = ScriptableObject.CreateInstance<VehicleMaterialConfiguration>();
        factory.hideFlags = HideFlags.HideAndDontSave;
        factory.flags = VehicleMaterialFlags.None;
        factory.slot = VehicleMaterialSlot.Exterior;
        // Native source clones force CustomShader, which bypasses normal paint.
        factory.materialSource = null;
        factory.baseColourMap = LoadOrCreateMap("era-surface-base.png", "ERA rolled steel base", maps.Size, maps.BaseColourRgba, linear: false);
        factory.armMap = LoadOrCreateMap("era-surface-arm.png", "ERA rolled steel ARM", maps.Size, maps.ArmRgba, linear: true);
        factory.normalMap = LoadOrCreateMap("era-surface-normal.png", "ERA rolled steel normal", maps.Size, maps.NormalRgba, linear: true);
        // VehicleLit: paint weight = DPM.b * (1-saturate(3*(DPM.g-condition))).
        // High B allows camo tinting while letting subtle steel grain and wear show through.
        factory.dpmMap = LoadOrCreateMap("era-surface-dpm.png", "ERA rolled steel DPM", maps.Size, maps.DpmRgba, linear: true);
    }

    private static void EnsureDarkFactory()
    {
        if (darkFactory != null) return;
        var maps = EraSurfaceTextureData.GenerateDarkTrimMaps();
        darkFactory = ScriptableObject.CreateInstance<VehicleMaterialConfiguration>();
        darkFactory.hideFlags = HideFlags.HideAndDontSave;
        darkFactory.flags = VehicleMaterialFlags.None;
        darkFactory.slot = VehicleMaterialSlot.Exterior;
        darkFactory.materialSource = null;
        darkFactory.baseColourMap = CreateMap("Composite dark", maps.Size, maps.BaseColourRgba, linear: false);
        darkFactory.armMap = CreateMap("Composite rubber", maps.Size, maps.ArmRgba, linear: true);
        darkFactory.normalMap = CreateMap("Composite dark normal", maps.Size, maps.NormalRgba, linear: true);
        darkFactory.dpmMap = NeutralMap("Composite no paint",new Color(0,0,0,1),true);
    }

    private static Texture2D LoadOrCreateMap(string overrideFile, string name, int size, byte[] rgba, bool linear)
    {
        try
        {
            var pluginDir = Path.GetDirectoryName(typeof(Plugin).Assembly.Location);
            if (!string.IsNullOrEmpty(pluginDir))
            {
                var overridePath = Path.Combine(pluginDir, "era-assets", overrideFile);
                if (File.Exists(overridePath))
                {
                    var bytes = File.ReadAllBytes(overridePath);
                    var tex = new Texture2D(2, 2, TextureFormat.RGBA32, true, linear)
                    {
                        name = name + " (override)",
                        hideFlags = HideFlags.HideAndDontSave,
                        wrapMode = TextureWrapMode.Repeat,
                        filterMode = FilterMode.Trilinear,
                        anisoLevel = 4,
                    };
                    if (ImageConversion.LoadImage(tex, bytes, true) && tex.width >= 16 && tex.height >= 16)
                    {
                        OwnedTextures.Add(tex);
                        return tex;
                    }
                    Object.Destroy(tex);
                }
            }
        }
        catch (Exception ex)
        {
            MaterialFeature.ModLog.LogWarning($"[ERA texture] Override '{overrideFile}' skipped ({ex.Message}); procedural map retained.");
        }

        return CreateMap(name, size, rgba, linear);
    }

    private static Texture2D CreateMap(string name, int size, byte[] rgba, bool linear)
    {
        var texture = new Texture2D(size, size, TextureFormat.RGBA32, true, linear)
        {
            name = name,
            hideFlags = HideFlags.HideAndDontSave,
            wrapMode = TextureWrapMode.Repeat,
            filterMode = FilterMode.Trilinear,
            anisoLevel = 4,
        };
        int pixelCount = size * size;
        var pixels = new Il2CppStructArray<Color32>(pixelCount);
        for (int i = 0; i < pixelCount; i++)
        {
            int p = i * 4;
            pixels[i] = new Color32(rgba[p], rgba[p + 1], rgba[p + 2], rgba[p + 3]);
        }
        texture.SetPixels32(pixels);
        texture.Apply(true, true);
        OwnedTextures.Add(texture);
        return texture;
    }

    private static Texture2D NeutralMap(string name, Color colour, bool linear)
    {
        var texture = new Texture2D(1, 1, TextureFormat.RGBA32, false, linear)
        { name = name, hideFlags = HideFlags.HideAndDontSave, wrapMode = TextureWrapMode.Repeat, filterMode = FilterMode.Point };
        texture.SetPixel(0, 0, colour);
        texture.Apply(false, true);
        OwnedTextures.Add(texture);
        return texture;
    }

    private static void AddSurfacePointers(Surface surface)
    {
        EraMaterialPointers.Add(surface.Material.Pointer);
        if (surface.Material.Material != null) EraMaterialPointers.Add(surface.Material.Material.Pointer);
        if (surface.Dark != null)
        {
            EraMaterialPointers.Add(surface.Dark.Pointer);
            if (surface.Dark.Material != null) EraMaterialPointers.Add(surface.Dark.Material.Pointer);
        }
    }

    private static void RemoveSurfacePointers(Surface surface)
    {
        EraMaterialPointers.Remove(surface.Material.Pointer);
        if (surface.Material.Material != null) EraMaterialPointers.Remove(surface.Material.Material.Pointer);
        if (surface.Dark != null)
        {
            EraMaterialPointers.Remove(surface.Dark.Pointer);
            if (surface.Dark.Material != null) EraMaterialPointers.Remove(surface.Dark.Material.Pointer);
        }
    }

    private static void PruneDeadSurfaces()
    {
        TickBuffer.Clear();
        foreach (var pair in Surfaces)
        {
            var s = pair.Value;
            if (s.Model == null || s.Vehicle == null || s.Transform == null || s.Material.Material == null)
                TickBuffer.Add(pair.Key);
        }
        for (int i = 0; i < TickBuffer.Count; i++)
        {
            var key = TickBuffer[i];
            PendingSync.Remove(key);
            if (Surfaces.Remove(key, out var dead)) RemoveSurfacePointers(dead);
        }
    }
}
