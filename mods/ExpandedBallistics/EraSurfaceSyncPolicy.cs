using System;

namespace SprocketExpandedBallistics;

internal readonly record struct EraPaintSnapshot(
    bool HasPaintProperties,
    float PaintCondition,
    nint PaintTextureId,
    float TintR,
    float TintG,
    float TintB,
    float TintA)
{
    internal bool IsPainted => HasPaintProperties && PaintCondition >= 0f;
}

internal enum EraSyncStepResult
{
    KeepWaiting,
    RepaintNow,
    Complete,
}

/// <summary>
/// Pure state decisions for keeping placeable ERA paint synchronized with the vehicle exterior camo across reloads.
/// </summary>
internal static class EraSurfaceSyncPolicy
{
    internal const int DefaultMaxChecks = 120;
    internal const int DefaultSettleRequired = 12;

    /// <summary>
    /// Calling <c>VehicleMaterialPainter.Process(material, transform)</c> clears <c>requiresProcess</c> inside Sprocket.
    /// Preserve the pending vehicle-wide repaint whenever a repaint was already queued, the material just came out unpainted,
    /// or the vehicle load task is still running.
    /// </summary>
    internal static bool ShouldPreservePending(bool hadPendingBeforeProcess, EraPaintSnapshot currentState, bool vehicleIsLoading) =>
        hadPendingBeforeProcess || !currentState.IsPainted || vehicleIsLoading;

    internal static bool NeedsSync(EraPaintSnapshot eraState, EraPaintSnapshot? referenceExterior)
    {
        if (!eraState.HasPaintProperties) return false;
        if (referenceExterior is not { HasPaintProperties: true } refState) return false;

        if (refState.IsPainted && !eraState.IsPainted) return true;

        if (refState.IsPainted && eraState.IsPainted)
        {
            if (refState.PaintTextureId != 0 && eraState.PaintTextureId != refState.PaintTextureId) return true;
            if (MathF.Abs(eraState.PaintCondition - refState.PaintCondition) > 0.02f) return true;
            if (MathF.Abs(eraState.TintR - refState.TintR) > 0.02f ||
                MathF.Abs(eraState.TintG - refState.TintG) > 0.02f ||
                MathF.Abs(eraState.TintB - refState.TintB) > 0.02f)
                return true;
        }

        return false;
    }

    internal static EraSyncStepResult EvaluatePending(
        EraPaintSnapshot eraState,
        EraPaintSnapshot? referenceExterior,
        bool vehicleIsLoading,
        int checksDone,
        int settledChecks,
        int maxChecks = DefaultMaxChecks,
        int settleRequired = DefaultSettleRequired)
    {
        if (checksDone >= maxChecks) return EraSyncStepResult.Complete;
        if (NeedsSync(eraState, referenceExterior)) return EraSyncStepResult.RepaintNow;
        if (!vehicleIsLoading && settledChecks >= settleRequired) return EraSyncStepResult.Complete;
        return EraSyncStepResult.KeepWaiting;
    }
}
