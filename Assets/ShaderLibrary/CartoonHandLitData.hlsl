#if defined(SHADER_STAGE_RAY_TRACING)
#include "Packages/com.unity.render-pipelines.high-definition/Runtime/Material/Lit/LitData.hlsl"
#else
#define GetSurfaceAndBuiltinData GetCartoonHandLitData
#include "Packages/com.unity.render-pipelines.high-definition/Runtime/Material/Lit/LitData.hlsl"
#undef GetSurfaceAndBuiltinData

float4 _CartoonHandWrist;
float4 _CartoonHandForward;
float _CartoonHandVisibility;
float4 _CartoonHandContactPlane;
float4 _CartoonHandContactPoint;

void GetSurfaceAndBuiltinData(FragInputs input, float3 V, inout PositionInputs posInput,
    out SurfaceData surfaceData, out BuiltinData builtinData)
{
    float3 positionWS = GetAbsolutePositionWS(input.positionRWS);
    float distanceFromWrist = dot(positionWS - _CartoonHandWrist.xyz, _CartoonHandForward.xyz);
    float coverage = _CartoonHandVisibility * smoothstep(-_CartoonHandWrist.w, 0.0, distanceFromWrist);
    float threshold = (floor(InterleavedGradientNoise(input.positionSS.xy, 0) * 64.0) + 0.5) / 64.0;
    if (_CartoonHandContactPlane.w > 0.0)
    {
        float3 delta = positionWS - _CartoonHandContactPoint.xyz;
        float distanceToLeg = dot(delta, _CartoonHandContactPlane.xyz);
        float radius = _CartoonHandContactPoint.w;
        float contact = 1.0 - smoothstep(radius * 0.5, radius, length(delta));
        float outside = smoothstep(-_CartoonHandContactPlane.w, 0.0, distanceToLeg);
        coverage *= lerp(1.0, outside, contact);
    }
    clip(coverage - threshold);
    GetCartoonHandLitData(input, V, posInput, surfaceData, builtinData);
}
#endif
