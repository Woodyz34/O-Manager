// The shadow map of everything in the run-yourself world that stands still (RunShade.cs, 2026-12-23): trees, houses,
// stones, street things. Unity draws the sun's shadow map anew for every picture, though nothing but the people moves;
// here it is drawn a little at a time while the runner covers some ten metres, and then used until the next one is done.
// Pass 0 draws into it, with matrices of its own (_TvShadeClip), so it does not lean on anything Unity sets for a light.
// Pass 1 is RunShade's own test: one dot that says whether the place _TvShadeAsk is lit by the map (TvShadow.cginc).
Shader "O-Manager/TvShade"
{
    Properties
    {
        _MainTex ("Atlas", 2D) = "white" {}
        _Tiles ("Tiles per side", Float) = 8
        _Pad ("Padding share of a tile", Float) = 0.03125
        _Snow ("Snow", Range(0,1)) = 0
        _Kind ("0 no pictures, 1 the forest atlas, 2 the town's houses", Float) = 0
    }
    SubShader
    {
        Pass
        {
            Name "SHADE"
            Cull Off
            ZWrite On
            ZTest LEqual
            ColorMask 0

            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.0
            #pragma multi_compile_instancing
            #pragma instancing_options assumeuniformscaling
            #include "UnityCG.cginc"
            #include "TvTiles.cginc"
            #include "TvNoise.cginc"

            sampler2D _MainTex;
            float _Tiles, _Pad, _Snow, _Kind;
            float4x4 _TvShadeClip;
            float4 _TvShadeSun;     // xyz: the way the sunlight goes; w: metres everything is pushed along it
            float _TvShadeIn;       // metres a solid surface is drawn in along its normal where the light only grazes it

            struct Corner
            {
                float4 vertex : POSITION;
                float3 normal : NORMAL;
                float4 texcoord : TEXCOORD0;
                float4 texcoord1 : TEXCOORD1;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Dot
            {
                float4 pos : SV_POSITION;
                float3 at : TEXCOORD0;      // u, v, tile
                float2 ray : TEXCOORD1;     // the sun ray through here: where it meets a level plane
            };

            Dot vert (Corner v)
            {
                Dot o;
                UNITY_SETUP_INSTANCE_ID(v);
                // (as TvAtlasLit and TvTownLit read them)
                float tile = -1.0;
                if (_Kind > 1.5) { float raw = floor(v.texcoord1.x * 65535.0 + 0.5); tile = raw < 32767.5 ? raw - 1.0 : -1.0; }
                else if (_Kind > 0.5) tile = floor(v.texcoord1.x * 128.0 - 1.0 + 0.5);
                float3 wp = mul(unity_ObjectToWorld, float4(v.vertex.xyz, 1.0)).xyz;
                float3 n = mul((float3x3)unity_ObjectToWorld, v.normal);
                n /= max(length(n), 1e-6);
                float c = dot(n, _TvShadeSun.xyz);
                bool leaf = _Kind > 0.5 && _Kind < 1.5 && TvIsPlant(tile);
                wp += _TvShadeSun.xyz * _TvShadeSun.w - n * (leaf ? 0.0 : _TvShadeIn * sqrt(saturate(1.0 - c * c)));
                o.pos = mul(_TvShadeClip, float4(wp, 1.0));
                o.at = float3(v.texcoord.xy, tile);
                o.ray = wp.xz - _TvShadeSun.xz * (wp.y / _TvShadeSun.y);
                return o;
            }

            fixed4 frag (Dot i) : SV_Target
            {
                float tile = floor(i.at.z + 0.5);
                float2 dx = ddx(i.at.xy), dy = ddy(i.at.xy);
                if (_Kind > 0.5 && _Kind < 1.5)
                {
                    if (_Snow > 0.001) tile = TvInWinter(tile);
                    if (_Snow > 0.001 && TvIsGone(tile)) clip(-1.0);
                    UNITY_BRANCH
                    if (tile > 4.5 && !TvIsOpaque(tile))
                    {
                        // (as TvAtlasLit's shadow; just inside the card's edges, so frac never turns u or v = 1 into 0)
                        float inner = 1.0 - 2.0 * _Pad;
                        float2 wide = min(abs(dx) + abs(dy), 0.5);
                        float2 f = clamp(frac(i.at.xy * 0.9999 + 0.00005), wide, 1.0 - wide);
                        float row = floor(tile / _Tiles);
                        float2 at = float2(tile - row * _Tiles + _Pad + f.x * inner, _Tiles - row - _Pad - (1.0 - f.y) * inner) / _Tiles;
                        float leaf = tex2Dgrad(_MainTex, at, dx * inner / _Tiles, dy * inner / _Tiles).a;
                        // Spots of sun on the forest floor (2026-12-23): here and there every crown along a ray lets the light
                        // through, since a drawn crown has none of a real one's many small gaps. Trunks and houses never do
                        float gap = TvNoise(float3(i.ray.x * 1.9, 0.37, i.ray.y * 1.9)) * 0.65 + TvNoise(float3(i.ray.x * 0.41 + 7.3, 0.71, i.ray.y * 0.41)) * 0.35;
                        clip(min(leaf - 0.5, 0.63 - gap));
                    }
                }
                else if (_Kind > 1.5)
                {
                    // An iron railing: its rails, and its bars as the share of the light they take
                    if (tile > 16.5 && tile < 17.5)
                    {
                        bool rail = i.at.y > 0.90 || (i.at.y > 0.045 && i.at.y < 0.08);
                        float dither = frac(52.9829189 * frac(dot(floor(i.pos.xy), float2(0.06711056, 0.00583715))));
                        if (!rail) clip(0.16 - dither);
                    }
                    // A church window is a picture laid on the wall, a clock a round face
                    if (tile > 18.5 && tile < 21.5) clip(-1.0);
                }
                return 0;
            }
            ENDCG
        }

        Pass
        {
            Name "ASK"
            Cull Off
            ZWrite Off
            ZTest Always

            CGPROGRAM
            #pragma vertex vert_img
            #pragma fragment frag
            #pragma target 3.0
            #include "UnityCG.cginc"
            #define TV_SHADE_ONLY
            #include "TvShadow.cginc"

            float4 _TvShadeAsk;

            fixed4 frag (v2f_img i) : SV_Target
            {
                float s = TvShade(_TvShadeAsk.xyz);
                return fixed4(s, s, s, 1.0);
            }
            ENDCG
        }
    }
}
