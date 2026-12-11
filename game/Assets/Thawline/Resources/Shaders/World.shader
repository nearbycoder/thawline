// Draws the frozen disc from the per-cell display texture (R = display code, G = hp fraction).
Shader "Thawline/World"
{
    Properties
    {
        _WorldTex ("World", 2D) = "black" {}
        _LightTex ("Light", 2D) = "black" {}
    }
    SubShader
    {
        Tags { "RenderType"="Opaque" "Queue"="Geometry" "RenderPipeline"="UniversalPipeline" "IgnoreProjector"="True" }
        Pass
        {
            Name "World"
            ZWrite Off
            ZTest Always
            Cull Off
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.5
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            TEXTURE2D(_WorldTex);
            TEXTURE2D(_LightTex);
            SAMPLER(sampler_point_clamp);
            SAMPLER(sampler_linear_clamp);

            float4 _WorldSize;   // W, H, 1/W, 1/H
            float4 _Pal[32];     // rgb colour per display code, a = emission boost
            float4 _Params;      // x time, y dawn (0..1), z light strength, w detail (0 = low quality)
            float4 _Water;       // rgb base water colour
            float4 _Caustic;     // rgb caustic colour
            float4 _Center;      // xy disc centre, z radius

            struct appdata { float4 vertex : POSITION; };
            struct v2f { float4 pos : SV_POSITION; float2 wp : TEXCOORD0; };

            v2f vert(appdata v)
            {
                v2f o;
                float3 w = TransformObjectToWorld(v.vertex.xyz);
                o.pos = TransformWorldToHClip(w);
                o.wp = w.xy;
                return o;
            }

            float Hash(float2 p)
            {
                float3 p3 = frac(float3(p.xyx) * 0.1031);
                p3 += dot(p3, p3.yzx + 33.33);
                return frac((p3.x + p3.y) * p3.z);
            }

            float2 Fetch(float2 cell)
            {
                float2 uv = (cell + 0.5) * _WorldSize.zw;
                return SAMPLE_TEXTURE2D_LOD(_WorldTex, sampler_point_clamp, uv, 0).rg;
            }

            float CodeOf(float raw) { return raw - 64.0 * step(63.5, raw); }

            float3 WaterColor(float2 wp, float t, float ppc)
            {
                float a = sin(wp.x * 0.19 + t * 0.55) + sin(wp.y * 0.23 - t * 0.43) + sin((wp.x - wp.y) * 0.13 + t * 0.8);
                float b = sin(wp.x * 0.071 - t * 0.21 + sin(wp.y * 0.053 + t * 0.17) * 2.3) + sin(wp.y * 0.09 + t * 0.31 + sin(wp.x * 0.04) * 1.7);
                float c = pow(saturate(1.0 - abs(a * 0.33 + b * 0.5)), 7.0);
                float fade = saturate(ppc * 0.8);           // caustics fade out when zoomed far out
                float3 col = _Water.rgb * (0.85 + 0.15 * sin(b * 1.3));
                return col + _Caustic.rgb * c * fade;
            }

            // Shade one world-space point. ppc = pixels per cell.
            float3 Shade(float2 wp, float ppc, float detail)
            {
                float2 cell = floor(wp);
                float2 l = wp - cell;
                float2 s = Fetch(cell);
                float raw = floor(s.r * 255.0 + 0.5);
                float salted = step(63.5, raw);
                float code = raw - 64.0 * salted;
                float hp = s.g;
                float t = _Params.x;
                float h = Hash(cell);
                float3 col = float3(0.0, 0.0, 0.0);

                if (code < 0.5)
                {
                    col = WaterColor(wp, t, ppc);
                    if (ppc > 3.0 && detail > 0.5)
                    {
                        // a thin bright rim where open water meets ice
                        float rim = 0.0;
                        float w = 0.16;
                        if (CodeOf(floor(Fetch(cell + float2(-1, 0)).r * 255.0 + 0.5)) > 1.5) rim = max(rim, saturate(1.0 - l.x / w));
                        if (CodeOf(floor(Fetch(cell + float2( 1, 0)).r * 255.0 + 0.5)) > 1.5) rim = max(rim, saturate(1.0 - (1.0 - l.x) / w));
                        if (CodeOf(floor(Fetch(cell + float2(0, -1)).r * 255.0 + 0.5)) > 1.5) rim = max(rim, saturate(1.0 - l.y / w));
                        if (CodeOf(floor(Fetch(cell + float2(0,  1)).r * 255.0 + 0.5)) > 1.5) rim = max(rim, saturate(1.0 - (1.0 - l.y) / w));
                        col += _Caustic.rgb * rim * 0.55 * saturate((ppc - 3.0) * 0.25);
                    }
                    return col;
                }
                if (code < 1.5) return _Pal[1].rgb;

                bool hidden = (code < 2.5) || (code > 17.5);
                if (hidden)
                {
                    float tier = code > 20.5 ? code - 20.0 : 0.0;
                    // hidden rimestone gets a faint cool tint: a silhouette you only notice if you look
                    float3 tierCol = tier > 0.5 ? _Pal[(int)(tier + 2.0)].rgb : (code > 17.5 && code < 18.5 ? _Pal[13].rgb * 0.62 : _Pal[2].rgb);
                    col = _Pal[2].rgb * (0.86 + 0.28 * h);
                    col = lerp(col, tierCol * 0.10, 0.18);
                    // dawn lifts the darkness: hidden ice shows its true colours, dimmed
                    col = lerp(col, tierCol * 0.42, _Params.y);
                    if (code > 17.5 && code < 18.5) col = lerp(col, _Pal[13].rgb * 0.5, _Params.y);
                    if (ppc > 0.9 && h > 0.996)
                    {
                        float tw = pow(saturate(sin(t * (1.3 + h * 2.0) + h * 90.0)), 12.0);
                        col += float3(0.55, 0.75, 1.0) * tw * 0.6 * saturate(ppc - 0.9);
                    }
                    return col;
                }

                float4 pal = _Pal[(int)code];
                col = pal.rgb;
                float bevelAmt = saturate((ppc - 4.0) / 6.0) * detail;

                if (code < 12.5) // ice tiers
                {
                    col *= (0.9 + 0.2 * h);
                    col *= 0.5 + 0.5 * hp;
                    if (hp < 0.995 && ppc > 6.0)
                    {
                        float d = abs(l.x * (0.6 + h) - l.y + (h - 0.5) * 0.6);
                        float d2 = abs(l.x + l.y * (0.4 + h * 0.8) - 0.9 + h * 0.4);
                        float crack = max(smoothstep(0.07, 0.0, d), smoothstep(0.06, 0.0, d2) * step(hp, 0.5));
                        col *= 1.0 - crack * 0.6 * (1.0 - hp) * saturate((ppc - 6.0) * 0.3);
                    }
                    // light sheen (frosty highlight) on bright cells
                    col *= 1.0 + 0.10 * sin(t * 0.7 + cell.x * 0.31 + cell.y * 0.17);
                }
                else if (code < 13.5) // rimestone
                {
                    col *= 1.05 + 0.18 * sin(t * 1.4 + cell.x * 0.045 + cell.y * 0.06);
                    bevelAmt *= 0.5;
                }
                else if (code < 14.5) // aurora shard
                {
                    float pulse = 0.5 + 0.5 * sin(t * 3.2 + h * 6.283);
                    col *= 1.35 + 1.1 * pulse;
                    if (ppc > 5.0)
                    {
                        float2 d = abs(l - 0.5);
                        float star = saturate(1.0 - (min(d.x, d.y) * 9.0 + max(d.x, d.y) * 1.3));
                        col = lerp(col * 0.55, float3(1.0, 0.85, 1.0) * (1.8 + pulse), star * saturate((ppc - 5.0) * 0.3));
                    }
                    bevelAmt = 0.0;
                }
                else if (code < 15.5) // dowsing crystal
                {
                    float tw = pow(saturate(sin(t * 4.1 + h * 37.0) * 0.5 + 0.5), 4.0);
                    col *= 1.2 + 1.2 * tw;
                    if (ppc > 5.0)
                    {
                        float2 d = abs(l - 0.5);
                        float gem = saturate(1.0 - (d.x + d.y) * 2.2);
                        col = lerp(col * 0.45, float3(0.85, 1.0, 1.0) * (1.6 + tw), gem);
                    }
                    bevelAmt = 0.0;
                }
                else if (code < 16.5) // relic
                {
                    col *= 1.7 + 0.6 * sin(t * 2.4);
                }
                else // dawnstone
                {
                    col *= 2.1 + 0.9 * sin(t * 2.0 + h);
                }

                if (salted > 0.5)
                {
                    float bub = step(0.82, frac(h * 13.0 + t * 0.9 + l.y * 2.0));
                    col = lerp(col, float3(0.42, 1.0, 0.5), 0.38) + float3(0.1, 0.35, 0.12) * bub * 0.6;
                }

                if (bevelAmt > 0.0)
                {
                    float topLeft = 1.0 - step(0.14, l.x) * step(l.y, 0.86);
                    float botRight = 1.0 - step(l.x, 0.86) * step(0.14, l.y);
                    float shade = 1.0 + 0.16 * topLeft - 0.26 * botRight;
                    col *= lerp(1.0, shade, bevelAmt);
                }
                return col;
            }

            half4 frag(v2f i) : SV_Target
            {
                float2 fw = fwidth(i.wp);
                float cellPerPx = max(fw.x, fw.y);
                float ppc = 1.0 / max(cellPerPx, 1e-5);
                float detail = _Params.w;
                float3 col = float3(0.0, 0.0, 0.0);
                if (ppc >= 1.0)
                {
                    col = Shade(i.wp, ppc, detail);
                }
                else
                {
                    // zoomed far out: supersample and keep bright features visible
                    float2 o = fw * 0.25;
                    float3 a = Shade(i.wp + float2(-o.x, -o.y), ppc, 0);
                    float3 b = Shade(i.wp + float2( o.x, -o.y), ppc, 0);
                    float3 c = Shade(i.wp + float2(-o.x,  o.y), ppc, 0);
                    float3 d = Shade(i.wp + float2( o.x,  o.y), ppc, 0);
                    float3 avg = (a + b + c + d) * 0.25;
                    float3 mx = max(max(a, b), max(c, d));
                    col = lerp(avg, mx, 0.45);
                }

                // warm ember light
                if (_Params.z > 0.0)
                {
                    float2 suv = GetNormalizedScreenSpaceUV(i.pos);
                    float3 light = SAMPLE_TEXTURE2D_LOD(_LightTex, sampler_linear_clamp, suv, 0).rgb;
                    col += light * _Params.z * (0.35 + 0.65 * saturate(dot(col, float3(0.3, 0.5, 0.2)) * 2.0));
                }
                return half4(col, 1.0);
            }
            ENDHLSL
        }
    }
}
