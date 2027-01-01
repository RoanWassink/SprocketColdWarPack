namespace SprocketCarouselAutoloader;

// Pure lifecycle policy. A native ignition spends the current Play supply exactly once.
internal sealed class CarouselDamagePolicy
{
    internal bool Ignited { get; private set; }
    // A destroyed basket stops emitting HealthChanged. The rounds still
    // exist. Only consider a new damage request that lost no further HP.
    internal static float RemainingAmmoDamage(float requested,float applied,float current,float maximum) =>
        applied==0 && current==0 && float.IsFinite(requested) && requested<0 &&
        float.IsFinite(maximum) && maximum>0 ? Math.Min(-requested,maximum) : 0;
    internal bool ShouldApply(int remaining, float maximumHealth, float damage) =>
        !Ignited && remaining > 0 && float.IsFinite(maximumHealth) && maximumHealth > 0 &&
        float.IsFinite(damage) && damage > 0;
    internal bool CommitIgnition(int remaining)
    {
        if (Ignited || remaining <= 0) return false;
        Ignited = true;
        return true;
    }
    internal void ResetForNewPlay() => Ignited = false;
}
