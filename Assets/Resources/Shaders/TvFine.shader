// What Ultra does with the finished 3D picture (RunFine.cs, 2026-12-28, Anders: "helt sjukt ... fina ljuseffekter"). Every
// solid thing has left the metres to it in the picture's alpha (TvAlphaOut), so nothing has to be drawn a second time.
//  0  sunbeams and hollows, at half size: the air between the eyes and what is seen is walked through step by step and the
//     shadow maps asked at each if the sun gets there (r: how much light the air sends on), and how closed in each
//     place is by what is round it (g: 1 in the open)
//  1  the same, smoothed without running over edges (a: metres)
//  2  the part of the picture that is brighter than it can be shown, at half size; 3 half of that and so on; 4 back up again
//  5  all of it put together
Shader "O-Manager/TvFine"
{
    Properties
    {
        _MainTex ("Picture", 2D) = "black" {}
    }
    CGINCLUDE
    #include "UnityCG.cginc"
    #define TV_SUN half3(1.75, 1.54, 1.18)
    #define TV_SKY_LIGHT half3(0.592, 0.708, 0.812)
    #define TV_GROUND_LIGHT half3(0.078, 0.070, 0.038)
    #define TV_FOG half3(0.571, 0.672, 0.701)
    #define TV_SHADE_MAPS
    #include "TvNight.cginc"
    #include "TvNoise.cginc"
    #include "TvShadow.cginc"

    sampler2D _MainTex;
    float4 _MainTex_TexelSize;
    sampler2D _TvSceneMap;      // everything solid, a: metres (straight ahead)
    float4 _TvSceneMap_TexelSize;
    sampler2D _TvAirMap, _TvGlowMap;
    // The eyes: where they are, and the ways to the middle of the picture and out to its right and upper edges (one metre ahead)
    float4 _TvEye, _TvAhead, _TvAside, _TvAbove;
    float4 _TvFineLook;         // x: sunbeams, y: hollows, z: glow, w: how far the beams are followed (m)
    float _TvGrade;             // how much of the picture's own mood (0 none)
    float4 _TvStep;             // xy: the way the smoothing goes, in dots

    float3 TvWay (float2 uv)
    {
        float2 e = uv * 2.0 - 1.0;
        return _TvAhead.xyz + _TvAside.xyz * e.x + _TvAbove.xyz * e.y;
    }

    float TvMetres (float2 uv)
    {
        return tex2Dlod(_TvSceneMap, float4(uv, 0.0, 0.0)).a;
    }

    float TvGrain (float2 px)
    {
        return frac(52.9829189 * frac(dot(floor(px), float2(0.06711056, 0.00583715))));
    }
    ENDCG

    SubShader
    {
        Cull Off
        ZWrite Off
        ZTest Always

        Pass
        {
            Name "AIR"
            CGPROGRAM
            #pragma vertex vert_img
            #pragma fragment frag
            #pragma target 3.0

            float4 frag (v2f_img i) : SV_Target
            {
                float metres = TvMetres(i.uv);
                float3 way = TvWay(i.uv);
                float turn = TvGrain(i.pos.xy);

                // The beams: 24 places between the eyes and what is seen, closer together near the eyes
                float beams = 0.0;
                UNITY_BRANCH
                if (_TvShadeOn > 0.5 && _TvFineLook.x > 0.0)
                {
                    float reach = min(metres, _TvFineLook.w), before = 0.0;
                    UNITY_LOOP
                    for (int k = 0; k < 24; k++)
                    {
                        float t = (k + 1.0) / 24.0;
                        float here = reach * t * (0.35 + 0.65 * t);
                        float3 p = _TvEye.xyz + way * lerp(before, here, turn);
                        beams += TvAirLit(p) * (here - before);
                        before = here;
                    }
                    beams = beams * length(way) / _TvFineLook.w;
                }

                // The hollows: how much nearer the neighbours lie than the surface's own plane, in a ring of a third of a metre
                float open = 1.0;
                UNITY_BRANCH
                if (metres < 70.0 && _TvFineLook.y > 0.0)
                {
                    float2 dot_ = _TvSceneMap_TexelSize.xy * 1.5;
                    float3 at = way * metres;
                    // the plane through here, from the neighbour that lies closest on each side
                    float l = TvMetres(i.uv - float2(dot_.x, 0.0)), r = TvMetres(i.uv + float2(dot_.x, 0.0));
                    float b = TvMetres(i.uv - float2(0.0, dot_.y)), a = TvMetres(i.uv + float2(0.0, dot_.y));
                    float3 dx = abs(l - metres) < abs(r - metres) ? at - TvWay(i.uv - float2(dot_.x, 0.0)) * l : TvWay(i.uv + float2(dot_.x, 0.0)) * r - at;
                    float3 dy = abs(b - metres) < abs(a - metres) ? at - TvWay(i.uv - float2(0.0, dot_.y)) * b : TvWay(i.uv + float2(0.0, dot_.y)) * a - at;
                    float3 n = cross(dx, dy);
                    n *= rsqrt(max(dot(n, n), 1e-20));
                    if (dot(n, way) > 0.0) n = -n;
                    float ring = clamp(0.45 / metres, 0.004, 0.16);     // (of the picture's half height)
                    float shut = 0.0;
                    UNITY_LOOP
                    for (int m = 0; m < 14; m++)
                    {
                        float2 e = TvDisc(m, 14.0, turn * 6.2831853) * ring;
                        float2 uv = i.uv + e * 0.5 * float2(_TvSceneMap_TexelSize.x * _TvSceneMap_TexelSize.w, 1.0) / length(_TvAbove.xyz);
                        float3 to = TvWay(uv) * TvMetres(uv) - at;
                        float d2 = dot(to, to);
                        float up = dot(to, n) * rsqrt(max(d2, 1e-8));
                        shut += saturate(up - 0.12) * saturate(1.0 - d2 * 1.6);
                    }
                    open = saturate(1.0 - shut / 14.0 * 2.6);
                    open = lerp(open, 1.0, smoothstep(40.0, 70.0, metres));
                }
                return float4(beams, open, 0.0, metres);
            }
            ENDCG
        }

        Pass
        {
            Name "SMOOTH"
            CGPROGRAM
            #pragma vertex vert_img
            #pragma fragment frag
            #pragma target 3.0

            float4 frag (v2f_img i) : SV_Target
            {
                float4 here = tex2Dlod(_MainTex, float4(i.uv, 0.0, 0.0));
                float2 sum = here.rg;
                float beamAll = 1.0, openAll = 1.0;
                for (int k = 1; k <= 4; k++)
                {
                    float w = 1.0 - k * 0.16;
                    float2 off = _MainTex_TexelSize.xy * _TvStep.xy * k;
                    float4 a = tex2Dlod(_MainTex, float4(i.uv + off, 0.0, 0.0)), b = tex2Dlod(_MainTex, float4(i.uv - off, 0.0, 0.0));
                    // (the air is alike on both sides of an edge a good way off: only what is much nearer is left out)
                    float2 near = saturate(1.0 - abs(float2(a.a, b.a) - here.a) / (0.04 * here.a + 0.05));
                    float2 air = saturate(1.0 - abs(float2(a.a, b.a) - here.a) / (0.5 * here.a + 0.5));
                    sum += float2(a.r * air.x + b.r * air.y, a.g * near.x + b.g * near.y) * w;
                    beamAll += (air.x + air.y) * w;
                    openAll += (near.x + near.y) * w;
                }
                return float4(sum.x / beamAll, sum.y / openAll, 0.0, here.a);
            }
            ENDCG
        }

        Pass
        {
            Name "BRIGHT"
            CGPROGRAM
            #pragma vertex vert_img
            #pragma fragment frag
            #pragma target 3.0

            float4 frag (v2f_img i) : SV_Target
            {
                float2 o = _MainTex_TexelSize.xy;
                float3 c = min(tex2D(_MainTex, i.uv + o * float2(-1.0, -1.0)).rgb, 16.0) + min(tex2D(_MainTex, i.uv + o * float2(1.0, -1.0)).rgb, 16.0)
                    + min(tex2D(_MainTex, i.uv + o * float2(-1.0, 1.0)).rgb, 16.0) + min(tex2D(_MainTex, i.uv + o * float2(1.0, 1.0)).rgb, 16.0);
                c *= 0.25;
                float most = max(c.r, max(c.g, c.b));
                // (white clouds and birch bark just begin to; the sun and its glitter in water shine)
                return float4(c * smoothstep(0.80, 1.30, most), 1.0);
            }
            ENDCG
        }

        Pass
        {
            Name "HALF"
            CGPROGRAM
            #pragma vertex vert_img
            #pragma fragment frag
            #pragma target 3.0

            float4 frag (v2f_img i) : SV_Target
            {
                float2 o = _MainTex_TexelSize.xy;
                float3 c = tex2D(_MainTex, i.uv).rgb * 4.0 + tex2D(_MainTex, i.uv + o * float2(-1.0, -1.0)).rgb + tex2D(_MainTex, i.uv + o * float2(1.0, -1.0)).rgb
                    + tex2D(_MainTex, i.uv + o * float2(-1.0, 1.0)).rgb + tex2D(_MainTex, i.uv + o * float2(1.0, 1.0)).rgb;
                return float4(c * 0.125, 1.0);
            }
            ENDCG
        }

        Pass
        {
            // (added to the larger picture that is there already)
            Name "DOUBLE"
            Blend One One
            CGPROGRAM
            #pragma vertex vert_img
            #pragma fragment frag
            #pragma target 3.0

            float4 frag (v2f_img i) : SV_Target
            {
                float2 o = _MainTex_TexelSize.xy * 0.5;
                float3 c = tex2D(_MainTex, i.uv + float2(-o.x * 2.0, 0.0)).rgb + tex2D(_MainTex, i.uv + float2(o.x * 2.0, 0.0)).rgb
                    + tex2D(_MainTex, i.uv + float2(0.0, -o.y * 2.0)).rgb + tex2D(_MainTex, i.uv + float2(0.0, o.y * 2.0)).rgb
                    + 2.0 * (tex2D(_MainTex, i.uv + float2(-o.x, o.y)).rgb + tex2D(_MainTex, i.uv + o).rgb
                    + tex2D(_MainTex, i.uv - o).rgb + tex2D(_MainTex, i.uv + float2(o.x, -o.y)).rgb);
                return float4(c / 12.0, 1.0);
            }
            ENDCG
        }

        Pass
        {
            Name "WHOLE"
            CGPROGRAM
            #pragma vertex vert_img
            #pragma fragment frag
            #pragma target 3.0

            float4 frag (v2f_img i) : SV_Target
            {
                float3 c = min(tex2D(_MainTex, i.uv).rgb, 1.0);
                float metres = TvMetres(i.uv);
                // The half size picture, from those of its dots that lie as far off as this one
                float2 size = float2(_TvSceneMap_TexelSize.z, _TvSceneMap_TexelSize.w) * 0.5;
                float2 q = i.uv * size - 0.5, f = frac(q);
                q = (floor(q) + 0.5) / size;
                float2 o = 1.0 / size, air = float2(0.0, 0.0);
                float all_ = 0.0;
                for (int k = 0; k < 4; k++)
                {
                    float2 s = float2(k == 1 || k == 3 ? 1.0 : 0.0, k > 1 ? 1.0 : 0.0);
                    float4 a = tex2Dlod(_TvAirMap, float4(q + s * o, 0.0, 0.0));
                    float w = lerp(1.0 - f.x, f.x, s.x) * lerp(1.0 - f.y, f.y, s.y) / (0.02 + abs(a.a - metres) / max(metres, 0.1)) + 1e-5;
                    air += a.rg * w;
                    all_ += w;
                }
                air /= all_;
                // Hollows: only the sky's light is missing there, so what the sun shines on darkens less
                float lum = dot(c, float3(0.3, 0.55, 0.15));
                c *= lerp(1.0, air.y, _TvFineLook.y * (1.0 - 0.55 * smoothstep(0.25, 0.8, lum)));
                // Beams: the air sends the light mostly straight on, so they are strongest towards the sun
                float3 way = normalize(TvWay(i.uv));
                float t = dot(way, _TvSkySun.xyz) * 0.5 + 0.5;
                float on = 0.03 + 0.34 * t * t * t + 0.62 * pow(t, 14.0);
                float3 beam = float3(1.0, 0.90, 0.70) * (air.x * on * _TvFineLook.x);
                c += beam * (1.0 - c);
                float3 glow = tex2Dlod(_TvGlowMap, float4(i.uv, 0.0, 0.0)).rgb * _TvFineLook.z;
                c += glow * (1.0 - 0.6 * saturate(c));
                // The picture's own mood (2026-12-30): shadows a little cooler and deeper, what the sun shines on warmer, the
                // colours a touch fuller. By night nothing
                float on2 = _TvGrade * (1.0 - _TvNight), l2 = dot(saturate(c), float3(0.25, 0.60, 0.15));
                float3 mood = lerp(float3(0.955, 1.0, 1.075), float3(1.055, 1.0, 0.925), smoothstep(0.02, 0.42, l2));
                float3 graded = max(lerp(float3(l2, l2, l2), c, 1.03), 0.0) * mood;
                graded *= lerp(0.86, 1.06, smoothstep(0.0, 0.30, l2));
                c = lerp(c, graded, on2);
                c += (TvGrain(i.pos.xy) - 0.5) * (1.0 / 255.0) * (0.25 + c);
                return float4(max(c, 0.0), 1.0);
            }
            ENDCG
        }
    }
}
