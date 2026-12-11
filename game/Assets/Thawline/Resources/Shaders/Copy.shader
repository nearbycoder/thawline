// Copies dirty 64x64 chunks from the CPU staging atlas into the big world render texture.
Shader "Thawline/Copy"
{
    Properties { _MainTex ("Atlas", 2D) = "black" {} }
    SubShader
    {
        Tags { "RenderType"="Opaque" "RenderPipeline"="UniversalPipeline" }
        Pass
        {
            ZWrite Off ZTest Always Cull Off Blend Off
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            TEXTURE2D(_MainTex);
            SAMPLER(sampler_point_clamp);
            struct appdata { float4 vertex : POSITION; float2 uv : TEXCOORD0; };
            struct v2f { float4 pos : SV_POSITION; float2 uv : TEXCOORD0; };
            v2f vert(appdata v)
            {
                v2f o;
                o.pos = mul(UNITY_MATRIX_VP, float4(v.vertex.xyz, 1.0));
                o.uv = v.uv;
                return o;
            }
            half4 frag(v2f i) : SV_Target
            {
                return SAMPLE_TEXTURE2D_LOD(_MainTex, sampler_point_clamp, i.uv, 0);
            }
            ENDHLSL
        }
    }
}
