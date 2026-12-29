// The player's own hands before their own eyes (RunHand.cs, 2026-12-29): skin with its creases and nails from two pictures, light
// that goes a little way into the skin and comes out red, a soft shine, and the warm light of a flame held in the hand or beside
// it. Lit as seen from the eyes, not by the world's sun, so a hand looks the same whichever way one runs. The map lies between
// the thumb and the fingers: the hand is drawn once behind the sheet and once in front of it (_Cut), each its own side of it.
Shader "O-Manager/RunHand"
{
    Properties
    {
        _MainTex ("Skin (share of its middle), a: palm", 2D) = "white" {}
        _Relief ("Slopes (rg), nail (b)", 2D) = "gray" {}
        _Skin ("Skin", Color) = (0.9,0.71,0.56,1)
        _Sleeve ("Sleeve", Color) = (0.2,0.4,0.6,1)
        _Cuff ("Cuff", Color) = (0.1,0.2,0.3,1)
        _Long ("Long sleeves", Float) = 0
        _Cut ("0 all of it, 1 what is before the sheet, -1 what is behind it", Float) = 0
        _Cloth ("1: a woven band, not a hand", Float) = 0
    }
    SubShader
    {
        Tags { "RenderType"="Opaque" "Queue"="Geometry" }
        Pass
        {
            Cull Back
            ZWrite On
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.0
            #include "UnityCG.cginc"

            sampler2D _MainTex, _Relief;
            half4 _Skin, _Sleeve, _Cuff;
            float _Long, _Cut, _Cloth;
            // The same for every hand (RunHand.Lit): the daylight, a flame's place before the eyes and its light
            float _RunHandLight;
            float4 _RunHandFlame, _RunHandFlameColour;

            struct Corner { float4 vertex : POSITION; float3 normal : NORMAL; float2 uv : TEXCOORD0; fixed4 color : COLOR; };
            struct Seen
            {
                float4 pos : SV_POSITION;
                float4 uv : TEXCOORD0;      // xy: the picture, z: how open the place is, w: metres up the arm
                float3 at : TEXCOORD1;      // before the eyes: x right, y up, z away
                float3 n : TEXCOORD2;
                float2 own : TEXCOORD3;     // x: how far behind the sheet
            };

            Seen vert (Corner v)
            {
                Seen o;
                float arm = v.color.g * 0.5 - 0.05;
                float3 p = v.vertex.xyz + v.normal * (_Long * 0.0035 * smoothstep(0.034, 0.038, arm));
                o.own = float2(v.vertex.z, 0);
                o.pos = UnityObjectToClipPos(float4(p, 1));
                o.at = UnityObjectToViewPos(p) * float3(1, 1, -1);
                o.n = mul((float3x3)UNITY_MATRIX_V, UnityObjectToWorldNormal(v.normal)) * float3(1, 1, -1);
                o.uv = float4(v.uv, v.color.r, arm);
                return o;
            }

            //<shade
            float Speck (float2 p)
            {
                p = frac(p * float2(0.1031, 0.1130));
                p += dot(p, p.yx + 33.33);
                return frac((p.x + p.y) * p.x);
            }

            // Threads over and under each other: x how high, y the thread's own shade
            float2 Weave (float2 q)
            {
                float2 cell = floor(q), f = frac(q) - 0.5;
                float over = frac((cell.x + cell.y) * 0.5) < 0.25 ? 1.0 : 0.0;
                float2 r = over > 0.5 ? f : f.yx;
                float h = sqrt(saturate(1.0 - r.y * r.y * 3.6)) * (1.0 - r.x * r.x * 1.4);
                return float2(h, Speck(cell));
            }

            // slope: along the picture's x and y; X and Y: those ways before the eyes
            float3 HandColour (float3 n, float3 at, float4 skinPic, float3 relief, float3 X, float3 Y, float2 pic, float open, float arm,
                float3 skin, float3 sleeve, float3 cuff, float isLong, float cloth, float light, float3 lampAt, float3 lampCol)
            {
                float nail = relief.z;
                n = normalize(n - X * ((relief.x - 0.502) * 2.0 * 1.7) - Y * ((relief.y - 0.502) * 2.0 * 1.7));
                float3 base = skin * skinPic.rgb / 0.62;
                // A nail is lighter and pinker than the skin round it; the picture says how white it is there (its half moon, its edge)
                float3 bed = lerp(skin, float3(0.93, 0.66, 0.58), 0.62);
                base = lerp(base, lerp(bed, float3(0.90, 0.84, 0.77), saturate((skinPic.g / 0.62 - 1.0) / 0.5)), nail);
                // (palms are light on dark skin too)
                float dark = saturate(1.0 - dot(skin, float3(0.3, 0.6, 0.1)) * 2.6);
                base = lerp(base, max(base, float3(0.42, 0.25, 0.18) * skinPic.rgb / 0.62), dark * skinPic.a * 0.75);
                float gloss = lerp(26.0, 110.0, nail), shine = lerp(0.055, 0.26, nail), into = 1.0;
                open = saturate(open);
                float isCloth = max(cloth, isLong * step(0.036, arm));
                if (isCloth > 0.5)
                {
                    float2 w = cloth > 0.5 ? Weave(pic) : float2(0.8 + 0.2 * Speck(floor(at.xy * 3000.0)), 0.5);
                    base = (cloth > 0.5 || arm > 0.056 ? sleeve : cuff) * (0.45 + 0.60 * w.x) * (0.86 + 0.28 * w.y);
                    shine = 0.012;
                    into = 0.15;
                    if (cloth < 0.5) base *= 0.7 + 0.3 * smoothstep(0.0, 0.0015, abs(arm - 0.056));
                }
                else if (isLong > 0.5) open *= 0.45 + 0.55 * smoothstep(0.037, 0.024, arm);
                float3 toEye = normalize(-at), sun = normalize(float3(-0.42, 0.74, -0.52));
                float3 soft = float3(0.42, 0.20, 0.13) * into + 0.04;
                float3 lit = saturate((dot(n, sun) + soft) / (1.0 + soft));
                lit *= lit * 0.35 + 0.65;
                // Where little light comes in it has gone through skin: warm, not grey
                float3 shade = pow(float3(open, open, open), float3(0.75, 1.15, 1.35));
                float3 sky = lerp(float3(0.21, 0.17, 0.15), float3(0.42, 0.45, 0.50), n.y * 0.5 + 0.5);
                float3 c = base * (lit * float3(1.00, 0.95, 0.87) * (0.45 + 0.55 * shade) + sky * shade);
                float fres = 0.35 + 2.2 * pow(1.0 - saturate(dot(n, toEye)), 4.0);
                c += pow(saturate(dot(n, normalize(sun + toEye))), gloss) * shine * fres * 2.0 * open;
                c += pow(1.0 - saturate(dot(n, toEye)), 3.0) * 0.05 * open * into;
                // The sky in the smooth nail: a soft streak along it
                float glaze = saturate(dot(n, normalize(normalize(float3(-0.30, 0.62, -0.72)) + toEye)));
                c += nail * (pow(glaze, 45.0) * 0.16 + pow(glaze, 260.0) * 0.20) * open;
                c *= light;
                // The flame: near things much more than far ones, and it shines a little through thin skin
                float3 to = lampAt - at;
                float d2 = dot(to, to);
                to /= sqrt(max(d2, 1e-8));
                float3 warm = saturate((dot(n, to) + soft * 1.3) / (1.0 + soft * 1.3));
                float3 fire = lampCol / (1.0 + d2 * 22.0);
                c += fire * (base * warm * (0.35 + 0.65 * shade) + pow(saturate(dot(n, normalize(to + toEye))), gloss) * shine * fres * 2.0 * open);
                return c / (1.0 + c * 0.22);
            }
            //shade>

            fixed4 frag (Seen i) : SV_Target
            {
                clip(_Cut == 0.0 ? 1.0 : -_Cut * i.own.x);
                float3 n = normalize(i.n);
                // Which ways the picture's x and y go there (no tangents in the mesh; also right for the mirrored hand)
                float3 px = ddx(i.at), py = ddy(i.at);
                float2 ux = ddx(i.uv.xy), uy = ddy(i.uv.xy);
                float3 a = cross(py, n), b = cross(n, px);
                float3 X = a * ux.x + b * uy.x, Y = a * ux.y + b * uy.y;
                float k = rsqrt(max(max(dot(X, X), dot(Y, Y)), 1e-20));
                float3 relief = _Cloth > 0.5 ? float3(0.502, 0.502, 0.0) : tex2D(_Relief, i.uv.xy).rgb;
                float3 c = HandColour(n, i.at, _Cloth > 0.5 ? half4(0.62, 0.62, 0.62, 0) : tex2D(_MainTex, i.uv.xy), relief, X * k * sign(dot(cross(px, py), n)), Y * k * sign(dot(cross(px, py), n)), i.uv.xy, i.uv.z, i.uv.w,
                    _Skin.rgb, _Sleeve.rgb, _Cuff.rgb, _Long, _Cloth, _RunHandLight, _RunHandFlame.xyz, _RunHandFlameColour.rgb);
                #ifdef UNITY_COLORSPACE_GAMMA
                c = LinearToGammaSpace(c);
                #endif
                return fixed4(c, 1);
            }
            ENDCG
        }
    }
}
