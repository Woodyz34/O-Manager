// The houses of the 3D town (2026-12-22, Anders: finer and more lifelike houses that are cheaper to draw).
//
// Before, every window was built out of eight boxes (frame, pane, bars, sill ...), the walls further off had no windows
// at all, and the houses shared the plants' shader (cut-out, drawn from both sides). Now a whole storey of a wall is ONE
// rectangle, and this shader draws the windows on it, worked out for each pixel: a real recess (the view ray is
// followed in to the glass), the shadow the wall throws on the pane, frames and glazing bars, curtains and blinds, a room
// behind the pane, and the sky and the houses opposite mirrored in it. The edges are filtered by how big a pixel is on
// the wall, so far houses keep their windows and nothing flickers. Solid and one-sided, so the graphics card skips
// everything hidden before it is shaded.
//
// Each corner carries u, v in its first uv and two whole numbers in the second (IN.atlas.z and w in here):
//   z -1       no picture, the corner's colour only
//   z 0..15    a picture of the town atlas (Resources/Textures/TvTownAtlas.png, painted by Docs/town_atlas.py), u, v in
//              pictures; its alpha is the height, read as relief
//   z 16       a clipped hedge or a shrub: its leaves worked out from the place, its edge ragged (v = metres in from it)
//   z 17       an iron railing 0.95 m high, its bars drawn and the rest see-through (u, v in metres; w 1: old, with rings)
//   z 32768 up a storey of wall with windows: 32768 + picture + 16 * window style + 256 * frame colour + 2048 * the
//              house's own number (TvTownAtlas.Panel). u counts windows along the wall, v storeys up it;
//              w = the window step in 2 cm * 128 + the storey height in 5 cm. Style 10 up: a door, u and v 0..1 over
//              it; w = its width in 2 cm * 128 + its height in 5 cm.
// Lit, toned and fogged exactly as TvAtlasLit, so the town sits in the same picture.
Shader "O-Manager/TvTownLit"
{
    Properties
    {
        _MainTex ("Town atlas", 2D) = "white" {}
        _Signs ("Words over the shops", 2D) = "black" {}
        _Tiles ("Tiles per side", Float) = 4
        _Pad ("Padding share of a tile", Float) = 0.03125
        _Bump ("Relief (m)", Range(0,0.05)) = 0.012
        _BumpFar ("Relief and rooms behind the panes out to (m); 0 = none (Low)", Float) = 30
        _FogStart ("Fog start (m)", Float) = 45
        _FogEnd ("Fog end (m)", Float) = 230
        _Fade ("Cross-fade (1 = shown)", Float) = 1
        _Snow ("Snow (run-yourself winter)", Range(0,1)) = 0
    }
    SubShader
    {
        Tags { "RenderType"="Opaque" }
        LOD 200
        Cull Back

        CGPROGRAM
        #pragma surface surf Tv vertex:tvVert finalcolor:tvFinal keepalpha addshadow noambient novertexlights nofog nolightmap fullforwardshadows
        #pragma target 3.5

        #define TV_SUN half3(1.75, 1.54, 1.18)
        #define TV_SKY_LIGHT half3(0.592, 0.708, 0.812)
        #define TV_GROUND_LIGHT half3(0.078, 0.070, 0.038)
        #define TV_FOG half3(0.571, 0.672, 0.701)
        #include "TvNight.cginc"
        #include "TvNoise.cginc"
        #include "TvShadow.cginc"
        #include "TvSky.cginc"

        sampler2D _MainTex;
        sampler2D _Signs;
        float _Tiles;
        float _Pad;
        float _Bump;
        float _BumpFar;
        float _FogStart;
        float _FogEnd;
        float _Fade;
        half _Snow;

        struct Input
        {
            float4 color : COLOR;
            float3 worldPos;
            float3 worldNormal;
            float3 tvRel;      // the place counted from the eyes (its slopes: see tvVert)
            float4 atlas;      // u, v, number, second number
        };

        struct SurfaceOutputTv
        {
            fixed3 Albedo;
            fixed3 Normal;
            fixed3 Emission;
            half Specular;
            fixed Gloss;
            fixed Alpha;
            half3 WNormal;     // the world normal with the picture's relief on it
            half Sun;          // how much of the sun reaches in here (the shadow of the wall on a recessed pane)
            half Glow;         // Night-O: how much it glows by itself (a lit window), less fogged
        };

        // How far in front of the eyes
        float TvDepth (Input IN) { return -dot(IN.tvRel, UNITY_MATRIX_V[2].xyz); }

        void tvVert (inout appdata_full v, out Input o)
        {
            UNITY_INITIALIZE_OUTPUT(Input, o);
            // Two whole numbers packed in 16 bits each (TvWorldView.TexturedCorner, TvTownAtlas)
            float raw = floor(v.texcoord1.x * 65535.0 + 0.5);
            o.atlas = float4(v.texcoord.xy, raw < 32767.5 ? raw - 1.0 : raw, floor(v.texcoord1.y * 65535.0 + 0.5));
            // Where the corner is seen from the eyes, not in the world: the world lies kilometres down, and there a place holds
            // no finer steps than a tenth of a millimetre or more. A surface right in front of the camera has several pixels
            // on each step, so its slopes came out as nought and black stripes ran over it (2026-12-23, Anders)
            o.tvRel = mul(unity_ObjectToWorld, float4(v.vertex.xyz, 1.0)).xyz - _WorldSpaceCameraPos;
        }

        half4 LightingTv (SurfaceOutputTv s, half3 lightDir, half atten)
        {
            half nl = saturate(dot(s.WNormal, lightDir));
            half4 c;
            #ifdef UNITY_PASS_FORWARDADD
            // Night-O: a headlamp (a Unity spot light with shadows, RunWorld) adds its light in a pass of its own
            #if defined(SPOT)
            c.rgb = s.Albedo * _LightColor0.rgb * (nl * atten);
            #else
            c.rgb = 0;
            #endif
            #else
            c.rgb = s.Albedo * TvSunNow(_TvNight) * (nl * atten * s.Sun);
            #endif
            c.a = s.Alpha;
            return c;
        }

        float TvHash (float3 p)
        {
            p = frac(p * 0.1031);
            p += dot(p, p.zyx + 31.32);
            return frac((p.x + p.y) * p.z);
        }

        half4 TvTile (float tile, float2 uv, float2 duvx, float2 duvy)
        {
            float inner = 1.0 - 2.0 * _Pad;
            float2 f = frac(uv);
            float2 cell = float2(fmod(tile, _Tiles), floor(tile / _Tiles));
            float2 fromTop = float2(cell.x + _Pad + f.x * inner, cell.y + _Pad + (1.0 - f.y) * inner) / _Tiles;
            return tex2Dgrad(_MainTex, float2(fromTop.x, 1.0 - fromTop.y), duvx * inner / _Tiles, duvy * inner / _Tiles);
        }

        // How much of a pixel w wide round x lies between a and b (0..1): a clean edge at any distance
        float TvIn (float x, float a, float b, float w)
        {
            return saturate((min(x + w * 0.5, b) - max(x - w * 0.5, a)) / w);
        }

        #include "TvRooms.cginc"

        // Metres one picture covers (TvTownAtlas.Size)
        float TvSizeOf (float mat)
        {
            if (mat < 0.5) return 3.0;     // plaster
            if (mat < 3.5) return 1.92;    // brick, standing and lying boards
            if (mat < 4.5) return 3.0;     // concrete
            if (mat < 6.5) return 2.0;     // metal, rubble
            return 1.6;                    // granite
        }

        // The mirrored surroundings: the sky, bluer higher up, and the dark uneven line of the houses opposite
        float3 TvMirror (float3 r, float seed)
        {
            float3 sky = lerp(TV_FOG * 1.05, float3(0.24, 0.40, 0.66), saturate(r.y * 1.5));
            // (the drawn sky with its clouds where there is one)
            UNITY_BRANCH
            if (_TvSkySun.w > 0.5)
            {
                half through;
                sky = TvUntone(TvSkyIn(r, _TvNight, through));
            }
            float a = r.x * 5.0 + r.z * 7.0 + seed;
            float line_ = 0.20 + 0.16 * TvHash(float3(floor(a), 3.0, seed)) ;
            float3 town = lerp(float3(0.10, 0.095, 0.085), float3(0.20, 0.17, 0.14), TvHash(float3(floor(a), 9.0, seed)));
            return lerp(town, sky, smoothstep(line_ - 0.03, line_ + 0.03, r.y));
        }

        void surf (Input IN, inout SurfaceOutputTv o)
        {
            // Cross-fade between two levels of detail of a piece (RunWorld): each on its own share of the pixels
            if (_Fade < 0.999)
            {
                float4 clipPos = mul(UNITY_MATRIX_VP, float4(IN.worldPos, 1.0));
                float2 px = floor((clipPos.xy / max(abs(clipPos.w), 1e-5) * 0.5 + 0.5) * _ScreenParams.xy);
                float dither = frac(52.9829189 * frac(dot(px, float2(0.06711056, 0.00583715))));
                clip(_Fade >= 0 ? _Fade - dither : dither + _Fade + 1.0);
            }
            float3 c = IN.color.rgb;
            #ifndef UNITY_COLORSPACE_GAMMA
            c = GammaToLinearSpace(c);
            #endif
            float3 base = c;
            float3 wp = IN.worldPos;
            float3 n = normalize(IN.worldNormal);
            float3 dpx = ddx(IN.tvRel), dpy = ddy(IN.tvRel);
            float code = floor(IN.atlas.z + 0.5);
            float near = _BumpFar > 0.5 ? saturate(1.5 - TvDepth(IN) / _BumpFar) : 0.0;
            o.Sun = 1.0;
            half glow = 0.0;
            float3 extra = float3(0, 0, 0);      // light that is not the surface's own (mirrored sky, a lit room)
            float mat = code;
            float2 uv = IN.atlas.xy, duvx = ddx(uv), duvy = ddy(uv);
            float wall = 1.0;                    // how much of the pixel is plain wall (and not window)

            float style = -1.0, seed = 0.0, trimId = 0.0, sells = 0.0;
            float2 size = float2(1, 1);
            float2 at = uv, dax = duvx, day = duvy;
            if (code > 32767.5)
            {
                float k = code - 32768.0;
                mat = fmod(k, 16.0);
                style = fmod(floor(k / 16.0), 16.0);
                trimId = fmod(floor(k / 256.0), 8.0);
                seed = floor(k / 2048.0);
                float q = floor(IN.atlas.w + 0.5);
                size = float2(floor(q / 128.0) * 0.02, fmod(q, 128.0) * 0.05);
                // The wall's picture laid along the wall from the place itself, so it runs on from storey to storey
                float s = 1.0 / TvSizeOf(mat);
                float2 t = normalize(float2(-n.z, n.x));
                uv = float2(dot(wp.xz, t), wp.y) * s + seed * float2(0.37, 0.61);
                duvx = float2(dot(dpx.xz, t), dpx.y) * s;
                duvy = float2(dot(dpy.xz, t), dpy.y) * s;
            }
            bool door = style > 9.5 && style < 14.5;
            float fw = max(length(dpx), length(dpy));

            // ---- The wall's window or door: its measures, and where in it the pixel is ----
            float4 a = float4(1.05, 1.65, 0.85, 0.13), b = float4(0.11, 2.0, 3.0, 0.045);
            float2 id = floor(at), p = float2(0, 0);
            float W = 0.0, Hh = 0.0, wx = 1.0, wy = 1.0;
            bool within = false;                 // well inside the opening: nothing of the wall itself is seen
            bool beside = true;                  // the wall away from it: nothing of the window is seen
            if (style > -0.5)
            {
                // The window's size and make by its style: width, height, sill over the storey's floor, how deep it sits;
                // the band round it, panes across, panes up, width of the bars
                // (0 town house: as above)
                if (style > 0.5) { a = float4(1.0, 1.25, 0.90, 0.07); b = float4(0.12, 2.0, 3.0, 0.035); }     // 1 wooden villa
                if (style > 1.5) { a = float4(1.55, 1.35, 0.90, 0.11); b = float4(0.0, 1.5, 1.0, 0.055); }     // 2 flats
                if (style > 2.5) { a = float4(2.55, 1.70, 0.85, 0.12); b = float4(0.0, 4.0, 1.0, 0.05); }      // 3 school, office
                if (style > 3.5) { a = float4(3.0, 1.10, 3.4, 0.10); b = float4(0.0, 5.0, 1.0, 0.05); }        // 4 hall, high up
                if (style > 4.5) { a = float4(0.85, 1.35, 0.80, 0.20); b = float4(0.15, 2.0, 3.0, 0.04); }     // 5 old stone town
                if (style > 5.5) { a = float4(2.6, 2.30, 0.40, 0.16); b = float4(0.10, 2.0, 1.4, 0.06); }      // 6 shop
                if (style > 6.5) { a = float4(1.0, 1.95, 0.75, 0.15); b = float4(0.13, 2.0, 4.0, 0.04); }      // 7 tall, arched
                if (style > 7.5) { a = float4(2.1, 2.10, 0.12, 0.10); b = float4(0.0, 3.0, 1.0, 0.06); }       // 8 onto a balcony
                if (style > 8.5) { a = float4(1.1, 1.05, 1.0, 0.08); b = float4(0.10, 2.0, 1.0, 0.045); }      // 9 small home
                if (style > 14.5) { a = float4(0.95, 2.15, 0.04, 0.20); b = float4(0.15, 2.0, 3.0, 0.045); }   // 15 old, a glass door onto a small balcony
                W = min(a.x, size.x - 0.35); Hh = a.y;
                if (door)
                {
                    id = float2(0, 0);
                    p = float2((at.x - 0.5) * size.x, at.y * size.y);
                    W = size.x - 0.24; Hh = size.y - 0.12;
                    b.x = 0.12;
                    a.w = 0.14;
                }
                else p = float2((at.x - id.x - 0.5) * size.x, (at.y - id.y) * size.y - a.z);
                // A shop's windows are counted from 64 times what it sells (TvTownAtlas.ShopOf)
                if (style > 5.5 && style < 6.5) { sells = floor(id.x / 64.0); id.x -= sells * 64.0; }
                wx = max(length(float2(dax.x, day.x)) * size.x, 1e-4); wy = max(length(float2(dax.y, day.y)) * size.y, 1e-4);
                // (an arch's head is up to 0.22 m lower at its sides)
                within = abs(p.x) < W * 0.5 - wx && p.y > wy && p.y < Hh - wy - (style > 6.5 && style < 7.5 ? 0.22 : 0.0);
                beside = abs(p.x) > W * 0.5 + b.x + 0.08 + wx || p.y < -1.11 - wy || p.y > Hh + b.x * 1.25 + wy;
            }

            UNITY_BRANCH
            if (code > 15.5 && code < 16.5)
            {
                // Leaves: pointed ones round scattered points, 6 cm apart, on the face's own plane, the topmost seen; each its
                // own shade and tilt with a midrib, dark in between. Far off only their mean is left.
                float3 an = abs(n);
                float2 lp = (an.y > an.x && an.y > an.z ? wp.xz : an.x > an.z ? wp.zy : wp.xy) * 17.0;
                float2 li = floor(lp), lf = frac(lp);
                float topmost = -1.0, who = 0.35, gap = 0.0, rib = 0.0, across = 0.0;
                float leafy = saturate(1.6 - fw * 17.0 * 1.6);
                #ifdef UNITY_PASS_SHADOWCASTER
                // (its shadow has the same ragged edge without each leaf worked out)
                clip(IN.atlas.y - (0.045 + 0.05 * TvNoise(wp * 4.0)) * leafy);
                leafy = 0.0;
                #endif
                if (leafy > 0.0)
                {
                    for (int ly = -1; ly <= 1; ly++)
                        for (int lx = -1; lx <= 1; lx++)
                        {
                            float2 o2 = float2(lx, ly);
                            float h0 = TvHash(float3(li + o2, 1.0)), h9 = TvHash(float3(li + o2, 5.0));
                            float2 r0 = o2 + float2(h0, h9) - lf;
                            // each turned its own way
                            float ca = cos(h0 * 40.0), sa = sin(h0 * 40.0);
                            r0 = float2(r0.x * ca - r0.y * sa, r0.x * sa + r0.y * ca);
                            float y1 = r0.y * 1.08;
                            float in0 = 0.50 * (1.0 - y1 * y1) * (1.0 - 0.25 * y1) - abs(r0.x);
                            if (in0 > 0.0 && h9 > topmost && abs(y1) < 1.0)
                            {
                                topmost = h9; who = h0;
                                gap = saturate(in0 * 9.0) * (0.55 + 0.45 * h9);
                                rib = saturate(1.0 - abs(r0.x) * 22.0);
                                across = r0.x;
                            }
                        }
                }
                float ragged = (0.5 + 0.5 * who) * 0.07 + 0.05 * TvNoise(wp * 4.0);
                clip(IN.atlas.y - ragged * leafy);
                float clump = TvNoise(wp * 2.3) * 0.6 + TvNoise(wp * 6.1) * 0.4;
                c *= lerp(0.80, (0.24 + 0.80 * gap) * (0.72 + 0.6 * who) * (1.0 + 0.22 * rib + 0.35 * across), leafy) * (0.68 + 0.6 * clump);
                c = lerp(c, c * float3(1.35, 1.12, 0.6), saturate(who * 3.0 - 2.2) * leafy);
                float3 lean = float3(TvHash(float3(who, 1.0, 2.0)), TvHash(float3(who, 2.0, 3.0)), TvHash(float3(who, 3.0, 4.0))) - 0.5;
                n = normalize(n + lean * 1.1 * leafy + (clump - 0.5) * 0.6 * float3(1, 1, 1));
            }
            else if (code > 16.5 && code < 17.5)
            {
                // A railing: two rails and thin bars between them; an old one has a row of rings under the top rail.
                // Far off, where a bar is less than a pixel, its share of the pixels
                float rw = max(length(float2(duvx.x, duvy.x)), 1e-4), rh = max(length(float2(duvx.y, duvy.y)), 1e-4);
                bool old = IN.atlas.w > 0.5;
                float gapW = old ? 0.12 : 0.10, bx = (frac(uv.x / gapW) - 0.5) * gapW, up0 = old ? 0.79 : 0.91;
                float cover = max(TvIn(uv.y, 0.905, 0.95, rh), TvIn(uv.y, 0.05, 0.075, rh));
                cover = max(cover, TvIn(bx, -0.007, 0.007, rw) * TvIn(uv.y, 0.05, up0, rh));
                if (old)
                {
                    cover = max(cover, TvIn(uv.y, 0.775, 0.79, rh));
                    float ring = abs(length(float2(bx, uv.y - 0.848)) - 0.045);
                    cover = max(cover, saturate((0.009 + max(rw, rh) * 0.5 - ring) / max(rw, rh)) * min(1.0, 0.018 / max(rw, rh)));
                }
                float4 cp = mul(UNITY_MATRIX_VP, float4(wp, 1.0));
                float2 cpx = floor((cp.xy / max(abs(cp.w), 1e-5) * 0.5 + 0.5) * _ScreenParams.xy);
                float dith = frac(52.9829189 * frac(dot(cpx, float2(0.06711056, 0.00583715))));
                clip(cover - lerp(0.5, 0.08 + 0.84 * dith, saturate(max(rw, rh) * 90.0 - 0.3)));
            }
            else if (code > 17.5 && code < 18.5)
            {
                // A painted board: its word (the picture says how far it is to the letter's edge), and a thin line round it
                float word = floor(IN.atlas.w + 0.5);
                float2 cell = float2(floor(word / 16.0), fmod(word, 16.0));
                float2 inside = saturate(uv);
                float2 q = float2((cell.x + clamp(uv.x, 0.004, 0.996)) / 2.0, 1.0 - (cell.y + 1.0 - clamp(uv.y, 0.03, 0.97)) / 16.0);
                float far = tex2Dgrad(_Signs, q, duvx / float2(2.0, 16.0), duvy / float2(2.0, 16.0)).r;
                // (the picture's grey goes from 0 to 1 over 12 of the field's 64 px)
                float px = max(length(float2(duvx.y, duvy.y)), length(float2(duvx.x, duvy.x)) * 8.0) * 64.0 / 12.0;
                float ink = saturate((far - 0.5) / max(px, 0.02) + 0.5) * (inside.x == uv.x && inside.y == uv.y ? 1.0 : 0.0);
                bool pale = dot(c, float3(0.3, 0.6, 0.1)) > 0.35;
                float3 paint = pale ? float3(0.05, 0.055, 0.06) : TvHash(float3(word, 4.0, 9.0)) < 0.5 ? float3(0.62, 0.44, 0.14) : float3(0.78, 0.75, 0.66);
                c *= 0.92 + 0.16 * TvNoise(wp * float3(3.0, 9.0, 3.0));
                c = lerp(c, paint, ink);
                extra += paint * ink * _TvNight * 0.10;
            }
            else if (code > 18.5 && code < 20.5)
            {
                // A church's arched window (19) or a belfry's louvres (20), in a band of stone; the wall shows outside it
                float q = floor(IN.atlas.w + 0.5);
                float W = floor(q / 128.0) * 0.02, Hh = fmod(q, 128.0) * 0.05, px = max(max(length(float2(duvx.x, duvy.x)), length(float2(duvx.y, duvy.y))), 1e-4);
                float spring = Hh - W * 0.5;
                float2 g = uv;
                // how far inside the arch a point is (metres; below 0 outside)
                float in0 = min(uv.y > spring ? W * 0.5 - length(float2(uv.x, uv.y - spring)) : W * 0.5 - abs(uv.x), uv.y);
                clip(in0 + 0.16);
                float hole = saturate(in0 / px + 0.5);
                // its depth in the wall, 0.25 m
                float3 fn = normalize(IN.worldNormal), t = normalize(float3(-fn.z, 0.0, fn.x)), see = normalize(wp - _WorldSpaceCameraPos);
                float into = max(-dot(see, fn), 0.05);
                g += float2(dot(see, t) * sign(dot(dpx, t) * duvx.x + dot(dpy, t) * duvy.x + 1e-9), see.y) / into * 0.25;
                float in1 = min(g.y > spring ? W * 0.5 - length(float2(g.x, g.y - spring)) : W * 0.5 - abs(g.x), g.y);
                float glass = saturate(in1 / px + 0.5);
                float3 side = base * 0.55;
                float3 pane;
                if (code > 19.5)
                {
                    float slat = frac(g.y / 0.22);
                    pane = lerp(float3(0.045, 0.05, 0.048), float3(0.15, 0.16, 0.15), lerp(smoothstep(0.35, 0.95, slat), 0.45, saturate(px * 6.0)));
                }
                else
                {
                    // leaded panes, most of them pale, some in colour
                    float2 cell = float2(W / 3.0, 0.42), pc = float2(g.x + W * 0.5, g.y) / cell, id = floor(pc), e = min(frac(pc), 1.0 - frac(pc)) * cell;
                    float lead = 1.0 - saturate((min(e.x, e.y) - 0.012) / px + 0.5);
                    float h1 = TvHash(float3(id, 3.0 + floor(wp.x * 0.2))), h2 = TvHash(float3(id.yx, 7.0));
                    float3 tint = h1 < 0.62 ? float3(0.13, 0.14, 0.13) : h1 < 0.72 ? float3(0.20, 0.05, 0.04) : h1 < 0.82 ? float3(0.04, 0.08, 0.20) : h1 < 0.92 ? float3(0.22, 0.15, 0.04) : float3(0.05, 0.14, 0.08);
                    float3 mir = TvMirror(reflect(see, normalize(fn + (float3(h1, h2, frac(h1 * 7.0)) - 0.5) * 0.09)), 3.0);
                    float fres = 0.12 + 0.88 * pow(1.0 - saturate(-dot(see, fn)), 4.0);
                    pane = tint = lerp(tint, float3(0.12, 0.13, 0.12), 0.35); pane *= 0.55;
                    extra += (mir * fres * (1.0 - _TvNight) + tint * 2.6 * TV_GLOW_WINDOW * _TvNight) * hole * glass * (1.0 - lead);
                    glow = hole * glass * (1.0 - lead);
                    pane = lerp(pane, float3(0.03, 0.03, 0.032), lead);
                }
                c *= 0.9 + 0.2 * TvNoise(wp * 5.0);
                c = lerp(c, lerp(side, pane, glass), hole);
            }
            else if (code > 20.5 && code < 21.5)
            {
                // A clock face: a dark ring, twelve marks and two hands (its hour, twenty past or ten to)
                float r = length(uv), px = max(length(float2(duvx.x, duvy.x)), 1e-4);
                clip(1.0 - r);
                float ang = atan2(uv.x, uv.y) / 6.2831853;
                float mark = saturate((0.10 - abs(frac(ang * 12.0 + 0.5) - 0.5)) / max(px * 2.0, 0.02)) * TvIn(r, 0.66, 0.84, px);
                float hour = floor(IN.atlas.w + 0.5), late = fmod(hour, 2.0) < 0.5 ? 0.3333 : 0.8333;
                float t1 = (hour + late) / 12.0 * 6.2831853, t2 = late * 6.2831853;
                float2 d1 = float2(sin(t1), cos(t1)), d2 = float2(sin(t2), cos(t2));
                float a1 = dot(uv, d1), a2 = dot(uv, d2);
                float hands = max(TvIn(uv.x * d1.y - uv.y * d1.x, -0.055, 0.055, px) * TvIn(a1, -0.12, 0.48, px), TvIn(uv.x * d2.y - uv.y * d2.x, -0.035, 0.035, px) * TvIn(a2, -0.15, 0.74, px));
                float ink = saturate(max(max(mark, hands), TvIn(r, 0.90, 1.1, px)));
                c = lerp(c, float3(0.045, 0.05, 0.06), ink);
                extra += c * 0.35 * _TvNight;
                glow = 0.4;
            }
            else if (code > -0.5 && !door && !within)
            {
                half4 tex = TvTile(mat, uv, duvx, duvy);
                // concrete and roofing felt have no courses: a second look at another size, by patches, so
                // the picture's repeat never shows
                if ((mat > 3.5 && mat < 4.5) || (mat > 9.5 && mat < 10.5))
                    tex = lerp(tex, TvTile(mat, uv.yx * 0.43 + 0.31, duvx.yx * 0.43, duvy.yx * 0.43), smoothstep(0.35, 0.65, TvNoise(wp * 0.7 + 3.0)));
                // brick and natural stone: the mortar keeps its own pale colour whatever the stones' is
                if (mat > 0.5 && mat < 1.5)
                {
                    float joint = smoothstep(0.62, 0.40, tex.a);
                    c = lerp(c * tex.rgb * 1.12, float3(0.40, 0.375, 0.335), joint * 0.8);
                }
                else c *= tex.rgb;
                // big soft patches of weather, so no wall shows the picture's repeat
                c *= 0.90 + 0.2 * TvNoise(wp * 0.45 + seed);
                // Years of weather on a house's wall (2026-12-23: they looked painted yesterday). How much is the house's own.
                UNITY_BRANCH
                if (style > -0.5)
                {
                    float age = TvHash(float3(seed, 21.0, 4.0)), up = at.y * size.y;
                    float side = dot(wp.xz, normalize(float2(-n.z, n.x)));
                    // rain runs down it in faint stripes, some of them pale
                    float run = TvNoiseAA(float3(side * 2.6, wp.y * 0.16, seed), fw * 2.6) * 0.65 + TvNoiseAA(float3(side * 9.0, wp.y * 0.35, seed + 8.0), fw * 9.0) * 0.35;
                    c *= 1.0 + (run - 0.55) * (0.16 + 0.26 * age);
                    if (mat > 1.5 && mat < 3.5)
                    {
                        // boards: the paint has faded differently on each, and gone chalky in the sun
                        float board = mat < 2.5 ? TvNoiseAA(float3(side * 8.5, wp.y * 0.12, seed + 3.0), fw * 8.5) : TvNoiseAA(float3(side * 0.12, wp.y * 8.5, seed + 3.0), fw * 8.5);
                        c *= 0.90 + 0.20 * board;
                        float l = dot(c, float3(0.2126, 0.7152, 0.0722));
                        c = lerp(c, float3(l, l, l) * 1.15, 0.16 * age);
                    }
                    else if (mat < 0.5 && age > 0.35)
                    {
                        // plaster: flaked off low down in places, the older coat grey-brown under it, its edge a shade lighter
                        float flake = TvNoise(wp * 1.15 + seed) * 0.62 + TvNoise(wp * 5.3 + seed) * 0.28 + TvNoise(wp * 17.0) * 0.10;
                        float line_ = 0.685 + 0.10 * saturate(up * 0.45), off = smoothstep(line_, line_ + 0.012 + fw * 0.4, flake);
                        c = lerp(c * (1.0 + 0.10 * smoothstep(line_ - 0.03, line_, flake)), float3(0.26, 0.225, 0.185) * (0.75 + 0.5 * tex.a), off);
                        UNITY_BRANCH
                        if (off > 0.5 && near > 0.0)
                        {
                            // the plaster's thickness: its edge above throws a narrow shadow into the hole
                            float3 hp = wp + float3(0.0, 0.016, 0.0);
                            float over = TvNoise(hp * 1.15 + seed) * 0.62 + TvNoise(hp * 5.3 + seed) * 0.28 + TvNoise(hp * 17.0) * 0.10;
                            c *= 1.0 - 0.5 * near * (1.0 - smoothstep(line_ - 0.004, line_ + 0.012, over));
                        }
                    }
                    // splashes from the street, and green where it never dries
                    float foot = saturate(1.0 - up / (0.55 + 0.9 * run));
                    c = lerp(c, c * lerp(float3(0.60, 0.56, 0.50), float3(0.52, 0.60, 0.42), saturate(age * 2.0 - 1.1)), foot * foot * 0.85);
                }
                float bump = _BumpFar > 0.5 ? _Bump * saturate(1.0 - TvDepth(IN) / _BumpFar) : 0.0;
                UNITY_BRANCH
                if (bump > 0.0)
                {
                    // relief: the picture's height, its slope from two more looks one pixel over
                    float hx = TvTile(mat, uv + duvx, duvx, duvy).a, hy = TvTile(mat, uv + duvy, duvx, duvy).a;
                    float deep = mat > 7.5 && mat < 12.5 ? 4.0 : mat < 0.5 ? 0.9 : 1.6;
                    float3 r1 = cross(dpy, n), r2 = cross(n, dpx);
                    float det = dot(dpx, r1);
                    float3 grad = sign(det) * ((hx - tex.a) * r1 + (hy - tex.a) * r2);
                    float3 bent = abs(det) * n - grad * bump * deep;
                    if (dot(bent, bent) > 1e-30) n = normalize(bent);
                }
            }

            UNITY_BRANCH
            if (!beside)
            {
                // ---- The frame's own directions: t along the wall, up, and into the wall ----
                float3 fn = normalize(IN.worldNormal);
                float3 t = float3(-fn.z, 0.0, fn.x);
                float3 see = normalize(wp - _WorldSpaceCameraPos);
                float into = max(-dot(see, fn), 0.04);
                float2 slope = float2(dot(see, t), see.y) / into;       // metres along and up per metre in
                float3 sun = _WorldSpaceLightPos0.xyz;
                float sunIn = dot(sun, fn);
                float2 sunSlope = float2(dot(sun, t), sun.y) / max(sunIn, 0.05);

                // The frames' paint: white mostly, else grey, brown, green, blue, red, black
                float3 trim = trimId < 1.5 ? float3(0.80, 0.79, 0.75) : trimId < 2.5 ? float3(0.60, 0.55, 0.43) : trimId < 3.5 ? float3(0.055, 0.060, 0.065)
                            : trimId < 4.5 ? float3(0.045, 0.12, 0.085) : trimId < 5.5 ? float3(0.12, 0.052, 0.026) : trimId < 6.5 ? float3(0.065, 0.13, 0.20) : float3(0.25, 0.045, 0.035);

                float r1h = TvHash(float3(id, seed + 1.0)), r2h = TvHash(float3(id.yx + 7.0, seed + 3.0)), r3h = TvHash(float3(id + 19.0, seed + 5.0));

                // A segment arch over the tall windows: the head lower towards the sides
                bool arch = style > 6.5 && style < 7.5;
                float head = arch ? Hh - 0.22 * (4.0 * p.x * p.x / (W * W)) : Hh;
                float hole = TvIn(p.x, -W * 0.5, W * 0.5, wx) * TvIn(p.y, 0.0, head, wy);

                // ---- Round the window, on the wall: the band, the sill and what runs down from it ----
                float outer = b.x;
                float sideBand = TvIn(p.x, -W * 0.5 - outer, W * 0.5 + outer, wx) * TvIn(p.y, door ? 0.0 : -0.02, head + outer * 1.25, wy);
                float band = outer > 0.001 ? saturate(sideBand - hole) : 0.0;
                bool stone = (style > 4.5 && style < 5.5) || style > 14.5;
                float3 bandCol = stone ? float3(0.27, 0.255, 0.23) * (0.85 + 0.3 * TvNoise(wp * 9.0))
                               : style > 0.5 && style < 1.5 ? trim : style > 5.5 && style < 6.5 ? trim * 0.9 : lerp(base, float3(0.80, 0.78, 0.72), 0.72);
                if (door) bandCol = trim;
                c = lerp(c, bandCol, band);
                n = normalize(lerp(n, fn, band));     // (its own smooth face, not the boards behind it)
                // the band stands out a little: a dark line under and outside it
                float lineOut = TvIn(p.x, -W * 0.5 - outer - 0.025, W * 0.5 + outer + 0.025, wx) * TvIn(p.y, -0.02, head + outer * 1.25 + 0.0, wy);
                if (outer > 0.001) c *= 1.0 - 0.35 * saturate(lineOut - sideBand);
                if (!door)
                {
                    float sillW = W * 0.5 + outer + 0.05;
                    float sill = TvIn(p.x, -sillW, sillW, wx) * TvIn(p.y, -0.075, 0.0, wy);
                    float under = TvIn(p.x, -sillW + 0.02, sillW + 0.02, wx) * TvIn(p.y, -0.19, -0.075, wy);
                    float3 sillCol = stone ? bandCol : lerp(trim, float3(0.33, 0.34, 0.35), style > 1.5 ? 0.85 : 0.0);
                    float streak = TvNoise(float3(wp.x * 7.0, wp.y * 0.6, wp.z * 7.0));
                    c *= 1.0 - 0.16 * streak * TvIn(p.x, -sillW, sillW, wx) * saturate(1.0 + p.y / 1.1) * (p.y < 0.0 ? 1.0 : 0.0);
                    o.Sun *= 1.0 - 0.65 * under;
                    c = lerp(c, sillCol * 1.15, sill);
                    n = normalize(lerp(n, fn, sill));
                }
                wall = 1.0 - hole;

                // ---- In the opening ----
                UNITY_BRANCH
                if (hole > 0.003)
                {
                    float D = a.w;
                    float2 g = p + slope * D;                      // where the eye's ray meets the plane of the pane
                    float gHead = arch ? Hh - 0.22 * (4.0 * g.x * g.x / (W * W)) : Hh;
                    float onPane = TvIn(g.x, -W * 0.5, W * 0.5, wx) * TvIn(g.y, 0.0, gHead, wy);
                    // the reveal: the wall's own thickness, seen when the ray meets a side first
                    float3 rev = lerp(base, bandCol, 0.55) * 0.78;
                    float3 revN = abs(g.x) > W * 0.5 ? -sign(g.x) * t : float3(0.0, g.y < 0.0 ? 1.0 : -1.0, 0.0);
                    // the sun on the pane: from the point on it out to the sun, is it through the opening?
                    float2 s2 = g + sunSlope * D;
                    float sunPane = sunIn > 0.02 ? TvIn(s2.x, -W * 0.5, W * 0.5, max(wx, 0.02)) * TvIn(s2.y, -0.2, Hh, max(wy, 0.02)) : 0.0;

                    // Frame and bars in the pane's plane
                    float2 e = float2(W * 0.5 - abs(g.x), min(g.y, gHead - g.y));
                    float fr = 0.055 + (style > 5.5 && style < 6.5 ? 0.02 : 0.0);
                    float frame = 1.0 - TvIn(g.x, -W * 0.5 + fr, W * 0.5 - fr, wx) * TvIn(g.y, fr, gHead - fr, wy);
                    float bars = 0.0;
                    float2 pane = float2(0, 0);
                    float bar = b.w;
                    if (door)
                    {
                        // handled below
                    }
                    else if (style > 1.5 && style < 2.5)
                    {
                        // one big pane and a narrow one beside it
                        float at1 = (r1h < 0.5 || seed < 8.0) ? W * 0.16 : -W * 0.16;
                        at1 = fmod(seed, 2.0) < 0.5 ? W * 0.18 : -W * 0.18;
                        bars = TvIn(g.x, at1 - bar, at1 + bar, wx);
                        pane.x = g.x > at1 ? 1.0 : 0.0;
                    }
                    else if (b.z < 1.2)
                    {
                        float cw = W / b.y, cx = g.x + W * 0.5;
                        float kx = floor(cx / cw + 0.5);
                        bars = kx > 0.5 && kx < b.y - 0.5 ? TvIn(cx, kx * cw - bar * 0.7, kx * cw + bar * 0.7, wx) : 0.0;
                        pane.x = floor(cx / cw);
                        // a hall's and a school's upper lights
                        if (style > 2.5 && style < 3.5) { bars = max(bars, TvIn(g.y, Hh * 0.72 - 0.025, Hh * 0.72 + 0.025, wy)); pane.y = g.y > Hh * 0.72 ? 1.0 : 0.0; }
                    }
                    else
                    {
                        // two casements: a post in the middle, a transom above, thin bars
                        float tr = Hh * (style > 0.5 && style < 1.5 ? 2.0 : 0.70);
                        bars = TvIn(g.x, -bar, bar, wx);
                        if (style < 0.5 || arch || (style > 5.5 && style < 6.5)) bars = max(bars, TvIn(g.y, tr - bar, tr + bar, wy));
                        pane = float2(g.x > 0.0 ? 1.0 : 0.0, g.y > tr ? 1.0 : 0.0);
                        // the thin bars: rows of small panes in some houses
                        bool thin = style > 0.5 && style < 1.5 ? true : stone ? true : style < 0.5 || arch ? fmod(seed, 3.0) < 0.5 : false;
                        if (thin)
                        {
                            float low = tr < Hh ? tr : Hh;
                            float rowh = low / (tr < Hh ? 2.0 : 3.0);
                            float ky = floor(g.y / rowh + 0.5);
                            if (g.y < low && ky > 0.5 && ky * rowh < low - 0.05) bars = max(bars, TvIn(g.y, ky * rowh - 0.016, ky * rowh + 0.016, wy));
                            pane.y += floor(min(g.y, low - 0.01) / rowh);
                        }
                    }

                    // The pane: a room behind it, curtains or a blind just inside, and the mirrored sky over it all
                    float3 room = float3(0.045, 0.040, 0.034);
                    float litDay = r1h < 0.12 ? 1.0 : 0.0;
                    float litNight = r1h < 0.42 ? 1.0 : 0.0;
                    bool shop = style > 5.5 && style < 6.5;
                    if (shop) { litDay = 1.0; litNight = 1.0; }
                    float veil = 0.0, onSill = 0.0;
                    float3 veilCol = float3(0.62, 0.60, 0.55), sillThing = float3(0, 0, 0), shine = float3(0, 0, 0), sillShine = float3(0, 0, 0);
                    bool home = !shop && !door && !(style > 3.5 && style < 4.5);
                    UNITY_BRANCH
                    if (near > 0.0 && !door)
                    {
                        // the ray goes on into the room: which of its walls, floor or ceiling does it meet (3.4 m deep)
                        float3 dir = float3(slope, 1.0);
                        float halfW = size.x * 0.5 + (shop ? 2.0 : 0.4), floorY = -a.z, ceilY = size.y - a.z - 0.3, deep = shop ? 4.5 : 3.4;
                        float tx = (sign(dir.x) * halfW - g.x) / (abs(dir.x) > 1e-3 ? dir.x : 1e-3);
                        float ty = ((dir.y > 0.0 ? ceilY : floorY) - g.y) / (abs(dir.y) > 1e-3 ? dir.y : 1e-3);
                        float tz = deep;
                        float hit = min(tz, min(abs(tx), abs(ty)));
                        float2 h2 = g + slope * hit;
                        // how wide a pixel is there: it grows with the way
                        float grows = 1.0 / max(length(wp - _WorldSpaceCameraPos) * into, 0.3), aa = max(wx, wy) * 1.1, aaIn = aa * (1.0 + hit * grows);
                        float3 own3 = float3(r1h, r2h, r3h), re = frac(own3 * float3(47.0, 59.0, 83.0));
                        float3 paint = re.x < 0.3 ? float3(0.50, 0.45, 0.35) : re.x < 0.5 ? float3(0.31, 0.38, 0.40) : re.x < 0.7 ? float3(0.33, 0.39, 0.29) : re.x < 0.85 ? float3(0.52, 0.34, 0.27) : float3(0.55, 0.53, 0.49);
                        paint *= 0.85 + 0.3 * r3h;
                        if (shop) paint = lerp(paint, float3(0.42, 0.32, 0.21), 0.5);
                        float3 inner = paint * 0.8;
                        if (hit >= tz - 0.001)
                        {
                            float2 q2 = float2(h2.x, h2.y - floorY);
                            if (shop) inner = TvShopWall(sells, q2 + float2(id.x * size.x, 0.0), paint, seed, aaIn);
                            else if (home) inner = TvHomeWall(q2, floor(re.y * 6.0), paint, re.zxy, aaIn, shine);
                        }
                        else if (abs(ty) < abs(tx))
                        {
                            if (dir.y > 0.0) inner = float3(0.55, 0.54, 0.51);
                            else
                            {
                                // floorboards, and a rug
                                float board = floor(h2.x / 0.14);
                                inner = float3(0.27, 0.165, 0.09) * (0.75 + 0.5 * TvHash(float3(board, floor(hit / 1.2 + TvHash(float3(board, 1.0, 1.0))), seed)));
                                float2 rug = abs(float2(h2.x, hit - 1.9)) - float2(0.95, 0.75);
                                if (home && re.z < 0.7) inner = lerp(inner, TvHomeColour(re.z * 1.4) * (max(rug.x, rug.y) > -0.12 ? 1.5 : 1.0), TvInk(max(rug.x, rug.y), aaIn * 2.0));
                            }
                        }
                        // a picture on a side wall
                        else if (home) inner = lerp(inner, TvHomeColour(re.y), TvBlock(float2(hit, h2.y - floorY), float2(1.7, 1.6), float2(0.35, 0.26), aaIn * 2.0));
                        float lit0 = 1.0, front = 0.0, at0 = 0.45;
                        if (shop)
                        {
                            // Somebody behind the counter, or guests at the tables of a café; lamps hang from the ceiling
                            float back = sells > 1.5 && sells < 2.5 ? 1.7 : 2.9;
                            if (hit > back)
                            {
                                float2 q5 = g + slope * back - float2(0.0, floorY);
                                float aa5 = aa * (1.0 + back * grows);
                                float4 who = float4(0, 0, 0, 0);
                                if (back < 2.0)
                                {
                                    // (they sit, one on each side of a round table)
                                    float side = q5.x > 0.0 ? 1.0 : -1.0;
                                    float gone_ = TvHash(float3(id.x * 2.0 + side, seed, 31.0));
                                    if (gone_ < 0.62) who = TvSomebody(float2(q5.x - side * 0.62, q5.y + 0.42), gone_ * 1.6, aa5);
                                    TvLay(who.rgb, who.a, float3(0.23, 0.13, 0.06), max(TvBlock(q5, float2(0.0, 0.73), float2(0.40, 0.020), aa5), TvBlock(q5, float2(0.0, 0.36), float2(0.025, 0.36), aa5)));
                                    TvLay(who.rgb, who.a, float3(0.76, 0.74, 0.70), max(TvBlock(q5, float2(-0.18, 0.79), float2(0.035, 0.035), aa5), TvBlock(q5, float2(0.20, 0.79), float2(0.035, 0.035), aa5)));
                                    TvLay(who.rgb, who.a, float3(0.62, 0.08, 0.07), TvDot(q5, float2(0.01, 0.86), 0.03, aa5));
                                }
                                else if (r3h < 0.45) who = TvSomebody(q5 - float2((r1h - 0.5) * 0.9, 0.0), r2h, aa5);
                                inner = lerp(inner, who.rgb, who.a);
                                if (who.a > 0.5) hit = back;
                                float2 lamp = float2((frac(q5.x / 1.1) - 0.5) * 1.1, q5.y - (ceilY - floorY) + 0.75);
                                float shade = TvInk(max(abs(lamp.x) - 0.05 - 0.55 * saturate(0.17 - lamp.y), max(-lamp.y, lamp.y - 0.19)), aa5);
                                inner = lerp(inner, float3(0.05, 0.05, 0.05), TvInk(abs(lamp.x) - 0.006, aa5) * step(0.15, lamp.y));
                                inner = lerp(inner, TvHomeColour(r1h) * 1.2, shade);
                                shine += float3(1.3, 0.95, 0.55) * TvOval(lamp, float2(0.0, 0.0), float2(0.07, 0.035), aa5);
                            }
                            // What the shop shows, on a low shelf just inside the pane
                            float2 q3 = g + slope * 0.45;
                            float aa3 = aa * (1.0 + 0.45 * grows), shelfY = sells > 9.5 && sells < 10.5 ? 0.06 : 0.16;
                            float slot = sells > 5.5 && sells < 6.5 ? 0.52 : sells > 3.5 && sells < 4.5 ? 0.36 : 0.32 + 0.10 * r3h, sx = q3.x / slot + r1h * 5.0, sid = floor(sx);
                            float hA = TvHash(float3(sid, r1h * 57.0, seed)), hB = TvHash(float3(sid, r2h * 91.0, seed + 2.0));
                            float2 lq = float2((sx - sid - 0.5) * slot, q3.y - shelfY);
                            float4 ware = float4(0, 0, 0, 0);
                            // What stands in this slot, -1 nothing. One call of TvWare for them all: it is long, and written into the shader
                            // once for every call
                            float goods = hA > 0.10 ? sells : -1.0, hG = frac(hA * 7.0);
                            if (sells < 0.5)
                            {
                                // (no sign over this one: now this, now that)
                                goods = r2h < 0.25 ? 15.0 : r2h < 0.45 ? 6.0 : r2h < 0.65 ? 4.0 : r2h < 0.8 ? 11.0 : 3.0;
                                hG = hA;
                            }
                            if (sells > 6.5 && sells < 7.5) { goods = hA < 0.4 ? 14.0 : -1.0; hG = 0.7; }
                            if (sells > 9.5 && sells < 10.5) ware = TvBike(float2(q3.x * (r2h < 0.5 ? 1.0 : -1.0), lq.y), r1h, aa3);
                            else if (sells > 1.5 && sells < 2.5)
                            {
                                // a half curtain on a brass rod, so one sees over it into the café
                                float fold = 0.80 + 0.20 * sin(q3.x * 55.0) * saturate(1.0 - aa3 * 25.0);
                                float up3 = q3.y - 0.72;
                                TvLay(ware.rgb, ware.a, (r3h < 0.5 ? float3(0.36, 0.055, 0.045) : float3(0.68, 0.65, 0.58)) * fold, TvInk(up3 + 0.02 * abs(sin(q3.x * 27.0)), aa3));
                                TvLay(ware.rgb, ware.a, float3(0.52, 0.36, 0.12), TvInk(abs(up3) - 0.012, aa3));
                            }
                            else if (goods > -0.5) ware = TvWare(goods, lq, slot, hG, hB, aa3);
                            float shelf = q3.y < shelfY ? 1.0 : 0.0;
                            front = max(ware.a, shelf);
                            if (hit < at0) front = 0.0;
                            float3 wares = lerp(paint * (q3.y > shelfY - 0.04 ? 1.1 : 0.6), ware.rgb, ware.a);
                            inner = lerp(inner, wares, front);
                            lit0 = lerp(1.0, 1.25, front);
                            hit = lerp(hit, at0, front);
                        }
                        else if (home)
                        {
                            // Somebody at home, and the lamp over the table
                            float2 q4 = g + slope * 1.5 - float2(0.0, floorY);
                            float aa4 = aa * (1.0 + 1.5 * grows);
                            if (hit > 1.5)
                            {
                                float2 lamp = q4 - float2((re.x - 0.5) * 0.4, ceilY - floorY - 0.62);
                                float shade = re.y < 0.4 ? TvInk(max(abs(lamp.x) - 0.06 - 0.75 * saturate(0.16 - lamp.y), max(-lamp.y, lamp.y - 0.18)), aa4)
                                            : re.y < 0.7 ? TvDot(lamp, float2(0.0, 0.10), 0.17, aa4) : TvBlock(lamp, float2(0.0, 0.10), float2(0.21, 0.09), aa4);
                                inner = lerp(inner, float3(0.04, 0.04, 0.04), TvInk(abs(lamp.x) - 0.006, aa4) * step(0.1, lamp.y));
                                inner = lerp(inner, re.y < 0.4 ? TvHomeColour(re.z) : float3(0.75, 0.70, 0.58), shade);
                                shine += float3(1.5, 1.05, 0.55) * (re.y < 0.4 ? TvOval(lamp, float2(0.0, 0.0), float2(0.10, 0.03), aa4) : shade * 0.8);
                                if (shade > 0.5) hit = 1.5;
                                if (frac(re.x * 13.0 + re.z * 5.0) < 0.13)
                                {
                                    float4 who = TvSomebody(q4 - float2((re.z - 0.5) * W * 0.6, 0.0), re.y, aa4);
                                    inner = lerp(inner, who.rgb, who.a);
                                    if (who.a > 0.5) { hit = 1.2; shine *= 0.0; }
                                }
                            }
                            // What stands on the sill
                            float2 q6 = g + slope * 0.10;
                            float4 thing = TvSill(q6, W, Hh, frac(own3 * float3(31.0, 71.0, 23.0)), _Snow, aa * (1.0 + 0.1 * grows), sillShine);
                            sillThing = thing.rgb;
                            onSill = thing.a * near;
                        }
                        // darker further in from the window; a lit room warm all through
                        float day = 0.72 / (1.0 + hit * 0.42);
                        inner *= shop ? lerp(0.95 / (1.0 + hit * 0.30), 0.75, _TvNight) * lit0 : lerp(day, 0.75, max(litDay * 0.6, _TvNight));
                        room = lerp(room, inner, near);
                        shine *= near;
                    }
                    else if (shop) room = float3(0.13, 0.11, 0.09);
                    if (home)
                    {
                        // curtains hang at the sides, more or less drawn; a blind now and then; a white net
                        float open = 0.62 + 0.36 * r2h;
                        float cur = 1.0 - TvIn(g.x + slope.x * 0.08, -W * 0.5 * open, W * 0.5 * open, wx);
                        float fold = 0.75 + 0.25 * sin((g.x + slope.x * 0.08) * 70.0 + r3h * 6.0) * saturate(1.0 - wx * 25.0);
                        float3 cloth = r3h < 0.55 ? float3(0.66, 0.63, 0.56) : r3h < 0.7 ? float3(0.36, 0.13, 0.09) : r3h < 0.85 ? float3(0.20, 0.29, 0.34) : float3(0.45, 0.36, 0.17);
                        veil = cur * 0.95;
                        // a short valance along the top in some, in a pattern of its own
                        float topAt = gHead - 0.05 - 0.17 - 0.02 * abs(sin(g.x * 24.0));
                        if (frac(r1h * 23.0) < 0.4) veil = max(veil, TvIn(g.y + slope.y * 0.07, topAt, Hh + 1.0, wy) * 0.95);
                        if (frac(r3h * 11.0) < 0.35) cloth *= 0.82 + 0.3 * TvIn(frac(g.x * 9.0), 0.0, 0.5, min(wx * 9.0, 1.0));
                        veilCol = cloth * fold;
                        float blind = r3h * 7.0 - floor(r3h * 7.0);
                        if (blind < 0.18)
                        {
                            float to = Hh * (0.45 + blind * 2.6);
                            float down = TvIn(g.y + slope.y * 0.05, to, Hh + 1.0, wy);
                            float slat = 0.86 + 0.14 * sin(g.y * 160.0) * saturate(1.0 - wy * 60.0);
                            veil = max(veil * (1.0 - down), down);
                            veilCol = lerp(veilCol, float3(0.60, 0.585, 0.54) * slat, down);
                        }
                    }
                    // what lies behind the glass is lit by what comes in: the sky, and the sun when it reaches the pane
                    float3 behind = lerp(room, veilCol * (0.30 + 0.55 * sunPane * saturate(sunIn)), veil * 0.92);
                    if (litDay > 0.5 && !shop) behind = lerp(behind, veilCol * float3(0.85, 0.62, 0.36), veil * 0.6);
                    // the lamps in there, seen past the curtains (by day only the rooms where they are lit)
                    shine *= 1.0 - veil;
                    behind += shine * (shop ? 0.55 : 0.4 * litDay);
                    // the pots and the cat on the sill stand before the curtains, in the light from outside
                    behind = lerp(behind, sillThing * (0.42 + 0.60 * sunPane * saturate(sunIn)), onSill) + sillShine * 0.35;
                    float3 gn = normalize(fn + (float3(TvHash(float3(pane, r1h * 91.0)), TvHash(float3(pane, r2h * 77.0)), TvHash(float3(pane, r3h * 53.0))) - 0.5) * 0.045);
                    float3 mirror = reflect(see, gn);
                    float fres = 0.065 + 0.935 * pow(1.0 - saturate(-dot(see, gn)), 4.0);
                    float3 mir = TvMirror(mirror, floor(seed * 0.5));
                    // the sun itself flashes in a pane now and then
                    float flash = pow(saturate(dot(mirror, sun)), 900.0) * 6.0 * sunPane;
                    float3 paneCol = behind * (1.0 - fres) + mir * fres + flash;

                    if (door)
                    {
                        // ---- A door: 10 panelled wood with a light over it, 11 glazed steel, 12 a shop's glass door, 13 a garage or loading door, 14 old plank door ----
                        float leafTop = style < 10.5 ? min(2.15, Hh - 0.05) : style > 13.5 ? Hh : min(2.3, Hh);
                        float2 h = g;
                        float3 leaf = base;
                        float glassy = 0.0;
                        bars = 0.0;
                        float over = TvIn(h.y, leafTop, Hh, wy);
                        if (style < 10.5)
                        {
                            glassy = over * (1.0 - TvIn(h.y, leafTop, leafTop + 0.07, wy));
                            bars = max(over * TvIn(h.y, leafTop, leafTop + 0.07, wy), over * TvIn(abs(h.x), W * 0.16, W * 0.16 + 0.03, wx));
                            // a pair of leaves when it is wide; three panels a leaf, each with a shaded edge
                            float lw = W > 1.25 ? W * 0.5 : W;
                            float lx = W > 1.25 ? abs(h.x) : h.x + W * 0.5;
                            float split = W > 1.25 ? TvIn(h.x, -0.008, 0.008, wx) : 0.0;
                            float px1 = TvIn(lx, 0.13, lw - 0.13, wx);
                            float p1 = px1 * TvIn(h.y, 0.16, 0.72, wy), p2 = px1 * TvIn(h.y, 0.86, 1.25, wy), p3 = px1 * TvIn(h.y, 1.38, 1.98, wy);
                            float qx1 = TvIn(lx, 0.16, lw - 0.16, wx);
                            float q1 = qx1 * TvIn(h.y, 0.19, 0.69, wy), q22 = qx1 * TvIn(h.y, 0.89, 1.22, wy), q3 = qx1 * TvIn(h.y, 1.41, 1.95, wy);
                            leaf *= 1.0 - 0.45 * (p1 + p2 + p3 - q1 - q22 - q3) - 0.6 * split;
                            if (fmod(seed, 2.0) > 0.5) glassy = max(glassy, q3);
                        }
                        else if (style < 12.5)
                        {
                            float rim = style < 11.5 ? 0.13 : 0.07;
                            float lx = W > 1.5 ? abs(h.x) - W * 0.25 : h.x;
                            float hw2 = W > 1.5 ? W * 0.25 : W * 0.5;
                            glassy = TvIn(lx, -hw2 + rim, hw2 - rim, wx) * TvIn(h.y, style < 11.5 ? 0.35 : 0.12, leafTop - rim, wy);
                            glassy = max(glassy, over * TvIn(h.y, leafTop + 0.05, Hh - 0.05, wy) * TvIn(h.x, -W * 0.5 + 0.06, W * 0.5 - 0.06, wx));
                        }
                        else if (style < 13.5) leaf *= 0.90 + 0.10 * smoothstep(0.0, 0.12, abs(frac(h.y / 0.45) - 0.5) * 2.0) - 0.35 * TvIn(frac(h.y / 0.45), 0.0, 0.05, wy / 0.45);
                        else leaf *= 0.85 + 0.25 * TvHash(float3(floor(h.x / 0.14), seed, 2.0)) - 0.5 * TvIn(frac(h.x / 0.14), 0.0, 0.07, wx / 0.14);
                        leaf *= 0.92 + 0.16 * TvNoise(float3(wp.x * 14.0, wp.y * 1.2, wp.z * 14.0));
                        // a brass handle and a kick plate
                        float hx1 = W > 1.25 ? 0.07 : W * 0.5 - 0.09;
                        float handle = style < 13.5 && !(style > 12.5) ? TvIn(h.x, hx1 - 0.018, hx1 + 0.018, wx) * TvIn(h.y, 0.98, style > 11.5 ? 1.5 : 1.16, wy) : 0.0;
                        leaf = lerp(leaf, float3(0.42, 0.30, 0.10), handle);
                        frame = 0.0;
                        veil = 0.0;
                        float3 dk = lerp(float3(0.05, 0.045, 0.04), float3(0.14, 0.12, 0.09), style > 11.5 ? 1.0 : 0.3);
                        UNITY_BRANCH
                        if (near > 0.0 && style > 10.5 && style < 12.5)
                        {
                            // The hall behind a glass door: pale walls, a tiled floor, lamps in the ceiling, an inner door far in
                            float3 into = float3(slope, 1.0);
                            float wideH = W * 0.5 + 0.9, sideAt = (sign(into.x) * wideH - g.x) / (abs(into.x) > 1e-3 ? into.x : 1e-3);
                            float flatAt = ((into.y > 0.0 ? Hh + 0.25 : 0.0) - g.y) / (abs(into.y) > 1e-3 ? into.y : 1e-3);
                            float far_ = 5.0, met = min(far_, min(abs(sideAt), abs(flatAt)));
                            float2 on = g + slope * met;
                            float3 hallCol = lerp(float3(0.46, 0.43, 0.36), float3(0.36, 0.42, 0.40), r2h);
                            if (met > far_ - 0.001) hallCol = lerp(hallCol * 0.85, lerp(float3(0.20, 0.12, 0.07), float3(0.12, 0.18, 0.20), r3h), TvIn(on.x, -0.55, 0.55, 0.02) * TvIn(on.y, 0.0, 2.1, 0.02));
                            else if (abs(flatAt) < abs(sideAt))
                                hallCol = into.y > 0.0 ? lerp(float3(0.42, 0.41, 0.38), float3(1.6, 1.5, 1.3), TvIn(on.x, -0.15, 0.15, 0.03) * TvIn(frac(met / 1.6), 0.3, 0.6, 0.05))
                                                       : float3(0.24, 0.23, 0.21) * (fmod(floor(on.x / 0.4 + 40.0) + floor(met / 0.4), 2.0) < 0.5 ? 1.0 : 0.7);
                            else hallCol *= on.y < 1.1 ? 0.62 : 1.0;
                            dk = lerp(dk, hallCol * (0.60 / (1.0 + met * met * 0.05)), near);
                        }
                        paneCol = dk * (1.0 - fres) + mir * fres;
                        float gl = glassy * (1.0 - bars);
                        c = lerp(c, lerp(lerp(leaf, trim, bars), float3(0, 0, 0), gl), hole * onPane);
                        extra += paneCol * gl * hole * onPane * (1.0 - _TvNight);
                        glow = gl * hole * onPane * (r1h < 0.6 ? 1.0 : 0.0);
                        c = lerp(c, rev, hole * (1.0 - onPane));
                        o.Sun = lerp(o.Sun, sunPane, hole * onPane);
                    }
                    else
                    {
                        float solid = saturate(max(frame, bars));
                        // a dark edge where the frame meets the glass
                        float glass = onPane * (1.0 - solid);
                        float3 frameCol = trim * (0.86 + 0.14 * step(fr * 0.5, min(e.x, e.y)));
                        c = lerp(c, lerp(rev, frameCol, onPane), hole);
                        c = lerp(c, float3(0, 0, 0), hole * glass);
                        extra += paneCol * hole * glass * (1.0 - _TvNight);
                        o.Sun = lerp(o.Sun, lerp(saturate(dot(sun, revN)) > 0.0 ? 0.55 : 0.0, sunPane, onPane), hole);
                        n = normalize(lerp(n, lerp(revN, fn, onPane), hole));
                        glow = litNight * hole * glass;
                        extra += TV_GLOW_WINDOW * sillShine * (hole * glass * near * _TvNight);
                        extra += _TvNight * hole * glass * (litNight > 0.5 ? float3(0, 0, 0) : float3(0.002, 0.003, 0.005));
                    }
                    if (_TvNight > 0.001 && glow > 0.0)
                    {
                        float3 warm = TV_GLOW_WINDOW * (door ? 0.7 : lerp(0.35 + 1.4 * dot(room, float3(0.3, 0.5, 0.2)), 0.55 + 0.4 * veilCol.r, veil)) * (0.55 + 0.6 * r2h);
                        // a shop's lamps show its wares in their own colours, and a lit home what is in it (close by)
                        if (style > 5.5 && style < 6.5) warm = TV_GLOW_WINDOW * (0.03 + 1.45 * room * (0.5 + room) + shine);
                        else if (home) warm = lerp(warm, lerp(TV_GLOW_WINDOW * (0.03 + 1.5 * room * (0.5 + room) * (1.0 - veil) + 0.6 * veil * veilCol + shine) * (0.6 + 0.6 * r2h), sillThing * TV_GLOW_WINDOW * 0.30, onSill), near);
                        extra += warm * glow * _TvNight;
                    }
                    n = lerp(n, fn, door ? hole : 0.0);
                }
            }

            // Bare concrete and asphalt with no picture of its own: bridges' decks and sides, slabs, steps (2026-12-24: flat grey
            // paint beside streets with grain). Told by its colour: grey, neither white paint nor black iron
            UNITY_BRANCH
            if (code < -0.5)
            {
                float lum = dot(c, float3(0.3, 0.6, 0.1)), tint = max(c.r, max(c.g, c.b)) - min(c.r, min(c.g, c.b));
                float bare = smoothstep(0.05, 0.10, lum) * (1.0 - smoothstep(0.42, 0.55, lum)) * (1.0 - smoothstep(0.22, 0.34, tint / max(lum, 0.01)));
                UNITY_BRANCH
                if (bare > 0.01)
                {
                    float top = smoothstep(0.80, 0.95, n.y);
                    // (rain runs down a side: streaks, longer than they are wide)
                    float3 q = float3(wp.x * 1.7, wp.y * lerp(0.35, 1.0, top), wp.z * 1.7);
                    float stain = TvNoise(q) * 0.6 + TvNoise(q * 0.31 + 7.0) * 0.4;
                    float rough = 0.80 + 0.40 * stain;
                    UNITY_BRANCH
                    if (fw < 0.03) rough *= 1.0 + (TvNoise(wp * 60.0) - 0.5) * lerp(0.16, 0.50, top) * saturate(1.0 - fw * 40.0) + (TvNoise(wp * 17.0) - 0.5) * lerp(0.10, 0.24, top) * saturate(1.5 - fw * 45.0);
                    c *= lerp(1.0, rough, bare);
                }
            }

            // Winter (run yourself, Snow): snow on whatever faces up, as in TvAtlasLit
            if (_Snow > 0.001)
            {
                float3 sn = normalize(IN.worldNormal);
                float patch = saturate(0.84 + 0.3 * TvNoise(wp * 0.9 + 13.0));     // (2026-12-26, Anders: the same everywhere, no bare patches)
                bool leaves = code > 15.5 && code < 16.5;      // a hedge carries a whole cap of it
                if (leaves) patch = 0.80 + 0.2 * patch;
                float cover = saturate(smoothstep(0.35, 0.8, sn.y) * patch * _Snow * (leaves ? 1.35 : 1.2));
                if (leaves)
                {
                    // Its sides (2026-12-23: summer green under the cap): dull winter leaves, rimed, and snow caught among
                    // them, most just under the top (the lit leaves, not the dark between them)
                    float rime = TvNoise(wp * 5.0 + 3.0) * 0.6 + TvNoise(wp * 1.1) * 0.4, lum = dot(c, float3(0.3, 0.6, 0.1));
                    c = lerp(c, lum * float3(1.12, 1.0, 0.80), 0.50 * _Snow);
                    cover = max(cover, _Snow * (0.10 + 0.55 * smoothstep(0.54, 0.80, rime)) * smoothstep(0.02, 0.12, lum));
                }
                c = lerp(c, float3(0.80, 0.84, 0.93) * (0.9 + 0.1 * TvNoise(wp * 3.1)), cover);
                n = normalize(lerp(n, sn + 0.12 * (TvNoise(wp * 2.3 + 5.0) - 0.5) * float3(1, 0, 1), cover * 0.85));   // its own soft face
            }
            o.Albedo = c;
            o.WNormal = n;
            half up = n.y * 0.5 + 0.5;
            o.Emission = c * (TvAmbientNow(up, _TvNight) + TvNightLights(wp, n, 0.0, _TvNight, false)) + extra;
            o.Glow = glow * _TvNight;
            o.Alpha = 1;
        }

        float3 TvFit (float3 v)
        {
            float3 a = v * (v + 0.0245786) - 0.000090537;
            float3 b = v * (0.983729 * v + 0.4329510) + 0.238081;
            return a / b;
        }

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
            color.rgb = TvTone(max(color.rgb, 0.0)) * (1.0 - smoothstep(_FogStart, _FogEnd, TvDepth(IN)));
            color.a = 0.0;
            #else
            float3 c = TvTone(max(color.rgb, 0.0));
            float fog = TvFogOver(_FogStart, _FogEnd, TvDepth(IN), IN.tvRel, _TvNight) * (1.0 - 0.75 * saturate(o.Glow));
            color.rgb = lerp(c, TvHaze(_TvNight, IN.tvRel), fog);
            color.a = TvAlphaOut(TvDepth(IN));
            #endif
        }
        ENDCG
    }
    Fallback "Diffuse"
}
