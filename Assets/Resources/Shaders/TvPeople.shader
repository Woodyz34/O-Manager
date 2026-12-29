// The people of the 3D views: runners (TV/TvStickFigure.cs) and the town's people (RunYourself/RunPeople.cs), 2026-12-23.
// The meshes come from TV/TvPeopleData.cs. A corner has the colour of its piece (skin, cloth, hair: sRGB) and in alpha
// what it is made of; texcoord1.x is a second colour (three bytes in one number). The picture (_MainTex, made by
// Docs/people/build_people.py) says how much lighter, darker or redder than that colour each place is, and in alpha
// where the second colour goes: a top's stripes, brows and beard on skin, the iris of an eye; on hair, where there is
// hair at all. So one picture and one material draw every person, whatever they wear. The light is TvVertexLit's, with a
// little more: skin lets light through, hair and eyes shine, cloth is soft at its edges.
Shader "O-Manager/TvPeople"
{
    Properties
    {
        _MainTex ("People", 2D) = "grey" {}
        _Relief ("Relief", 2D) = "bump" {}
        _HairTex ("Hair", 2D) = "grey" {}
        _ReliefReach ("Relief out to (m)", Float) = 14
        _FogStart ("Fog start (m)", Float) = 45
        _FogEnd ("Fog end (m)", Float) = 230
    }
    SubShader
    {
        Tags { "RenderType"="TransparentCutout" "Queue"="Geometry" }
        LOD 200
        Cull Off

        CGPROGRAM
        #pragma surface surf Tv vertex:tvVert finalcolor:tvFinal keepalpha addshadow noambient novertexlights nofog nolightmap fullforwardshadows
        #pragma target 3.0
        #pragma multi_compile_instancing

        // Linear colours, already times their strength (as TvVertexLit)
        #define TV_SUN half3(1.75, 1.54, 1.18)
        #define TV_SKY_LIGHT half3(0.592, 0.708, 0.812)
        #define TV_GROUND_LIGHT half3(0.078, 0.070, 0.038)
        #define TV_FOG half3(0.571, 0.672, 0.701)
        #include "TvNight.cginc"
        #include "TvShadow.cginc"

        sampler2D _MainTex;
        sampler2D _Relief;
        sampler2D _HairTex;   // its light (the root of it), the relief's x and y, and where there is hair
        float _ReliefReach;
        float _FogStart;
        float _FogEnd;

        struct Input
        {
            float4 color : COLOR;
            float3 worldPos;
            float3 worldNormal;
            float3 tvRel;      // the place counted from the eyes (its slopes: see tvVert)
            float2 tvUv;
            half3 tint;
            float facing : VFACE;
        };

        struct SurfaceOutputTv
        {
            fixed3 Albedo;
            fixed3 Normal;
            fixed3 Emission;
            half Specular;
            fixed Gloss;
            fixed Alpha;
            half3 WNormal;
            half Skin;
        };

        // How far in front of the eyes
        float TvDepth (Input IN) { return -dot(IN.tvRel, UNITY_MATRIX_V[2].xyz); }

        void tvVert (inout appdata_full v, out Input o)
        {
            UNITY_INITIALIZE_OUTPUT(Input, o);
            // Where the corner is seen from the eyes, not in the world: the world lies kilometres down, and there a place holds
            // no finer steps than a tenth of a millimetre or more. A surface right in front of the camera has several pixels
            // on each step, so its slopes came out as nought and black stripes ran over it (2026-12-23, Anders)
            o.tvRel = mul(unity_ObjectToWorld, float4(v.vertex.xyz, 1.0)).xyz - _WorldSpaceCameraPos;
            o.tvUv = v.texcoord.xy;
            float t = v.texcoord1.x;
            o.tint = half3(floor(t / 65536.0), floor(fmod(t, 65536.0) / 256.0), fmod(t, 256.0)) / 255.0;
        }

        half4 LightingTv (SurfaceOutputTv s, half3 lightDir, half atten)
        {
            half d = dot(s.WNormal, lightDir);
            half nl = saturate(d);
            // Light goes into skin and comes out again: softer, and red just where the shadow begins
            half3 lit = lerp(nl.xxx, saturate((d + half3(0.22, 0.11, 0.08)) / half3(1.22, 1.11, 1.08)), s.Skin);
            half4 c;
            #ifdef UNITY_PASS_FORWARDADD
            // Night-O: only a headlamp (a real spot light) lights in a pass of its own, as in TvVertexLit
            #if defined(SPOT)
            c.rgb = s.Albedo * _LightColor0.rgb * lit * atten;
            #else
            c.rgb = 0;
            #endif
            #else
            c.rgb = (s.Albedo * lit + s.Gloss * nl) * TvSunNow(TvNightNow(0.0)) * atten;
            #endif
            c.a = s.Alpha;
            return c;
        }

        void surf (Input IN, inout SurfaceOutputTv o)
        {
            fixed4 pic = tex2D(_MainTex, IN.tvUv);
            // What it is: hair 0, cloth 0.24, eye 0.39, skin 0.5 (no beard) to 1 (a full one)
            half kind = IN.color.a;
            half hair = step(kind, 0.1), skin = step(0.45, kind), eye = step(0.32, kind) * (1.0 - skin);
            fixed4 strands = tex2D(_HairTex, IN.tvUv);
            clip(lerp(1.0, strands.a - 0.42, hair));
            pic.rgb = lerp(pic.rgb, (strands.r * strands.r).xxx, hair);
            // On skin the upper half of alpha is brows and scalp, the lower half the beard's place
            half beard = saturate(kind * 2.0 - 1.0);
            half second = lerp(pic.a, max(saturate(pic.a * 2.0 - 1.0), saturate(pic.a * 2.0) * beard), skin) * (1.0 - hair);
            float3 a = IN.color.rgb, b = IN.tint;
            #ifndef UNITY_COLORSPACE_GAMMA
            a = GammaToLinearSpace(a);
            b = GammaToLinearSpace(b);
            #endif
            float3 c = pic.rgb * 2.5 * lerp(a, b, second) * lerp(half3(1, 1, 1), half3(0.68, 0.62, 0.56), skin);
            c = lerp(c, dot(c, float3(0.3, 0.6, 0.1)) * float3(1.06, 1.0, 0.86), 0.15 * hair);   // (no hair is as strong in colour as paint)

            // (a lock of hair is lit as the head it lies on, also seen from its back, or its ends turn black)
            float3 wn = normalize(IN.worldNormal) * (IN.facing < 0.0 && hair < 0.5 ? -1.0 : 1.0);
            half near = saturate(2.0 - TvDepth(IN) * 2.0 / _ReliefReach);
            UNITY_BRANCH
            if (near > 0.01)
            {
                // The relief without tangents: which way the picture lies is read from how it changes over the screen
                float3 q = tex2D(_Relief, IN.tvUv).xyz * 2.0 - 1.0;
                q = lerp(q, float3(strands.gb * 2.0 - 1.0, 0.8), hair);
                float3 dx = ddx(IN.tvRel), dy = ddy(IN.tvRel);
                float2 ux = ddx(IN.tvUv), uy = ddy(IN.tvUv);
                float3 px = cross(dy, wn), py = cross(wn, dx);
                float3 t = px * ux.x + py * uy.x, u = px * ux.y + py * uy.y;
                float k = rsqrt(max(max(dot(t, t), dot(u, u)), 1e-20));
                float side = dot(cross(dx, dy), wn) < 0.0 ? -1.0 : 1.0;
                wn = normalize(wn * q.z + (t * q.x + u * q.y) * (k * near * side));
            }
            o.WNormal = wn;
            o.Skin = skin;
            half night = TvNightNow(0.0);
            half up = wn.y * 0.5 + 0.5;
            float3 toEye = normalize(_WorldSpaceCameraPos - IN.worldPos);
            half rim = 1.0 - saturate(dot(wn, toEye));
            rim *= rim;
            // Cloth is lighter seen along it (its fluff), and hair has a sheen; a wet eye mirrors the sky
            half cloth = (1.0 - hair) * (1.0 - skin) * (1.0 - eye);
            c *= 1.0 + 0.35 * rim * rim * cloth;
            half3 sunDir = normalize(_WorldSpaceLightPos0.xyz);
            half nh = saturate(dot(wn, normalize(sunDir + toEye)));
            half shine = pow(nh, 18.0) * (0.05 * skin + 0.10 * hair) + pow(nh, 90.0) * 0.8 * eye + pow(nh, 8.0) * 0.012 * cloth;
            // (a second colour lighter than the skin itself is a nail, not a brow: smooth and a little shiny)
            half nail = second * skin * step(dot(a, float3(1, 1, 1)), dot(b, float3(1, 1, 1)));
            shine += pow(nh, 60.0) * 0.18 * nail;
            o.Gloss = shine * (1.0 - second * 0.5 * (skin - nail));
            o.Albedo = c;
            half3 lamps = TvNightLights(IN.worldPos, wn, 0.0, night, false);
            half3 sky = TvAmbientNow(up, night);
            // (skin glows a little from the light inside it, also in the shade)
            o.Emission = c * (sky * lerp(half3(1, 1, 1), half3(1.12, 1.0, 0.94), skin) + lamps) + sky * (rim * (0.05 * skin + 0.05 * hair) + 0.05 * eye);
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
            float fog = TvFogOver(_FogStart, _FogEnd, TvDepth(IN), IN.tvRel, TvNightNow(0.0));
            #ifdef UNITY_PASS_FORWARDADD
            color.rgb = TvTone(max(color.rgb, 0.0)) * (1.0 - fog);
            color.a = 0.0;
            #else
            color.rgb = lerp(TvTone(max(color.rgb, 0.0)), TvHaze(TvNightNow(0.0), IN.tvRel), fog);
            color.a = TvAlphaOut(TvDepth(IN));
            #endif
        }
        ENDCG
    }
    Fallback "Transparent/Cutout/VertexLit"
}
