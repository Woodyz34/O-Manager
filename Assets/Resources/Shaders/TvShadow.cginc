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

// The i:th of n places spread evenly over a disc, turned by turn
float2 TvDisc (float i, float n, float turn)
{
    float a = i * 2.39996323 + turn;
    return float2(cos(a), sin(a)) * sqrt((i + 0.5) / n);
}

// A number (0..1) of a pixel's own, the same from picture to picture
float TvPixelTurn (float3 wp)
{
    float4 at = mul(UNITY_MATRIX_VP, float4(wp, 1.0));
    float2 px = floor((at.xy / max(abs(at.w), 1e-5) * 0.5 + 0.5) * _ScreenParams.xy);
    return frac(52.9829189 * frac(dot(px, float2(0.06711056, 0.00583715))));
}

#if defined(TV_SHADE_ONLY) || defined(TV_SHADE_MAPS) || (defined(UNITY_PASS_FORWARDBASE) && defined(UNITY_SHADOW_ATTENUATION))

UNITY_DECLARE_SHADOWMAP(_TvShadeMap);
float4x4 _TvShadeFrom;      // from the world to the map: 0..1 across it, z its depth
float4 _TvShadeLook;        // x: one dot of the map (0..1), y: 1 / metres the shadows fade out over, z: where they end, w: how light a shadow is
float _TvShadeOn;
// Ultra (2026-12-28, Anders: shadows as good as they get, and worked out further off). A second, coarser map reaches some
// hundreds of metres. And close by a shadow is sharp at the foot of what throws it and softer the further that is away, as
// in real life, where the sun is a disc half a degree across: _TvShadeSoft.x = that disc as metres of blur for each metre
// (0: the four looks as before), y: 1 / how wide the map is in metres, z: how deep it is in metres (below 0: 1 is
// towards the sun), w: the map's dots across
float4 _TvShadeSoft;
UNITY_DECLARE_SHADOWMAP(_TvShadeFarMap);
float4x4 _TvShadeFarFrom;
float4 _TvShadeFarLook;     // as _TvShadeLook; w: 1 when there is a far map
float4 _TvShadeFarSoft;     // y, z, w as _TvShadeSoft

// p: the place in the map. How much of the sun's disc is seen from there
half TvShadeSharpToSoft (float3 p, float3 wp)
{
    float turn = TvPixelTurn(wp) * 6.2831853;
    // How far off is what stands in the way? Looked for within the widest edge there is (what is 35 m off)
    float wide = 35.0 * _TvShadeSoft.x;
    float inWay = 0.0, off = 0.0;
    UNITY_LOOP
    for (int i = 0; i < 12; i++)
    {
        float2 at = p.xy + TvDisc(i, 12.0, turn) * (wide * _TvShadeSoft.y);
        float d = (p.z - _TvShadeMap.Load(int3(at * _TvShadeSoft.w, 0)).r) * _TvShadeSoft.z;      // metres from it to here
        float hit = step(0.03 + wide * 0.55, d);
        inWay += hit;
        off += hit * d;
    }
    // (nothing further off than the blur itself: what is close by is looked at in the map as it is)
    float metres = inWay > 0.5 ? clamp(off / inWay * _TvShadeSoft.x, 0.0, wide) : 0.0;
    float dot_ = 1.0 / (_TvShadeSoft.y * _TvShadeSoft.w);
    metres = max(metres, dot_ * 1.1);
    // (a surface at a slant to the light must not shade itself where the looks reach further out)
    p.z -= (metres * 0.7) / _TvShadeSoft.z;
    float seen = 0.0;
    UNITY_LOOP
    for (int k = 0; k < 16; k++)
    {
        float2 at = p.xy + TvDisc(k, 16.0, turn) * (metres * _TvShadeSoft.y);
        seen += UNITY_SAMPLE_SHADOW(_TvShadeMap, float3(at, p.z));
    }
    return seen * 0.0625;
}

// The far map: 1 in the sun, 0 in the shade; 1 past its end
half TvShadeFar (float3 wp, float away)
{
    float3 p = mul(_TvShadeFarFrom, float4(wp, 1.0)).xyz;
    half gone = saturate((away - _TvShadeFarLook.z) * _TvShadeFarLook.y + 1.0);
    half seen = 1.0;
    UNITY_BRANCH
    if (gone < 0.99 && all(abs(p - 0.5) < 0.497))
    {
        float turn = TvPixelTurn(wp) * 6.2831853;
        float s = _TvShadeFarLook.x * 1.3;
        p.z -= 0.12 / _TvShadeFarSoft.z;
        half sum = 0.0;
        UNITY_LOOP
        for (int i = 0; i < 6; i++) sum += UNITY_SAMPLE_SHADOW(_TvShadeFarMap, float3(p.xy + TvDisc(i, 6.0, turn) * s, p.z));
        seen = lerp(sum / 6.0, 1.0, gone);
    }
    return seen;
}

// Whether the sun gets to a place in the air (the sunbeams, TvFine): one look
float TvAirLit (float3 wp)
{
    float3 p = mul(_TvShadeFrom, float4(wp, 1.0)).xyz;
    float lit = 1.0;
    UNITY_BRANCH
    if (all(abs(p - 0.5) < 0.497)) lit = UNITY_SAMPLE_SHADOW(_TvShadeMap, p);
    else if (_TvShadeFarLook.w > 0.5)
    {
        p = mul(_TvShadeFarFrom, float4(wp, 1.0)).xyz;
        if (all(abs(p - 0.5) < 0.497)) lit = UNITY_SAMPLE_SHADOW(_TvShadeFarMap, p);
    }
    return lit;
}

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
        if (away > 30.0 && _TvShadeSoft.x == 0.0) seen = UNITY_SAMPLE_SHADOW(_TvShadeMap, p);
        else
        #endif
        UNITY_BRANCH
        if (_TvShadeSoft.x > 0.0) seen = TvShadeSharpToSoft(p, wp);
        else
        {
            half4 four;
            four.x = UNITY_SAMPLE_SHADOW(_TvShadeMap, float3(p.xy + s * float2(-0.35, -0.95), p.z));
            four.y = UNITY_SAMPLE_SHADOW(_TvShadeMap, float3(p.xy + s * float2(0.95, -0.35), p.z));
            four.z = UNITY_SAMPLE_SHADOW(_TvShadeMap, float3(p.xy + s * float2(0.35, 0.95), p.z));
            four.w = UNITY_SAMPLE_SHADOW(_TvShadeMap, float3(p.xy + s * float2(-0.95, 0.35), p.z));
            seen = dot(four, 0.25);
        }
        lit = lerp(_TvShadeLook.w, 1.0, seen);
    }
    else gone = 1.0;
    #ifndef TV_SHADE_ONLY
    UNITY_BRANCH
    if (_TvShadeFarLook.w > 0.5 && gone > 0.0) lit = lerp(lit, lerp(_TvShadeLook.w, 1.0, TvShadeFar(wp, away)), gone);
    else
    #endif
    lit = lerp(lit, 1.0, gone);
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
