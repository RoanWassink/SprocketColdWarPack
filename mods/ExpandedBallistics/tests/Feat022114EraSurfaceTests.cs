using System.Text.RegularExpressions;

namespace SprocketExpandedBallistics;

internal static class Feat022114EraSurfaceTests
{
    internal static void Run(Action<bool, string> check)
    {
        // 1. Determinism & size validation
        var mapsA = EraSurfaceTextureData.Generate(128, 22114);
        var mapsB = EraSurfaceTextureData.Generate(128, 22114);
        check(mapsA.Size == 128 && mapsA.BaseColourRgba.Length == 128 * 128 * 4, "generated array length matches 4*size^2");
        check(mapsA.BaseColourRgba.SequenceEqual(mapsB.BaseColourRgba)
           && mapsA.ArmRgba.SequenceEqual(mapsB.ArmRgba)
           && mapsA.NormalRgba.SequenceEqual(mapsB.NormalRgba)
           && mapsA.DpmRgba.SequenceEqual(mapsB.DpmRgba), "procedural texture generation is deterministic");

        foreach (int badSize in new[] { 0, -64, 15, 300, 2048 })
        {
            bool threw = false;
            try { EraSurfaceTextureData.Generate(badSize); }
            catch (ArgumentOutOfRangeException) { threw = true; }
            check(threw, $"reject invalid size {badSize}");
        }

        // 2. Full 512x512 production maps quality, seamlessness, and PBR channels
        var full = EraSurfaceTextureData.Generate();
        check(full.Size == 512, "default size is 512");

        CheckSeamless(full.BaseColourRgba, full.Size, 6.0, "base", check);
        CheckSeamless(full.ArmRgba, full.Size, 6.0, "arm", check);
        CheckSeamless(full.NormalRgba, full.Size, 18.0, "normal", check);
        CheckSeamless(full.DpmRgba, full.Size, 6.0, "dpm", check);

        // BaseColour: clean satin army-green / olive-drab ERA paint (Kontakt-1 style: G > R > B)
        double lumSum = 0;
        double lumSq = 0;
        double rSum = 0, gSum = 0, bSum = 0;
        byte maxBase = 0;
        byte minBase = 255;
        int nPx = full.Size * full.Size;
        for (int i = 0; i < nPx; i++)
        {
            int p = i * 4;
            byte r = full.BaseColourRgba[p];
            byte g = full.BaseColourRgba[p + 1];
            byte b = full.BaseColourRgba[p + 2];
            byte a = full.BaseColourRgba[p + 3];
            if (a != 255) { check(false, "base alpha must be 255"); break; }
            rSum += r;
            gSum += g;
            bSum += b;
            byte hi = Math.Max(r, Math.Max(g, b));
            byte lo = Math.Min(r, Math.Min(g, b));
            if (hi > maxBase) maxBase = hi;
            if (lo < minBase) minBase = lo;
            double lum = (0.2126 * r + 0.7152 * g + 0.0722 * b) / 255.0;
            lumSum += lum;
            lumSq += lum * lum;
        }
        double meanR = rSum / nPx;
        double meanG = gSum / nPx;
        double meanB = bSum / nPx;
        double meanLum = lumSum / nPx;
        double stdLum = Math.Sqrt(Math.Max(0, lumSq / nPx - meanLum * meanLum));
        check(meanR is >= 88 and <= 112 && meanG is >= 94 and <= 118 && meanB is >= 60 and <= 84,
            $"unpainted ERA base is army green RGB=({meanR:F1},{meanG:F1},{meanB:F1})");
        check(meanG > meanR && meanR > meanB && (meanG - meanB) >= 24.0,
            $"unpainted ERA base has distinct olive-green hue (G-R={meanG - meanR:F1}, G-B={meanG - meanB:F1})");
        check(meanLum is >= 0.34 and <= 0.46, $"unpainted ERA base luminance matches satin olive paint ({meanLum:F3})");
        check(maxBase <= 140 && minBase >= 48, $"unpainted ERA base stays clean & non-crushed ([{minBase}..{maxBase}])");
        check(stdLum is >= 0.004 and <= 0.025, $"unpainted ERA base has subtle smooth tonal grain (std={stdLum:F4})");

        // ARM: AO [230..255], Roughness [100..155] (satin paint), Metallic [10..40] (dielectric paint over steel)
        byte minAo = 255, maxAo = 0, minRough = 255, maxRough = 0, minMet = 255, maxMet = 0;
        for (int i = 0; i < nPx; i++)
        {
            int p = i * 4;
            byte ao = full.ArmRgba[p];
            byte rough = full.ArmRgba[p + 1];
            byte met = full.ArmRgba[p + 2];
            if (ao < minAo) minAo = ao; if (ao > maxAo) maxAo = ao;
            if (rough < minRough) minRough = rough; if (rough > maxRough) maxRough = rough;
            if (met < minMet) minMet = met; if (met > maxMet) maxMet = met;
        }
        check(minAo >= 230 && maxAo <= 255 && maxAo - minAo >= 4, $"ARM.r AO range & smoothness ([{minAo}..{maxAo}])");
        check(minRough >= 100 && maxRough <= 155 && maxRough - minRough >= 10, $"ARM.g satin Roughness range ([{minRough}..{maxRough}])");
        check(minMet >= 10 && maxMet <= 40 && maxMet - minMet >= 4, $"ARM.b low painted Metallic range ([{minMet}..{maxMet}])");

        // NormalMap: unit vectors, Z > 0.94, subtle painted steel micro-relief
        double maxLenErr = 0;
        double minNz = 1.0;
        double maxNxy = 0.0;
        for (int i = 0; i < nPx; i++)
        {
            int p = i * 4;
            double nx = (full.NormalRgba[p] / 255.0) * 2.0 - 1.0;
            double ny = (full.NormalRgba[p + 1] / 255.0) * 2.0 - 1.0;
            double nz = (full.NormalRgba[p + 2] / 255.0) * 2.0 - 1.0;
            double len = Math.Sqrt(nx * nx + ny * ny + nz * nz);
            double err = Math.Abs(len - 1.0);
            if (err > maxLenErr) maxLenErr = err;
            if (nz < minNz) minNz = nz;
            maxNxy = Math.Max(maxNxy, Math.Max(Math.Abs(nx), Math.Abs(ny)));
        }
        check(maxLenErr < 0.03, $"normal vectors remain unit-length (maxErr={maxLenErr:F4})");
        check(minNz >= 0.94 && maxNxy >= 0.015 && maxNxy <= 0.25, $"normal map has subtle painted relief (minNz={minNz:F3}, maxNxy={maxNxy:F3})");

        // DPM: light dirt, subtle wear, and clean high paint-weight for chosen camo
        byte minDirt = 255, maxDirt = 0, minWear = 255, maxWear = 0, minMask = 255, maxMask = 0;
        double minFullPaintWeight = 1.0;
        double minWornPaintWeight = 1.0;
        for (int i = 0; i < nPx; i++)
        {
            int p = i * 4;
            byte dirt = full.DpmRgba[p];
            byte wear = full.DpmRgba[p + 1];
            byte mask = full.DpmRgba[p + 2];
            if (dirt < minDirt) minDirt = dirt; if (dirt > maxDirt) maxDirt = dirt;
            if (wear < minWear) minWear = wear; if (wear > maxWear) maxWear = wear;
            if (mask < minMask) minMask = mask; if (mask > maxMask) maxMask = mask;

            double gNorm = wear / 255.0;
            double bNorm = mask / 255.0;
            double wFull = bNorm * (1.0 - Math.Clamp(3.0 * (gNorm - 1.0), 0.0, 1.0));
            double wWorn = bNorm * (1.0 - Math.Clamp(3.0 * (gNorm - 0.05), 0.0, 1.0));
            if (wFull < minFullPaintWeight) minFullPaintWeight = wFull;
            if (wWorn < minWornPaintWeight) minWornPaintWeight = wWorn;
        }
        check(minDirt >= 12 && maxDirt <= 65 && maxDirt - minDirt >= 12, $"DPM.r light dirt variation ([{minDirt}..{maxDirt}])");
        check(minWear >= 2 && maxWear <= 50 && maxWear - minWear >= 10, $"DPM.g wear threshold variation ([{minWear}..{maxWear}])");
        check(minMask >= 235 && maxMask <= 253 && maxMask - minMask >= 4, $"DPM.b paint weight stays high & clean ([{minMask}..{maxMask}])");
        check(minFullPaintWeight >= 0.92, $"fresh camo keeps high coverage everywhere (minWeight={minFullPaintWeight:F3})");
        check(minWornPaintWeight < minFullPaintWeight - 0.08, $"lowered paint condition reveals army-green base through wear ({minWornPaintWeight:F3})");

        // 3. Dark trim maps
        var dark = EraSurfaceTextureData.GenerateDarkTrimMaps();
        check(dark.Size == 128 && dark.BaseColourRgba[0] < 35 && dark.ArmRgba[1] > 190 && dark.ArmRgba[2] == 0 && dark.DpmRgba[2] == 0,
            "Composite dark trim maps are textured dark non-metallic unpainted rubber");

        // 4. Reload paint sync policy
        var unpainted = new EraPaintSnapshot(true, -1f, 0, 1f, 1f, 1f, 1f);
        var paintedTexA = new EraPaintSnapshot(true, 1f, 1001, 0.42f, 0.46f, 0.36f, 1f);
        var paintedTexB = new EraPaintSnapshot(true, 1f, 2002, 0.42f, 0.46f, 0.36f, 1f);
        var paintedNoTex = new EraPaintSnapshot(true, 1f, 0, 0.42f, 0.46f, 0.36f, 1f);
        var paintedLowCond = new EraPaintSnapshot(true, 0.45f, 1001, 0.42f, 0.46f, 0.36f, 1f);
        var customShader = new EraPaintSnapshot(false, -1f, 0, 1f, 1f, 1f, 1f);

        check(EraSurfaceSyncPolicy.ShouldPreservePending(true, paintedTexA, false), "preserve pending when hadPending=true");
        check(EraSurfaceSyncPolicy.ShouldPreservePending(false, unpainted, false), "preserve pending when material processed unpainted (-1)");
        check(EraSurfaceSyncPolicy.ShouldPreservePending(false, paintedTexA, true), "preserve pending while vehicle load task is active");
        check(!EraSurfaceSyncPolicy.ShouldPreservePending(false, paintedTexA, false), "allow clearing pending only when already painted and idle");

        check(EraSurfaceSyncPolicy.NeedsSync(unpainted, paintedTexA), "reload bug: unpainted ERA against painted exterior triggers sync");
        check(EraSurfaceSyncPolicy.NeedsSync(paintedNoTex, paintedTexA), "late async camo texture triggers sync");
        check(EraSurfaceSyncPolicy.NeedsSync(paintedTexA, paintedTexB), "swapped camo texture triggers sync");
        check(EraSurfaceSyncPolicy.NeedsSync(paintedLowCond, paintedTexA), "paint condition mismatch triggers sync");
        check(EraSurfaceSyncPolicy.NeedsSync(paintedTexA with { TintR = 0.8f }, paintedTexA), "tint mismatch triggers sync");
        check(!EraSurfaceSyncPolicy.NeedsSync(paintedTexA, paintedTexA), "matched ERA needs no sync");
        check(!EraSurfaceSyncPolicy.NeedsSync(unpainted, unpainted), "truly unpainted tank leaves ERA unpainted");
        check(!EraSurfaceSyncPolicy.NeedsSync(customShader, paintedTexA), "custom shader never forced into sync");

        check(EraSurfaceSyncPolicy.EvaluatePending(unpainted, paintedTexA, false, 0, 0) == EraSyncStepResult.RepaintNow, "step repaints immediately on mismatch");
        check(EraSurfaceSyncPolicy.EvaluatePending(paintedTexA, paintedTexA, true, 5, 5) == EraSyncStepResult.KeepWaiting, "step waits while loading");
        check(EraSurfaceSyncPolicy.EvaluatePending(paintedTexA, paintedTexA, false, 5, 4) == EraSyncStepResult.KeepWaiting, "step waits until settled checks reached");
        check(EraSurfaceSyncPolicy.EvaluatePending(paintedTexA, paintedTexA, false, 15, 12) == EraSyncStepResult.Complete, "step completes once idle & settled");
        check(EraSurfaceSyncPolicy.EvaluatePending(unpainted, paintedTexA, true, 120, 0) == EraSyncStepResult.Complete, "step terminates cleanly at maxChecks bound");

        // 5. Source & Harmony hook budget contracts (0 new hooks)
        string root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../"));
        string surfaceSrc = File.ReadAllText(Path.Combine(root, "Material/EraSurface.cs"));
        string reliktSrc = File.ReadAllText(Path.Combine(root, "Material/ReliktPrototype.cs"));
        string featureSrc = File.ReadAllText(Path.Combine(root, "Material/MaterialFeature.cs"));

        check(!surfaceSrc.Contains("NeutralMap(\"ERA base\",Color.white"), "1x1 Color.white placeholder removed from EraSurface");
        check(surfaceSrc.Contains("EraSurfaceTextureData.Generate()"), "EraSurface uses procedural rolled-steel texture generator");
        check(surfaceSrc.Contains("ShouldPreservePending") && surfaceSrc.Contains("MarkMaterialModified"), "EraSurface preserves requiresProcess after Process");
        check(surfaceSrc.Contains("internal static void OnVehicleBuilt") && surfaceSrc.Contains("internal static void TickPending") && surfaceSrc.Contains("internal static void Clear"),
            "EraSurface exposes build/tick reconciliation and Unload cleanup");
        check(reliktSrc.Contains("EraSurface.TickPending();"), "ReliktPrototype.DeferredTick calls EraSurface.TickPending");
        check(featureSrc.Contains("EraSurface.OnVehicleBuilt(__instance);") && featureSrc.Contains("EraSurface.Clear();"),
            "MaterialFeature wires OnVehicleBuilt and Clear");

        int harmonyPatches = 0, rangePatches = 0;
        foreach (string cs in Directory.GetFiles(root, "*.cs", SearchOption.AllDirectories))
        {
            string rel = Path.GetRelativePath(root, cs).Replace('\\', '/');
            if (rel.StartsWith("tests/") || rel.StartsWith("work/") || rel.StartsWith("outputs/") || rel.StartsWith("tools/") || rel.StartsWith("obj/") || rel.StartsWith("bin/"))
                continue;
            int count = Regex.Matches(File.ReadAllText(cs), @"\[HarmonyPatch\b").Count;
            if (rel == "RuntimeSandboxRange.cs") rangePatches += count;
            else harmonyPatches += count;
        }
        check(harmonyPatches == 48, $"non-range Harmony patch count stays at 48 (actual={harmonyPatches})");
        check(rangePatches == 3, "flat range only patches spawn, reset and mission exit");
    }

    private static void CheckSeamless(byte[] rgba, int size, double maxAvgDiff, string label, Action<bool, string> check)
    {
        double hDiff = 0;
        double vDiff = 0;
        for (int i = 0; i < size; i++)
        {
            int left = (i * size) * 4;
            int right = (i * size + size - 1) * 4;
            int top = i * 4;
            int bottom = ((size - 1) * size + i) * 4;
            for (int c = 0; c < 3; c++)
            {
                hDiff += Math.Abs(rgba[left + c] - rgba[right + c]);
                vDiff += Math.Abs(rgba[top + c] - rgba[bottom + c]);
            }
        }
        double avgH = hDiff / (size * 3.0);
        double avgV = vDiff / (size * 3.0);
        check(avgH <= maxAvgDiff && avgV <= maxAvgDiff, $"{label} seams wrap continuously (avgH={avgH:F2}, avgV={avgV:F2})");
    }
}
