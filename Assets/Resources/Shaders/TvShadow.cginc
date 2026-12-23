// The sun's shadows read straight from the shadow map while a surface is drawn (2026-12-22). Unity's usual way for a
// sun is to draw everything in sight once more only for its depth, work the shadows out over the whole picture from
// that, and read them back; that extra drawing was as many triangles as the picture itself, and it leaves light and dark
// rims round trees with MSAA. It is turned off for the game (Editor/DirectSunShadows.cs, the graphics tiers in the
// project settings), and then this reads the map itself: four looks a little apart, each blended by the graphics card,
// so the edge is soft. Included after TvNight.cginc by the shaders of the 3D world; Unity's own headers come first.
//
// In the run-yourself world everything that stands still has a shadow map of its own, which is drawn once in a while and
// not for every picture (RunShade.cs, TvShade.shader, 2026-12-23): TvShade reads that one while _TvShadeOn is set, and
// Unity's own then holds only the shadows of what moves.
#ifndef TV_SHADOW_INCLUDED
#define TV_SHADOW_INCLUDED

#if defined(TV_SHADE_ONLY) || (defined(UNITY_PASS_FORWARDBASE) && defined(UNITY_SHADOW_ATTENUATION))

UNITY_DECLARE_SHADOWMAP(_TvShadeMap);
float4x4 _TvShadeFrom;      // from the world to the map: 0..1 across it, z its depth
float4 _TvShadeLook;        // x: one dot of the map (0..1), y: 1 / metres the shadows fade out over, z: where they end, w: how light a shadow is
float _TvShadeOn;

// 1 in the sun, _TvShadeLook.w in the shadow of something that stands still
half TvShade (float3 wp)
{
    float3 p = mul(_TvShadeFrom, float4(wp, 1.0)).xyz;
    float away = distance(wp, _WorldSpaceCameraPos);
    half gone = saturate((away - _TvShadeLook.z) * _TvShadeLook.y + 1.0);
    #ifdef TV_SHADE_ONLY
    gone = 0.0;
    #endif
    half lit = 1.0;
    UNITY_BRANCH
    if (gone < 0.99 && all(abs(p - 0.5) < 0.497))
    {
        float s = _TvShadeLook.x;
        // (turned a little against the map's rows, so the four never land on the same ones)
        half seen;
        #ifndef TV_SHADE_ONLY
        // From 30 m off a dot of the map is about a dot of the picture: one look will do
        UNITY_BRANCH
        if (away > 30.0) seen = UNITY_SAMPLE_SHADOW(_TvShadeMap, p);
        else
        #endif
        {
            half4 four;
            four.x = UNITY_SAMPLE_SHADOW(_TvShadeMap, float3(p.xy + s * float2(-0.35, -0.95), p.z));
            four.y = UNITY_SAMPLE_SHADOW(_TvShadeMap, float3(p.xy + s * float2(0.95, -0.35), p.z));
            four.z = UNITY_SAMPLE_SHADOW(_TvShadeMap, float3(p.xy + s * float2(0.35, 0.95), p.z));
            four.w = UNITY_SAMPLE_SHADOW(_TvShadeMap, float3(p.xy + s * float2(-0.95, 0.35), p.z));
            seen = dot(four, 0.25);
        }
        lit = lerp(lerp(_TvShadeLook.w, 1.0, seen), 1.0, gone);
    }
    return lit;
}

#endif

#if defined(UNITY_PASS_FORWARDBASE) && defined(UNITY_SHADOW_ATTENUATION)

#if defined(SHADOWS_SCREEN) && defined(UNITY_NO_SCREENSPACE_SHADOWS) && defined(SHADOWS_NATIVE)

half TvSunShadow (float3 wp)
{
    #ifdef TV_GONE
    UNITY_BRANCH
    if (TV_GONE) return 1.0;            // (a pixel that is cut away)
    #endif
    // Fades out over the last part of the shadow distance, as Unity's own
    float z = dot(_WorldSpaceCameraPos - wp, UNITY_MATRIX_V[2].xyz);
    half gone = UnityComputeShadowFade(UnityComputeShadowFadeDistance(wp, z));
    half lit = 1.0;
    UNITY_BRANCH
    if (gone < 0.99)
    {
        float3 p = mul(unity_WorldToShadow[0], float4(wp, 1.0)).xyz;
        half seen;
        UNITY_BRANCH
        if (_TvShadeOn > 0.5) seen = UNITY_SAMPLE_SHADOW(_ShadowMapTexture, p);      // only people in it: one look will do
        else
        {
            float wide, high;
            _ShadowMapTexture.GetDimensions(wide, high);
            float2 s = 1.0 / float2(wide, high);
            // (turned a little against the map's rows, so the four never land on the same ones)
            half4 four;
            four.x = UNITY_SAMPLE_SHADOW(_ShadowMapTexture, float3(p.xy + s * float2(-0.35, -0.95), p.z));
            four.y = UNITY_SAMPLE_SHADOW(_ShadowMapTexture, float3(p.xy + s * float2(0.95, -0.35), p.z));
            four.z = UNITY_SAMPLE_SHADOW(_ShadowMapTexture, float3(p.xy + s * float2(0.35, 0.95), p.z));
            four.w = UNITY_SAMPLE_SHADOW(_ShadowMapTexture, float3(p.xy + s * float2(-0.95, 0.35), p.z));
            seen = dot(four, 0.25);
        }
        lit = lerp(lerp(_LightShadowData.r, 1.0, seen), 1.0, gone);
    }
    UNITY_BRANCH
    if (_TvShadeOn > 0.5) lit = min(lit, TvShade(wp));
    return lit;
}

#undef UNITY_SHADOW_ATTENUATION
#define UNITY_SHADOW_ATTENUATION(a, worldPos) TvSunShadow(worldPos)

#elif !defined(SHADOWS_SCREEN)

// Nothing that moves throws a shadow just now (Unity then leaves its own map out)
half TvSunShadow (float3 wp)
{
    #ifdef TV_GONE
    UNITY_BRANCH
    if (TV_GONE) return 1.0;            // (a pixel that is cut away)
    #endif
    half lit = 1.0;
    UNITY_BRANCH
    if (_TvShadeOn > 0.5) lit = TvShade(wp);
    return lit;
}

#undef UNITY_SHADOW_ATTENUATION
#define UNITY_SHADOW_ATTENUATION(a, worldPos) TvSunShadow(worldPos)

#endif
#endif
#endif
