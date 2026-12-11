// Additive glow used for embers, trails and most effects. uv.xy = local coords, uv.z = shape, uv.w = intensity.
Shader "Thawline/Glow"
{
    Properties { }
    SubShader
    {
        Tags { "RenderType"="Transparent" "Queue"="Transparent" "RenderPipeline"="UniversalPipeline" "IgnoreProjector"="True" }
        Pass
        {
            ZWrite Off ZTest Always Cull Off
            Blend One One
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            struct appdata { float4 vertex : POSITION; float4 color : COLOR; float4 uv : TEXCOORD0; };
            struct v2f { float4 pos : SV_POSITION; float4 color : COLOR; float4 uv : TEXCOORD0; };
            v2f vert(appdata v)
            {
                v2f o;
                o.pos = TransformObjectToHClip(v.vertex.xyz);
                o.color = v.color;
                o.uv = v.uv;
                return o;
            }
            half4 frag(v2f i) : SV_Target
            {
                float2 p = i.uv.xy;
                float shape = i.uv.z;
                float a;
                if (shape < 0.5)        // orb: hot core + soft halo
                {
                    float r = length(p);
                    float core = smoothstep(0.42, 0.0, r);
                    float halo = saturate(1.0 - r);
                    a = core * 1.6 + halo * halo * 0.55;
                }
                else if (shape < 1.5)   // trail: x along (0 head, 1 tail), y across
                {
                    float along = saturate(p.x);
                    float across = abs(p.y);
                    a = pow(1.0 - along, 1.6) * saturate(1.0 - across * across);
                }
                else if (shape < 2.5)   // ring
                {
                    float r = length(p);
                    a = smoothstep(0.16, 0.0, abs(r - 0.84)) * step(r, 1.0);
                }
                else if (shape < 3.5)   // solid square (debris pixel)
                {
                    a = 1.0;
                }
                else if (shape < 4.5)   // line (lightning), y across
                {
                    a = saturate(1.0 - abs(p.y));
                    a *= a;
                }
                else if (shape < 5.5)   // soft disc
                {
                    float r2 = dot(p, p);
                    a = saturate(1.0 - r2);
                    a *= a;
                }
                else                    // star burst rays
                {
                    float r = length(p);
                    float ang = atan2(p.y, p.x);
                    float rays = pow(abs(cos(ang * 4.0)), 18.0) + 0.6 * pow(abs(cos(ang * 4.0 + 0.785)), 30.0);
                    a = rays * saturate(1.0 - r) + smoothstep(0.35, 0.0, r);
                }
                return half4(i.color.rgb * a * i.uv.w, 1.0);
            }
            ENDHLSL
        }
    }
}
