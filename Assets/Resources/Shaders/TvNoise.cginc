// Smooth noise in 3D for the 3D world's shaders (TvVertexLit, TvAtlasLit). It used to be worked out for every pixel from
// eight hashed corners (about 120 instructions a time, up to twenty times a pixel on a stone or a trunk), most of the
// whole cost of the picture. Now the corners' values lie in a small 3D picture (TV/TvNoiseTexture.cs: 64 cells a side,
// 256 kB, set for all shaders as _TvNoise3D) and the graphics card blends between them itself: one look, the same
// shapes (2026-12-22, Anders: nicer graphics that need less computing power).
// The noise comes back after 64 cells; everything that uses it blends several sizes, so no repeat can be seen.
#ifndef TV_NOISE_INCLUDED
#define TV_NOISE_INCLUDED

sampler3D _TvNoise3D;

float TvNoise (float3 p)
{
    float3 i = floor(p), f = p - i;
    f = f * f * (3.0 - 2.0 * f);
    return tex3Dlod(_TvNoise3D, float4((i + f + 0.5) * 0.015625, 0.0)).r;
}

// Fine noise that fades to its middle when its spots get smaller than about two pixels (fw = cells per pixel), so it
// never sparkles into white and dark specks (2026-11-25, Anders: specks on the trunks)
float TvNoiseAA (float3 p, float fw)
{
    return lerp(0.5, TvNoise(p), saturate(2.0 - fw * 2.5));
}

// Grain on a surface: fine and clean, mostly a little lighter than the colour (Anders, 2026-11-20: no dirt), with only
// a faint large patch under it. About -0.1 .. +0.13 round the colour. The finest sizes fade out with distance, where
// they would only flicker, and are not worked out there at all.
half TvSurfaceGrain (float3 p, float depth)
{
    float big = TvNoise(p * 0.83) * 0.6 + TvNoise(p * 2.31 + 17.3) * 0.4;
    float small = 0.0;
    UNITY_BRANCH
    if (depth < 40.0)
    {
        float fine = 1.0 - depth / 40.0, finest = saturate(1.0 - depth / 14.0);
        small = (TvNoise(p * 6.17 + 41.9) - 0.5) * 0.55 * fine + (TvNoise(p * 15.3 + 7.7) - 0.5) * 0.45 * finest;
    }
    return (big - 0.5) * 0.06 + small * 0.4 + 0.02;
}

// The rock of a cliff (2026-12-23): layers that lie a little on the slant, split by upright joints into blocks, each its
// own shade, dark in the cracks, which are wide here and close there. fw = metres per pixel. Returns what to multiply the
// rock's colour by; seam = how close a crack is (moss grows there), shelf = where snow can lie.
float TvRockWall (float3 wp, float3 wn, float fw, out float seam, out float shelf)
{
    float jag = (TvNoise(wp * 3.7 + 50.0) - 0.5) * 0.17;
    float lev = wp.y * 0.62 + wp.x * 0.13 - wp.z * 0.09 + TvNoise(wp * 0.31 + 61.0) * 1.1 + jag;
    float row = floor(lev), inRow = lev - row;
    float upr = ((abs(wn.x) > abs(wn.z) ? wp.z : wp.x) + inRow * 0.35) * 0.42 + frac(row * 0.618) * 7.0 + TvNoise(wp * 0.7 + 83.0) * 0.7 + jag;
    float col = floor(upr), inCol = upr - col;
    float2 off = float2(min(inRow, 1.0 - inRow) * 1.6, min(inCol, 1.0 - inCol) * 2.4);     // (metres from the crack)
    float2 open = saturate(float2(TvNoise(wp * 0.8 + 7.0), TvNoise(wp * 0.9 + 27.0)) * 3.0 - float2(0.9, 1.2));
    float2 wide = 0.015 + 0.05 * open + fw * 0.7;
    float2 dark = (1.0 - smoothstep(wide * 0.25, wide, off)) * open;
    seam = max((1.0 - off.x * 3.0) * open.x, (1.0 - off.y * 4.0) * open.y * 0.7);
    shelf = saturate(1.15 - inRow * 7.0) * saturate(open.x * 1.6 - 0.5);
    // (each block its own shade, darker high in the layer, where the one above hangs over it)
    return (0.84 + 0.27 * frac(row * 0.379 + col * 0.731)) * (1.06 - 0.2 * smoothstep(0.3, 1.0, inRow))
        * (1.0 - 0.7 * max(dark.x, dark.y) * saturate(1.3 - fw * 5.0));
}

#endif
