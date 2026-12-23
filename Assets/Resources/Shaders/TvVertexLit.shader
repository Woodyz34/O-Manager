// The 3D view of a TV control (TV/TvWorldView.cs). The light is worked out here and not taken from the scene, so the
// picture looks the same whatever lights and quality settings the game has: a warm sun (the scene's sun gives only the
// direction and the shadows), light from the sky above and from the ground below, film-like tone mapping (ACES) and fog
// into the sky colour far away. The colour comes from every corner of the mesh (written in sRGB), times _Color. The
// ground also gets a fine grain (_DetailTex, repeated every 5 metres). Also used by the run-yourself game mode's world
// (RunYourself/RunWorld.cs), which sets the fog to its own view distance.
// The ground can also get the forest floor (_FloorTex, 2026-11-25): moss, needles and twigs multiplied on its colour.
// Everything else (houses, trees, stones, people) can get a surface grain too (_Surface, 2026-11-20, Anders: the
// objects as lively as the ground): soft patches and specks from noise worked out of the place in 3D, never repeating,
// lighter and darker and richer in colour, so no face is one flat colour.
Shader "O-Manager/TvVertexLit"
{
    Properties
    {
        _Color ("Color", Color) = (1,1,1,1)
        _DetailTex ("Ground grain", 2D) = "white" {}
        _Detail ("Ground grain strength", Range(0,1)) = 0
        _Surface ("Surface grain strength", Range(0,1)) = 0
        _FloorTex ("Forest floor", 2D) = "white" {}
        _Floor ("Forest floor strength", Range(0,1)) = 0
        _ReliefFar ("Ground relief out to (m); 0 = none (Low)", Float) = 0
        _FogStart ("Fog start (m)", Float) = 45
        _FogEnd ("Fog end (m)", Float) = 230
        _Fade ("Cross-fade (1 = shown)", Float) = 1
        _DayAlways ("Lit as by day even at night (the hand holding the map)", Float) = 0
        _Snow ("Snow cover (run-yourself Snow)", Range(0,1)) = 0
    }
    SubShader
    {
        Tags { "RenderType"="Opaque" }
        LOD 200
        Cull Back

        CGPROGRAM
        #pragma surface surf Tv vertex:tvVert finalcolor:tvFinal addshadow noambient novertexlights nofog nolightmap fullforwardshadows
        #pragma target 3.0

        // Linear colours, already times their strength
        #define TV_SUN half3(1.75, 1.54, 1.18)
        #define TV_SKY_LIGHT half3(0.592, 0.708, 0.812)
        #define TV_GROUND_LIGHT half3(0.078, 0.070, 0.038)
        #define TV_FOG half3(0.571, 0.672, 0.701)
        #include "TvNight.cginc"
        #include "TvNoise.cginc"
        #include "TvShadow.cginc"

        fixed4 _Color;
        sampler2D _DetailTex;
        half _Detail;
        sampler2D _FloorTex;
        half _Floor;
        float _ReliefFar;
        half _Surface;
        // The TV's fog starts at 45 m and the sky takes over at 230 m; the run-yourself world sets its own (RunWorld)
        float _FogStart;
        float _FogEnd;
        float _Fade;
        half _DayAlways;
        half _Snow;

        struct Input
        {
            float4 color : COLOR;
            float3 worldPos;
            float3 worldNormal;
            float tvDepth;
        };

        struct SurfaceOutputTv
        {
            fixed3 Albedo;
            fixed3 Normal;
            fixed3 Emission;
            half Specular;
            fixed Gloss;
            fixed Alpha;
            half3 WNormal;     // the world normal with the ground's relief on it
        };

        void tvVert (inout appdata_full v, out Input o)
        {
            UNITY_INITIALIZE_OUTPUT(Input, o);
            o.tvDepth = -UnityObjectToViewPos(v.vertex).z;
        }

        half4 LightingTv (SurfaceOutputTv s, half3 lightDir, half atten)
        {
            half nl = saturate(dot(s.WNormal, lightDir));
            half4 c;
            #ifdef UNITY_PASS_FORWARDADD
            // Night-O: a headlamp (a Unity spot light with shadows, RunWorld) adds its light in a pass of its own. Only
            // spot lights count; any other light in the scene stays out of the 3D world, as before.
            #if defined(SPOT)
            c.rgb = s.Albedo * _LightColor0.rgb * (nl * atten);
            #else
            c.rgb = 0;
            #endif
            #else
            c.rgb = s.Albedo * TvSunNow(TvNightNow(_DayAlways)) * (nl * atten);
            #endif
            c.a = s.Alpha;
            return c;
        }

        // The forest floor's own height (0..1) at a place: moss cushions half a metre and 15 cm across
        float TvCushions (float3 p)
        {
            return TvNoise(p * 2.3 + 9.0) * 0.5 + TvNoise(p * 8.1 + 2.0) * 0.5;
        }

        void surf (Input IN, inout SurfaceOutputTv o)
        {
            // Cross-fade between two levels of detail of a piece (RunWorld, 2026-11-26): the coming one shows on a share
            // _Fade (0..1) of the pixels, the going one (_Fade -1..-2) on exactly the other pixels, so nothing pops
            if (_Fade < 0.999)
            {
                float4 clipPos = mul(UNITY_MATRIX_VP, float4(IN.worldPos, 1.0));
                float2 px = floor((clipPos.xy / max(abs(clipPos.w), 1e-5) * 0.5 + 0.5) * _ScreenParams.xy);
                float dither = frac(52.9829189 * frac(dot(px, float2(0.06711056, 0.00583715))));
                clip(_Fade >= 0 ? _Fade - dither : dither + _Fade + 1.0);
            }
            float3 c = IN.color.rgb;
            half night = TvNightNow(_DayAlways);
            // A street lamp's glass glows at night (Night-O)
            half glow = night > 0.001 && TvIsLampGlass(IN.color.rgb) ? night : 0.0;
            half window = night > 0.001 && glow <= 0.0 && TvIsWarmWindow(IN.color.rgb) ? night : 0.0;
            #ifndef UNITY_COLORSPACE_GAMMA
            c = GammaToLinearSpace(c);
            #endif
            c *= _Color.rgb;
            // Two layers turned against each other, so the ground's grain does not repeat either
            float2 g = IN.worldPos.xz;
            half grain = tex2D(_DetailTex, g * 0.2).r * 0.5 + tex2D(_DetailTex, float2(g.x * 0.4161 + g.y * 0.9093, g.y * 0.4161 - g.x * 0.9093) * 0.1367 + 0.3).r * 0.5;
            c *= lerp(1.0, grain, _Detail);
            // The forest floor (2026-11-25), every 2.5 m, about 1 on average: needles, twigs and leaves where the ground is
            // brown (rgb), shoots of moss where it is green (a) (2026-12-23, Docs/floor_tile.py; 2.2 is full white)
            // (not on steep faces such as cliffs, where it would run down in stripes)
            float3 wn = normalize(IN.worldNormal);
            half level = saturate(wn.y * 2.5 - 1.25);
            half mossy = saturate((IN.color.g - max(IN.color.r, IN.color.b)) * 12.0);
            if (_Floor > 0.001)
            {
                half4 bed = tex2D(_FloorTex, g * 0.4) * 2.2;
                c *= lerp((half3)1.0, lerp(bed.rgb, bed.aaa, mossy), _Floor * level);
            }
            // The floor is not flat as a carpet (2026-12-22): cushions of moss and grass that catch the light on one side
            // and are darker down between them, near the runner. Green ground most, paths and bare earth less.
            half relief = _ReliefFar > 0.5 ? _Floor * level * saturate(1.6 - IN.tvDepth * 1.6 / _ReliefFar) : 0.0;
            UNITY_BRANCH
            if (relief > 0.01)
            {
                relief *= 0.3 + 0.7 * mossy;
                float3 q = IN.worldPos;
                float h0 = TvCushions(q);
                float2 slope = float2(TvCushions(q + float3(0.04, 0, 0)), TvCushions(q + float3(0, 0, 0.04))) - h0;
                wn = normalize(wn - float3(slope.x, 0, slope.y) * (3.2 * relief * (1.0 - 0.55 * night)));    // (a headlamp's light comes in low: gentler, or black holes)
                c *= max(0.2, 1.0 + relief * (h0 - 0.5) * 1.3);
            }
            UNITY_BRANCH
            if (_Surface > 0.001)
            {
                half v = TvSurfaceGrain(IN.worldPos, IN.tvDepth);
                // Not dirt but life (Anders, 2026-11-20): the grain goes both lighter and darker, and the light specks
                // make the colour stronger, never greyer; the colours as a whole a little richer
                c *= 1.0 + v * 0.75 * _Surface;
                half l = dot(c, half3(0.2126, 0.7152, 0.0722));
                c = max(0.0, lerp(l.xxx, c, 1.0 + _Surface * (0.14 + max(v, 0.0) * 1.4)));
            }
            // Snow (2026-12-17, Anders: a winter theme, "fina reflektioner på natten"): the level ground white, a little
            // blue in its hollows, thinner in patches (no glints: 2026-12-18, Anders: white dots at night)
            UNITY_BRANCH
            if (_Snow > 0.001)
            {
                half flatness = saturate(IN.worldNormal.y * 4.0 - 2.6);
                half patch = saturate(0.55 + 0.6 * TvNoise(IN.worldPos * 0.31 + 5.7));
                half3 snow = half3(0.80, 0.84, 0.93) * (0.9 + 0.1 * TvNoise(IN.worldPos * 2.7));
                // Lakes and streams freeze (2026-12-17, Anders: "is på sjöar och bäckar, med snö på"): grey-blue ice with
                // pale cracks and streaks, and drifts of snow on it that leave bare, swept patches between them
                float3 vc = IN.color.rgb;
                if (vc.b > vc.r + 0.12 && vc.b > vc.g + 0.04 && vc.g > vc.r + 0.04)
                {
                    half streak = TvNoise(float3(IN.worldPos.x * 0.35 + IN.worldPos.z * 0.12, 0.0, IN.worldPos.z * 1.6) * 1.3);
                    half crack = 1.0 - saturate(abs(TvNoise(IN.worldPos * 0.9 + 11.0) - 0.5) * 40.0);
                    half3 ice = lerp(half3(0.38, 0.50, 0.58), half3(0.62, 0.72, 0.78), streak) + crack * 0.18;
                    #ifndef UNITY_COLORSPACE_GAMMA
                    ice = GammaToLinearSpace(ice);
                    #endif
                    c = ice;
                    patch = saturate(TvNoise(IN.worldPos * 0.22 + 2.1) * 2.2 - 0.55);
                }
                half cover = saturate(_Snow * flatness * patch * 1.25);
                c = lerp(c, snow, cover);
            }
            o.Albedo = c;
            // Light from the sky and the ground; at night also from the lamps (the headlamps, street lamps), and the
            // glow of a lamp's glass
            o.WNormal = wn;
            half up = wn.y * 0.5 + 0.5;
            half3 lamps = TvNightLights(IN.worldPos, wn, 0.0, night, false);
            o.Emission = c * (TvAmbientNow(up, night) + lamps) + TV_GLOW_LAMP * glow + TV_GLOW_WINDOW * window;
            o.Specular = max(glow, window);   // (not used for light: carries the glow to the fog, tvFinal)
            o.Alpha = 1;
        }

        float3 TvFit (float3 v)
        {
            float3 a = v * (v + 0.0245786) - 0.000090537;
            float3 b = v * (0.983729 * v + 0.4329510) + 0.238081;
            return a / b;
        }

        // ACES film tone mapping, as in the look test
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

        void tvFinal (Input IN, SurfaceOutputTv o, inout fixed4 color)
        {
            #ifdef UNITY_PASS_FORWARDADD
            // a lamp's own pass is added on top: its light tone mapped and faded out in the (black) fog
            color.rgb = TvTone(max(color.rgb, 0.0)) * (1.0 - smoothstep(_FogStart, _FogEnd, IN.tvDepth));
            #else
            float3 c = TvTone(max(color.rgb, 0.0));
            // A glowing lamp is seen far through the night (Night-O)
            float fog = smoothstep(_FogStart, _FogEnd, IN.tvDepth) * (1.0 - 0.75 * saturate(o.Specular));
            color.rgb = lerp(c, TvFogNow(TvNightNow(_DayAlways)), fog);
            #endif
        }
        ENDCG
    }
    Fallback "Diffuse"
}
