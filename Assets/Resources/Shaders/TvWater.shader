// The water of the 3D world (2026-12-23, Anders: "mer verkligt ... även små bäckar ... att de rinner i riktningen som
// den sluttar"): lakes and ponds, streams and ditches, and the dark pools of the bogs (TvWorldBuilderWater.cs). The light,
// the night, the fog and the snow are the same as the ground's (TvVertexLit).
//  - The bottom shows through where the water is shallow, so the shore has no hard edge; deep water is dark and brown
//    as in a Swedish forest lake, a bog's pool nearly black.
//  - The surface mirrors a sky with a dark line of forest round it, worked out from the direction alone (no second picture
//    of the world is drawn), more the flatter you look at it.
//  - Large lakes have waves (2026-12-30, Anders: "några vågor som kommer upp mot kanten"): low swells out on the water, and
//    nearer land longer ones that turn in towards the shore, rise, break in a little foam, run up the beach and draw back,
//    leaving it wet (TvSwell). Ponds have none. In the shallows the sun draws its net of light on the bottom.
//  - Lakes have small ripples. Streams run: their ripples and foam move the way the corner's flow points, faster and
//    whiter where it is steep.
// The corners carry what they need in the plain layout: the normal is the flow (x and z: which way and how fast, a flat
// surface has none), the colour r the depth (0.2 = the waterline, 1 = 1 m), g how much it froths, b the kind (0 a lake,
// 0.5 a stream, 1 a bog's pool). A lake's corners (TvWorldBuilderShore.cs) say something else: the normal which way the
// shore is, g how large the water is, b (up to 0.235) how far off the shore is.
// Drawn after the ground and still among the solid things (queue 2465), so the sun's shadows fall on it.
Shader "O-Manager/TvWater"
{
    Properties
    {
        _FogStart ("Fog start (m)", Float) = 45
        _FogEnd ("Fog end (m)", Float) = 230
        _Fade ("Cross-fade (1 = shown)", Float) = 1
        _Snow ("Snow: the water is ice", Range(0,1)) = 0
        _Fine ("Fine ripples (0 on Low)", Range(0,1)) = 1
    }
    SubShader
    {
        Tags { "RenderType"="Opaque" "Queue"="AlphaTest+15" }
        LOD 200
        Cull Back
        Blend SrcAlpha OneMinusSrcAlpha

        CGPROGRAM
        #pragma surface surf Tv vertex:tvVert finalcolor:tvFinal keepalpha noambient novertexlights nofog nolightmap fullforwardshadows
        #pragma target 3.0

        // Linear colours, as TvVertexLit
        #define TV_SUN half3(1.75, 1.54, 1.18)
        #define TV_SKY_LIGHT half3(0.592, 0.708, 0.812)
        #define TV_GROUND_LIGHT half3(0.078, 0.070, 0.038)
        #define TV_FOG half3(0.571, 0.672, 0.701)
        #include "TvNight.cginc"
        #include "TvNoise.cginc"
        #include "TvShadow.cginc"
        #include "TvSky.cginc"

        // Ultra: the finished picture of everything solid, with the metres to it in the alpha (RunFine): what stands round the
        // water is mirrored in it as it is. _TvSceneOn.x: 1 when there is one, y: how many metres a reflection reaches
        sampler2D _TvSceneMap;
        float4 _TvSceneOn;

        float _FogStart;
        float _FogEnd;
        float _Fade;
        half _Snow;
        half _Fine;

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
            half Specular;     // how strongly the sun glitters
            fixed Gloss;
            fixed Alpha;
            half3 WNormal;     // the surface's normal with its waves
            half3 WView;       // towards the eye
        };

        // The swell of a lake at a place: how high it stands over the still water (z, metres) and its slope (xy).
        // off: metres to the shore, way: towards it (0 .. 1 long), size: how large the lake is
        // crest: how close to breaking a wave is here
        float3 TvSwell (float2 at, float off, float2 way, float size, float t, out float crest)
        {
            // Towards the shore: a crest every 4.4 m, one in 3.1 s. Not in straight rows: parts of it come earlier and higher
            float bend = TvNoise(float3(at.x * 0.11, 3.0, at.y * 0.11)), high = TvNoise(float3(at.x * 0.16, t * 0.11, at.y * 0.16 + 9.0));
            float turn = off * 1.43 + t * 2.03 + bend * 7.0;
            float s = sin(turn), c = cos(turn);
            // (narrow crests and wide hollows, as real waves; steeper in front)
            float up = 0.5 + 0.5 * s, wave = up * up * (0.6 + 0.4 * up);
            float near = saturate(1.35 - off * 0.115) * saturate(length(way) * 1.5) * size;
            float high2 = 0.095 * (0.45 + 0.9 * high) * near;
            float3 swell = float3(way * (-1.0 * high2 * c * up * (1.0 + up)), high2 * (wave - 0.36));
            crest = wave * near * (0.45 + 0.9 * high);
            // Out on the water: three low swells, across each other
            float far = saturate(off * 0.16 - 0.1) * size * (0.5 + 0.8 * high);
            float2 w1 = float2(1.15, 0.52), w2 = float2(0.35, 1.72), w3 = float2(-1.55, 1.95);
            float3 a = float3(dot(at, w1), dot(at, w2), dot(at, w3)) + t * float3(1.75, 2.05, 2.5) + bend * float3(3.0, 5.0, 7.0);
            float3 amp = float3(0.028, 0.017, 0.010) * far, co = cos(a) * amp;
            swell += float3(w1 * co.x + w2 * co.y + w3 * co.z, dot(sin(a), amp));
            return swell;
        }

        // A lake's corner: which way the shore is, and how far off
        float2 TvShoreWay (float3 normal) { return normal.xz * 1.4286; }
        float TvShoreOff (float b) { return b * 51.0; }

        void tvVert (inout appdata_full v, out Input o)
        {
            UNITY_INITIALIZE_OUTPUT(Input, o);
            UNITY_BRANCH
            if (_Snow < 0.001 && v.color.b < 0.25 && v.color.g > 0.01)
            {
                float3 at = mul(unity_ObjectToWorld, float4(v.vertex.xyz, 1.0)).xyz;
                float crest;
                float up = TvSwell(at.xz, TvShoreOff(v.color.b), TvShoreWay(v.normal), v.color.g, _Time.y, crest).z;
                // (on the beach the water lies as a skin on the ground, however low the wave is: tvSurf says where it is wet)
                v.vertex.y += max(up, 0.012 - (v.color.r - 0.2) * 1.25);
            }
            o.tvDepth = -UnityObjectToViewPos(v.vertex).z;
        }

        half4 LightingTv (SurfaceOutputTv s, half3 lightDir, half atten)
        {
            half nl = saturate(dot(s.WNormal, lightDir));
            half4 c;
            #ifdef UNITY_PASS_FORWARDADD
            #if defined(SPOT)
            c.rgb = s.Albedo * _LightColor0.rgb * (nl * atten);
            #else
            c.rgb = 0;
            #endif
            #else
            // the sun's own mirror picture, broken up by the waves: broad and soft, never single sparks
            half3 h = normalize(lightDir + s.WView);
            half glint = pow(saturate(dot(s.WNormal, h)), 260.0) * s.Specular;
            c.rgb = (s.Albedo * nl + glint) * TvSunNow(TvNightNow(0.0)) * atten;
            #endif
            c.a = s.Alpha;
            return c;
        }

        // What the surface mirrors in a direction: the sky, and up to a wavy height the dark forest round the water.
        // close: 0 a lake's far shore, 1 trees close by on both sides with gaps of sky between the crowns
        half3 TvMirror (float3 r, float3 wp, half close, half night)
        {
            float el = max(r.y, 0.0);
            float2 way = r.xz / max(length(r.xz), 1e-3);
            float3 q = float3(way.x, 0.0, way.y);
            float tops = TvNoise(q * 3.7 + 3.0) * 0.35 + TvNoise(q * 11.0 + 5.0) * 0.3 + TvNoise(q * 41.0 + 8.0) * 0.35;
            float height = lerp(0.03 + 0.13 * tops, 0.02 + 0.95 * saturate(tops * 2.4 - 0.80), close);
            // Crowns with holes and ragged edges, not smooth cones (2026-12-23)
            float3 rq = float3(way.x * 27.0, el * 15.0, way.y * 27.0);
            float rag = TvNoise(rq + 13.0) * 0.6 + TvNoise(rq * 2.7 + 31.0) * 0.4;
            height *= 0.62 + 0.76 * rag;
            half3 sky = lerp(TV_FOG, half3(0.26, 0.40, 0.60), saturate(el * 1.5));
            UNITY_BRANCH
            if (_TvSkySun.w > 0.5)
            {
                half through;
                sky = TvUntone(TvSkyIn(normalize(float3(r.x, el, r.z)), night, through));
            }
            else sky *= 0.9 + 0.35 * smoothstep(0.45, 0.75, TvNoise(float3(r.x, 0.0, r.z) / (el + 0.25) * 1.3 + 21.0));
            half3 wood = lerp(half3(0.030, 0.046, 0.022), half3(0.075, 0.100, 0.045), tops * el / max(height, 0.01));
            wood *= 0.55 + 0.9 * rag;
            half trees = (1.0 - smoothstep(height * 0.8, height * 1.1 + 0.01, el)) * (1.0 - 0.75 * close * smoothstep(0.60, 0.70, rag) * smoothstep(0.05, 0.3, el));
            half3 day = lerp(sky, wood, trees);
            half3 dark = lerp(half3(0.006, 0.009, 0.017), half3(0.001, 0.0015, 0.002), trees);
            if (_TvSkySun.w > 0.5) dark = lerp(sky, half3(0.001, 0.0015, 0.002), trees);
            return lerp(day, dark, night);
        }

        // Where a place is in the finished picture (0..1), and how far off it is
        float3 TvInPicture (float3 wp)
        {
            float4 c = mul(UNITY_MATRIX_VP, float4(wp, 1.0));
            return float3(float2(c.x, c.y * _ProjectionParams.x) / max(c.w, 1e-4) * 0.5 + 0.5, c.w);
        }

        // What the mirrored line of sight meets in the finished picture: followed in longer and longer steps till it has gone in
        // behind something, then back and forth to the very place. a: how sure it is
        half4 TvMirrored (float3 wp, float3 r, float turn)
        {
            half4 found = half4(0.0, 0.0, 0.0, 0.0);
            float before = 0.0, at = 0.25 + 0.35 * turn;
            float3 q = float3(0.0, 0.0, 0.0);
            UNITY_LOOP
            for (int i = 0; i < 40; i++)
            {
                q = TvInPicture(wp + r * at);
                if (q.z < 0.1 || any(abs(q.xy - 0.5) > 0.5) || at > _TvSceneOn.y) break;
                float behind = q.z - tex2Dlod(_TvSceneMap, float4(q.xy, 0.0, 0.0)).a;
                if (behind > 0.0)
                {
                    float a = before, b = at;
                    UNITY_LOOP
                    for (int k = 0; k < 6; k++)
                    {
                        float m = (a + b) * 0.5;
                        q = TvInPicture(wp + r * m);
                        if (q.z > tex2Dlod(_TvSceneMap, float4(q.xy, 0.0, 0.0)).a) b = m; else a = m;
                    }
                    q = TvInPicture(wp + r * b);
                    half4 seen = tex2Dlod(_TvSceneMap, float4(q.xy, 0.0, 0.0));
                    // (gone in behind something near, and not into it: go on past it)
                    // (nor at the rim of a tree, where the metres are those of the tree and the sky behind it mixed)
                    float2 dot_ = 1.2 / _ScreenParams.xy;
                    float other = max(abs(tex2Dlod(_TvSceneMap, float4(q.x + dot_.x, q.y, 0.0, 0.0)).a - seen.a), abs(tex2Dlod(_TvSceneMap, float4(q.x - dot_.x, q.y, 0.0, 0.0)).a - seen.a));
                    // (nor in a thin twig: from one wave to the next it is hit and missed, which is a swarm of dots)
                    other = max(other, max(abs(tex2Dlod(_TvSceneMap, float4(q.x, q.y + dot_.y * 2.0, 0.0, 0.0)).a - seen.a), abs(tex2Dlod(_TvSceneMap, float4(q.x, q.y - dot_.y * 2.0, 0.0, 0.0)).a - seen.a)));
                    if (q.z - seen.a < 0.06 + (b - a) * 1.5 + max(b - 3.0, 0.0) * 0.03 && other < 0.3 + seen.a * (0.03 + seen.a * 0.0012))
                    {
                        float2 rim = min(q.xy, 1.0 - q.xy);
                        found = half4(seen.rgb, saturate(min(rim.x * 12.0, rim.y * 16.0)) * saturate((_TvSceneOn.y - b) * 0.05));
                        break;
                    }
                }
                before = at;
                at = at * 1.14 + 0.12;
            }
            return found;
        }

        // The slope of a little sea of round waves (xy) and its height (z)
        float3 TvWave (float3 p)
        {
            float h = TvNoise(p);
            return float3(TvNoise(p + float3(0.35, 0.0, 0.0)) - h, TvNoise(p + float3(0.0, 0.0, 0.35)) - h, h);
        }

        // Froth drawn out along the flow: the noise averaged over a short way
        float TvStreak (float3 p, float3 along)
        {
            return (TvNoise(p) + TvNoise(p + along) + TvNoise(p - along)) * 0.3333;
        }

        void surf (Input IN, inout SurfaceOutputTv o)
        {
            // Cross-fade between two levels of detail of a piece, as TvVertexLit
            if (_Fade < 0.999)
            {
                float4 clipPos = mul(UNITY_MATRIX_VP, float4(IN.worldPos, 1.0));
                float2 px = floor((clipPos.xy / max(abs(clipPos.w), 1e-5) * 0.5 + 0.5) * _ScreenParams.xy);
                float dither = frac(52.9829189 * frac(dot(px, float2(0.06711056, 0.00583715))));
                clip(_Fade >= 0 ? _Fade - dither : dither + _Fade + 1.0);
            }
            half night = TvNightNow(0.0);
            float depth = (IN.color.r - 0.2) * 1.25;                    // metres of water
            half froth = IN.color.g;
            half stream = saturate(1.0 - abs(IN.color.b - 0.5) * 4.0), pool = saturate(IN.color.b * 4.0 - 3.0);
            float3 wp = IN.worldPos;
            float3 view = normalize(_WorldSpaceCameraPos - wp);
            // The waves of a lake: the water stands higher or lower with them, so its edge runs up the beach and back
            half size = IN.color.b < 0.25 ? IN.color.g * (1.0 - step(0.001, _Snow)) : 0.0;
            float3 swell = float3(0.0, 0.0, 0.0);
            float crest = 0.0, off = TvShoreOff(IN.color.b), still = depth;
            UNITY_BRANCH
            if (size > 0.01)
            {
                froth = 0.0;
                swell = TvSwell(wp.xz, off, TvShoreWay(IN.worldNormal), size, _Time.y, crest);
                depth += swell.z;
            }
            half edge = smoothstep(0.0, lerp(0.05, 0.03, stream), depth);
            // (where a wave has just been the beach is wet: a dark skin with a shine)
            half damp = size > 0.01 ? smoothstep(-0.075 * size, -0.01, still - swell.z * 0.3 + (TvNoise(wp * 2.3) - 0.5) * 0.03) * saturate(1.4 - still * 20.0) : 0.0;
            clip(max(edge, damp) - 0.01);
            half3 up = half3(0.0, 1.0, 0.0);

            UNITY_BRANCH
            if (_Snow > 0.001)
            {
                // Frozen, with drifts of snow (2026-12-17, Anders: "is på sjöar och bäckar, med snö på")
                half streak = TvNoise(float3(wp.x * 0.35 + wp.z * 0.12, 0.0, wp.z * 1.6) * 1.3);
                half crack = 1.0 - saturate(abs(TvNoise(wp * 0.9 + 11.0) - 0.5) * 40.0);
                half3 ice = lerp(half3(0.38, 0.50, 0.58), half3(0.62, 0.72, 0.78), streak) + crack * 0.18;
                #ifndef UNITY_COLORSPACE_GAMMA
                ice = GammaToLinearSpace(ice);
                #endif
                half drift = saturate(TvNoise(wp * 0.22 + 2.1) * 2.2 - 0.55 + 0.6 * saturate(1.0 - depth * 9.0));
                half3 snow = half3(0.80, 0.84, 0.93) * (0.9 + 0.1 * TvNoise(wp * 2.7));
                o.Albedo = lerp(ice, snow, saturate(_Snow * drift * 1.25));
                o.WNormal = up;
                o.WView = view;
                o.Specular = 0.0;
                o.Alpha = edge;
                o.Emission = o.Albedo * (TvAmbientNow(1.0, night) + TvNightLights(wp, up, 0.0, night, false));
            }
            else
            {
                float dist = IN.tvDepth;
                float t = _Time.y;
                // How many metres one pixel covers along the water: waves smaller than that are left out, not left to flicker
                float seen = dist * 0.0016 / max(view.y, 0.04);
                float3 slope = float3(0.0, 0.0, 0.0);
                half foam = 0.0;
                UNITY_BRANCH
                if (stream > 0.01)
                {
                    // Running water: the pattern is carried along the flow for a while and then starts again, two of them
                    // half a turn apart, so it never tears however the stream bends
                    float3 flow = float3(IN.worldNormal.x, 0.0, IN.worldNormal.z);
                    float speed = length(flow);
                    float3 way = flow / max(speed, 1e-3);
                    float3 run = flow * 2.2;                             // metres a second
                    float a = frac(t * 0.45), b = frac(t * 0.45 + 0.5);
                    float wb = abs(1.0 - 2.0 * a), wa = 1.0 - wb;
                    float3 pa = wp - run * ((a - 0.5) * 2.2222), pb = wp - run * ((b - 0.5) * 2.2222) + 37.3;
                    float big = saturate(1.6 - seen * 6.0), fine = saturate(1.6 - seen * 14.0) * _Fine;
                    float amp = 0.22 + 1.1 * speed;
                    slope = (TvWave(pa * 3.1) * wa + TvWave(pb * 3.1) * wb) * (0.80 * amp * big);
                    UNITY_BRANCH
                    if (fine > 0.01) slope += (TvWave(pa * 8.3 + 5.0) * wa + TvWave(pb * 8.3 + 5.0) * wb) * (0.70 * amp * fine);
                    UNITY_BRANCH
                    if (speed > 0.12)
                    {
                        float3 s = way * 1.5;
                        float f = TvStreak(pa * 9.0, s) * wa + TvStreak(pb * 9.0, s) * wb;
                        float g = TvNoise(pa * 27.0) * wa + TvNoise(pb * 27.0) * wb, big2 = TvNoise(pa * 2.1 + 60.0) * wa + TvNoise(pb * 2.1 + 60.0) * wb;
                        // white where it falls steeply, thin lines along the current elsewhere
                        float level = 0.76 - 0.18 * froth;
                        foam = smoothstep(level, level + 0.22, f + (g - 0.5) * 0.30 * _Fine * fine + (big2 - 0.5) * 0.45) * saturate(0.30 + 0.6 * froth) * edge;
                    }
                }
                else
                {
                    // Still water: a light wind's waves in two directions, in gusts with calm, glossy patches between; a bog's
                    // pool lies nearly like a mirror
                    float gust = smoothstep(0.30, 0.70, TvNoise(float3(wp.x * 0.045 + t * 0.03, 1.0, wp.z * 0.045 + t * 0.02)));
                    float calm = lerp(0.35 + 0.65 * gust, 0.10, pool) * saturate(0.3 + depth * 2.0);
                    float big = saturate(1.6 - seen * 1.3), mid = saturate(1.6 - seen * 4.0) * max(_Fine, 1.0 - 2.0 * size), fine = saturate(1.6 - seen * 11.0) * _Fine;     // (Low has the swell instead of the middle ones)
                    float2 r = float2(wp.x * 0.8 + wp.z * 0.6, wp.z * 0.8 - wp.x * 0.6);
                    slope = TvWave(float3(wp.x * 0.9 + t * 0.42, t * 0.10, wp.z * 1.5 + t * 0.55)) * (0.10 * big);
                    // (far out only the big waves are left: nothing more is read there)
                    UNITY_BRANCH
                    if (mid > 0.01) slope += TvWave(float3(r.x * 2.6 - t * 0.55, t * 0.22 + 7.0, r.y * 3.9 + t * 0.65)) * (0.14 * mid);
                    UNITY_BRANCH
                    if (fine > 0.01) slope += TvWave(float3(wp.x * 8.5 + t * 0.9, t * 0.5 + 3.0, wp.z * 10.0 - t * 1.1)) * (0.11 * fine);
                    slope *= calm;
                    UNITY_BRANCH
                    if (size > 0.01)
                    {
                        slope.xy += swell.xy * saturate(1.5 - seen * 1.6);
                        UNITY_BRANCH
                        if (off < 7.0 && dist < 90.0)
                        {
                            // Foam: along the water's edge where it runs up, and on a crest that breaks in the shallows; torn to
                            // lace by two noises that drift apart
                            float big3 = TvNoise(float3(wp.x * 1.7, t * 0.25, wp.z * 1.7)), n1 = TvNoise(float3(wp.x * 7.3, t * 0.5, wp.z * 7.3)), n2 = 0.5;
                            UNITY_BRANCH
                            if (_Fine > 0.5) n2 = TvNoise(float3(wp.x * 17.0 + 4.0, t * 0.7, wp.z * 17.0));
                            // (threads round bubbles, not patches)
                            float lace = (1.0 - abs(n1 * 2.0 - 1.0)) * 0.5 + (1.0 - abs(n2 * 2.0 - 1.0)) * 0.3 + big3 * 0.3;
                            float rim = (1.0 - smoothstep(0.012, 0.075, depth)) * smoothstep(0.0, 0.012, depth);
                            float torn = smoothstep(0.30, 0.95, crest * 1.5) * saturate(1.35 - off * 0.42);
                            float left = saturate(1.0 - off * 0.30) * 0.45;      // (what the last one left behind)
                            foam = smoothstep(0.70, 1.02, lace * 0.70 + max(max(rim * 0.42, torn * 0.36), left * 0.32)) * (0.35 + 0.30 * _Fine) * saturate(size * 1.6) * edge;
                        }
                    }
                }
                half3 n = normalize(half3(-slope.x, 1.0, -slope.y));

                // The water itself: what light it sends back, and how much of the bottom it hides
                half3 body = lerp(half3(0.016, 0.026, 0.024), half3(0.016, 0.018, 0.012), stream);
                body = lerp(body, half3(0.012, 0.008, 0.004), pool);
                half hide = 1.0 - exp(-max(depth, 0.0) * lerp(lerp(3.6, 11.0, stream), 14.0, pool));
                // (Schlick: 2 % straight down, all of it along the surface)
                half f0 = 1.0 - saturate(dot(n, view));
                half f2 = f0 * f0;
                // (running water throws up small faces of its surface everywhere, so it shines from above too)
                half fresnel = (0.02 + 0.07 * stream + 0.98 * f2 * f2 * f0) * 0.9;
                float3 r2 = reflect(-view, n);
                half3 mirror = TvMirror(r2, wp, max(stream * 0.8, pool * 0.45), night);
                UNITY_BRANCH
                if (_TvSceneOn.x > 0.5)
                {
                    // (a ripple turns the line of sight; it is never sent down into the water)
                    float3 r3 = normalize(float3(r2.x, max(r2.y, 0.015), r2.z));
                    half4 seen = TvMirrored(wp, r3, TvPixelTurn(wp));
                    mirror = lerp(mirror, TvUntone(seen.rgb), seen.a);
                }
                half cover = 1.0 - (1.0 - hide) * (1.0 - fresnel);
                // The sun's net of light on the bottom, where the water is shallow (seen a little shifted, as water bends the sight)
                half net = 0.0;
                UNITY_BRANCH
                if (_Fine > 0.5 && stream < 0.01 && pool < 0.01 && depth > 0.03 && depth < 0.9 && dist < 26.0 && night < 0.5)
                {
                    float2 q = wp.xz - view.xz / max(view.y, 0.3) * depth * 0.6;
                    float wob = TvNoise(float3(q.x * 1.1, t * 0.3 + 5.0, q.y * 1.1)) * 1.3;
                    float r1 = 1.0 - abs(TvNoise(float3(q.x * 2.6 + wob, t * 0.55, q.y * 2.6 - wob)) * 2.0 - 1.0);
                    float r2 = 1.0 - abs(TvNoise(float3(q.y * 3.3 - wob + 11.0, t * 0.47 + 7.0, q.x * 3.3 + wob)) * 2.0 - 1.0);
                    net = pow(saturate(r1 * 0.55 + r2 * 0.45), 7.0) * saturate(depth * 9.0) * saturate(1.0 - depth * 1.1) * saturate(2.0 - dist * 0.077);
                }
                half3 foamC = half3(0.44, 0.48, 0.48);
                half lit = net * 0.30 * (1.0 - hide) * (1.0 - fresnel) * (1.0 - foam);
                half a1 = cover + (1.0 - cover) * max(foam, lit);
                half k = 1.0 / max(a1, 0.01);
                // (divided by the cover, as the blending multiplies by it again)
                o.Albedo = (body * hide * (1.0 - fresnel) * (1.0 - foam) + foamC * foam + half3(0.46, 0.44, 0.30) * lit) * k;
                o.WNormal = n;
                o.WView = view;
                o.Specular = 0.5 * k * (1.0 - foam) * saturate(1.3 - dist * 0.012) * (1.0 - night);
                o.Emission = mirror * (fresnel * (1.0 - foam) * k) + o.Albedo * (TvAmbientNow(1.0, night) + TvNightLights(wp, n, 0.0, night, false));
                o.Alpha = a1 * edge;
                UNITY_BRANCH
                if (damp > edge)
                {
                    // (only wet: the beach shows through, darker)
                    half wet = damp * (0.42 + 0.35 * fresnel) * (1.0 - edge);
                    half all_ = o.Alpha + wet * (1.0 - o.Alpha);
                    o.Albedo *= o.Alpha / max(all_, 0.01);
                    o.Emission = (o.Emission * o.Alpha + mirror * (fresnel * wet * 0.5)) / max(all_, 0.01);
                    o.Specular *= edge;
                    o.Alpha = all_;
                }
            }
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
            color.rgb = TvTone(max(color.rgb, 0.0)) * (o.Alpha * (1.0 - smoothstep(_FogStart, _FogEnd, IN.tvDepth)));
            #else
            float3 c = TvTone(max(color.rgb, 0.0));
            float fog = TvFogOver(_FogStart, _FogEnd, IN.tvDepth, IN.worldPos - _WorldSpaceCameraPos, TvNightNow(0.0));
            color.rgb = lerp(c, TvHaze(TvNightNow(0.0), IN.worldPos - _WorldSpaceCameraPos), fog);
            color.a = o.Alpha;
            #endif
        }
        ENDCG
    }
    Fallback "Diffuse"
}
