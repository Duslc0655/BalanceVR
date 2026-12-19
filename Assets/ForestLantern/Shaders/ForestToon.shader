// 森林送燈人的卡通著色：兩段色階光影 + 柔和邊緣光 + 自發光 + 霧 + 外描邊。
// 描邊用「反轉外殼」：沿平滑法線（存在 tangent.xyz，程序網格產生時寫入）往外推，在螢幕空間保持固定粗細。
Shader "ForestLantern/Toon"
{
    Properties
    {
        _BaseColor ("Base Color", Color) = (1,1,1,1)
        _ShadeColor ("Shade Tint", Color) = (0.55,0.5,0.75,1)
        _ShadeThreshold ("Shade Threshold", Range(-1,1)) = 0.1
        _ShadeSoftness ("Shade Softness", Range(0.001,0.5)) = 0.06
        _RimColor ("Rim Color", Color) = (0.75,0.8,1,1)
        _RimStrength ("Rim Strength", Range(0,2)) = 0.35
        _RimPower ("Rim Power", Range(0.5,8)) = 3
        [HDR] _EmissionColor ("Emission", Color) = (0,0,0,1)
        _OutlineColor ("Outline Color", Color) = (0.12,0.08,0.14,1)
        _OutlineWidth ("Outline Width", Range(0,10)) = 2
        [Toggle] _UseSmoothNormal ("Smooth Normal In Tangent", Float) = 1
    }

    SubShader
    {
        Tags { "RenderType"="Opaque" "RenderPipeline"="UniversalPipeline" "Queue"="Geometry" }

        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
        CBUFFER_START(UnityPerMaterial)
            half4 _BaseColor;
            half4 _ShadeColor;
            half _ShadeThreshold;
            half _ShadeSoftness;
            half4 _RimColor;
            half _RimStrength;
            half _RimPower;
            half4 _EmissionColor;
            half4 _OutlineColor;
            half _OutlineWidth;
            half _UseSmoothNormal;
        CBUFFER_END
        ENDHLSL

        Pass
        {
            Name "ToonForward"
            Tags { "LightMode"="UniversalForward" }
            Cull Back

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #pragma multi_compile_fog
            #pragma multi_compile _ _ADDITIONAL_LIGHTS_VERTEX _ADDITIONAL_LIGHTS
            #pragma multi_compile _ _FORWARD_PLUS
            #pragma multi_compile _ _CLUSTER_LIGHT_LOOP
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float3 normalWS : TEXCOORD1;
                half fog : TEXCOORD2;
                UNITY_VERTEX_INPUT_INSTANCE_ID
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Varyings vert(Attributes v)
            {
                Varyings o = (Varyings)0;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_TRANSFER_INSTANCE_ID(v, o);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                VertexPositionInputs p = GetVertexPositionInputs(v.positionOS.xyz);
                o.positionCS = p.positionCS;
                o.positionWS = p.positionWS;
                o.normalWS = TransformObjectToWorldNormal(v.normalOS);
                o.fog = ComputeFogFactor(p.positionCS.z);
                return o;
            }

            half Band(half ndl)
            {
                return smoothstep(_ShadeThreshold - _ShadeSoftness, _ShadeThreshold + _ShadeSoftness, ndl);
            }

            half4 frag(Varyings i) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(i);
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                float3 n = normalize(i.normalWS);
                float3 v = normalize(GetWorldSpaceViewDir(i.positionWS));
                half3 baseCol = _BaseColor.rgb;
                half3 shadeCol = baseCol * _ShadeColor.rgb;

                // 主光（月光）：兩段色階
                Light mainLight = GetMainLight();
                half lit = Band(dot(n, mainLight.direction));
                half3 col = lerp(shadeCol, baseCol, lit) * (0.35 + 0.65 * mainLight.color);

                // 環境光（天空藍、地面暗）
                col += baseCol * SampleSH(n) * 0.6;

                // 點光（燈籠、燭火、精靈）：同樣做成色階，暖光一圈一圈的感覺
                #if defined(_ADDITIONAL_LIGHTS)
                uint count = GetAdditionalLightsCount();
                InputData inputData = (InputData)0;
                inputData.positionWS = i.positionWS;
                inputData.normalWS = n;
                inputData.normalizedScreenSpaceUV = GetNormalizedScreenSpaceUV(i.positionCS);
                LIGHT_LOOP_BEGIN(count)
                    Light l = GetAdditionalLight(lightIndex, i.positionWS);
                    half atten = l.distanceAttenuation;
                    half ndl = saturate(dot(n, l.direction) * 0.5 + 0.5);
                    half stepped = smoothstep(0.02, 0.12, atten) * 0.55 + smoothstep(0.15, 0.35, atten) * 0.45;
                    col += baseCol * l.color * stepped * (0.4 + 0.6 * Band(ndl * 2 - 1));
                LIGHT_LOOP_END
                #endif

                // 邊緣光：讓輪廓在夜裡浮出來，像繪本
                half rim = pow(1 - saturate(dot(n, v)), _RimPower) * _RimStrength;
                col += _RimColor.rgb * rim * (0.4 + 0.6 * lit);

                col += _EmissionColor.rgb;
                col = MixFog(col, i.fog);
                return half4(col, 1);
            }
            ENDHLSL
        }

        Pass
        {
            Name "Outline"
            Tags { "LightMode"="SRPDefaultUnlit" }
            Cull Front
            ZWrite On

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #pragma multi_compile_fog

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
                float4 tangentOS : TANGENT;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                half fog : TEXCOORD0;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Varyings vert(Attributes v)
            {
                Varyings o = (Varyings)0;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                float3 smoothN = (_UseSmoothNormal > 0.5 && dot(v.tangentOS.xyz, v.tangentOS.xyz) > 0.01) ? v.tangentOS.xyz : v.normalOS;
                float4 cs = TransformObjectToHClip(v.positionOS.xyz);
                float3 nWS = TransformObjectToWorldNormal(smoothN);
                float2 nCS = mul((float3x3)UNITY_MATRIX_VP, nWS).xy;
                float len = length(nCS);
                if (len > 1e-4)
                {
                    // 固定螢幕粗細，遠處不會變成一團黑；太近時限制粗細
                    float w = _OutlineWidth * 0.0018 * min(cs.w, 6.0);
                    cs.xy += (nCS / len) * w;
                }
                o.positionCS = cs;
                o.fog = ComputeFogFactor(cs.z);
                return o;
            }

            half4 frag(Varyings i) : SV_Target
            {
                half3 col = MixFog(_OutlineColor.rgb, i.fog);
                return half4(col, 1);
            }
            ENDHLSL
        }

        // 深度（給 URP 的深度預通道）
        Pass
        {
            Name "DepthOnly"
            Tags { "LightMode"="DepthOnly" }
            ZWrite On
            ColorMask R

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            struct Attributes { float4 positionOS : POSITION; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct Varyings { float4 positionCS : SV_POSITION; UNITY_VERTEX_OUTPUT_STEREO };
            Varyings vert(Attributes v)
            {
                Varyings o = (Varyings)0;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.positionCS = TransformObjectToHClip(v.positionOS.xyz);
                return o;
            }
            half frag(Varyings i) : SV_Target { return 0; }
            ENDHLSL
        }
    }
    FallBack "Hidden/Universal Render Pipeline/FallbackError"
}
