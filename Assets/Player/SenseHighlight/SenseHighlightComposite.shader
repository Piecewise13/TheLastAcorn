// Turns the sense highlight mask into glowing edges, added on top of the grayed SenseOverlay image.
// SenseHighlightFeature blits the mask through this after SenseOverlay and before bloom, so HDR
// colours past the bloom threshold glow the same way the scent trails do.
Shader "Hidden/TheLastAcorn/SenseHighlightComposite"
{
    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" }

        Cull Off
        ZWrite Off
        ZTest Always
        // Premultiplied: edges cover the image by their alpha, fills add on top (alpha 0).
        Blend One OneMinusSrcAlpha

        Pass
        {
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.core/Runtime/Utilities/Blit.hlsl"

            // Set per frame by SenseHighlightFeature from its settings.
            float4 _EdgeColor;
            float4 _MossColor;
            float _EdgeWidth;
            float _EdgeAlpha;
            float _FillOpacity;
            float _MossFillOpacity;
            float4 _MaskTexelSize;   // 1/width, 1/height, width, height

            // Global, eased by SenseVisuals.
            float _SenseAmount;

            #define DIRECTIONS 12

            half4 Frag(Varyings input) : SV_Target
            {
                float2 uv = input.texcoord;

                // Width is authored in pixels at 1080p and scales with the screen.
                float2 radius = _MaskTexelSize.xy * _EdgeWidth * (_MaskTexelSize.w / 1080.0);

                half2 centre = SAMPLE_TEXTURE2D_X_LOD(_BlitTexture, sampler_LinearClamp, uv, 0).rg;
                half2 most = centre;
                half2 least = centre;

                // Two rings of samples. The edge is wherever the mask changes within the width,
                // so it straddles the silhouette: half outside the trunk, half inside.
                [unroll]
                for (int i = 0; i < DIRECTIONS; i++)
                {
                    float angle = i * (TWO_PI / DIRECTIONS);
                    float2 dir = float2(cos(angle), sin(angle)) * radius;

                    half2 nearSample = SAMPLE_TEXTURE2D_X_LOD(_BlitTexture, sampler_LinearClamp, uv + dir * 0.5, 0).rg;
                    half2 farSample = SAMPLE_TEXTURE2D_X_LOD(_BlitTexture, sampler_LinearClamp, uv + dir, 0).rg;
                    most = max(most, max(nearSample, farSample));
                    least = min(least, min(nearSample, farSample));
                }

                half2 edge = most - least;

                // Edges: drawn over the image at _EdgeAlpha (1 = solid, 0 = gone).
                half coverage = saturate(max(edge.r, edge.g)) * _EdgeAlpha;
                half3 edgeColour = (_EdgeColor.rgb * edge.r + _MossColor.rgb * edge.g) * _EdgeAlpha;

                // Fills: added on top, they never hide what's under them.
                half3 fillColour = _EdgeColor.rgb * centre.r * _FillOpacity
                                 + _MossColor.rgb * centre.g * _MossFillOpacity;

                return half4(edgeColour + fillColour, coverage) * _SenseAmount;
            }
            ENDHLSL
        }
    }
}
