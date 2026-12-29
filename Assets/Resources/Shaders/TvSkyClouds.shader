// Paints the clouds of the run-yourself world's sky (RunSky.cs, 2026-12-28) into a picture of the whole dome (TvSky.cginc):
// fair weather clouds between 1 and 2 kilometres up, walked through step by step along every line of sight with the
// sunlight followed into them, and thin veils high above. Far too much to do for every picture on the screen, so a strip of
// the dome is painted in each frame, and the sky blends from one finished dome to the next.
Shader "O-Manager/TvSkyClouds"
{
    SubShader
    {
        Pass
        {
            Cull Off
            ZWrite Off
            ZTest Always

            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.0
            #include "UnityCG.cginc"
            #include "TvNoise.cginc"

            float4 _TvDomeStrip;    // x, y: the strip's first and last row (0..1); z: a dot (0..1)
            float4 _TvDomeSun;      // xyz: towards the sun
            float4 _TvDomeLook;     // xz: how far the clouds have gone (km); y: how much of the sky they cover (0..1); w: steps

            struct Dot
            {
                float4 pos : SV_POSITION;
                float2 uv : TEXCOORD0;
            };

            // (the square's corners are 0 and 1; laid out by hand, so nothing hangs on how Unity sets up a camera)
            Dot vert (float4 corner : POSITION)
            {
                Dot o;
                float2 at = float2(corner.x, lerp(_TvDomeStrip.x, _TvDomeStrip.y, corner.y));
                o.uv = at;
                at = at * 2.0 - 1.0;
                #if UNITY_UV_STARTS_AT_TOP
                at.y = -at.y;
                #endif
                o.pos = float4(at, 0.5, 1.0);
                return o;
            }

            #define TV_LOW 1.05
            #define TV_HIGH 2.35

            // How thick the cloud is at a place (km); fine: also its small billows
            float TvCloud (float3 p, float up, bool fine)
            {
                float3 q = float3(p.x - _TvDomeLook.x, p.y, p.z - _TvDomeLook.z);
                // where there are clouds at all: heaps some kilometres apart
                float heap = TvNoise(float3(q.x * 0.52, 0.4, q.z * 0.52)) * 0.62 + TvNoise(float3(q.x * 1.37 + 9.0, 3.7, q.z * 1.37)) * 0.38;
                // none right in front of the sun: the ground has its shadows all the time
                float3 off = p - _TvDomeSun.xyz * (p.y / _TvDomeSun.y);
                heap -= 0.26 * saturate(1.25 - dot(off, off) * (0.75 + 1.5 * TvNoise(float3(q.x * 1.1 + 5.0, 6.3, q.z * 1.1))));
                // flat below, heaped up above: the higher the narrower
                float body = heap - (1.0 - 0.66 * _TvDomeLook.y) + 0.13 - 0.34 * up * up;
                body = min(body, up * 1.5);
                if (body < -0.19) return 0.0;
                float puff = abs(TvNoise(q * 2.9 + 4.0) * 2.0 - 1.0) * 0.20 + abs(TvNoise(q * 6.3 + 14.0) * 2.0 - 1.0) * 0.12;
                if (fine) puff += abs(TvNoise(q * 14.1 + 1.0) * 2.0 - 1.0) * 0.065 + abs(TvNoise(q * 31.0 + 7.0) * 2.0 - 1.0) * 0.035;
                else puff += 0.04;
                return saturate((body + 0.17 - puff) * 7.0);
            }

            float4 frag (Dot i) : SV_Target
            {
                float2 e = (i.uv - 0.5) * 2.0;
                float r2 = dot(e, e);
                if (r2 > 1.02) return float4(0.0, 0.0, 0.0, 1.0);
                float3 d = float3(2.0 * e.x, 1.0 - r2, 2.0 * e.y) / (1.0 + r2);
                float3 sun = _TvDomeSun.xyz;
                float c = dot(d, sun);
                float3 light = float3(0.0, 0.0, 0.0);
                float through = 1.0;

                // The heaped clouds
                float low = max(d.y, 0.035);
                float from = TV_LOW / low, to = min(TV_HIGH / low, from + 7.0);
                float steps = _TvDomeLook.w, stride = (to - from) / steps;
                float jitter = frac(52.9829189 * frac(dot(floor(i.uv / _TvDomeStrip.z), float2(0.06711056, 0.00583715))));
                // forward through thin edges near the sun, evenly elsewhere
                float edge = 0.62 + 0.75 * pow(saturate(c), 10.0) + 0.20 * saturate(c);
                UNITY_LOOP
                for (int k = 0; k < 96; k++)
                {
                    if (k >= (int)steps || through < 0.02) break;
                    float3 p = d * (from + (k + 0.3 + 0.4 * jitter) * stride);
                    float up = (p.y - TV_LOW) / (TV_HIGH - TV_LOW);
                    float thick = TvCloud(p, up, true);
                    UNITY_BRANCH
                    if (thick > 0.004)
                    {
                        // how much cloud the sunlight has come through
                        float way = 0.0, s = 0.05;
                        UNITY_LOOP
                        for (int m = 0; m < 5; m++)
                        {
                            float3 l = p + sun * s;
                            way += TvCloud(l, (l.y - TV_LOW) / (TV_HIGH - TV_LOW), m < 2) * s * 0.75;
                            s *= 1.75;
                        }
                        // (light finds its way on through a cloud far better than straight: a second, slower fading)
                        float lit = exp(-way * 11.0) * 0.72 + exp(-way * 2.2) * 0.28;
                        float powder = 1.0 - 0.35 * exp(-thick * 4.0);
                        float3 here = float3(1.02, 0.97, 0.89) * (lit * edge * powder * 1.25) + lerp(float3(0.27, 0.31, 0.38), float3(0.42, 0.50, 0.62), saturate(up * 1.4));
                        float gone = exp(-thick * stride * 13.0);
                        light += here * (through * (1.0 - gone));
                        through *= gone;
                    }
                }

                // Veils of ice high above, drawn out by the wind
                float3 h = d * (8.0 / low);
                h.xz -= _TvDomeLook.xz * 0.6;
                float2 along = float2(h.x * 0.83 + h.z * 0.56, h.z * 0.83 - h.x * 0.56);
                float bend = TvNoise(float3(h.x * 0.11, 9.0, h.z * 0.11)) * 2.2;
                float veil = TvNoise(float3(along.x * 0.16, 1.0, along.y * 0.75 + bend)) * 0.5 + TvNoise(float3(along.x * 0.42, 5.0, along.y * 2.1 + bend * 2.0)) * 0.3
                    + TvNoise(float3(along.x * 1.1, 8.0, along.y * 5.3 + bend * 4.0)) * 0.2;
                float where_ = TvNoise(float3(h.x * 0.05 + 3.0, 2.0, h.z * 0.05));
                veil = smoothstep(0.48, 0.92, veil) * smoothstep(0.35, 0.75, where_) * 0.55 * smoothstep(0.05, 0.3, d.y);
                light += float3(0.92, 0.94, 0.97) * (veil * through);
                through *= 1.0 - veil;
                return float4(light, through);
            }
            ENDCG
        }
    }
}
