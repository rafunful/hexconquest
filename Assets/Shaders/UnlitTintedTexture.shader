// URP LIT TOON shader (3D pixel-art Phase 0). Drop-in (same name + _MainTex/_Color) for
// terrain faces: albedo = tex * tint, shaded by a gentle 3-band quantized N·L ramp so the
// vivid baked pixel-art palette stays bright while gaining 3D form under the directional sun.
// Requires the 3D Forward (Universal) renderer.
Shader "HexConquest/UnlitTintedTexture"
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

            struct Attributes { float4 positionOS : POSITION; float3 normalOS : NORMAL; float2 uv : TEXCOORD0; };
            struct Varyings   { float4 positionCS : SV_POSITION; float2 uv : TEXCOORD0; float3 normalWS : TEXCOORD1; };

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
                return OUT;
            }

            // STEP A — _Color is now WHITE (elevation/ownership left BandTint), so the old
            // 0.82..1.0 ramp would crush the vivid baked albedo into mud in shadow. We add a
            // COLORED warm-neutral AMBIENT FLOOR that the sun ramp adds on top of: 3 hard bands,
            // effective ~0.78 / 0.90 / 1.0, shadows tinted warm and NEVER black.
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
                half3 albedo = tex.rgb * _Color.rgb;
                half3 lit    = albedo * ToonLight(IN.normalWS);
                return half4(lit, tex.a * _Color.a);
            }
            ENDHLSL
        }
    }
    Fallback "Universal Render Pipeline/Unlit"
}
