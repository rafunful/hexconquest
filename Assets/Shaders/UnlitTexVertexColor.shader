// URP LIT TOON vertex-color shader (3D pixel-art Phase 0). Drop-in for settlement meshes:
//   albedo = tex * vColor * tint, × a gentle 3-band quantized N·L ramp under the sun.
// The MeshBuilder bakes per-face fake-AO + per-house palette into mesh.colors; that now sits
// UNDER a real directional light. _Color retained for per-faction MPB recolor of banner/trim.
// Requires the 3D Forward (Universal) renderer.
Shader "HexConquest/UnlitTexVertexColor"
{
    Properties
    {
        _Color   ("Tint", Color) = (1,1,1,1)
        _MainTex ("Texture", 2D) = "white" {}
    }
    SubShader
    {
        Tags { "RenderType"="Opaque" "Queue"="Geometry" "RenderPipeline"="UniversalPipeline" }
        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode"="UniversalForward" }
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS   : NORMAL;
                float2 uv         : TEXCOORD0;
                half4  color      : COLOR;
            };
            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv         : TEXCOORD0;
                float3 normalWS   : TEXCOORD1;
                half4  color      : COLOR;
            };

            TEXTURE2D(_MainTex); SAMPLER(sampler_MainTex);
            CBUFFER_START(UnityPerMaterial)
                float4 _MainTex_ST;
                half4  _Color;
            CBUFFER_END

            Varyings vert (Attributes IN)
            {
                Varyings OUT;
                OUT.positionCS = TransformObjectToHClip(IN.positionOS.xyz);
                OUT.uv         = TRANSFORM_TEX(IN.uv, _MainTex);
                OUT.normalWS   = TransformObjectToWorldNormal(IN.normalOS);
                OUT.color      = IN.color;
                return OUT;
            }

            // STEP A — matching COLORED warm-neutral AMBIENT FLOOR (see UnlitTintedTexture):
            // 3 hard bands add on top of the floor → effective ~0.78 / 0.90 / 1.0, warm shadows.
            half3 ToonLight (float3 nWS)
            {
                Light mainLight = GetMainLight();
                half ndl = saturate(dot(normalize(nWS), mainLight.direction));
                const half3 ambient = half3(0.42h, 0.40h, 0.36h);   // warm-neutral floor (~0.40)
                half rampAdd = ndl > 0.66h ? 0.60h : (ndl > 0.33h ? 0.50h : 0.38h);
                return ambient + rampAdd;                            // ~1.0 / 0.90 / 0.78
            }

            half4 frag (Varyings IN) : SV_Target
            {
                half4 tex    = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, IN.uv);
                half3 albedo = tex.rgb * IN.color.rgb * _Color.rgb;
                half3 lit    = albedo * ToonLight(IN.normalWS);
                return half4(lit, tex.a * IN.color.a * _Color.a);
            }
            ENDHLSL
        }
    }
    Fallback "Universal Render Pipeline/Unlit"
}
