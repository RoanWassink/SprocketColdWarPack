using System.Text.Json;
using System.Text.RegularExpressions;

namespace SprocketTacticalAI.Tests;

public static class HookAuditTests
{
    private static readonly (string TypeToken, string MethodToken)[] ExpectedPatches =
    {
        ("VehicleOrderConstruction", "SelectConstructAndApply"),
        ("CommanderAI", "Order"),
        ("CommanderAI", "UpdateFormationTasks"),
        ("DriverAI", "Step"),
        ("CommanderAI", "SlowTick"),
    };

    public static int Run()
    {
        int passed = 0;
        string repoRoot = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", ".."));
        string srcDir = Path.Combine(repoRoot, "src");
        if (!Directory.Exists(srcDir))
            throw new InvalidOperationException("Source directory not found: " + srcDir);

        // 1. Scan all [HarmonyPatch] attributes across src/ to guarantee no hidden/unaudited hooks exist.
        var patchRegex = new Regex(@"\[HarmonyPatch\(\s*typeof\(([^)]+)\)\s*,\s*nameof\(([^)]+)\)", RegexOptions.Compiled);
        var discovered = new List<(string TypeName, string MethodName, string File)>();

        foreach (var file in Directory.GetFiles(srcDir, "*.cs", SearchOption.AllDirectories))
        {
            string text = File.ReadAllText(file);
            foreach (Match m in patchRegex.Matches(text))
            {
                string rawType = m.Groups[1].Value.Trim();
                string rawMethod = m.Groups[2].Value.Trim();
                string shortType = rawType.Contains('.') ? rawType[(rawType.LastIndexOf('.') + 1)..] : rawType;
                string shortMethod = rawMethod.Contains('.') ? rawMethod[(rawMethod.LastIndexOf('.') + 1)..] : rawMethod;
                discovered.Add((shortType, shortMethod, Path.GetFileName(file)));
            }
        }

        if (discovered.Count != ExpectedPatches.Length)
            throw new Exception($"Expected {ExpectedPatches.Length} HarmonyPatch attributes, found {discovered.Count}.");
        passed++;

        foreach (var exp in ExpectedPatches)
        {
            if (!discovered.Any(d => d.TypeName == exp.TypeToken && d.MethodName == exp.MethodToken))
                throw new Exception($"Missing expected patch {exp.TypeToken}.{exp.MethodToken}");
            passed++;
        }

        // 2. Verify ICF == 1 and non-trivial body length (>= 0x30 bytes) in the selected build's dump.
        string dumpPath = Environment.GetEnvironmentVariable("TACTICALAI_NATIVE_DUMP")
            ?? Path.GetFullPath(Path.Combine(repoRoot, "..", "..", "out", "native.json"));
        if (!File.Exists(dumpPath))
            throw new FileNotFoundException("Native methods dump not found for ICF audit", dumpPath);

        string json = File.ReadAllText(dumpPath);
        if (json.Length > 0 && json[0] == '\uFEFF') json = json[1..];

        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement.ValueKind == JsonValueKind.Array
            ? doc.RootElement
            : doc.RootElement.GetProperty("Methods");

        var rvaCounts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var entries = new List<(string Name, string Rva, int Length)>();

        foreach (var el in root.EnumerateArray())
        {
            string name = el.TryGetProperty("Name", out var np) ? (np.GetString() ?? "")
                : el.TryGetProperty("FullName", out var fp) ? (fp.GetString() ?? "") : "";
            string rva = el.TryGetProperty("RVA", out var rp) ? (rp.GetString() ?? "") : "";
            int len = 0;
            if (el.TryGetProperty("Length", out var lp))
            {
                if (lp.ValueKind == JsonValueKind.Number) len = lp.GetInt32();
                else if (lp.ValueKind == JsonValueKind.String)
                {
                    string ls = lp.GetString() ?? "0";
                    len = ls.StartsWith("0x", StringComparison.OrdinalIgnoreCase)
                        ? Convert.ToInt32(ls[2..], 16)
                        : int.Parse(ls);
                }
            }
            if (!string.IsNullOrEmpty(rva))
                rvaCounts[rva] = rvaCounts.TryGetValue(rva, out var c) ? c + 1 : 1;
            entries.Add((name, rva, len));
        }

        foreach (var (typeToken, methodToken) in ExpectedPatches)
        {
            string needle = $"{typeToken}::{methodToken}(";
            var matches = entries.Where(e => e.Name.Contains(needle, StringComparison.Ordinal)).ToList();
            if (matches.Count != 1)
                throw new Exception($"Expected one native method matching {needle} in {dumpPath}, found {matches.Count}");

            foreach (var match in matches)
            {
                int icf = rvaCounts[match.Rva];
                if (icf != 1)
                    throw new Exception($"ICF COLLISION on {match.Name} at {match.Rva}: shared by {icf} methods!");
                if (match.Length < 0x30)
                    throw new Exception($"Tiny native body on {match.Name} at {match.Rva}: Len=0x{match.Length:X}");
                passed++;
            }
        }

        return passed;
    }
}
