using Sprocket.Vehicles.Cannons;
using UnityEngine;

namespace SprocketExpandedBallistics;

internal static partial class RuntimeAtgmTrail
{
    [ThreadStatic] private static IntPtr vented;

    // Publish only the distance during this FireInternal call. Visual Effects
    // uses the same world pose as the actual muzzle flash, including on slopes.
    internal static void Vent(Cannon cannon)
    {
        if(!OnVisualThread)return;
        try
        {
            vented=cannon.Behaviour.Pointer;
            float length=cannon.Blueprint.BoreLength*.001f;
            if(length<=0)return;
            if(cannon.Barrel?.TryCast<CannonBarrelModel>() is {} barrel&&
               cannon.breechModel?.TryCast<CannonBreech>() is {} breech)
            {
                var muzzle=barrel.transform.TransformPoint(barrel.FireLocalPosition);
                var distance=MathF.Abs(Vector3.Dot(breech.LoadPosition-muzzle,barrel.transform.forward));
                if(distance>length*.7f&&distance<length*1.6f)length=distance;
            }
            BallisticsEffectApi.CurrentRearVentDistance=length;
        }
        catch(Exception ex){Plugin.ModLog.LogWarning("[Recoilless] Rear vent unavailable. "+ex.Message);}
    }
}
