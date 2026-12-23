Shader "Hidden/RopeLab/Tension"
{
    SubShader
    {
        Tags { "RenderPipeline"="HDRenderPipeline" "RenderType"="HDUnlitShader" "Queue"="Geometry" }
        HLSLINCLUDE
        #pragma target 4.5
        #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Common.hlsl"
        #include "Packages/com.unity.render-pipelines.high-definition/Runtime/ShaderLibrary/ShaderVariables.hlsl"

        struct Vertex { float3 position : POSITION; float3 normal : NORMAL; float4 color : COLOR; };
        struct Varying { float4 position : SV_POSITION; float3 color : COLOR; };

        Varying Vert(Vertex v)
        {
            Varying o;
            o.position = TransformObjectToHClip(v.position);
            float3 n = TransformObjectToWorldNormal(v.normal);
            float facing = abs(mul((float3x3)UNITY_MATRIX_V, n).z);
            o.color = v.color.rgb * v.color.rgb * (0.36 + 0.64 * facing);
            return o;
        }

        float4 Frag(Varying v) : SV_Target { return float4(v.color,1); }
        ENDHLSL

        Pass
        {
            Name "DepthForwardOnly"
            Tags { "LightMode"="DepthForwardOnly" }
            ZWrite On
            ColorMask 0
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            ENDHLSL
        }
        Pass
        {
            Name "ForwardOnly"
            Tags { "LightMode"="ForwardOnly" }
            ZWrite On
            ZTest LEqual
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            ENDHLSL
        }
    }
}
