// The sun's shadows read straight from the shadow map while a surface is drawn (2026-12-22). Unity's usual way for a
// sun is to draw everything in sight once more only for its depth, work the shadows out over the whole picture from
// that, and read them back; that extra drawing was as many triangles as the picture itself, and it leaves light and dark
// rims round trees with MSAA. It is turned off for the game (Editor/DirectSunShadows.cs, the graphics tiers in the
// project settings), and then this reads the map itself: four looks a little apart, each blended by the graphics card,
// so the edge is soft. Included after TvNight.cginc by the shaders of the 3D world; Unity's own headers come first.
#ifndef TV_SHADOW_INCLUDED
#define TV_SHADOW_INCLUDED

#if defined(UNITY_PASS_FORWARDBASE) && defined(SHADOWS_SCREEN) && defined(UNITY_NO_SCREENSPACE_SHADOWS) && defined(SHADOWS_NATIVE) && defined(UNITY_SHADOW_ATTENUATION)

half TvSunShadow (float3 wp)
{
    // Fades out over the last part of the shadow distance, as Unity's own
    float z = dot(_WorldSpaceCameraPos - wp, UNITY_MATRIX_V[2].xyz);
    half gone = UnityComputeShadowFade(UnityComputeShadowFadeDistance(wp, z));
    half lit = 1.0;
    UNITY_BRANCH
    if (gone < 0.99)
    {
        float3 p = mul(unity_WorldToShadow[0], float4(wp, 1.0)).xyz;
        float wide, high;
        _ShadowMapTexture.GetDimensions(wide, high);
        float2 s = 1.0 / float2(wide, high);
        // (turned a little against the map's rows, so the four never land on the same ones)
        half4 four;
        four.x = UNITY_SAMPLE_SHADOW(_ShadowMapTexture, float3(p.xy + s * float2(-0.35, -0.95), p.z));
        four.y = UNITY_SAMPLE_SHADOW(_ShadowMapTexture, float3(p.xy + s * float2(0.95, -0.35), p.z));
        four.z = UNITY_SAMPLE_SHADOW(_ShadowMapTexture, float3(p.xy + s * float2(0.35, 0.95), p.z));
        four.w = UNITY_SAMPLE_SHADOW(_ShadowMapTexture, float3(p.xy + s * float2(-0.95, 0.35), p.z));
        lit = lerp(lerp(_LightShadowData.r, 1.0, dot(four, 0.25)), 1.0, gone);
    }
    return lit;
}

#undef UNITY_SHADOW_ATTENUATION
#define UNITY_SHADOW_ATTENUATION(a, worldPos) TvSunShadow(worldPos)

#endif
#endif
