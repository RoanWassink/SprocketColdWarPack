using Il2CppInterop.Runtime;
using Sprocket.Vehicles.Cannons;
using Sprocket.WeaponFramework;
using UnityEngine;
using UnityEngine.Events;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine.Rendering.HighDefinition;
using Object = UnityEngine.Object;

namespace SprocketExpandedBallistics;

// Visual only: a sealed launch canister on the launcher cradle while the native
// chamber is Loaded; gone while empty or reloading. No collider, mass or crew.
// The canister is NOT parented under the native barrel: firing clones parts of
// that hierarchy (ejection), which duplicated it onto the hull. It follows the
// muzzle frame just before rendering instead, and is an ordinary scene object.
internal static class AtgmLoadedRoundVisual
{
    private sealed record Round(Cannon Cannon, GameObject Root, Transform Barrel, Vector3 Muzzle, Mesh Mesh);
    private static readonly Dictionary<IntPtr, Round> rounds = new();
    private static Material[]? finishes;
    private static int warnings;

    private static Material Paint(string name, Color color, float smooth, float metal=0)
    {
        var m = new Material(Shader.Find("HDRP/Lit") ?? throw new InvalidOperationException("HDRP/Lit unavailable")) { name = name, hideFlags = HideFlags.HideAndDontSave };
        m.SetColor("_BaseColor", color); m.SetFloat("_Smoothness", smooth); m.SetFloat("_Metallic", metal); HDMaterial.ValidateMaterial(m); return m;
    }

    internal static void Build(Cannon cannon, CannonBarrelModel barrel, float tubeLength)
    {
        Remove(cannon.Pointer);
        finishes ??= new[]
        {
            Paint("Graphite enamel", new Color(.22f,.24f,.26f,1), .39f,.27f),
            Paint("Brushed steel", new Color(.48f,.5f,.51f,1), .55f,.76f),
            Paint("Rubber", new Color(.085f,.085f,.09f,1), .24f),
            Paint("Amber", new Color(.93f,.58f,.13f,1), .36f),
            Paint("Stencil", new Color(.79f,.79f,.72f,1), .28f)
        };
        var shape = new AtgmCanister(cannon.Blueprint.Caliber, tubeLength);
        Install();
        var root = new GameObject("ATGM launch canister") { layer = barrel.gameObject.layer };
        var mesh = new Mesh { name="ATGM sealed round", hideFlags=HideFlags.HideAndDontSave };
        try
        {
            Follow(root.transform, barrel.transform, barrel.FireLocalPosition);
            mesh.vertices = shape.Points.Select(v => new Vector3(v.X,v.Y,v.Z)).ToArray();
            mesh.subMeshCount = shape.Faces.Length;
            for (int i=0; i<shape.Faces.Length; i++) mesh.SetTriangles(shape.Faces[i].ToArray(),i);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            root.AddComponent<MeshFilter>().sharedMesh = mesh;
            root.AddComponent<MeshRenderer>().sharedMaterials = new Il2CppReferenceArray<Material>(finishes);
            root.SetActive(Loaded(cannon));
            rounds[cannon.Pointer] = new(cannon, root, barrel.transform, barrel.FireLocalPosition, mesh);
        }
        catch
        {
            Object.Destroy(root);
            Object.Destroy(mesh);
            throw;
        }
    }

    // Editor (no live weapon) shows a loaded launcher; in battle follow the chamber.
    private static bool Loaded(Cannon cannon)
    {
        var weapon = cannon.Behaviour?.TryCast<WeaponBehaviour>();
        if (weapon == null) return true;
        return weapon.Functioning && weapon.LoadState.ToString() == "Loaded";
    }

    internal static void Update()
    {
        if (rounds.Count == 0) return;
        foreach (var pair in rounds.ToArray())
        {
            try
            {
                var round = pair.Value;
                if (round.Root == null || round.Barrel == null || round.Cannon == null || round.Cannon.WasCollected) { Remove(pair.Key); continue; }
                var loaded = Loaded(round.Cannon);
                if (round.Root.activeSelf != loaded) round.Root.SetActive(loaded);
            }
            catch (Exception ex)
            {
                Remove(pair.Key);
                if (warnings++ < 3) Plugin.ModLog.LogWarning("[ATGM launcher] Loaded round visual: " + ex.Message);
            }
        }
    }

    private static bool installed;
    private static void Install()
    {
        if (installed) return;
        installed = true;
        Application.add_onBeforeRender(DelegateSupport.ConvertDelegate<UnityAction>((Action)BeforeRender));
    }

    private static void Follow(Transform root, Transform barrel, Vector3 muzzle)
    {
        root.SetPositionAndRotation(barrel.TransformPoint(muzzle), barrel.rotation);
    }

    // After all native animation (traverse, elevation, recoil) for this frame.
    private static void BeforeRender()
    {
        if (rounds.Count == 0) return;
        foreach (var pair in rounds.ToArray())
        {
            try
            {
                var round = pair.Value;
                if (round.Root == null || round.Barrel == null) { Remove(pair.Key); continue; }
                if (round.Root.activeSelf) Follow(round.Root.transform, round.Barrel, round.Muzzle);
            }
            catch { Remove(pair.Key); }
        }
    }

    internal static void Remove(IntPtr cannon)
    {
        if (!rounds.Remove(cannon, out var round)) return;
        if (round.Mesh != null) Object.Destroy(round.Mesh);
        if (round.Root != null) Object.Destroy(round.Root);
    }

    internal static void Clear()
    {
        foreach (var key in rounds.Keys.ToArray()) Remove(key);
        if (finishes != null) foreach (var m in finishes) if (m != null) Object.Destroy(m);
        finishes = null;
    }
}
