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

#endif
