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
        _Paving ("Town paving: 0 none, 1 asphalt with pavements, 2 the old stone town's cobbles", Float) = 0
        _Lawn ("Green ground is mown lawn (towns)", Range(0,1)) = 0
        _PaveTex ("Town atlas (slabs, setts)", 2D) = "white" {}
        _Snow ("Snow cover (run-yourself Snow)", Range(0,1)) = 0
        _HazeFoot ("Haze up to a height: from y, over so many metres (a mast beyond the drawn world)", Vector) = (-1000000,1,0,0)
        _LampTint ("Colour of a glowing lamp (the masts' are red)", Color) = (1,1,1,1)
    }
    SubShader
    {
        Tags { "RenderType"="Opaque" }
        LOD 200
        Cull Back

        CGPROGRAM
        #pragma surface surf Tv vertex:tvVert finalcolor:tvFinal keepalpha addshadow noambient novertexlights nofog nolightmap fullforwardshadows
        #pragma target 3.0

        // Linear colours, already times their strength
        #define TV_SUN half3(1.75, 1.54, 1.18)
        #define TV_SKY_LIGHT half3(0.592, 0.708, 0.812)
        #define TV_GROUND_LIGHT half3(0.078, 0.070, 0.038)
        #define TV_FOG half3(0.571, 0.672, 0.701)
        #include "TvNight.cginc"
        #include "TvNoise.cginc"
        #include "TvShadow.cginc"
        #include "TvFoot.cginc"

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
        half4 _LampTint;
        float4 _HazeFoot;
        half _Snow;
        half _Lawn;
        half _Paving;
        sampler2D _PaveTex;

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

        // A hash of a whole-number place (no sin, so it holds far from the origin)
        float TvHash (float3 p)
        {
            p = frac(p * 0.1031);
            p += dot(p, p.zyx + 31.32);
            return frac((p.x + p.y) * p.z);
        }

        // A picture of the town atlas (4 x 4, TvTownAtlas) on the ground
        half4 TvPave (float tile, float2 uv, float2 dx, float2 dy)
        {
            float2 f = frac(uv);
            float2 cell = float2(fmod(tile, 4.0), floor(tile / 4.0));
            float2 q = float2(cell.x + 0.03125 + f.x * 0.9375, cell.y + 0.03125 + (1.0 - f.y) * 0.9375) * 0.25;
            return tex2Dgrad(_PaveTex, float2(q.x, 1.0 - q.y), dx * 0.234375, dy * 0.234375);
        }

        // How much of a pixel w wide round x lies between a and b
        float TvBetween (float x, float a, float b, float w)
        {
            return saturate((min(x + w * 0.5, b) - max(x - w * 0.5, a)) / w);
        }

        // A town's streets (2026-12-22): asphalt with mended patches and manhole covers, and along the houses a
        // pavement of slabs with a granite kerb and a gutter. house = metres to the nearest house wall (the corners'
        // alpha, up to 8 m). In a lane narrower than two pavements they meet, so lanes are paved right across. The old
        // stone town: setts all over, worn smooth in the middle, with a row of slabs along the walls.
        float3 TvPaving (float3 c, float3 wp, float house, float depth)
        {
            float2 g = wp.xz;
            float2 dx = ddx(g), dy = ddy(g);
            float w = max(max(length(dx), length(dy)), 1e-4), dw = max(abs(ddx(house)) + abs(ddy(house)), 1e-4);
            // the houses' foot: a little darker where the sky does not reach
            float foot = 1.0 - 0.35 * saturate(1.0 - house / 0.9) * saturate(1.0 - house / 0.9);
            bool old = _Paving > 1.5;
            if (old)
            {
                float2 r = float2(g.x * 0.921 + g.y * 0.389, g.y * 0.921 - g.x * 0.389);
                float2 rx = float2(dx.x * 0.921 + dx.y * 0.389, dx.y * 0.921 - dx.x * 0.389), ry = float2(dy.x * 0.921 + dy.y * 0.389, dy.y * 0.921 - dy.x * 0.389);
                half4 setts = TvPave(14.0, r / 1.6, rx / 1.6, ry / 1.6);
                float edge = TvBetween(house, 0.0, 0.75, dw);
                float3 s = c * setts.rgb * 1.75;
                UNITY_BRANCH
                if (edge > 0.0) s = lerp(s, c * TvPave(13.0, r / 2.4, rx / 2.4, ry / 2.4).rgb * 1.15, edge);
                return s * foot * (0.88 + 0.24 * TvNoise(wp * 0.35));
            }
            // Only what a pixel shows is worked out: the slabs or the asphalt, both just where they meet in one pixel
            const float Walk = 1.9;
            float walk = TvBetween(house, 0.0, Walk, dw);
            float kerb = TvBetween(house, Walk, Walk + 0.16, dw);
            float3 road = c, pave = c;
            UNITY_BRANCH
            if (walk > 0.0)
            {
                // The pavement: slabs, their colour a little warmer and lighter than the street
                half4 slabs = TvPave(13.0, float2(g.x * 0.94 + g.y * 0.342, g.y * 0.94 - g.x * 0.342) / 2.4, dx / 2.4, dy / 2.4);
                pave = c * float3(1.42, 1.38, 1.30) * slabs.rgb;
            }
            UNITY_BRANCH
            if (walk + kerb < 0.999)
            {
                // The asphalt (2026-12-23: it was one even grey): worn pale where it is driven and trodden, darker and coarser
                // where it is not, stains of oil and old rain, the stones in it close by; laid in lanes with a seam between
                // them; mended patches a shade apart with a dark tar seam round them, and a manhole here and there
                float wear = TvNoise(float3(g * 0.21, 4.0)), blot = TvNoise(float3(g * 0.9, 12.0)), fine = TvNoiseAA(float3(g * 6.5, 21.0), w * 6.5);
                road *= 0.80 + 0.30 * smoothstep(0.25, 0.75, wear * 0.6 + blot * 0.25 + fine * 0.15);
                road *= lerp(float3(1.0, 1.0, 1.0), float3(1.05, 1.0, 0.92), smoothstep(0.45, 0.8, TvNoise(float3(g * 0.13, 40.0))));
                // (oil, and gum trodden flat: small dark spots in some places)
                float oil = smoothstep(0.70, 0.80, TvNoise(float3(g * 1.3, 55.0)) * 0.75 + fine * 0.25) * step(0.45, wear);
                road *= 1.0 - 0.30 * oil;
                UNITY_BRANCH
                if (w < 0.02)
                {
                    float stone = TvNoiseAA(float3(g * 85.0, 3.0), w * 85.0), pit = TvNoiseAA(float3(g * 38.0, 8.0), w * 38.0);
                    road *= 1.0 + (stone - 0.5) * 0.40 + (pit - 0.5) * 0.28;
                }
                // the seams between the lanes it was laid in, 3.6 m wide, a little wavy, gone in places
                float2 lane = float2(g.x * 0.743 + g.y * 0.669, g.y * 0.743 - g.x * 0.669);
                float along = lane.x + (TvNoise(float3(lane.y * 0.4, 1.0, 6.0)) - 0.5) * 0.12;
                float seam = (frac(along / 3.6) - 0.5) * 3.6;
                road *= 1.0 - 0.30 * TvBetween(seam, -0.012, 0.012, w) * step(0.42, TvNoise(float3(lane * 0.17, 30.0)));
                road *= 0.97 + 0.06 * TvHash(float3(floor(along / 3.6), 5.0, 2.0));
                float2 cell = floor(g / 9.0);
                float h2 = TvHash(float3(cell, 7.0));
                float2 at = g - (cell + 0.5) * 9.0;
                UNITY_BRANCH
                if (h2 < 0.45)
                {
                    float h1 = TvHash(float3(cell, 3.0)), h3 = TvHash(float3(cell, 13.0));
                    float2 turn = float2(cos(h1 * 6.28), sin(h1 * 6.28));
                    float2 q = float2(at.x * turn.x + at.y * turn.y, at.y * turn.x - at.x * turn.y);
                    float2 half_ = float2(0.6 + 2.6 * h3, 0.4 + 0.9 * frac(h3 * 7.0));
                    float inside = TvBetween(q.x, -half_.x, half_.x, w) * TvBetween(q.y, -half_.y, half_.y, w);
                    float inner = TvBetween(q.x, -half_.x + 0.05, half_.x - 0.05, w) * TvBetween(q.y, -half_.y + 0.05, half_.y - 0.05, w);
                    road *= 1.0 - inside * (0.16 * frac(h3 * 13.0) + 0.05) - (inside - inner) * 0.28;
                }
                else if (h2 > 0.72 && (_Paving < 1.1 || house < 7.9))
                {
                    float2 a2 = at - (float2(TvHash(float3(cell, 3.0)), TvHash(float3(cell, 13.0))) - 0.5) * 4.0;
                    float r = length(a2);
                    float lid = TvBetween(r, -1.0, 0.33, w), rim = TvBetween(r, 0.30, 0.36, w);
                    float grid = saturate(TvBetween(frac(a2.x * 11.0), 0.0, 0.35, w * 11.0) + TvBetween(frac(a2.y * 11.0), 0.0, 0.35, w * 11.0));
                    road = lerp(road, float3(0.045, 0.043, 0.040) * (1.0 + 0.9 * grid), lid);
                    road *= 1.0 - 0.45 * rim;
                }
                // thin cracks, close by only
                UNITY_BRANCH
                if (w < 0.025)
                {
                    float jag = (TvNoise(float3(g * 4.0, 5.0)) - 0.5) * 0.07 + (TvNoise(float3(g * 15.0, 7.0)) - 0.5) * 0.02;
                    float crack = abs(TvNoise(float3(g * 0.55, 2.0)) - 0.5 + jag), tired = TvNoise(float3(g * 0.12, 9.0));
                    // (where it is tired the cracks meet in a net)
                    float net = min(abs(TvNoise(float3(g * 2.1, 14.0)) - 0.5 + jag), abs(TvNoise(float3(g * 2.4, 25.0)) - 0.5 + jag));
                    float shown = saturate(1.0 - w * 40.0);
                    road *= 1.0 - 0.45 * saturate(1.0 - crack / max(0.005, w * 0.4)) * shown * step(0.50, tired);
                    road *= 1.0 - 0.40 * saturate(1.0 - net / max(0.014, w * 1.4)) * shown * smoothstep(0.66, 0.74, tired);
                }
                road *= 1.0 - 0.14 * TvBetween(house, Walk + 0.16, Walk + 0.55, dw);
            }
            c = lerp(road, pave, walk);
            UNITY_BRANCH
            if (kerb > 0.0)
            {
                // The kerb: granite, in lengths, lit along its top and dark against the street
                float3 stone = float3(0.25, 0.247, 0.238) * (0.85 + 0.3 * TvNoise(wp * 7.0));
                stone *= 1.0 - 0.45 * TvBetween(house, Walk + 0.12, Walk + 0.16, dw);
                c = lerp(c, stone, kerb);
            }
            return c * foot * (0.93 + 0.14 * TvNoise(wp * 0.35));
        }

        // A town's streets in winter (2026-12-23: white from wall to wall, like a field, with all the summer street worked
        // out under it): trodden and driven flat, the wheels' tracks a shade darker, a low ploughed ridge along the kerb, a
        // little grit on the pavements and clean snow in by the walls. house as in TvPaving
        float3 TvSnowStreet (float3 c, float3 wp, float house)
        {
            float2 g = wp.xz;
            float w = max(max(length(ddx(g)), length(ddy(g))), 1e-4), dw = max(abs(ddx(house)) + abs(ddy(house)), 1e-4);
            float broad = TvNoise(float3(g * 0.23, 4.0)), lump = TvNoise(float3(g * 1.6, 9.0)), fine = TvNoiseAA(float3(g * 8.0, 21.0), w * 8.0);
            float3 snow = float3(0.80, 0.84, 0.93) * (0.90 + 0.10 * lump);
            float at = house + (lump - 0.5) * 0.35 + (broad - 0.5) * 0.5 + (fine - 0.5) * 0.12;
            float3 s;
            if (_Paving > 1.5)
            {
                // The old town has no wheels and no plough (2026-12-26, Anders: "väldigt mycket snö" here too, not in
                // patches): deep snow from wall to wall, a little trodden down the middle; no stone is seen
                float trod = smoothstep(0.5, 1.7, at + (lump - 0.5) * 0.5);
                s = snow * lerp(1.0, 0.80 + 0.10 * broad + 0.07 * fine, trod);
                UNITY_BRANCH
                if (w < 0.03)
                {
                    // Hollows of feet, close by
                    float step1 = TvNoiseAA(float3(g * 3.4, 31.0), w * 3.4), step2 = TvNoiseAA(float3(g * 13.0, 6.0), w * 13.0);
                    s *= 1.0 - trod * (0.16 * smoothstep(0.50, 0.72, step1) + 0.10 * (step2 - 0.5));
                }
            }
            else
            {
                // (2026-12-26, Anders: "ännu mer snö", and the same everywhere, not in patches: the road was grey with
                // bare wheel tracks) White from wall to wall: the walk trodden, a low ridge, the road pressed flat and
                // the wheels' way a shade darker, never down to the asphalt
                float ridge = TvBetween(at, 1.75, 2.45, dw + 0.12), walk = smoothstep(0.15, 0.55, at) * (1.0 - smoothstep(1.55, 1.85, at));
                float road = smoothstep(2.30, 2.60, at);
                float tracks = TvBetween(at, 3.05, 3.60, dw + 0.25) + TvBetween(at, 4.65, 5.20, dw + 0.25);
                float pressed = 0.80 + 0.10 * broad + 0.07 * fine;
                s = snow * lerp(1.0, pressed, max(walk * 0.8, road));
                s *= 1.0 - road * tracks * (0.10 + 0.08 * fine);
                s = lerp(s, snow * (0.90 + 0.18 * fine), ridge * 0.9);
                // grit, close by
                UNITY_BRANCH
                if (w < 0.02)
                {
                    float grit = smoothstep(0.74, 0.82, TvNoiseAA(float3(g * 48.0, 3.0), w * 48.0));
                    s *= 1.0 - 0.25 * grit * walk * smoothstep(0.45, 0.7, lump);
                    s *= 0.93 + 0.14 * TvNoiseAA(float3(g * 27.0, 6.0), w * 27.0);     // trodden lumps
                }
            }
            return s * (1.0 - 0.22 * saturate(1.0 - house / 0.9) * saturate(1.0 - house / 0.9));
        }

        // A town's mown lawn (2026-12-23): fine blades lying every way close by, and over it patches of clover, darker and
        // bluer, and of dry straw-coloured grass
        float3 TvLawn (float3 c, float3 wp, float depth, float w)
        {
            float a = TvNoise(wp * 0.71 + 60.0), b = TvNoise(wp * 2.3 + 14.0);
            c *= lerp(float3(1.0, 1.0, 1.0), float3(1.24, 1.08, 0.78), smoothstep(0.50, 0.85, a * 0.7 + b * 0.3) * 0.8);
            c *= lerp(float3(1.0, 1.0, 1.0), float3(0.70, 0.86, 0.80), smoothstep(0.58, 0.70, TvNoise(wp * 1.1 + 33.0) * 0.6 + b * 0.4) * 0.7);
            UNITY_BRANCH
            if (depth < 16.0)
            {
                float2 g = wp.xz + (float2(b, TvNoise(wp * 5.0 + 3.0)) - 0.5) * 0.16;
                float n1 = TvNoiseAA(float3((g.x * 0.92 + g.y * 0.39) * 95.0, 1.5, (g.y * 0.92 - g.x * 0.39) * 13.0), w * 45.0);
                float n2 = TvNoiseAA(float3((g.x * 0.17 + g.y * 0.985) * 88.0, 9.5, (g.y * 0.17 - g.x * 0.985) * 12.0), w * 45.0);
                float n3 = TvNoiseAA(float3((g.x * -0.64 + g.y * 0.77) * 105.0, 17.5, (g.y * -0.64 - g.x * 0.77) * 14.0), w * 45.0);
                float h = max(n1, max(n2, n3));
                c *= lerp(1.0, 0.18 + 1.25 * h, 0.9 * saturate(1.6 - depth * 0.1));
            }
            return c;
        }

        // The ground of a bog (2026-12-23, Anders: "även mosse ska se mer verklig ut"): a carpet of bog moss in yellow-green,
        // wine red and straw, each in patches of its own, swelling into soft cushions, with dark wet peat between them that
        // mirrors a little of the sky. share: how much bog the place is. wet: how much water stands there.
        float3 TvBog (float3 c, float3 wp, half share, float depth, float2 dx, float2 dy, out half wet)
        {
            float a = TvNoise(wp * 0.55 + 31.0), b = TvNoise(wp * 1.7 + 12.0);
            float close = saturate(1.4 - depth * 0.035);
            float h = b * 0.55 + a * 0.45, m = 0.5;
            UNITY_BRANCH
            if (close > 0.0)
            {
                m = TvNoise(wp * 5.3 + 4.0);
                h = lerp(h, h * 0.62 + m * 0.38, close);
            }
            // the small heads of the moss, close by
            float dots = lerp(0.5, TvNoise(wp * 41.0) * 0.65 + TvNoise(wp * 17.0) * 0.35, saturate(1.15 - depth * 0.11));
            float edge = 0.5 + (m - 0.5) * 0.45 + (dots - 0.5) * 0.55;
            half red = smoothstep(edge + 0.05, edge + 0.21, TvNoise(wp * 0.41 + 77.0) * 0.6 + b * 0.4);
            half straw = smoothstep(edge + 0.04, edge + 0.20, TvNoise(wp * 0.73 + 50.0));
            float3 moss = lerp(float3(0.130, 0.150, 0.030), float3(0.205, 0.215, 0.060), m);
            moss = lerp(moss, float3(0.235, 0.165, 0.065), straw * 0.75);
            moss = lerp(moss, float3(0.165, 0.050, 0.034), red * 0.70);
            wet = smoothstep(0.43, 0.33, h);
            // (the forest floor's picture of moss shoots, twice as fine as in the forest)
            half shoots = tex2Dgrad(_FloorTex, wp.xz * 0.83 + 0.37, dx * 0.83, dy * 0.83).a * 2.2;
            moss *= (0.45 + 1.1 * saturate(h * 1.5 - 0.15)) * (0.45 + 0.75 * dots) * (0.15 + 0.85 * shoots);
            moss = lerp(moss, float3(0.020, 0.016, 0.009), wet * 0.9);
            // (the corner's own light and dark goes along: shade under trees, the edge of the bog)
            moss *= 0.75 + 1.6 * dot(c, float3(0.2126, 0.7152, 0.0722));
            wet *= share;
            return lerp(c, moss, share);
        }

        // How high the snow lies over the forest's ground, in metres
        float TvSnowTop (float2 g, float w)
        {
            return TvNoise(float3(g.x * 0.95, 2.0, g.y * 0.95)) * 0.20 + TvNoiseAA(float3(g.x * 2.7 + g.y, 6.0, g.y * 2.7 - g.x), w * 2.9) * 0.08
                + TvNoiseAA(float3(g.x * 7.3 - g.y * 2.0, 9.0, g.y * 7.3 + g.x * 2.0), w * 7.6) * 0.022;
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
            bool tape = night > 0.001 && TvIsTape(IN.color.rgb);
            if (tape) c = TV_TAPE_GREY;
            c *= _Color.rgb;
            // Two layers turned against each other, so the ground's grain does not repeat either
            float2 g = IN.worldPos.xz;
            half grain = tex2D(_DetailTex, g * 0.2).r * 0.5 + tex2D(_DetailTex, float2(g.x * 0.4161 + g.y * 0.9093, g.y * 0.4161 - g.x * 0.9093) * 0.1367 + 0.3).r * 0.5;
            c *= lerp(1.0, grain, _Detail);
            bool ploughed = _Paving > 0.5 && _Snow > 0.3;
            UNITY_BRANCH
            if (ploughed) c = TvSnowStreet(c, IN.worldPos, IN.color.a * 8.0);
            else if (_Paving > 0.5) c = TvPaving(c, IN.worldPos, IN.color.a * 8.0, IN.tvDepth);
            // The forest floor (2026-11-25), every 2.5 m, about 1 on average: needles, twigs and leaves where the ground is
            // brown (rgb), shoots of moss where it is green (a) (2026-12-23, Docs/floor_tile.py; 2.2 is full white)
            // (not on steep faces such as cliffs, where it would run down in stripes)
            float3 wn = normalize(IN.worldNormal);
            // (how the face itself lies: the ground's steps beside cliffs have normals as if they were level, and the floor's
            // picture ran down them in stripes, 2026-12-23)
            float3 rx = ddx(IN.worldPos), ry = ddy(IN.worldPos);
            float3 lie = abs(cross(rx, ry));
            half steep = saturate(1.6 - 2.4 * lie.y / max(length(lie), 1e-12));
            half level = saturate(wn.y * 2.5 - 1.25) * (1.0 - steep);
            half mossy = saturate((IN.color.g - max(IN.color.r, IN.color.b)) * 12.0);
            if (_Floor > 0.001)
            {
                half4 bed = tex2D(_FloorTex, g * 0.4) * 2.2;
                // (moss a few metres off ran together to smooth green paint, 2026-12-23: its shoots with more shade between
                // them, and the same picture once more, turned and three times as large, as tufts and hollows that last further)
                half tufts = tex2D(_FloorTex, float2(g.x * 0.119 + g.y * 0.067, g.y * 0.119 - g.x * 0.067) + 0.37).a * 2.2;
                half shoots = max(0.18, 1.0 + (bed.a - 1.0) * 1.5) * max(0.35, 1.0 + (tufts - 1.0) * 1.1);
                // (lawns and pastures, lighter green than any moss, are grass: that picture only faintly)
                shoots = lerp(shoots, 0.85 + 0.15 * bed.a, saturate((IN.color.g - 0.455) * 40.0) * 0.75);
                // (a forest map's meadow: dark down among the grass near by, as seen between its tufts; further off the ground
                // stands for the grass itself)
                shoots *= lerp(1.0, lerp(0.50, 1.0, smoothstep(5.0, 26.0, IN.tvDepth)), saturate((IN.color.g - 0.43) * 30.0) * (1.0 - _Lawn));
                half3 moss = shoots * lerp(half3(0.90, 0.97, 0.95), half3(1.16, 1.06, 0.92), saturate(tufts - 0.5));
                c *= lerp((half3)1.0, lerp(bed.rgb, moss, mossy), _Floor * level);
            }
            // The floor is not flat as a carpet (2026-12-22): cushions of moss and grass that catch the light on one side
            // and are darker down between them, near the runner. Green ground most, paths and bare earth less.
            half bog = _Paving < 0.5 ? (1.0 - IN.color.a) * saturate(_Floor * 4.0) * (1.0 - _Snow) : 0.0, wet = 0.0;
            float2 gx = ddx(g), gy = ddy(g);
            UNITY_BRANCH
            if (bog > 0.004)
            {
                // (torn along the edge, not faded: tongues of moss reach into the forest)
                bog = smoothstep(0.25, 0.60, bog + (TvNoise(IN.worldPos * 1.3 + 3.0) - 0.5) * 0.45);
                c = TvBog(c, IN.worldPos, bog, IN.tvDepth, gx, gy, wet);
                mossy = max(mossy, bog);
            }
            UNITY_BRANCH
            if (_Lawn > 0.5)
            {
                // (olive too, but not the brown of bare earth)
                half green = saturate((IN.color.g - IN.color.r) * 20.0 + 0.5) * saturate((IN.color.g - IN.color.b) * 8.0) * level;
                if (green > 0.02) c = lerp(c, TvLawn(c, IN.worldPos, IN.tvDepth, max(length(gx), length(gy))), green);
            }
            // Bare rock where a forest's ground is steep (2026-12-23: smooth grey as concrete between the cliffs): cracked and
            // uneven, streaked where water runs down it, pale with lichen here, and moss on what faces up a little
            half stone = _Floor > 0.001 && _Lawn < 0.5 && _Paving < 0.5
                ? saturate(1.5 - (max(IN.color.r, max(IN.color.g, IN.color.b)) - min(IN.color.r, min(IN.color.g, IN.color.b))) * 9.0) * saturate((0.88 - wn.y) * 7.0) : 0.0;
            // (only where the ground's own colour is grey, as the builder paints it by a cliff or on rock: a steep bank of
            // earth and moss where the map has no rock stays earth, 2027-01-01, Anders on Delsjön)
            if (_Floor > 0.001 && _Lawn < 0.5 && _Paving < 0.5)
                stone = max(stone, steep * saturate(1.5 - (max(IN.color.r, max(IN.color.g, IN.color.b)) - min(IN.color.r, min(IN.color.g, IN.color.b))) * 9.0));
            UNITY_BRANCH
            if (stone > 0.01)
            {
                float3 q = IN.worldPos;
                float w = length(abs(rx) + abs(ry));
                bool alongZ = lie.x > lie.z;
                float n1 = TvNoise(q * 0.7 + 3.0), n2 = TvNoise(q * 2.6 + 8.0), n3 = TvNoiseAA(q * 11.0, w * 11.0);
                // (the same layers and blocks as the cliffs beside it)
                float seam, shelf, rock = TvRockWall(q, wn, w, seam, shelf);
                float grain = TvNoiseAA(q * 29.0, w * 29.0) * 0.5 + TvNoiseAA(q * 67.0 + 9.0, w * 67.0) * 0.5;
                float streak = TvNoise(float3(q.x * 1.3, q.y * 0.22, q.z * 1.3));
                // (rock under steep moss or earth too; the floor's own picture, laid from above, would run down it in stripes)
                float3 r = lerp(float3(0.26, 0.26, 0.245), IN.color.rgb, saturate(1.5 - (max(IN.color.r, max(IN.color.g, IN.color.b)) - min(IN.color.r, min(IN.color.g, IN.color.b))) * 12.0)) * (0.24 + 0.30 * n1 + 0.20 * n2 + 0.24 * (n3 - 0.5)) * rock * (0.55 + 0.9 * grain) * (0.85 + 0.2 * smoothstep(0.25, 0.6, streak));
                r = lerp(r, r * float3(1.12, 0.98, 0.86), smoothstep(0.5, 0.75, TvNoise(q * 0.45 + 40.0)));
                r = lerp(r, float3(0.36, 0.37, 0.31) * (0.7 + 0.5 * n3), smoothstep(0.60, 0.78, TvNoise(q * 1.7 + 25.0) * 0.75 + n3 * 0.15 + grain * 0.10) * 0.35);
                float m = smoothstep(0.55, 0.63, n1 * 0.45 + n2 * 0.38 + n3 * 0.17 + (min(wn.y, 1.0 - 0.55 * steep) - 0.62) * 0.55 + saturate(seam) * 0.09);
                float shoots = tex2Dgrad(_FloorTex, float2((alongZ ? q.z : q.x) * 0.5, q.y * 0.5), float2((alongZ ? rx.z : rx.x) * 0.5, rx.y * 0.5), float2((alongZ ? ry.z : ry.x) * 0.5, ry.y * 0.5)).a * 2.2;
                float3 mc = lerp(float3(0.045, 0.075, 0.012), float3(0.110, 0.145, 0.026), TvNoise(q * 1.9 + 30.0)) * (0.25 + 0.9 * shoots);
                c = lerp(c, lerp(r, mc, m), stone);
                // its bumps take the light
                float2 up = float2(TvNoise((q + float3(0.07, 0, 0)) * 2.6 + 8.0), TvNoise((q + float3(0, 0, 0.07)) * 2.6 + 8.0)) - n2;
                wn = normalize(wn - float3(up.x, 0, up.y) * 2.6 * stone);
            }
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
            if (_Snow > 0.001 && !ploughed)
            {
                half flatness = saturate(IN.worldNormal.y * 4.0 - 2.6);
                // (in a town whole, 2026-12-26, Anders: it lay in patches)
                half patch = _Lawn > 0.5 ? 1.0 : saturate(0.55 + 0.6 * TvNoise(IN.worldPos * 0.31 + 5.7));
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
                else if (_Floor > 0.001 && IN.tvDepth < 45.0)
                {
                    // A forest's snow is no sheet of paper (2026-12-24): it lies in soft lumps over the bushes and tussocks
                    // under it
                    float2 g = IN.worldPos.xz;
                    float at = 1.0 - IN.tvDepth / 45.0, w = max(length(rx), length(ry));
                    float h0 = TvSnowTop(g, w);
                    float2 slope = float2(TvSnowTop(g + float2(0.05, 0), w), TvSnowTop(g + float2(0, 0.05), w)) - h0;
                    float3 lies = normalize(IN.worldNormal);
                    wn = normalize(lerp(wn, lies, 0.8 * _Snow) - float3(slope.x, 0, slope.y) * (40.0 * at * _Snow * (1.0 - 0.75 * night)));
                    snow *= lerp(0.62, 0.84, _Lawn) + lerp(0.36, 0.14, _Lawn) * saturate(h0 * 4.4 - 0.1);
                }
                half cover = saturate(_Snow * flatness * patch * 1.25);
                c = lerp(c, snow, cover);
            }
            // (less of the sky reaches the ground close to a trunk, a stone or a wall; the sun is the shadows' matter)
            half open = 1.0 - TvFootDark(IN.worldPos, IN.tvDepth) * level;
            c *= 0.55 + 0.45 * open;
            o.Albedo = c;
            // Light from the sky and the ground; at night also from the lamps (the headlamps, street lamps), and the
            // glow of a lamp's glass
            o.WNormal = wn;
            half up = wn.y * 0.5 + 0.5;
            half3 lamps = TvNightLights(IN.worldPos, wn, 0.0, night, false);
            UNITY_BRANCH
            if (wet > 0.01)
            {
                // water standing in the moss: the sky in it, seen along the ground
                half f = 1.0 - saturate(dot(wn, normalize(_WorldSpaceCameraPos - IN.worldPos)));
                o.Emission = TvHaze(night, reflect(IN.worldPos - _WorldSpaceCameraPos, wn)) * (wet * (0.03 + 0.42 * f * f * f * f));
            }
            else o.Emission = half3(0.0, 0.0, 0.0);
            o.Emission += c * (TvAmbientNow(up, night) * (0.4 + 0.6 * open) + lamps) + TV_GLOW_LAMP * _LampTint.rgb * glow + TV_GLOW_WINDOW * window;
            UNITY_BRANCH
            if (tape) o.Emission += TvTape(IN.worldPos, wn, night);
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
            color.a = 0.0;
            #else
            float3 c = TvTone(max(color.rgb, 0.0));
            // A glowing lamp is seen far through the night (Night-O)
            float fog = TvFogOver(_FogStart, _FogEnd, IN.tvDepth, IN.worldPos - _WorldSpaceCameraPos, TvNightNow(_DayAlways)) * (1.0 - 0.75 * saturate(o.Specular));
            fog = max(fog, 1.0 - smoothstep(_HazeFoot.x, _HazeFoot.x + _HazeFoot.y, IN.worldPos.y));
            color.rgb = lerp(c, TvHaze(TvNightNow(_DayAlways), IN.worldPos - _WorldSpaceCameraPos), fog);
            color.a = TvAlphaOut(IN.tvDepth);
            #endif
        }
        ENDCG
    }
    Fallback "Diffuse"
}
