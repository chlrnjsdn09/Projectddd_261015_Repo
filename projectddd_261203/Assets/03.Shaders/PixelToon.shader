Shader "Custom/PixelArt"
{
    Properties
    {
        _PixelSize("Pixel Size", Range(1, 16)) = 4
        _ColorSteps("Color Steps", Range(2, 32)) = 8
    }

    SubShader
    {
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" }
        ZWrite Off Cull Off ZTest Always

        Pass
        {
            Name "PixelArt"

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.core/Runtime/Utilities/Blit.hlsl"

            float _PixelSize;
            float _ColorSteps;

            // 화면을 큰 픽셀 격자로 나눔
            float2 Pixelate(float2 uv)
            {
                float2 grid = _ScreenParams.xy / _PixelSize;
                return (floor(uv * grid) + 0.5) / grid;
            }

            // 색 단계를 줄여 도트 팔레트처럼 만듦
            half3 Posterize(half3 color)
            {
                half3 srgb = LinearToSRGB(color);
                srgb = floor(srgb * _ColorSteps + 0.5) / _ColorSteps;
                return SRGBToLinear(srgb);
            }

            half4 Frag(Varyings input) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);

                float2 uv = Pixelate(input.texcoord);
                half4 color = SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_PointClamp, uv);
                color.rgb = Posterize(color.rgb);
                return color;
            }
            ENDHLSL
        }
    }
}