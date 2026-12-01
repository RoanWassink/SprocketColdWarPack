using System;

namespace SprocketExpandedBallistics;

/// <summary>
/// Deterministic, seamlessly tileable army-green painted steel PBR texture generator for placeable ERA and composite modules.
/// Channel layout follows Sprocket's <c>VehicleLit</c> shader: BaseColour (sRGB), ARM (R=AO, G=Roughness, B=Metallic),
/// NormalMap (OpenGL tangent-space), and DPM (R=Dirt, G=Wear threshold, B=Paint mask weight).
/// </summary>
internal static class EraSurfaceTextureData
{
    internal const int DefaultSize = 512;

    internal readonly record struct EraSurfaceMaps(
        int Size,
        byte[] BaseColourRgba,
        byte[] ArmRgba,
        byte[] NormalRgba,
        byte[] DpmRgba);

    internal static EraSurfaceMaps Generate(int size = DefaultSize, int seed = 22120)
    {
        ValidateSize(size);
        int count = size * size;
        var height = new float[count];
        var baseRgba = new byte[count * 4];
        var armRgba = new byte[count * 4];
        var normalRgba = new byte[count * 4];
        var dpmRgba = new byte[count * 4];

        var macroBuf = new float[count];
        var medBuf = new float[count];
        var grainBuf = new float[count];
        var fineBuf = new float[count];

        // Pass 1: periodic multi-scale height and material signals for clean satin-painted military steel
        uint uSeed = (uint)seed;
        for (int y = 0; y < size; y++)
        {
            float v = (float)y / size;
            int row = y * size;
            for (int x = 0; x < size; x++)
            {
                float u = (float)x / size;
                int idx = row + x;

                float macro = 0.62f * PeriodicNoise(u, v, 3, 3, uSeed ^ 0x11A3u)
                            + 0.38f * PeriodicNoise(u, v, 7, 7, uSeed ^ 0x29F1u);

                float med = 0.58f * PeriodicNoise(u, v, 13, 13, uSeed ^ 0x3D07u)
                          + 0.42f * PeriodicNoise(u, v, 29, 29, uSeed ^ 0x4E5Bu);

                // Subtle fine paint orange-peel / rolled-sheet micro-grain
                float brushMain = 0.58f * PeriodicNoise(u, v, 17, 79, uSeed ^ 0x5B2Du)
                                + 0.42f * PeriodicNoise(u, v, 31, 149, uSeed ^ 0x67C9u);
                float brushCross = PeriodicNoise(u, v, 73, 23, uSeed ^ 0x71E3u);
                float grain = 0.72f * brushMain + 0.28f * brushCross;

                float fine = 0.55f * PeriodicNoise(u, v, 97, 97, uSeed ^ 0x8941u)
                           + 0.45f * PeriodicNoise(u, v, 193, 193, uSeed ^ 0x9AD7u);

                macroBuf[idx] = macro;
                medBuf[idx] = med;
                grainBuf[idx] = grain;
                fineBuf[idx] = fine;

                height[idx] = 0.50f
                            + (macro - 0.5f) * 0.08f
                            + (med - 0.5f) * 0.14f
                            + (grain - 0.5f) * 0.20f
                            + (fine - 0.5f) * 0.18f;
            }
        }

        // Pass 2: encode BaseColour, ARM, Normal, and DPM from cohesive signals
        const float normalStrength = 0.42f;
        for (int y = 0; y < size; y++)
        {
            int yPrev = (y - 1 + size) % size;
            int yNext = (y + 1) % size;
            int row = y * size;
            int rowPrev = yPrev * size;
            int rowNext = yNext * size;

            for (int x = 0; x < size; x++)
            {
                int xPrev = (x - 1 + size) % size;
                int xNext = (x + 1) % size;
                int idx = row + x;
                int p = idx * 4;

                float macro = macroBuf[idx];
                float med = medBuf[idx];
                float grain = grainBuf[idx];
                float fine = fineBuf[idx];

                // Clean satin army-green / olive-drab ERA paint (Kontakt-1 4BO olive: ~RGB 98, 104, 70)
                float shade = (macro - 0.5f) * 6.5f
                            + (med - 0.5f) * 4.5f
                            + (grain - 0.5f) * 3.5f
                            + (fine - 0.5f) * 2.5f;

                float warmShift = (macro - 0.5f) * 2.5f;
                byte rBase = ToByte(98f + shade + warmShift, 78, 122);
                byte gBase = ToByte(104f + shade + warmShift * 0.4f, 84, 128);
                byte bBase = ToByte(70f + shade - warmShift * 0.4f, 52, 92);

                baseRgba[p + 0] = rBase;
                baseRgba[p + 1] = gBase;
                baseRgba[p + 2] = bBase;
                baseRgba[p + 3] = 255;

                // ARM: R = AO (0.94..1.00), G = Roughness (0.42..0.56 satin paint), B = Metallic (0.05..0.12 painted dielectric)
                float ao = 0.980f - (0.5f - med) * 0.025f - (0.5f - fine) * 0.015f;
                float roughness = 0.485f + (macro - 0.5f) * 0.060f - (grain - 0.5f) * 0.045f + (fine - 0.5f) * 0.030f;
                float metallic = 0.080f + (grain - 0.5f) * 0.030f + (fine - 0.5f) * 0.015f;

                armRgba[p + 0] = ToByte(ao * 255f, 236, 255);
                armRgba[p + 1] = ToByte(roughness * 255f, 104, 146);
                armRgba[p + 2] = ToByte(metallic * 255f, 12, 34);
                armRgba[p + 3] = 255;

                // NormalMap: subtle satin-painted sheet steel micro-relief on seamlessly wrapped height field
                float dhdx = (height[row + xNext] - height[row + xPrev]) * normalStrength;
                float dhdy = (height[rowNext + x] - height[rowPrev + x]) * normalStrength;
                float nx = -dhdx;
                float ny = -dhdy;
                float nz = 1.0f;
                float invLen = 1.0f / MathF.Sqrt(nx * nx + ny * ny + nz * nz);
                nx *= invLen;
                ny *= invLen;
                nz *= invLen;

                normalRgba[p + 0] = ToByte((nx * 0.5f + 0.5f) * 255f, 0, 255);
                normalRgba[p + 1] = ToByte((ny * 0.5f + 0.5f) * 255f, 0, 255);
                normalRgba[p + 2] = ToByte((nz * 0.5f + 0.5f) * 255f, 128, 255);
                normalRgba[p + 3] = 255;

                // DPM: R = light dirt (0.06..0.22), G = subtle wear threshold (0.02..0.16), B = high paint mask (0.94..0.99)
                float dirt = 0.12f + (macro - 0.5f) * 0.08f + (med - 0.5f) * 0.05f;
                float wear = 0.07f + (med - 0.5f) * 0.07f + (fine - 0.5f) * 0.04f;
                float paintMask = 0.965f + (macro - 0.5f) * 0.025f + (grain - 0.5f) * 0.015f;

                dpmRgba[p + 0] = ToByte(dirt * 255f, 14, 58);
                dpmRgba[p + 1] = ToByte(wear * 255f, 4, 44);
                dpmRgba[p + 2] = ToByte(paintMask * 255f, 238, 252);
                dpmRgba[p + 3] = 255;
            }
        }

        return new EraSurfaceMaps(size, baseRgba, armRgba, normalRgba, dpmRgba);
    }

    internal static EraSurfaceMaps GenerateDarkTrimMaps(int size = 128, int seed = 22115)
    {
        ValidateSize(size);
        int count = size * size;
        var height = new float[count];
        var baseRgba = new byte[count * 4];
        var armRgba = new byte[count * 4];
        var normalRgba = new byte[count * 4];
        var dpmRgba = new byte[count * 4];
        uint uSeed = (uint)seed;

        for (int y = 0; y < size; y++)
        {
            float v = (float)y / size;
            int row = y * size;
            for (int x = 0; x < size; x++)
            {
                float u = (float)x / size;
                int idx = row + x;
                float rubberGrain = 0.55f * PeriodicNoise(u, v, 32, 32, uSeed ^ 0x1337u)
                                  + 0.45f * PeriodicNoise(u, v, 64, 64, uSeed ^ 0x7331u);
                height[idx] = rubberGrain;

                byte c = ToByte(15f + (rubberGrain - 0.5f) * 10f, 8, 28);
                int p = idx * 4;
                baseRgba[p + 0] = c;
                baseRgba[p + 1] = c;
                baseRgba[p + 2] = c;
                baseRgba[p + 3] = 255;

                armRgba[p + 0] = ToByte((0.95f - (0.5f - rubberGrain) * 0.06f) * 255f, 220, 255);
                armRgba[p + 1] = ToByte((0.83f + (rubberGrain - 0.5f) * 0.08f) * 255f, 195, 232);
                armRgba[p + 2] = 0;
                armRgba[p + 3] = 255;

                // DPM: unpainted rubber/seal (B = 0)
                dpmRgba[p + 0] = ToByte((0.10f + (rubberGrain - 0.5f) * 0.08f) * 255f, 10, 45);
                dpmRgba[p + 1] = 0;
                dpmRgba[p + 2] = 0;
                dpmRgba[p + 3] = 255;
            }
        }

        const float strength = 1.2f;
        for (int y = 0; y < size; y++)
        {
            int yPrev = (y - 1 + size) % size;
            int yNext = (y + 1) % size;
            int row = y * size;
            int rowPrev = yPrev * size;
            int rowNext = yNext * size;
            for (int x = 0; x < size; x++)
            {
                int xPrev = (x - 1 + size) % size;
                int xNext = (x + 1) % size;
                float nx = -(height[row + xNext] - height[row + xPrev]) * strength;
                float ny = -(height[rowNext + x] - height[rowPrev + x]) * strength;
                float nz = 1f;
                float inv = 1f / MathF.Sqrt(nx * nx + ny * ny + nz * nz);
                int p = (row + x) * 4;
                normalRgba[p + 0] = ToByte((nx * inv * 0.5f + 0.5f) * 255f, 0, 255);
                normalRgba[p + 1] = ToByte((ny * inv * 0.5f + 0.5f) * 255f, 0, 255);
                normalRgba[p + 2] = ToByte((nz * inv * 0.5f + 0.5f) * 255f, 128, 255);
                normalRgba[p + 3] = 255;
            }
        }

        return new EraSurfaceMaps(size, baseRgba, armRgba, normalRgba, dpmRgba);
    }

    private static float PeriodicNoise(float u, float v, int periodX, int periodY, uint seed)
    {
        float fx = u * periodX;
        float fy = v * periodY;
        int ix0 = ((int)MathF.Floor(fx)) % periodX;
        int iy0 = ((int)MathF.Floor(fy)) % periodY;
        if (ix0 < 0) ix0 += periodX;
        if (iy0 < 0) iy0 += periodY;
        int ix1 = (ix0 + 1) % periodX;
        int iy1 = (iy0 + 1) % periodY;

        float tx = fx - MathF.Floor(fx);
        float ty = fy - MathF.Floor(fy);
        float sx = Fade(tx);
        float sy = Fade(ty);

        float c00 = Lattice((uint)ix0, (uint)iy0, seed);
        float c10 = Lattice((uint)ix1, (uint)iy0, seed);
        float c01 = Lattice((uint)ix0, (uint)iy1, seed);
        float c11 = Lattice((uint)ix1, (uint)iy1, seed);

        float x0 = c00 + (c10 - c00) * sx;
        float x1 = c01 + (c11 - c01) * sx;
        return x0 + (x1 - x0) * sy;
    }

    private static float Lattice(uint x, uint y, uint seed) => (Hash(x, y, seed) & 0xFFFFFFu) / 16777215f;

    private static uint Hash(uint x, uint y, uint seed)
    {
        uint h = seed ^ (x * 0x9E3779B1u) ^ (y * 0x85EBCA77u);
        h ^= h >> 16;
        h *= 0x7FEB352Du;
        h ^= h >> 15;
        h *= 0x846CA68Bu;
        h ^= h >> 16;
        return h;
    }

    private static float Fade(float t) => t * t * t * (t * (t * 6f - 15f) + 10f);

    private static byte ToByte(float value, int min, int max) =>
        (byte)Math.Clamp((int)MathF.Round(value), min, max);

    private static void ValidateSize(int size)
    {
        if (size < 16 || size > 1024 || (size & (size - 1)) != 0)
            throw new ArgumentOutOfRangeException(nameof(size), size, "Texture size must be a power of two in [16, 1024].");
    }
}
