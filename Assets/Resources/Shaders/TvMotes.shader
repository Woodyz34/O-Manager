// Pollen, seeds and dust that float in the air and light up where the sun comes down through the trees (RunMotes.cs,
// 2026-12-30, Anders' list from a film about how games look better: "GPU particles, high count floating effects").
// Nothing is worked out by the game: one mesh of small squares, and every square finds its own place here from its number
// and the clock, in a box round the eyes that goes along with them. A mote that leaves the box on one side comes in on the
// other. By day only.
Shader "O-Manager/TvMotes"
{
    SubShader
    {
        Tags { "Queue"="Transparent+20" "RenderType"="Transparent" "IgnoreProjector"="True" }
        Pass
        {
            Cull Off
            ZWrite Off
            // (light on top of the picture; its alpha, the metres that Ultra goes by, is left as it is)
            Blend One One, Zero One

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

            float4 _TvMotes;        // x: seconds, y: how strong, z: the box's side (m), w: how large a dot of the picture is a metre off (m)

            struct Corner
            {
                float4 vertex : POSITION;       // its number as a place in the box (0..1)
                float2 texcoord : TEXCOORD0;    // which corner of the square (-1..1)
            };

            struct Dot
            {
                float4 pos : SV_POSITION;
                float2 at : TEXCOORD0;
                float3 mid : TEXCOORD1;
                float shine : TEXCOORD2;
            };

            Dot vert (Corner v)
            {
                Dot o;
                float3 id = v.vertex.xyz;
                float own = frac(id.x * 7.31 + id.y * 3.77 + id.z * 5.13), t = _TvMotes.x;
                // carried by the wind the clouds go with, up and down and round on the way
                float3 p = id * _TvMotes.z + float3(0.30, -0.035 - 0.05 * own, 0.18) * t * (0.6 + 0.8 * own);
                p += float3(sin(t * (0.5 + own) + id.y * 40.0), sin(t * (0.4 + 0.5 * own) + id.z * 50.0) * 0.6, cos(t * (0.45 + 0.6 * own) + id.x * 45.0)) * 0.30;
                float3 box = float3(_TvMotes.z, _TvMotes.z * 0.5, _TvMotes.z);
                float3 off = (frac((p - _WorldSpaceCameraPos) / box) - 0.5) * box;
                float away = max(length(off), 0.01);
                // never smaller than a dot of the picture and a bit, but then fainter: no flicker
                float real = 0.0035 + 0.0065 * own * own, least = away * _TvMotes.w * 1.35, size = max(real, least);
                o.mid = _WorldSpaceCameraPos + off;
                float3 right = UNITY_MATRIX_V[0].xyz, up = UNITY_MATRIX_V[1].xyz;
                float3 wp = o.mid + (right * v.texcoord.x + up * v.texcoord.y) * size * 1.6;
                o.pos = mul(UNITY_MATRIX_VP, float4(wp, 1.0));
                o.at = v.texcoord;
                // (brightest seen towards the sun; gone at the box's sides and right in front of the eyes)
                float sun = dot(off / away, _TvSkySun.xyz) * 0.5 + 0.5;
                o.shine = _TvMotes.y * (0.10 + 0.95 * sun * sun * sun) * saturate(real / size + 0.30)
                    * saturate((_TvMotes.z * 0.5 - away) * 0.6) * saturate(away * 1.6 - 0.8) * (0.55 + 0.45 * sin(t * (1.0 + 2.0 * own) + own * 60.0));
                return o;
            }

            float4 frag (Dot i) : SV_Target
            {
                float r = dot(i.at, i.at);
                float soft = saturate(1.0 - r);
                clip(soft * i.shine - 0.002);
                float lit = _TvShadeOn > 0.5 ? TvAirLit(i.mid) : 0.4;
                return float4(half3(1.0, 0.93, 0.72) * (soft * soft * i.shine * (0.07 + 0.93 * lit) * (1.0 - _TvNight)), 0.0);
            }
            ENDCG
        }
    }
}
