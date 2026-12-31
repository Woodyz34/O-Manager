// The trees, bushes, undergrowth, forest-floor litter and town walls of the 3D world with real pictures on them (2026-11-25):
// bark, needles, leaves, bilberry, grass, ferns, twigs (the forest atlas, TV/TvFlora.cs). Lit like TvVertexLit (its
// own sun, sky and ground light, ACES tone mapping, fog), so it sits in the same picture.
// Each corner carries u, v in its first uv and the atlas tile (and its rank) in the second; tile -1 = no picture (the corner's colour only).
// Tiles 36-37 (slash, heather from above) are plants too, 38 churned soil is solid; 20-21 stone and cliff get their
// own colours and moss (StoneLife). Tiles 0-4 (and 35) are bark (a fraction on a bark tile number carries the tree's moss and lichen, TreeLife), 20-24 stone and wood, 25-31 walls, roofs and glass, 32 moss at a trunk's foot (lit as solid
// things, with relief); 5-19 and 33-35 are leaves and plants.
// u, v repeat inside the tile (bark round a trunk), so the picture is looked up with its own slopes (no seam lines).
// The leaves and plants are cut out by the picture's alpha and drawn from both sides; they are lit softly through
// (light wraps round a leaf), with the normal the builder gave them (out of the crown), so a crown is lit as a whole.
Shader "O-Manager/TvAtlasLit"
{
    Properties
    {
        _MainTex ("Atlas", 2D) = "white" {}
        _FloorTex ("Forest floor (alpha: moss)", 2D) = "gray" {}
        _BarkHD ("Sharp bark (3 x 2 tiles, High and Ultra)", 2D) = "white" {}
        _BarkHDOn ("Use the sharp bark", Float) = 0
        _Tiles ("Tiles per side", Float) = 5
        _Pad ("Padding share of a tile", Float) = 0.03125
        _Cutoff ("Alpha cut", Range(0,1)) = 0.5
        _Surface ("Surface grain strength", Range(0,1)) = 0.25
        _Wind ("Leaves moving in the wind", Range(0,1)) = 1
        _Bump ("Relief of bark, stone and walls (m)", Range(0,0.05)) = 0.012
        _BumpFar ("Relief out to (m); 0 = none (Low)", Float) = 30
        _FogStart ("Fog start (m)", Float) = 45
        _FogEnd ("Fog end (m)", Float) = 230
        _Fade ("Cross-fade (1 = shown)", Float) = 1
        _Snow ("Snow (run-yourself winter)", Range(0,1)) = 0
    }
    SubShader
    {
        Tags { "Queue"="AlphaTest" "RenderType"="TransparentCutout" "IgnoreProjector"="True" }
        LOD 200
        Cull Off

        CGPROGRAM
        // (no alphatest:_Cutoff here: with it Unity only writes the colours (ColorMask RGB), and the metres Ultra's sunbeams
        // and hollows read from the picture's alpha were missing for every tree and plant: grey specks and glowing trunks,
        // 2026-12-28, Anders. surf does the cutting itself)
        #pragma surface surf Tv vertex:tvVert finalcolor:tvFinal keepalpha addshadow noambient novertexlights nofog nolightmap fullforwardshadows
        #pragma target 3.0
        // The run-yourself world draws its trees as many copies of a few (RunTrees, Graphics.RenderMeshInstanced)
        #pragma multi_compile_instancing
        // The copies are stood up, turned and scaled nearly alike all ways, so their normals can go by the same matrix as
        // their corners: no inverse matrix for every copy (half the data a copy sends each frame, 1023 a draw and not 511)
        #pragma instancing_options assumeuniformscaling

        #define TV_SUN half3(1.75, 1.54, 1.18)
        #define TV_SKY_LIGHT half3(0.592, 0.708, 0.812)
        #define TV_GROUND_LIGHT half3(0.078, 0.070, 0.038)
        #define TV_FOG half3(0.571, 0.672, 0.701)
        #include "TvNight.cginc"
        #include "TvNoise.cginc"
        // Set where the pixel is cut away (between the leaves, faded out): nothing more is worked out for it. In a forest two of
        // three pixels the trees and plants are drawn over are such ones (2026-12-23)
        static half tvGone = 0.0;
        #define TV_GONE (tvGone > 0.5)
        #include "TvShadow.cginc"
        #include "TvFoot.cginc"
        #include "TvTiles.cginc"
        // The copies drawn many at a time (RunTrees, RunTufts, RunThings) get the real headlamps' light here, not in
        // the lamp pass (which does not reach them)
        #if defined(INSTANCING_ON)
        #define TV_INSTANCED true
        #else
        #define TV_INSTANCED false
        #endif

        sampler2D _MainTex;
        sampler2D _FloorTex;    // the forest floor's picture (TvForestFloor): its alpha is a carpet of moss shoots
        sampler2D _BarkHD;
        #include "TvPath.cginc"
        float _BarkHDOn;
        float _Tiles;
        float _Pad;
        half _Cutoff;
        half _Surface;
        half _Wind;
        float _Bump;
        float _BumpFar;
        float _FogStart;
        float _FogEnd;
        float _Fade;
        half _Snow;
        // The trees' levels of detail (RunTrees, 2026-11-26): x where this level starts, y over how many metres
        // before that it comes in, z where it ends, w over how many metres before that it goes (0 = no such end);
        // _TvLodCenter.xy: the runner, from whom the distances are counted
        float4 _TvLod;
        float4 _TvLodCenter;
        // How much sooner than the rest some copies change level, as a share of the distance (0: all at the same one). Each has
        // its own share of it by where it stands (RunTufts.Own), so a stand changes plant by plant and not all at once
        float _TvLodEach;
        // The undergrowth thinned out with distance (RunWorld, 2026-11-26, Anders: Ultra lagged): all of it up to x
        // metres from the runner, only the share z of it from y metres on; w > 0.5: on. Each tuft has its own number
        // 0..1 (TvMesh.ranks; 0: never thinned) and shows while it is below the share there.
        float4 _TvThin;
        // The far trees thinned out (RunTrees, 2026-11-26): all up to x metres, the share z of them from y on; w > 0.5: on
        float4 _TvFarThin;
        // 1: each copy has its own shade, written into its matrix as how much longer its z axis is than its x axis
        // (RunTrees.TintStretch, 0.4 % for a shade of 1), so all the shades are one mesh and one draw
        float _TvTint;

        // A tree's own number 0..1 from where it stands (the same sums as RunTrees.Rank)
        float TvRank (float2 p)
        {
            float3 q = frac(float3(p.x * 0.1031, p.y * 0.1031, p.x * 0.0973));
            float d = q.x * (q.y + 33.33) + q.y * (q.z + 33.33) + q.z * (q.x + 33.33);
            q += d;
            return frac((q.x + q.y) * q.z);
        }

        struct Input
        {
            float4 color : COLOR;
            float3 worldPos;
            float3 worldNormal;
            float3 tvRel;      // the place counted from the eyes (its slopes: see tvVert)
            float4 atlas;      // xyz: u, v, tile; w: the cross-fade of this corner's tree or piece (as _Fade)
        };

        struct SurfaceOutputTv
        {
            fixed3 Albedo;
            fixed3 Normal;
            fixed3 Emission;
            half Specular;
            fixed Gloss;
            fixed Alpha;
            half Foliage;
            half3 WNormal;     // the world normal with the picture's relief on it
            half Glow;         // Night-O: how much it glows by itself (a lamp's glass, a lit window), less fogged
        };

        // Car paint, glass and bare metal (TvShapeBuilder.Finish, 2026-12-30): which way they mirror, and how sharp a spot of sun
        static float3 tvMirror = float3(0.0, 1.0, 0.0);
        static half tvPolish = 0.0;

        // How far in front of the eyes
        float TvDepth (Input IN) { return -dot(IN.tvRel, UNITY_MATRIX_V[2].xyz); }

        void tvVert (inout appdata_full v, out Input o)
        {
            UNITY_INITIALIZE_OUTPUT(Input, o);
            // The tile with its fraction, and the rank, packed in 16 bits each (TvWorldView.TexturedCorner)
            float tile = v.texcoord1.x * 128.0 - 1.0;
            float rank = v.texcoord1.y * 2.0 - 1.0;
            o.atlas = float4(v.texcoord.xy, tile, _Fade);
            if (_TvTint > 0.5)
            {
                float2 ax = float2(unity_ObjectToWorld._m00, unity_ObjectToWorld._m20), az = float2(unity_ObjectToWorld._m02, unity_ObjectToWorld._m22);
                v.color.rgb *= saturate((dot(az, az) / max(dot(ax, ax), 1e-8) - 1.0) / 0.016) * 2.0;
            }
            // A tree near the change to its next level: on its share of the pixels only (no pops)
            if (_TvLod.x > 0.001 || _TvLod.z > 0.001)
            {
                float2 root = mul(unity_ObjectToWorld, float4(0, 0, 0, 1)).xz;
                float d = distance(root, _TvLodCenter.xy);
                float e = d * (1.0 + _TvLodEach * abs(frac(dot(root, float2(3.17, 5.23))) * 2.0 - 1.0));
                if (rank < -0.5 && rank > -0.9) e *= 0.6;       // (the tall plants, TvWorldBuilder.TuftTall)
                // (_TvLod.w under 0: no other level takes over there, so it leaves over all of those metres, by the plain distance)
                bool last = _TvLod.w < 0.0;
                float going = _TvLod.z > 0.001 ? saturate(((last ? d : e) - (_TvLod.z - abs(_TvLod.w))) / max(abs(_TvLod.w), 0.01)) : 0.0;
                float coming = _TvLod.x > 0.001 ? saturate((e - (_TvLod.x - _TvLod.y)) / max(_TvLod.y, 0.01)) : 1.0;
                // The coming level is whole before the going one starts to leave: the dots of the change then only show where
                // the two outlines differ, not all over the tree (2026-12-23)
                coming = saturate(coming * 2.0);
                if (last) { coming *= 1.0 - going; going = 0.0; }
                else going = saturate(going * 2.0 - 1.0);
                o.atlas.w = going > 0.0 ? -1.0 - going : coming;
                if (_TvFarThin.w > 0.5 && d > _TvFarThin.x && going <= 0.0)
                {
                    float share = lerp(1.0, _TvFarThin.z, saturate((d - _TvFarThin.x) / max(_TvFarThin.y - _TvFarThin.x, 1.0)));
                    o.atlas.w *= saturate((share - TvRank(root)) / 0.1);
                }
            }
            // Thinned undergrowth: a tuft past its share fades out on its share of the pixels, and one well past it is
            // folded to a point, so the graphics card draws nothing for it
            // (a plant drawn as a copy, RunTufts, has -1 there: its number comes from where the copy stands)
            float tuftRank = rank < -0.5 ? max(TvRank(mul(unity_ObjectToWorld, float4(0, 0, 0, 1)).xz), 0.002) : rank;
            if (_TvThin.w > 0.5 && tuftRank > 0.0005)
            {
                // (a copy goes as a whole, by where it stands: corner by corner left thin slivers of half folded plants)
                float2 wp = mul(unity_ObjectToWorld, rank < -0.5 ? float4(0, 0, 0, 1) : v.vertex).xz;
                float d = distance(wp, _TvLodCenter.xy);
                float share = lerp(1.0, _TvThin.z, saturate((d - _TvThin.x) / max(_TvThin.y - _TvThin.x, 0.01)));
                float room = share - tuftRank;
                if (room < -0.04)
                {
                    v.vertex = float4(0, -1000, 0, 1);
                }
                else
                {
                    float keep = saturate(room / 0.12);
                    o.atlas.w = o.atlas.w >= 0.0 ? o.atlas.w * keep : o.atlas.w;
                    if (keep <= 0.0) o.atlas.w = 0.0;
                }
            }
            // Darker down at the foot: the trunk's own and the plants close to it (as the ground there, TvFoot)
            #ifndef UNITY_PASS_SHADOWCASTER
            if (TV_INSTANCED && _TvFootAt.w > 0.5)
            {
                float3 place = mul(unity_ObjectToWorld, float4(v.vertex.xyz, 1.0)).xyz;
                float over = 1.0 - (place.y - mul(unity_ObjectToWorld, float4(0, 0, 0, 1)).y);
                // (as much as the ground they stand on and no more: with 0.6 the heather at a stone's foot, in its shadow besides,
                // was black, 2026-12-26, Anders)
                if (over > 0.0) v.color.rgb *= 1.0 - 0.25 * min(over, 1.0) * TvFootDark(place, distance(place, _WorldSpaceCameraPos));
            }
            #endif
            // Leaves and needles stir a little in the wind: more at the tip of a card (v near 1) than at its base
            // (not the cards lying flat on the ground, litter and leaf tops: 2026-11-25, Anders: the litter moved)
            // (nor in the shadow: a couple of centimetres, half a dot of the shadow map)
            #ifndef UNITY_PASS_SHADOWCASTER
            if (_Wind > 0.001 && abs(v.normal.y) < 0.85 && TvIsWindy(tile))
            {
                float3 w = mul(unity_ObjectToWorld, v.vertex).xyz;
                float tip = saturate(v.texcoord.y + 0.25);
                float t = _Time.y;
                float sway = sin(t * 1.7 + w.x * 0.35 + w.z * 0.27) * 0.6 + sin(t * 3.1 + w.x * 1.3 - w.z * 0.9) * 0.4;
                // back into the copy's own space: turned the other way and divided by its scale (there is no inverse
                // matrix, see assumeuniformscaling above)
                float3x3 m = (float3x3)unity_ObjectToWorld;
                v.vertex.xyz += mul(float3(sway, sway * 0.4, sway * 0.7), m) * (0.018 * tip * _Wind / dot(m[0], m[0]));
            }
            #endif
            // Where the corner is seen from the eyes, not in the world: the world lies kilometres down, and there a place holds
            // no finer steps than a tenth of a millimetre or more. A surface right in front of the camera has several pixels
            // on each step, so its slopes came out as nought and black stripes ran over it (2026-12-23, Anders)
            o.tvRel = mul(unity_ObjectToWorld, float4(v.vertex.xyz, 1.0)).xyz - _WorldSpaceCameraPos;
        }

        half4 LightingTv (SurfaceOutputTv s, half3 lightDir, half atten)
        {
            UNITY_BRANCH
            if (tvGone > 0.5) return half4(0.0, 0.0, 0.0, 0.0);
            half d = dot(s.WNormal, lightDir);
            // Leaves: light wraps round them and comes through them
            half nl = s.Foliage > 0.5 ? saturate((d + 0.45) / 1.45) : saturate(d);
            half4 c;
            #ifdef UNITY_PASS_FORWARDADD
            // Night-O: a headlamp (a Unity spot light with shadows, RunWorld) adds its light in a pass of its own. Only
            // spot lights count; any other light in the scene stays out of the 3D world, as before.
            #if defined(SPOT) && !defined(INSTANCING_ON)
            c.rgb = s.Albedo * _LightColor0.rgb * (nl * atten);
            #else
            c.rgb = 0;
            #endif
            #else
            c.rgb = s.Albedo * TvSunNow(_TvNight) * (nl * atten);
            UNITY_BRANCH
            if (tvPolish > 0.0)
            {
                // the sun itself in it: a small sharp spot, and a soft shine round it
                half spot = saturate(dot(tvMirror, lightDir)), wide = spot * spot * spot * spot;
                wide *= wide; wide *= wide;
                half sharp = wide * wide; sharp *= sharp; sharp *= sharp;
                c.rgb += TvSunNow(_TvNight) * ((sharp * 2.2 + wide * 0.10) * tvPolish * atten);
            }
            // (the light that comes through a leaf is yellower than the light off it)
            c.rgb *= 1.0 + saturate(s.Foliage - 1.0) * half3(1.5, 1.35, 0.5);
            #endif
            c.a = s.Alpha;
            return c;
        }

        // A tile's picture at u, v (repeating inside the tile). Bark on High and Ultra comes from the sharp bark atlas
        // (2026-11-25, Anders: the trees looked pixly up close): the same pictures at twice the size, 3 x 2 tiles in
        // the order 0-4, 35, the same padding share.
        half4 TvTile (float tile, float2 uv, float2 duvx, float2 duvy)
        {
            float inner = 1.0 - 2.0 * _Pad;
            float2 f = frac(uv);
            half4 picture;
            UNITY_BRANCH
            if (_BarkHDOn > 0.5 && ((tile < 4.5 && tile > -0.5) || (tile > 34.5 && tile < 35.5)))
            {
                float k = tile > 4.5 ? 5.0 : tile;
                float2 cellH = float2(fmod(k, 3.0), floor(k / 3.0));
                float2 per = float2(3.0, 2.0);
                float2 topH = (cellH + _Pad + float2(f.x, 1.0 - f.y) * inner) / per;
                picture = tex2Dgrad(_BarkHD, float2(topH.x, 1.0 - topH.y), duvx * inner / per, duvy * inner / per);
            }
            else
            {
                // Seen at a slant or far off a pixel covers so much of the tile that it would reach over the padding into
                // the next one (white and yellow lines over the bushes from the plaster and brick tiles, 2026-12-23): the
                // look-up stays half such a stretch inside the tile
                // (a card's own edge is u or v = 1, which frac turns into 0: a row of stems showed along the top of the cards)
                if (TvIsPlant(tile))
                {
                    // (only a pixel past the edge: on a picture repeated along a branch more than that is the next one, and
                    // showed as a band of stripes)
                    float2 past = 0.5 + min(abs(duvx) + abs(duvy), 0.05);
                    if (abs(uv.x - 0.5) < past.x) f.x = saturate(uv.x);
                    if (abs(uv.y - 0.5) < past.y) f.y = saturate(uv.y);
                }
                float2 wide = max(abs(duvx) + abs(duvy), max(length(duvx), length(duvy)) * 0.3);
                f = clamp(f, min(wide, 0.5), 1.0 - min(wide, 0.5));
                float2 cell = float2(fmod(max(tile, 0.0), _Tiles), floor(max(tile, 0.0) / _Tiles));
                float2 fromTop = float2(cell.x + _Pad + f.x * inner, cell.y + _Pad + (1.0 - f.y) * inner) / _Tiles;
                picture = tex2Dgrad(_MainTex, float2(fromTop.x, 1.0 - fromTop.y), duvx * inner / _Tiles, duvy * inner / _Tiles);
            }
            return picture;
        }

        // The height of a rock's own unevenness (0..1): lumps of about 20 cm, 6 cm and 2 cm
        float TvLumps (float3 p, float fw)
        {
            return TvNoise(p * 4.7 + 3.0) * 0.55 + TvNoiseAA(p * 13.0, fw * 13.0) * 0.3 + TvNoiseAA(p * 41.0, fw * 41.0) * 0.15;
        }

        void tvSurf (Input IN, inout SurfaceOutputTv o)
        {
            // Cross-fade between two levels of detail of a piece (RunWorld, 2026-11-26): the coming one shows on a share
            // _Fade (0..1) of the pixels, the going one (_Fade -1..-2) on exactly the other pixels, so nothing pops
            float fade = IN.atlas.w;
            // A branch right in the runner's face goes on more and more of its pixels: no blurry green wall over the
            // picture, and fewer pixels to draw (2026-12-23)
            #ifdef UNITY_PASS_SHADOWCASTER
            float close = 1.0;                  // (its shadow stays)
            #else
            float close = TvIsPlant(floor(IN.atlas.z + 0.5)) ? saturate((distance(IN.worldPos, _WorldSpaceCameraPos) - 0.3) / 0.7) : 1.0;
            #endif
            // (all slopes up here, before any way out)
            float2 duvx = ddx(IN.atlas.xy), duvy = ddy(IN.atlas.xy);
            float3 dpx = ddx(IN.tvRel), dpy = ddy(IN.tvRel);
            if (min(fade, close) < 0.999)
            {
                float4 clipPos = mul(UNITY_MATRIX_VP, float4(IN.worldPos, 1.0));
                float2 px = floor((clipPos.xy / max(abs(clipPos.w), 1e-5) * 0.5 + 0.5) * _ScreenParams.xy);
                float dither = frac(52.9829189 * frac(dot(px, float2(0.06711056, 0.00583715))));
                #ifdef UNITY_PASS_SHADOWCASTER
                clip(fade >= 0 ? fade - dither : dither + fade + 1.0);
                #else
                if (min(fade >= 0 ? fade - dither : dither + fade + 1.0, close - dither) < 0.0) tvGone = 1.0;
                #endif
            }
            #ifdef UNITY_PASS_SHADOWCASTER
            // A shadow only asks whether anything is here: the leaves' and needles' picture, nothing more (2026-12-23). The
            // trees fill the shadow map about three times over, so this is a good share of a forest picture
            float shade = floor(IN.atlas.z + 0.5);
            float2 shx = duvx, shy = duvy;
            o.Alpha = 1.0;
            if (_Snow > 0.001) shade = TvInWinter(shade);
            if (_Snow > 0.001 && TvIsGone(shade)) clip(-1.0);
            UNITY_BRANCH
            if (shade > 4.5 && !TvIsOpaque(shade))
            {
                // (as TvTile; just inside the card's edges, so frac never turns u or v = 1 into 0)
                float inner = 1.0 - 2.0 * _Pad;
                float2 wide = min(abs(shx) + abs(shy), 0.5);
                float2 f = clamp(frac(IN.atlas.xy * 0.9999 + 0.00005), wide, 1.0 - wide);
                float row = floor(shade / _Tiles);
                float2 at = float2(shade - row * _Tiles + _Pad + f.x * inner, _Tiles - row - _Pad - (1.0 - f.y) * inner) / _Tiles;
                o.Alpha = tex2Dgrad(_MainTex, at, shx * inner / _Tiles, shy * inner / _Tiles).a;
            }
            return;
            #endif
            UNITY_BRANCH
            if (tvGone > 0.5) { o.Alpha = 0.0; return; }
            float3 c = IN.color.rgb;
            #ifndef UNITY_COLORSPACE_GAMMA
            c = GammaToLinearSpace(c);
            #endif
            // The tile's picture: u, v repeat inside the tile's inner part (its padding keeps the neighbours out)
            float tile = floor(IN.atlas.z + 0.5);
            if (_Snow > 0.001) tile = TvInWinter(tile);
            bool twigs = tile > 40.5 && tile < 42.5;
            if (twigs) c = float3(0.85, 0.85, 0.85);
            float fw = length(abs(dpx) + abs(dpy));
            // A card close by seen so edge-on that its picture is squeezed twelve times showed as long green stripes: gone
            // (2026-12-23)
            UNITY_BRANCH
            if (TvDepth(IN) < 30.0 && tile < 61.5 && TvIsPlant(tile) && abs(duvx.x * duvy.y - duvx.y * duvy.x) * 12.0 < max(dot(duvx, duvx), dot(duvy, duvy))) { tvGone = 1.0; o.Alpha = 0.0; return; }
            // (a path's ground is laid out by the place in the world, not along the path: TvPath.cginc)
            float2 tuv = IN.atlas.xy;
            bool path = TvIsPath(tile);
            if (path) { tuv = IN.worldPos.xz * TV_PATH_UV; duvx = dpx.xz * TV_PATH_UV; duvy = dpy.xz * TV_PATH_UV; }
            half4 tex = TvTile(tile, tuv, duvx, duvy);
            float stony = 0.0;
            UNITY_BRANCH
            if (path)
            {
                float3 trod;
                if (!TvPath(floor((IN.atlas.z - tile) * 10.0 + 0.5), (IN.atlas.x - 0.5) / 0.48, IN.worldPos, dpx, dpy, fw, tex, trod, stony)) {
                    tvGone = 1.0; o.Alpha = 0.0; return; }
                tex.rgb = trod;
            }
            UNITY_BRANCH
            if (!TvIsOpaque(tile) && tex.a < 0.5) {             // (as _Cutoff, whose own test comes after all of this)
                tvGone = 1.0; o.Alpha = 0.0; return; }
            // Stones and cliffs never show the picture's repeat (2026-11-25, Anders: a pattern of black lines on the
            // cliffs; every part of every 3D object its own): the same picture at another scale and place is blended
            // in by a slow noise of the world position, so no two metres of rock look alike
            UNITY_BRANCH
            if (tile > 19.5 && tile < 21.5)
            {
                half4 tex2 = TvTile(tile, IN.atlas.xy * 0.41 + float2(0.37, 0.71), duvx * 0.41, duvy * 0.41);
                float w = smoothstep(0.3, 0.7, TvNoise(IN.worldPos * 0.23 + 3.0));
                tex.rgb = lerp(tex.rgb, tex2.rgb, w);
            }
            if (tile < -0.5) tex = half4(1, 1, 1, 1);
            c *= tex.rgb;
            // Night-O: a street lamp's glass, and a window with a lit room behind it (the builder paints those warm,
            // TvTownHouses.Window), shine at night
            half glow = 0.0;
            half3 glowCol = half3(0, 0, 0);
            UNITY_BRANCH
            if (_TvNight > 0.001)
            {
                if (tile < -0.5 && TvIsLampGlass(IN.color.rgb)) { glow = 1.0; glowCol = TV_GLOW_LAMP; }
                else if (tile < -0.5 && TvIsWarmWindow(IN.color.rgb)) { glow = 1.0; glowCol = TV_GLOW_WINDOW; }
                else if (tile > 30.5 && tile < 31.5 && IN.color.r > 0.75 && IN.color.r > IN.color.b * 1.3)
                {
                    glow = 1.0;
                    glowCol = TV_GLOW_WINDOW * (0.6 + 0.6 * dot(tex.rgb, half3(0.3, 0.5, 0.2)));
                }
            }
            // A tree's own life on its bark (TreeLife in TV/TvMesh.cs): damp streaks, moss up the foot on its damp
            // side, pale crust lichen in patches, all from the tree's own place in the world so no two look alike
            float code = IN.atlas.z - tile;
            bool bark = (tile < 4.5 && tile > -0.5) || (tile > 34.5 && tile < 35.5);
            UNITY_BRANCH
            if (bark)
            {
                float3 wp = IN.worldPos;
                c *= 0.72 + 0.56 * TvNoise(float3(wp.x * 5.0, wp.y * 0.9, wp.z * 5.0));
                if (code > 0.01)
                {
                    float a = (code - 0.02) / 0.47;
                    float li = floor(a * 4.0 + 0.02);
                    float moss = saturate((a - li * 0.25) / 0.24);
                    float n = TvNoise(wp * 2.3) * 0.5 + TvNoise(wp * 7.1 + 3.1) * 0.33 + TvNoiseAA(wp * 21.0 + 9.7, fw * 21.0) * 0.17;
                    float th = 1.02 - min(moss, 0.8) * 0.75;   // never the whole trunk green
                    float mm = moss > 0.02 ? smoothstep(th - 0.05, th + 0.05, n) : 0.0;
                    // (the ground's own moss, not lime green)
                    float3 mc = lerp(float3(0.060, 0.110, 0.020), float3(0.140, 0.185, 0.038), TvNoiseAA(wp * 37.0, fw * 37.0));
                    mc *= 0.7 + 0.45 * TvNoiseAA(wp * 90.0, fw * 90.0);
                    float ln = TvNoise(wp * 9.0 + 11.0) * 0.6 + TvNoiseAA(wp * 26.0 + 5.0, fw * 26.0) * 0.4;
                    float lm = li > 1.5 ? smoothstep(0.68 - li * 0.03, 0.72 - li * 0.03, ln) * (0.12 + 0.08 * li) : 0.0;
                    float3 lc = float3(0.6, 0.62, 0.56) * (0.8 + 0.3 * TvNoiseAA(wp * 50.0, fw * 50.0));
                    lc = lc * lc;
                    lm *= smoothstep(0.25, 0.6, TvNoiseAA(wp * 63.0 + 2.0, fw * 63.0));   // a crust of small scales, not a painted patch
                    c = lerp(c, lc, lm * 0.75);
                    // A birch's foot: black, cracked up and down
                    if (tile > 2.5 && tile < 3.5)
                    {
                        float cr = TvNoise(float3(wp.x * 14.0, wp.y * 1.6, wp.z * 14.0)) * 0.7 + TvNoiseAA(wp * 40.0, fw * 40.0) * 0.3;
                        float bm = smoothstep(1.0 - moss * 0.9, 1.12 - moss * 0.9, n * 0.6 + cr * 0.4 + 0.05);
                        // (corky grey ridges with black furrows between them, broken off here and there; 2026-12-23: it was one flat grey)
                        float fu = abs(TvNoise(float3(wp.x * 31.0 + 4.0, wp.y * 5.0, wp.z * 31.0 + 1.0)) + (cr - 0.5) * 0.9 - 0.5);
                        float cork = smoothstep(0.0, 0.24, fu);
                        float3 bc = lerp(float3(0.016, 0.014, 0.012), float3(0.082, 0.072, 0.064) * (0.55 + 0.9 * TvNoiseAA(wp * 33.0 + 8.0, fw * 33.0)), cork);
                        // ... and here and there higher up a rough black diamond where the bark has burst, wider than high
                        float bu = TvNoise(float3(wp.x * 5.3 + 31.0, wp.y * 8.0, wp.z * 5.3 + 7.0)) + (cr - 0.5) * 0.35;
                        bm = max(bm, smoothstep(0.80, 0.85, bu));
                        c = lerp(c, bc, bm);
                    }
                    else c = lerp(c, mc, mm);
                }
            }
            // Wood that lies in the forest (fallen trunks, stumps' roots: no tree's own life in their tile): the forest floor's
            // moss creeping over what faces up, in patches (2026-12-23)
            UNITY_BRANCH
            if (code < 0.01 && (bark || (tile > 21.5 && tile < 22.5) || (tile > 13.5 && tile < 14.5 && IN.color.r < 0.7)))
            {
                float3 wp = IN.worldPos;
                float up = normalize(IN.worldNormal).y;
                float n = TvNoise(wp * 1.7 + 3.0) * 0.6 + TvNoise(wp * 7.0) * 0.28 + TvNoiseAA(wp * 23.0, fw * 23.0) * 0.12 - (tile > 13.5 && tile < 14.5 ? 0.26 : 0.0);     // (an old stump's top: less)
                float mm = smoothstep(0.80, 0.90, n + saturate(up) * 0.42) * smoothstep(0.15, 0.45, up);
                float shoots = tex2Dgrad(_FloorTex, wp.xz * 0.62, dpx.xz * 0.62, dpy.xz * 0.62).a * 2.2;
                float3 mc = lerp(float3(0.070, 0.108, 0.014), float3(0.150, 0.185, 0.032), TvNoise(wp * 1.9 + 30.0));
                c = lerp(c * (1.0 - 0.3 * smoothstep(0.70, 0.80, n + saturate(up) * 0.42) * (1.0 - mm)), mc * (0.25 + 0.9 * shoots) * (0.6 + 0.7 * TvNoiseAA(wp * 41.0, fw * 41.0)), mm);
            }
            // Stones and cliffs alive (2026-11-25, Anders: layers, cracks, different colours, moss on the stones): big
            // patches of warmer, colder and darker rock from the world position, dark streaks running down a cliff,
            // and moss where the rock faces up (a stone's own amount rides in its tile fraction, StoneLife; a cliff
            // has some everywhere)
            float shelf = 0.0;          // where snow can lie on a cliff
            UNITY_BRANCH
            if (tile > 19.5 && tile < 21.5)
            {
                float3 wp = IN.worldPos;
                float3 wn = normalize(IN.worldNormal);
                c *= (tile < 20.5 ? 0.50 : 0.84) + 0.3 * TvNoise(wp * 0.35 + 5.0);     // (boulders in the sun were white as chalk, 2026-12-24)
                c = lerp(c, c * float3(1.14, 0.98, 0.88), smoothstep(0.55, 0.75, TvNoise(wp * 0.6 + 17.0)));
                c = lerp(c, c * float3(0.88, 0.9, 0.93), smoothstep(0.6, 0.8, TvNoise(wp * 0.45 + 40.0)));
                // A cliff in layers and blocks, and the moss sits along the cracks and hangs from them instead of lying in
                // round spots all over like camouflage cloth (2026-12-23)
                float seam = 0.0;
                bool wall = tile > 20.5;
                if (wall)
                {
                    c *= TvRockWall(wp, wn, fw, seam, shelf) * 0.88;
                    c *= 0.94 + 0.1 * smoothstep(0.25, 0.7, TvNoise(float3(wp.x * 2.2, wp.y * 0.22, wp.z * 2.2)));
                    c = lerp(c, c * float3(1.2, 0.95, 0.75), smoothstep(0.74, 0.86, TvNoise(float3(wp.x * 1.3, wp.y * 0.3, wp.z * 1.3) + 9.0)) * 0.15);
                }
                float mossAmt = code > 0.01 ? saturate((code - 0.02) / 0.47) : (tile > 20.5 ? 0.45 : 0.0);
                float n3 = TvNoise(wp * 2.1) * 0.55 + TvNoise(wp * 6.3 + 2.0) * 0.3 + TvNoiseAA(wp * 19.0 + 7.0, fw * 19.0) * 0.15;
                if (wall) n3 = n3 * 0.62 + 0.38 * TvNoise(float3(wp.x * 1.7, wp.y * 0.45, wp.z * 1.7) + 11.0) + saturate(seam) * 0.16 - 0.10;
                float upf = saturate((wn.y - 0.1) * 1.4);
                // (boulders: a layer of moss on the top of the big ones, none where the stone's own amount runs out down its
                // sides: TreeLife.StoneCode, 2026-12-31)
                float m = (n3 - 0.5) * 1.5 + (wall ? upf * (0.2 + mossAmt * 0.5) + mossAmt * 0.35 - 0.30 : mossAmt * (0.73 + 0.93 * upf) - 0.42);
                // (more its own patches than whole faces of the stone, 2026-12-23)
                float mm = mossAmt > 0.01 ? smoothstep(0.0, 0.08, m) : 0.0;
                // The moss as dark and as green as the ground's round the stone (2026-12-22: it shone like paint), browner
                // and yellower in patches, in small tufts with shade between them
                // (2026-12-23: the shoots from the forest floor's own picture of moss, laid from above and from the side)
                // (by how the face itself lies: a cliff's edges have normals bent upwards, 2026-12-23)
                float3 lie = abs(cross(dpx, dpy));
                float side = smoothstep(0.62, 0.38, lie.y / max(length(lie), 1e-12));
                // (along the face it lies on: x + z stood still on a face turned 45 degrees, and the moss ran down it in stripes)
                bool alongZ = lie.x > lie.z;
                float2 su = float2((alongZ ? wp.z : wp.x) * 0.62, wp.y * 0.62), sx = float2((alongZ ? dpx.z : dpx.x) * 0.62, dpx.y * 0.62), sy = float2((alongZ ? dpy.z : dpy.x) * 0.62, dpy.y * 0.62);
                float shoots = lerp(tex2Dgrad(_FloorTex, wp.xz * 0.62, dpx.xz * 0.62, dpy.xz * 0.62).a, tex2Dgrad(_FloorTex, su, sx, sy).a, side) * 2.2;
                float3 mc = lerp(float3(0.070, 0.108, 0.014), float3(0.150, 0.185, 0.032), smoothstep(0.3, 0.75, TvNoise(wp * 1.9 + 30.0)));
                float tufts = TvNoiseAA(wp * 17.0 + 3.0, fw * 17.0) * 0.4 + TvNoiseAA(wp * 47.0, fw * 47.0) * 0.6;
                mc *= (0.10 + 0.9 * shoots) * (0.3 + 1.35 * smoothstep(0.15, 0.85, tufts)) * (0.7 + 0.6 * TvNoise(wp * 5.0 + 14.0)) * (wall ? 1.0 : 0.72);     // tufts on small cushions
                // rock in the shade and damp along the moss's edge
                c *= 1.0 - 0.35 * smoothstep(-0.18, 0.0, m) * step(0.01, mossAmt);
                // pale crust lichen in big patches where there is no moss (2026-11-25, Anders' photos: white parts)
                float ln2 = TvNoise(wp * 1.3 + 21.0) * 0.65 + TvNoise(wp * 4.1 + 6.0) * 0.35;
                float lw = smoothstep(0.6, wall ? 0.8 : 0.66, ln2 + (wall ? (TvNoiseAA(wp * 31.0, fw * 31.0) - 0.5) * 0.12 : 0.0)) * (1.0 - mm);
                c = lerp(c, float3(0.6, 0.61, 0.53) * (0.9 + 0.2 * TvNoise(wp * 9.0)), lw * (tile < 20.5 ? 0.28 : 0.4));
                c = lerp(c, mc, mm);
            }
            // (not on leaves and needles: at most 2 % on colours that vary far more by themselves)
            bool foliage = TvIsPlant(tile);
            UNITY_BRANCH
            if (_Surface > 0.001 && !foliage)
            {
                half v = TvSurfaceGrain(IN.worldPos, TvDepth(IN));
                c *= 1.0 + v * 0.75 * _Surface;
            }
            // Winter (run yourself, Snow; 2026-12-17, Anders): the leafy trees bare (their leaves gone, the twigs stay),
            // the green undergrowth and the litter under the snow, and snow lying on whatever faces up: the needles of the
            // pines and spruces, stones, cliffs, roofs and the tops of walls
            UNITY_BRANCH
            if (_Snow > 0.001)
            {
                bool gone = TvIsGone(tile);
                if (gone) clip(-1.0);
                float3 sn = normalize(IN.worldNormal);
                float patch = saturate(0.5 + 0.7 * TvNoise(IN.worldPos * 0.9 + 13.0));
                bool needles = TvIsNeedles(tile);
                // (far off the edge is smaller than a pixel: there the branch is a blend of both, or the whole forest is white
                // and black specks, 2026-12-24)
                float soft = 0.04 + 0.20 * saturate(TvDepth(IN) / 35.0), light = dot(tex.rgb, float3(0.3, 0.5, 0.2));
                // The snow lies on top of every branch, and only here and there a little of it is seen from below (2026-12-26,
                // Anders). Which side one looks at comes from the picture's own plane, turned towards the eyes: the normals are
                // bent round the crown and the same on both sides. A hanging spray, on edge, has lumps of it as before
                // (their edge follows the needles, which stick out of it: a soft edge looked like fog on the branch, 2026-12-23)
                float3 face = cross(dpx, dpy);
                face *= (dot(face, IN.tvRel) > 0.0 ? -1.0 : 1.0) / max(length(face), 1e-12);
                float over = smoothstep(0.05, 0.4, face.y), below = smoothstep(0.05, 0.3, -face.y);
                // (2026-12-29, Anders with photos of real snowy forests: far too little of it. Every branch now carries it, the
                // hanging sprays in lumps with dark needles between them, and from below about half is seen white)
                float full = lerp(lerp(0.36 - sn.y * 0.26, -0.02, over), 0.51, below);
                // Under a winter sky needles are dark and dull, with rime on them, not summer green
                if (needles) c = lerp(c, light * float3(0.66, 0.80, 0.70), 0.62 * _Snow) * (1.0 - 0.18 * _Snow);
                // on some trees the snow has blown onto the trunk as well, on the others hardly any (2026-12-26, Anders)
                float blown = smoothstep(0.42, 0.62, TvNoise(float3(IN.worldPos.x * 0.29, 7.0, IN.worldPos.z * 0.29)));
                float cover = needles ? smoothstep(full - soft * 0.5, full + soft * 1.6, TvNoise(IN.worldPos * 2.3 + 5.0) * 0.5 + TvNoise(IN.worldPos * 9.0) * 0.22 + (light - 0.13) * 1.3) * 0.95
                            : bark ? max(smoothstep(0.45, 0.9, sn.y) * 0.8,
                                         // snow blown onto the trunks' windward side in patches, not only on top
                                         // (2026-12-17, Anders: "trädstammarna kan också vara lite snöiga ... på sidan")
                                         smoothstep(lerp(0.05, -0.45, blown), 0.6, dot(sn.xz, float2(-0.6, 0.8))) * (0.25 + 0.75 * blown)
                                         * smoothstep(0.5 - 0.06 * blown, 0.72 - 0.06 * blown, TvNoise(IN.worldPos * float3(1.6, 0.7, 1.6) + 3.0)
                                             + (TvNoise(IN.worldPos * 11.0) - 0.5) * 0.22 + (light - 0.2) * 0.5) * 0.85)     // it holds in the bark's cracks and edges
                            : smoothstep(0.35, 0.8, sn.y) * patch;
                if (tile > 14.5 && tile < 15.5) cover = max(cover, 0.35);   // dead twigs: frosted
                cover = max(cover, smoothstep(0.35, 0.6, shelf * (0.4 + patch) * (1.9 * TvNoise(IN.worldPos * 3.1))));
                // the bare trees' twigs: white with rime and snow, darker here and there (his photos of birches and oaks)
                if (twigs) cover = 0.42 + 0.45 * smoothstep(0.25, 0.7, TvNoise(IN.worldPos * 1.7 + 9.0) * 0.6 + TvNoise(IN.worldPos * 7.0) * 0.4);
                float3 snowC = float3(0.80, 0.84, 0.93) * (0.9 + 0.1 * TvNoise(IN.worldPos * 3.1));
                // the needles under it make it uneven, and it is greyer low in the lump
                if (needles) snowC *= saturate(0.72 + light * 1.1) * (0.82 + 0.18 * saturate(sn.y * 1.5));
                // A path in winter: snow trodden hard and grey, with needles, bark and here and there the earth showing through
                // (2026-12-31: under a whole cover of snow it could not be told from the forest floor)
                if (path)
                {
                    float worn = TvNoise(IN.worldPos * 1.9 + 3.0) * 0.5 + TvNoise(IN.worldPos * 6.1) * 0.3 + TvNoiseAA(IN.worldPos * 21.0, fw * 21.0) * 0.2;
                    cover = 0.72 - 0.50 * smoothstep(0.46, 0.66, worn);
                    snowC *= 0.56 + 0.30 * TvNoise(IN.worldPos * 7.3 + 4.0);
                }
                c = lerp(c, snowC, saturate(cover * _Snow * 1.2));
            }
            o.Albedo = c;
            o.Foliage = foliage ? 1.0 : 0.0;
            #ifdef UNITY_PASS_FORWARDBASE
            // Seen towards the sun, leaves and needles shine: 1 to 2 (2026-12-23)
            if (foliage)
            {
                half thru = saturate(dot(normalize(IN.tvRel), _WorldSpaceLightPos0.xyz));
                o.Foliage += thru * thru;
            }
            #endif
            // Relief (2026-11-25, Anders: the bark looked flat, like a picture): the picture's light and dark read
            // as height, bent into the normal from the screen's own slopes (no tangents needed); fades out far away
            float3 n = normalize(IN.worldNormal);
            bool solid = TvIsSolid(tile);
            float bump = solid && _BumpFar > 0.5 ? _Bump * saturate(1.0 - TvDepth(IN) / _BumpFar) : 0.0;
            UNITY_BRANCH
            if (bump > 0.0)
            {
                // (2026-11-25, Anders: still specks on the trunks) the relief from the picture a little blurred (a mip
                // level or two up), so only real cracks and plates stand out, not each texel's grain
                float2 bx = duvx * 3.0, by = duvy * 3.0;
                float hgt = dot(TvTile(tile, tuv, bx, by).rgb, float3(0.3, 0.5, 0.2));
                bool rock = tile > 19.5 && tile < 21.5;
                // the picture's slope from two more looks one pixel over, not ddx/ddy of the height (those are the
                // same for 2 x 2 pixels, which showed as square specks up close)
                float hx = dot(TvTile(tile, tuv + duvx * 2.0, bx, by).rgb, float3(0.3, 0.5, 0.2));
                float hy = dot(TvTile(tile, tuv + duvy * 2.0, bx, by).rgb, float3(0.3, 0.5, 0.2));
                float dhx = (hx - hgt) * 0.5, dhy = (hy - hgt) * 0.5;
                // Rock and the moss on it are uneven by themselves too, lumps of a few centimetres and grains between
                // them, so the light breaks over a stone and its faces do not read as flat paper
                if (rock)
                {
                    float3 q = IN.worldPos;
                    // (at least 3 mm apart: closer the place itself has too few steps)
                    float h0 = TvLumps(q, fw), kx = max(1.0, 0.003 / max(length(dpx), 1e-7)), ky = max(1.0, 0.003 / max(length(dpy), 1e-7));
                    dhx = dhx * 0.6 + (TvLumps(q + dpx * kx, fw) - h0) * 6.0 / kx;
                    dhy = dhy * 0.6 + (TvLumps(q + dpy * ky, fw) - h0) * 6.0 / ky;
                }
                if (path)
                {
                    float3 q = IN.worldPos;
                    float h0 = TvPathLumps(q, fw), kx = max(1.0, 0.003 / max(length(dpx), 1e-7)), ky = max(1.0, 0.003 / max(length(dpy), 1e-7));
                    dhx = dhx * (0.5 + 0.9 * stony) + (TvPathLumps(q + dpx * kx, fw) - h0) * 5.0 / kx;
                    dhy = dhy * (0.5 + 0.9 * stony) + (TvPathLumps(q + dpy * ky, fw) - h0) * 5.0 / ky;
                }
                float3 r1 = cross(dpy, n), r2 = cross(n, dpx);
                float det = dot(dpx, r1);
                float3 grad = sign(det) * (dhx * r1 + dhy * r2);
                float3 bent = abs(det) * n - grad * bump;
                if (dot(bent, bent) > 1e-30) n = normalize(bent);
            }
            half3 mirrored = half3(0, 0, 0);
            UNITY_BRANCH
            if (tile < -0.5 && code > 0.07)
            {
                // What it stands in, simply: the sky, paler low down, a dark band of houses and trees, and the street
                float3 see = normalize(IN.tvRel);
                if (dot(see, n) > 0.0) n = -n;
                tvMirror = reflect(see, n);
                bool pane = code > 0.21 && code < 0.35, metal = code > 0.35;
                half edge = 1.0 - saturate(-dot(see, n));
                half fres = edge * edge; fres *= fres * edge;
                fres = metal ? 0.42 + 0.45 * fres : (pane ? 0.09 : 0.045) + 0.75 * fres;
                float line_ = tvMirror.y + 0.10 * (TvNoise(float3(tvMirror.x * 5.0, 1.0, tvMirror.z * 5.0) + floor(IN.worldPos.x * 0.2)) - 0.5);
                half3 sky = lerp(half3(0.78, 0.85, 0.88), half3(0.30, 0.46, 0.66), saturate(tvMirror.y * 1.3));
                half3 below_ = lerp(half3(0.13, 0.125, 0.115), half3(0.16, 0.17, 0.15), saturate(tvMirror.y * 6.0));
                half3 seen = lerp(below_, sky, smoothstep(0.10, 0.17, line_));
                // snow lies on what faces up, and at night there is little to mirror
                fres *= 1.0 - _Snow * smoothstep(0.35, 0.8, n.y);
                mirrored = seen * fres * lerp(1.0, 0.035, _TvNight) * (metal ? c * 1.1 + 0.12 : half3(1, 1, 1));
                c *= 1.0 - fres;
                tvPolish = (metal ? 0.5 : 1.0) * (1.0 - _Snow * smoothstep(0.35, 0.8, n.y));
                o.Albedo = c;
            }
            o.WNormal = n;
            half up = n.y * 0.5 + 0.5;
            // Light from the sky and the ground; at night also the lamps' light, and what glows by itself
            o.Emission = c * (TvAmbientNow(up, _TvNight) + TvNightLights(IN.worldPos, n, o.Foliage, _TvNight, TV_INSTANCED)) + glowCol * _TvNight + mirrored;
            o.Glow = glow * _TvNight;
            // Only the plants are cut out by the picture's alpha. A solid tile (rock, cliff, stone, bark, walls) is never:
            // seen far off or at a slant its picture comes from a small mip level, where the leaf tile next to it in the
            // atlas (14 above the cliff rock 21, 13 above the granite 20) bleeds in its see-through pixels and holes
            // showed in the cliffs (2026-11-28, Anders: some cliffs were still see-through)
            // (moss at a trunk's foot 32 and churned soil 38 keep their cut-out edges)
            bool opaque = TvIsOpaque(tile);
            o.Alpha = opaque ? 1.0 : tex.a;
        }

        // ... and what the picture's alpha cuts away
        void surf (Input IN, inout SurfaceOutputTv o)
        {
            tvSurf(IN, o);
            clip(o.Alpha - _Cutoff);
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
            UNITY_BRANCH
            if (tvGone > 0.5) return;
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
    Fallback "Legacy Shaders/Transparent/Cutout/VertexLit"
}
