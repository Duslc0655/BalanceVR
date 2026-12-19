// 柔和光暈：沒有貼圖，用 UV 算圓形漸層，加法混合。給燈籠、燭火、精靈、螢火蟲用。
// 用在一般 Quad 上時自動面向攝影機（billboard）；用在粒子上時直接吃粒子的頂點顏色。
Shader "ForestLantern/Glow"
{
    Properties
    {
        [HDR] _Color ("Color", Color) = (1,0.8,0.5,1)
        _Softness ("Softness", Range(0.5,6)) = 2.2
        [Toggle] _Billboard ("Billboard", Float) = 1
    }
    SubShader
    {
        Tags { "RenderType"="Transparent" "Queue"="Transparent+10" "RenderPipeline"="UniversalPipeline" "IgnoreProjector"="True" }
        Pass
        {
            Tags { "LightMode"="UniversalForward" }
            Blend One One
            ZWrite Off
            Cull Off

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #pragma multi_compile_fog
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _Color;
                half _Softness;
                half _Billboard;
            CBUFFER_END

            struct Attributes { float4 positionOS : POSITION; float2 uv : TEXCOORD0; half4 color : COLOR; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct Varyings { float4 positionCS : SV_POSITION; float2 uv : TEXCOORD0; half4 color : COLOR; half fog : TEXCOORD1; UNITY_VERTEX_OUTPUT_STEREO };

            Varyings vert(Attributes v)
            {
                Varyings o = (Varyings)0;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                float3 posWS;
                if (_Billboard > 0.5)
                {
                    float3 center = TransformObjectToWorld(float3(0, 0, 0));
                    float3 scale = float3(length(UNITY_MATRIX_M._m00_m10_m20), length(UNITY_MATRIX_M._m01_m11_m21), 1);
                    float3 right = normalize(UNITY_MATRIX_V._m00_m01_m02);
                    float3 up = normalize(UNITY_MATRIX_V._m10_m11_m12);
                    posWS = center + right * v.positionOS.x * scale.x + up * v.positionOS.y * scale.y;
                }
                else posWS = TransformObjectToWorld(v.positionOS.xyz);
                o.positionCS = TransformWorldToHClip(posWS);
                o.uv = v.uv;
                o.color = v.color;
                o.fog = ComputeFogFactor(o.positionCS.z);
                return o;
            }

            half4 frag(Varyings i) : SV_Target
            {
                float d = length(i.uv - 0.5) * 2;
                half a = pow(saturate(1 - d), _Softness);
                half3 c = _Color.rgb * i.color.rgb * a * i.color.a;
                c *= 1 - i.fog * 0; // 加法混合：霧中保留光點，夜裡比較美
                return half4(c, 0);
            }
            ENDHLSL
        }
    }
}
