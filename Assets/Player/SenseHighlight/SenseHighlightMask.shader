// Draws one climbable sprite into the sense highlight mask. SenseHighlightFeature draws every target
// sprite with this, on top of nothing (no depth test), so leaves in front don't hide anything.
//   R = climbable silhouette
//   G = slippery: painted moss (from MossCoverage's _MossMask) or a whole Slippery-layer piece
// BlendOp Max merges overlapping trunk pieces into one shape, so their seams leave no lines.
Shader "Hidden/TheLastAcorn/SenseHighlightMask"
{
    Properties
    {
        _MainTex ("Sprite Texture", 2D) = "white" {}
        _MossMask ("Moss Mask", 2D) = "black" {}
        _MossMaskRect ("Moss Mask Rect", Vector) = (0, 0, 0, 0)
        _Slippery ("Whole Piece Slippery", Float) = 0
    }

    SubShader
    {
        Tags { "RenderType" = "Transparent" "RenderPipeline" = "UniversalPipeline" }

        Cull Off
        ZWrite Off
        ZTest Always
        Blend One One
        BlendOp Max

        Pass
        {
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_instancing

            #include "Packages/com.unity.render-pipelines.universal/Shaders/2D/Include/Core2D.hlsl"

            TEXTURE2D(_MainTex);
            SAMPLER(sampler_MainTex);
            TEXTURE2D(_MossMask);
            SAMPLER(sampler_MossMask);

            float4 _MossMaskRect;
            float _Slippery;

            // Globals set by SenseVisuals.
            float _SenseMossThreshold;
            float _SenseAlphaCutoff;

            struct Attributes
            {
                float3 positionOS : POSITION;
                float2 uv : TEXCOORD0;
                half4 color : COLOR;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
                half alpha : TEXCOORD1;
            };

            Varyings Vert(Attributes input)
            {
                UNITY_SETUP_INSTANCE_ID(input);
                SetUpSpriteInstanceProperties();

                Varyings o;
                float3 positionOS = UnityFlipSprite(input.positionOS, unity_SpriteProps.xy);
                o.positionCS = TransformObjectToHClip(positionOS);
                o.uv = input.uv;
                o.alpha = input.color.a * unity_SpriteColor.a;
                return o;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                half alpha = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, input.uv).a * input.alpha;
                clip(alpha - _SenseAlphaCutoff);

                // Same lookup as MossShader: the sprite's sheet UV remapped into its own rect.
                half moss = 0;
                if (_MossMaskRect.z > 0 && _MossMaskRect.w > 0)
                {
                    float2 maskUV = (input.uv - _MossMaskRect.xy) / _MossMaskRect.zw;
                    half coverage = SAMPLE_TEXTURE2D(_MossMask, sampler_MossMask, maskUV).r;
                    // Hard-ish step at the gameplay threshold so the glow matches where you slip.
                    moss = smoothstep(_SenseMossThreshold - 0.05, _SenseMossThreshold + 0.05, coverage);
                }

                return half4(1, max(moss, _Slippery), 0, 1);
            }
            ENDHLSL
        }
    }
}
