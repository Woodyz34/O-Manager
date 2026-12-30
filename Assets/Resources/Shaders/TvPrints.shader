// Footprints (RunPrints.cs, 2026-12-30, Anders: the ones in the snow should look better, and there should be some in mud): a
// shoe's hollow pressed into the snow, the mud of a path, a bog or a sandy beach. Nothing is modelled: each print is one small
// piece laid on the ground, and how deep every place of it is is worked out here from the shape of an orienteering shoe with
// its studs. From that come the light on its sides, the shade the sun leaves in it and the heaped rim round it.
// It does not repaint the ground but darkens and lightens what is there, so its edge never shows, on any ground, in shadow
// or by a lamp. Drawn after the ground and before the water (queue 2464). The same prints are seen on every graphics level.
Shader "O-Manager/TvPrints"
{
    Properties
    {
        _Fine ("Studs, and the sun's shade in it (0 on Low)", Range(0,1)) = 1
    }
    SubShader
    {
        Tags { "RenderType"="Opaque" "Queue"="AlphaTest+14" "IgnoreProjector"="True" }
        Pass
        {
            Cull Off
            ZWrite Off
            Offset -2, -2
            // (the picture's alpha, the metres that Ultra goes by, stays the ground's)
            Blend One SrcAlpha, Zero One

            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.0
            #include "UnityCG.cginc"
            #define TV_SUN half3(1.75, 1.54, 1.18)
            #define TV_SKY_LIGHT half3(0.592, 0.708, 0.812)
            #define TV_GROUND_LIGHT half3(0.078, 0.070, 0.038)
            #define TV_FOG half3(0.571, 0.672, 0.701)
            #define TV_SHADE_MAPS
            #include "TvNight.cginc"
            #include "TvNoise.cginc"
            #include "TvShadow.cginc"

            half _Fine;
            float4 _TvPrintSun;     // towards the sun

            struct Corner
            {
                float4 vertex : POSITION;
                float3 normal : NORMAL;
                fixed4 color : COLOR;           // r: the ground (0 snow, 0.33 mud, 0.67 sand, 1 bog), g: how deep, b: its own number, a: 1 a left foot
                float4 texcoord : TEXCOORD0;    // xy: metres forward and to the right of the foot's middle, zw: the way it points
            };

            struct Dot
            {
                float4 pos : SV_POSITION;
                float4 at : TEXCOORD0;
                float3 wp : TEXCOORD1;
                float3 n : TEXCOORD2;
                fixed4 what : COLOR;
            };

            Dot vert (Corner v)
            {
                Dot o;
                o.wp = mul(unity_ObjectToWorld, float4(v.vertex.xyz, 1.0)).xyz;
                o.pos = mul(UNITY_MATRIX_VP, float4(o.wp, 1.0));
                // (too far off to be seen: nothing is drawn)
                if (distance(o.wp, _WorldSpaceCameraPos) > 46.0) o.pos = float4(0.0, 0.0, -2.0, 1.0);
                o.at = v.texcoord;
                o.n = v.normal;
                o.what = v.color;
                return o;
            }

            // How far outside the sole a place is (metres, below 0 inside). x: forward, y: towards the outer side
            float TvSole (float2 p)
            {
                float a = p.x / 0.150;
                // heel, the narrow waist on the inner side, the wide ball, the round toe
                float ball = smoothstep(-0.35, 0.45, a), waist = saturate(1.0 - abs(a + 0.12) * 2.2);
                float wide = lerp(0.034, 0.049, ball) - 0.010 * waist * waist;
                float t = max(max((a - 0.45) / 0.55, (-0.62 - a) / 0.38), 0.0);
                wide *= sqrt(saturate(1.0 - t * t));
                float mid = 0.008 * waist - 0.006 * ball * a;
                return length(float2(max(abs(p.y - mid) - wide, 0.0), max(abs(p.x) - 0.150, 0.0))) - min(min(wide - abs(p.y - mid), 0.150 - abs(p.x)), 0.02) * step(abs(p.y - mid), wide);
            }

            // The height of the ground in and round the print (metres, 0: untouched)
            // form: x: how deep, y: how wide its sides are, z: how high the rim, w: how deep the studs go. rag: the edge's own unevenness
            float TvHollow (float2 p, float4 form, float rag, float drag)
            {
                float d = TvSole(p) + rag;
                float down = 1.0 - smoothstep(-form.y * 0.55, form.y, d);
                // the heel comes down first and the toe pushes off: both deeper than the middle
                float a = p.x / 0.150;
                float h = -form.x * down * (0.84 + 0.16 * a * a);
                // the foot dragged in behind the heel, and flicked out before the toe
                float back = saturate((-0.10 - p.x) * 9.0) * saturate((p.x + 0.34) * 6.0) * (1.0 - smoothstep(0.012, 0.050, abs(p.y + rag)));
                h = min(h, -form.x * 0.42 * back * drag);
                // what was pressed out lies heaped round it, the most behind the ball
                float heap = saturate(1.0 - abs(d - form.y * 1.7) / (form.y * 1.5));
                h += form.z * heap * heap * (3.0 - 2.0 * heap) * (0.7 + 0.5 * saturate(-a)) * (1.0 - back * drag);
                // the studs: rows of small pits, every other row moved half a step
                float2 g = float2(p.x / 0.027, p.y / 0.023);
                g.y += 0.5 * step(0.5, frac(floor(g.x) * 0.5));
                float2 q = (frac(g) - 0.5) * float2(0.027, 0.023);
                h -= form.w * (1.0 - smoothstep(0.0040, 0.0078, length(q))) * saturate(-d * 160.0 - 0.6);
                return h;
            }

            float3 TvFit (float3 v)
            {
                float3 a = v * (v + 0.0245786) - 0.000090537;
                float3 b = v * (0.983729 * v + 0.4329510) + 0.238081;
                return a / b;
            }

            // ACES film tone mapping, as the ground's
            float3 TvTone (float3 c)
            {
                c *= 1.05 / 0.6;
                float3 i = float3(
                    dot(c, float3(0.59719, 0.35458, 0.04823)),
                    dot(c, float3(0.07600, 0.90834, 0.01566)),
                    dot(c, float3(0.02840, 0.13383, 0.83777)));
                i = TvFit(i);
                float3 o = float3(
                    dot(i, float3(1.60475, -0.53108, -0.07367)),
                    dot(i, float3(-0.10208, 1.10813, -0.00605)),
                    dot(i, float3(-0.00327, -0.07276, 1.07602)));
                return saturate(o);
            }

            float4 frag (Dot i) : SV_Target
            {
                float away = distance(i.wp, _WorldSpaceCameraPos);
                half shown = saturate((44.0 - away) * 0.08);
                half snow = saturate(1.0 - i.what.r * 6.0), bog = saturate(i.what.r * 6.0 - 5.0), sand = saturate(1.0 - abs(i.what.r - 0.67) * 6.0);
                half mud = saturate(1.0 - abs(i.what.r - 0.33) * 6.0);
                half deep = i.what.g;
                float3 fwd = normalize(float3(i.at.z, 0.0, i.at.w)), right = float3(fwd.z, 0.0, -fwd.x);
                float side = i.what.a > 0.5 ? -1.0 : 1.0;
                float2 p = float2(i.at.x, i.at.y * side);
                float3 n0 = normalize(i.n), view = normalize(_WorldSpaceCameraPos - i.wp);

                // depth, sides, rim, studs
                float4 form = snow * float4(0.085, 0.020, 0.014, 0.006) + mud * float4(0.026, 0.009, 0.008, 0.008)
                    + sand * float4(0.021, 0.016, 0.006, 0.003) + bog * float4(0.060, 0.022, 0.010, 0.000);
                form.xz *= 0.25 + 0.75 * deep;
                // (trodden snow is hard: a shallow, sharp print)
                form.y *= lerp(1.0, 0.45 + 0.55 * deep, snow);
                float seen = away * 0.0016 / max(view.y, 0.15);     // how much of the ground one pixel covers
                form.w *= _Fine * saturate(1.7 - seen * 260.0);
                float drag = snow * saturate(deep * 1.6 - 0.6);
                float3 q = i.wp + i.what.b * 17.0;
                float rag = (TvNoise(q * 19.0) - 0.5) * form.y * 0.9 + (TvNoise(q * 47.0) - 0.5) * form.y * 0.5 * _Fine;

                // Seen from the side one looks in over the near edge and down on the far side
                UNITY_BRANCH
                if (_Fine > 0.5 && away < 16.0)
                {
                    float2 look = float2(dot(view, fwd), dot(view, right) * side) / max(view.y, 0.38);
                    float h1 = TvHollow(p, form, rag, drag);
                    float2 p1 = p + look * h1 * 0.6;
                    p += look * TvHollow(p1, form, rag, drag) * 0.85;
                }
                const float E = 0.0035;
                float h = TvHollow(p, form, rag, drag);
                float2 g = float2(TvHollow(p + float2(E, 0.0), form, rag, drag), TvHollow(p + float2(0.0, E), form, rag, drag)) - h;
                g /= E;
                g *= min(1.0, 1.6 / max(length(g), 0.01));
                g *= 1.0 - 0.5 * TvNightNow(0.0);       // (a headlamp's light comes in low: gentler, or black rims)
                float3 n = normalize(n0 - fwd * g.x - right * (g.y * side));

                // The light with and without the print
                half night = TvNightNow(0.0);
                half lit = _TvShadeOn > 0.5 ? TvShade(i.wp) : 1.0;
                float3 s = _TvPrintSun.xyz;
                half shade = 1.0;
                UNITY_BRANCH
                if (_Fine > 0.5 && lit > 0.3 && night < 0.5 && away < 22.0)
                {
                    // (how far the sun reaches down into it)
                    float2 to = float2(dot(s, fwd), dot(s, right) * side) / max(s.y, 0.15);
                    float up1 = TvHollow(p + to * 0.018, form, rag, drag) - h - 0.018, up2 = TvHollow(p + to * 0.045, form, rag, drag) - h - 0.045;
                    shade = 1.0 - saturate(max(up1, up2) * 90.0 + 0.1);
                }
                half pit = saturate(-h / max(form.x, 0.004));
                half3 sun = TvSunNow(night) * lit;
                half3 flat_ = sun * saturate(dot(n0, s)) + TvAmbientNow(n0.y * 0.5 + 0.5, night) + TvNightLights(i.wp, n0, 0.0, night, true);
                half open = 1.0 - pit * lerp(0.32, 0.52, deep);
                half3 here = sun * saturate(dot(n, s)) * shade + TvAmbientNow(n.y * 0.5 + 0.5, night) * open + TvNightLights(i.wp, n, 0.0, night, true) * (0.55 + 0.45 * open);

                // What the ground is made of: only how it changes matters, apart from the wet mud, which has a colour of its own
                half3 stuff = snow * half3(0.72, 0.76, 0.84) + mud * half3(0.110, 0.074, 0.045) + sand * half3(0.27, 0.215, 0.140) + bog * half3(0.050, 0.036, 0.020);
                // (light that has gone through snow comes out blue)
                half3 pressed = lerp(half3(1.0, 1.0, 1.0), snow * half3(0.58, 0.68, 0.86) + (mud + bog) * half3(0.50, 0.47, 0.45) + sand * half3(0.66, 0.68, 0.72), pit);
                half3 before = TvTone(stuff * flat_), after = TvTone(stuff * pressed * here);
                half3 change = after / max(before, 0.0004);
                half keep = min(min(change.r, change.g), min(change.b, 1.0));
                half3 add = max(change - keep, 0.0) * before;

                // Mud and peat take the place over, and are wet at the bottom: the sky in them
                half worked = (mud + bog) * saturate(pit * 1.4 + saturate(h / max(form.z, 0.001)) * 0.55) * (0.35 + 0.65 * deep);
                half water = saturate(bog * saturate((pit - 0.45) * 5.0) + mud * saturate(deep * 1.7 - 0.9) * saturate((pit - 0.86) * 12.0));
                half3 wn = normalize(lerp(n, n0, water));
                half f = 1.0 - saturate(dot(wn, view));
                half shine = (mud + bog) * worked * (0.02 + 0.10 * f * f + 0.75 * f * f * f * f * f) * lerp(0.45, 1.5, water) * saturate(1.3 - seen * 60.0);
                half3 own = TvTone(stuff * lerp(lerp(1.0, 0.42, mud * pit), 0.30, water) * here * (0.8 + 0.4 * TvNoise(q * 31.0)) + TvHaze(night, reflect(-view, wn)) * shine);
                half cover = worked * 0.85;
                half fade = shown * saturate(8.0 - 8.0 * max(abs(i.at.x + 0.05) / 0.31, abs(i.at.y) / 0.13));
                add = lerp(add, own, cover) * fade;
                keep = lerp(1.0, keep * (1.0 - cover), fade);
                return float4(add, keep);
            }
            ENDCG
        }
    }
}
