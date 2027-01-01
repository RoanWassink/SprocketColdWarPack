using HarmonyLib;
using Sprocket.Placements;
using Sprocket.VehicleDesigner.Operations.Place;
using UnityEngine;

namespace SprocketSmokeLaunchers;

// The native operation owns picking, snapping, the attachment and the undo
// record. Only correct the preview's twist after it has resolved the hit.
[HarmonyPatch(typeof(PlaceOperation),nameof(PlaceOperation.ApplyFreePlaceOperation),
    new[]{typeof(Placement),typeof(Placement),typeof(bool),typeof(Ray)})]
internal static class BankPlacement
{
    private static bool reported;
    [HarmonyPostfix]
    private static void Postfix(PlaceOperation __instance,Placement __0,Placement __1)
    {
        try
        {
            if(__0==null || __0.orientationMode!=OrientationMode.UpFaceNormal || __0.parent==null) return;
            var obj=__instance.target?.Object;
            if(obj==null || obj.GUID!=Runtime.PartGuid || !obj.HasTag(Runtime.Tag)) return;
            var target=obj.VehicleTransform;
            if(target==null) return;
            var n=__0.rotation*Vector3.up;
            var parent=__0.parent.Rotation;
            var q=Launcher.MountRotation(new(parent.x,parent.y,parent.z,parent.w),new(n.x,n.y,n.z),__0.manualRotation);
            if(!float.IsFinite(q.LengthSquared())) return;
            var rotation=new Quaternion(q.X,q.Y,q.Z,q.W);
            __0.rotation=rotation;
            target.Rotation=rotation;
            if(__0.mirrorEnabled && __1!=null && target.Mirror is { } mirror && mirror!=null)
            {
                __instance.placementInfo.ApplyMirror();
                mirror.Rotation=__1.rotation;
            }
            if(!reported)
            {
                reported=true;
                Plugin.Instance.Log.LogInfo("[Smoke] Surface-aligned bank preview active.");
            }
        }
        catch(Exception ex) { Runtime.Warn("Bank surface alignment",ex); }
    }
}
