#define UNITY_BRANCH
#define UNITY_LOOP
#define UNITY_FLATTEN
#define UNITY_UNROLL
#define UNITY_DECLARE_SHADOWMAP(t) sampler2D t
#define UNITY_SAMPLE_SHADOW(t,c) tex2D(t,(c).xy).r
#define UNITY_INITIALIZE_OUTPUT(t,n) n=(t)0;
#define half float
#define half2 float2
#define half3 float3
#define half4 float4
#define fixed float
#define fixed2 float2
#define fixed3 float3
#define fixed4 float4
#define SHADER_TARGET 35
struct appdata_full { float4 vertex : POSITION; float4 tangent : TANGENT; float3 normal : NORMAL; float4 texcoord : TEXCOORD0; float4 texcoord1 : TEXCOORD1; float4 texcoord2 : TEXCOORD2; float4 texcoord3 : TEXCOORD3; float4 color : COLOR; };
struct SurfaceOutput { float3 Albedo; float3 Normal; float3 Emission; float Specular; float Gloss; float Alpha; };
