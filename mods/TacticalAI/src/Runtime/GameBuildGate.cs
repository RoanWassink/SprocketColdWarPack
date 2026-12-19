using System.Security.Cryptography;

namespace SprocketTacticalAI;

internal static class GameBuildGate
{
    internal static readonly string[] SupportedGameAssemblyHashes =
    {
        "3E58082804D97CF32FFD400E7427E767EF9576D23DB71B2BE96FBB7F825FC17B", // Sprocket 0.2.56.2
        "77FC601748991DC2101435C6B72C7A5A4B3DC3C68429B349C2EFEE711F6D5388", // Sprocket 0.2.56.3 (buildid 26757044)
        "3715839904BBC520C11F1BEB9DCFEDF06CC50ADAA7F5D1D005C21855F462D0F3", // Sprocket 0.2.57.2 (buildid 27481855)
    };

    internal static bool Verify(string gameRootPath, bool trustUnknownBuild, out string computedHash, out string reason)
    {
        computedHash = string.Empty;
        reason = string.Empty;
        try
        {
            var dllPath = Path.Combine(gameRootPath, "GameAssembly.dll");
            if (!File.Exists(dllPath))
            {
                reason = "GameAssembly.dll not found at " + dllPath;
                return false;
            }
            using var stream = File.OpenRead(dllPath);
            using var sha = SHA256.Create();
            computedHash = Convert.ToHexString(sha.ComputeHash(stream));
            if (IsKnownHash(computedHash))
            {
                reason = "qualified GameAssembly " + computedHash[..8];
                return true;
            }
            if (trustUnknownBuild)
            {
                reason = "unknown GameAssembly " + computedHash[..8] + " accepted via TrustUnknownGameBuild";
                return true;
            }
            reason = "unqualified GameAssembly " + computedHash + " (enable Compatibility.TrustUnknownGameBuild in Mod Settings to override)";
            return false;
        }
        catch (Exception ex)
        {
            reason = "failed to hash GameAssembly.dll: " + ex.Message;
            return false;
        }
    }

    internal static bool IsKnownHash(string? sha256Hex) =>
        !string.IsNullOrWhiteSpace(sha256Hex)
        && SupportedGameAssemblyHashes.Any(h => string.Equals(h, sha256Hex.Trim(), StringComparison.OrdinalIgnoreCase));
}
