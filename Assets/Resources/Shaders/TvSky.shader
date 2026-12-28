// The sky behind the run-yourself world on Medium and up (RunSky.cs, 2026-12-28); Low keeps one plain colour. Drawn as the
// camera's skybox, after everything solid, so it costs only where the sky is seen. See TvSky.cginc.
Shader "O-Manager/TvSky"
{
    SubShader
    {
        Tags { "Queue"="Background" "RenderType"="Background" "PreviewType"="Skybox" }
        Pass
        {
            Cull Off
            ZWrite Off

            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.0
            #include "UnityCG.cginc"
            #define TV_SUN half3(1.75, 1.54, 1.18)
            #define TV_SKY_LIGHT half3(0.592, 0.708, 0.812)
            #define TV_GROUND_LIGHT half3(0.078, 0.070, 0.038)
            #define TV_FOG half3(0.571, 0.672, 0.701)
            #include "TvNight.cginc"
            #include "TvSky.cginc"

            struct Dot
            {
                float4 pos : SV_POSITION;
                float3 way : TEXCOORD0;
            };

            Dot vert (float4 corner : POSITION)
            {
                Dot o;
                o.pos = UnityObjectToClipPos(corner);
                o.way = corner.xyz;
                return o;
            }

            float TvHash (float3 p)
            {
                p = frac(p * 0.1031);
                p += dot(p, p.zyx + 31.32);
                return frac((p.x + p.y) * p.z);
            }

            // A star here and there: the sky seen as the six sides of a box, each in small squares
            half3 TvStars (float3 d, float wide)
            {
                float3 a = abs(d);
                float most = max(a.x, max(a.y, a.z));
                float2 on = most == a.y ? d.xz / a.y : most == a.x ? d.yz / a.x : d.xy / a.z;
                float side = most == a.y ? 1.0 : most == a.x ? 2.0 + step(0.0, d.x) : 4.0 + step(0.0, d.z);
                float2 cell = floor(on * 60.0);
                float bright = TvHash(float3(cell, side));
                if (bright < 0.88) return half3(0.0, 0.0, 0.0);
                float2 at = float2(TvHash(float3(cell, side + 10.0)), TvHash(float3(cell, side + 20.0))) * 0.7 + 0.15;
                float off = length(on * 60.0 - cell - at) / 60.0;
                // (most are faint, a few bright, and the bright ones a little larger)
                bright = pow((bright - 0.88) / 0.12, 9.0);
                wide *= 0.55 + 0.45 * bright;
                float tint = TvHash(float3(cell, side + 30.0));
                return lerp(half3(1.0, 0.86, 0.70), half3(0.75, 0.86, 1.0), tint) * ((bright * 0.85 + 0.022) * saturate(1.4 - off / wide));
            }

            float4 frag (Dot i) : SV_Target
            {
                float3 d = normalize(i.way);
                float wide = max(length(fwidth(d)) * 1.3, 0.0008);     // (a dot of the picture)
                half night = _TvNight;
                half through;
                half3 c = TvSkyIn(d, night, through);
                float s = dot(d, _TvSkySun.xyz);
                UNITY_BRANCH
                if (night > 0.5)
                {
                    c += TvStars(d, wide) * (through * smoothstep(0.04, 0.25, d.y));
                    // the moon, half a degree across, with a glow
                    float3 off = d - _TvSkySun.xyz;
                    float m = length(off);
                    float disc = s > 0.0 ? saturate((0.0085 - m) / 0.0006) : 0.0;
                    float marks = 0.80 + 0.20 * smoothstep(-0.3, 0.4, sin(off.x * 520.0 + 1.0) * sin(off.y * 610.0) + sin(off.z * 380.0 + 2.0) * 0.5);
                    c = lerp(c, half3(0.80, 0.82, 0.78) * marks, disc * through);
                    c += half3(0.030, 0.034, 0.044) * (pow(saturate(s), 90.0) + 2.0 * pow(saturate(s), 1500.0)) * (0.4 + 0.6 * through);
                }
                else
                {
                    // the sun: brighter than the picture can show, so on Ultra it shines out over what is round it (TvFine)
                    float disc = smoothstep(0.99990, 0.99996, s);
                    float glow = pow(saturate(s), 1400.0) * 0.9 + pow(saturate(s), 260.0) * 0.30;
                    c += half3(1.0, 0.92, 0.74) * (glow * through);
                    c = lerp(c, half3(14.0, 12.6, 9.8), disc * through);
                }
                // (a hair of grain, or the smooth blue would show as bands)
                float grain = frac(52.9829189 * frac(dot(floor(i.pos.xy), float2(0.06711056, 0.00583715)))) - 0.5;
                c = max(c + grain * (1.0 / 255.0) * (0.25 + c), 0.0);
                // how far off it is, for what is worked out over the finished picture (TvFine); never seen
                return float4(c, _TvFine > 0.5 ? 5000.0 : 1.0);
            }
            ENDCG
        }
    }
}
