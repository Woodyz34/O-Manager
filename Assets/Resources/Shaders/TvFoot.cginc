// How dark the ground is close to what stands on it (RunFoot, TvFoot.cs, 2026-12-23): 0 out in the open, near 1 at the foot
// of a trunk, a stone or a house wall. 0 everywhere where the game has not set it (the TV's worlds)
#ifndef TV_FOOT_INCLUDED
#define TV_FOOT_INCLUDED
sampler2D _TvFootMap;
float4 _TvFootAt;       // xy: the picture's corner in the world, z: 1 / its side in metres, w: 1 when there is one

half TvFootDark (float3 wp, float depth)
{
    half dark = 0.0;
    UNITY_BRANCH
    if (_TvFootAt.w > 0.5 && depth < 28.0)
    {
        float2 at = (wp.xz - _TvFootAt.xy) * _TvFootAt.z;
        dark = tex2Dlod(_TvFootMap, float4(at, 0.0, 0.0)).r * saturate((28.0 - depth) * 0.125);
    }
    return dark;
}
#endif
