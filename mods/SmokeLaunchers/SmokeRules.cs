namespace SprocketSmokeLaunchers;
// Game-independent state: spending is monotonic, including repeated model builds,
// toggles, physics transitions and old-state loads into a live instance.
public sealed class AmmoState
{
    public bool Spent { get; private set; }
    public bool TrySpend() { if (Spent) return false; Spent = true; return true; }
    public string Save() => Spent ? "1:1" : "1:0";
    public void Load(string? value)
    {
        if (value == null) return; // old/new definition without addon state
        // Unknown/corrupt state fails closed; never turn it into free ammunition.
        Spent |= value != "1:0";
    }
}
public static class SmokeRules
{
    public const int Tubes = 3, MaxClouds = 48, PuffsPerCloud = 16, MaxBanks = 128;
    public const int MaxVolleyBanks = MaxClouds / Tubes;
    public const float Speed = 15, CloudSeconds = 25, MaxFlight = 10, CenterHeight = 2.2f;
    public const float VentTop = .56f; // relative to the centre, in grenade diameters
    public const float BankMass = 18, BankCost = 120, PuffSize = 6.5f;
    public static float Azimuth(int tube)
    {
        if (tube < 0 || tube >= Tubes) throw new ArgumentOutOfRangeException(nameof(tube));
        return TriLauncherGeometry.Azimuth(tube);
    }
    public static bool Fits(int shots, int free) => shots > 0 && shots <= MaxClouds && shots <= free;
    // Legacy reflection contract for Tactical AI.
    public static bool CanVolley(int banks, int freeClouds) => banks > 0 && banks <= MaxVolleyBanks && Fits(banks * Tubes,freeClouds);
    public static float Opacity(float age) => !float.IsFinite(age) || age < 0 ? 0 : Math.Clamp(age / .8f, 0, 1) * Math.Clamp((CloudSeconds - age) / 5, 0, 1);
    // The control scene can be absent while the photo camera takes over.
    // Only the combat observer ends the session. A hidden HUD stops the clock.
    public static bool Advance(bool control,bool photo,bool unpaused) => control && !photo && unpaused;
    public static bool HoldCombat(bool photo,bool control,bool inEditor,float sinceControl) =>
        !inEditor && (photo || (!control && sinceControl < .6f));
}
