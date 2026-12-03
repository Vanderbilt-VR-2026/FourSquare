Shader "FourSquare/End Scene Radial Fog"
{
    Properties
    {
        _FogColor ("Fog Color", Color) = (0.72, 0.78, 0.8, 1)
        _FogStart ("Clear Radius", Float) = 5.5
        _FogEnd ("Full Fog Radius", Float) = 11.5
    }

    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" "Queue" = "Transparent-100" "RenderType" = "Transparent" }
        Pass
        {
            Cull Front
            ZWrite Off
            ZTest Always
            Blend SrcAlpha OneMinusSrcAlpha

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_instancing

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareDepthTexture.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _FogColor;
                float _FogStart;
                float _FogEnd;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 centerWS : TEXCOORD0;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Varyings Vert(Attributes input)
            {
                Varyings output;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);
                output.positionCS = TransformObjectToHClip(input.positionOS.xyz);
                output.centerWS = TransformObjectToWorld(float3(0, 0, 0)).xz;
                return output;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
                float2 uv = GetNormalizedScreenSpaceUV(input.positionCS);
                float depth = SampleSceneDepth(uv);
                #if UNITY_REVERSED_Z
                    bool isSky = depth <= 0.000001;
                    if (isSky) depth = 0.0001;
                #else
                    bool isSky = depth >= 0.999999;
                    if (isSky) depth = 0.9999;
                    depth = lerp(UNITY_NEAR_CLIP_VALUE, 1, depth);
                #endif

                float3 worldPosition = ComputeWorldSpacePosition(uv, depth, UNITY_MATRIX_I_VP);
                if (isSky)
                {
                    float3 viewDirection = normalize(worldPosition - GetCameraPositionWS());
                    float horizonFog = 1 - smoothstep(-0.02, 0.12, viewDirection.y);
                    return half4(_FogColor.rgb, _FogColor.a * horizonFog);
                }

                float radius = distance(worldPosition.xz, input.centerWS);
                float fog = smoothstep(_FogStart, max(_FogEnd, _FogStart + 0.001), radius);
                return half4(_FogColor.rgb, _FogColor.a * fog);
            }
            ENDHLSL
        }
    }
}
