Shader "TheVayuputra/ToonOutlineOverride"
{
    Properties
    {
        _StrokeWidth ("Stroke Width", Range(0.0, 20.0)) = 0.15
        _StrokeColor ("Stroke Color", Color) = (0,0,0,1)
    }

    SubShader
    {
        Tags { "RenderType"="Opaque" "RenderPipeline"="UniversalPipeline" }

        Pass
        {
            Name "OutlineOnly"
            Cull Front
            Tags { "LightMode"="UniversalForward" }

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_fog

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            struct appdata
            {
                float4 vertex : POSITION;
                float3 normal : NORMAL;
            };

            struct v2f
            {
                float4 pos : SV_POSITION;
                half fogCoord : TEXCOORD0;
            };

            CBUFFER_START(UnityPerMaterial)
                float _StrokeWidth;
                float4 _StrokeColor;
            CBUFFER_END

          v2f vert(appdata v)
{
    v2f o;
    float4 clipPos = TransformObjectToHClip(v.vertex.xyz);
    float3 normalWS = TransformObjectToWorldNormal(v.normal);
    float3 normalCS = mul((float3x3)UNITY_MATRIX_VP, normalWS);
    float2 offset = normalize(normalCS.xy) * _StrokeWidth * 0.01;
    offset.x /= _ScreenParams.x / _ScreenParams.y;
    clipPos.xy += offset;
    o.pos = clipPos;
    o.fogCoord = ComputeFogFactor(clipPos.z);
    return o;
}

            float4 frag(v2f i) : SV_Target
            {
                return float4(MixFog(_StrokeColor.rgb, i.fogCoord), 1.0);
            }
            ENDHLSL
        }
    }
}
