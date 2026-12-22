#ifndef STOCKING_SKIN_PRESSURE_INCLUDED
#define STOCKING_SKIN_PRESSURE_INCLUDED
#include "StockingTear.hlsl"

TEXTURE2D(_SkinTearPressureMask);
TEXTURE2D_ARRAY(_SkinTearDistanceSlices);
SAMPLER(sampler_SkinTearPressureMask);
float _SkinTearPressureCount;
float _SkinTearNormalStrength;
float _SkinTearNormalEdgeWidth;
float _SkinTearBulgeHeight;
float4 _SkinTearPressureOrigin[32];
float4 _SkinTearPressureU[32];
float4 _SkinTearPressureV[32];
float4 _SkinTearPressureTear[16];
float4 _SkinTearDomeBounds[16];
TEXTURE2D(_SkinTearLiftMap);
float _SkinTearLiftMapActive;
float _SkinTearSides[16];

float StockingPressureLocalLoss(float3 position, float4 source, float loss)
{
    return loss * (1.0 - smoothstep(0.018, 0.06, distance(position, source.xyz)));
}

float StockingPressureHeight(float3 PositionWS, float3 ContactPositionWS, float BulgeStrength, bool shadingOnly, out float openingWeight)
{
    float profileSum = 0.0;
    float profileWeight = 0.0;

    float strongest = 0.0;
    float second = 0.0;
    float sharedContact = 0.0;
    [loop] for (int i = 0; i < min((int)_SkinTearPressureCount, 16); i++)
    {
        float2 uv = 0.0;
        float2 contactUV = 0.0;
        float contactUVWeight = 0.0;
        float planeDistance = 0.0;
        float contactLoss = 0.0;
        float total = 0.0;
        [unroll] for (int j = 0; j < 2; j++)
        {
            int index = 2 * i + j;
            float4 origin = _SkinTearPressureOrigin[index];
            if (origin.w < 0.0) continue;
            float4 u = _SkinTearPressureU[index];
            float4 v = _SkinTearPressureV[index];
            float3 delta = PositionWS - origin.xyz;
            float3 planeNormal = cross(u.xyz, v.xyz);
            float gap = abs(dot(delta, planeNormal)) * rsqrt(max(dot(planeNormal, planeNormal), 1e-12));
            float weight = rcp(0.00015 + dot(delta, delta));
            weight *= weight;
            uv += weight * float2(dot(delta, u.xyz) + u.w, dot(delta, v.xyz) + v.w);
            planeDistance += weight * gap;
            contactLoss = max(contactLoss, StockingPressureLocalLoss(ContactPositionWS, origin, 1.0 - origin.w));
            if (_SkinTearLiftMapActive > 0.5)
            {
                float3 contactDelta = ContactPositionWS - origin.xyz;
                float contactWeight = rcp(0.00015 + dot(contactDelta, contactDelta));
                contactWeight *= contactWeight;
                contactUV += contactWeight * float2(dot(contactDelta, u.xyz) + u.w, dot(contactDelta, v.xyz) + v.w);
                contactUVWeight += contactWeight;
            }
            total += weight;
        }
        if (total <= 0.0) continue;
        uv /= total;
        planeDistance /= total;
        if (contactUVWeight > 0.0)
        {
            contactUV /= contactUVWeight;
            if (all(contactUV >= 0.0) && all(contactUV <= 1.0))
            {
                float2 lift = SAMPLE_TEXTURE2D_LOD(_SkinTearLiftMap, stocking_linear_clamp_sampler, contactUV, 0.0).rg;
                contactLoss = max(contactLoss, lerp(lift.r, lift.g, _SkinTearSides[i]));
            }
        }
        float contact = 1.0 - contactLoss;
        if (contact <= 0.0) continue;
        float lower, upper, seed;
        float2 local = StockingTearWarpUV(uv, _SkinTearPressureTear[i], lower, upper, seed);
        if (any(local <= 0.0) || any(local >= 1.0) || planeDistance >= 0.035) continue;
        // The shading gradient needs a softer transition than the physical opening.
        bool largeMergedOpening = shadingOnly && _StockingSplitTearMasks > 0.5 && _SkinTearPressureTear[i].w < 0.0;
        float maskLod = shadingOnly ? (largeMergedOpening ? 5.0 : 3.5) : 0.0;
        float cutout = (_StockingSplitTearMasks > 0.5 ? StockingHoleSlotAlpha(i, local, maskLod) : SAMPLE_TEXTURE2D_LOD(_SkinTearPressureMask, sampler_SkinTearPressureMask, local, maskLod).a);
        contact *= 1.0 - smoothstep(0.012, 0.035, planeDistance);
        if (contact <= 0.0) continue;
        StockingTrackCutout(cutout, strongest, second);
        float maskContact = shadingOnly ? smoothstep(0.12, 0.55, cutout) : smoothstep(0.75, STOCKING_TEAR_CUTOUT, cutout);
        sharedContact = max(sharedContact, contact * maskContact);

        float weight = shadingOnly ? contact * maskContact
            : contact * smoothstep(STOCKING_TEAR_CUTOUT - 0.11, STOCKING_TEAR_CUTOUT, cutout);
        [branch] if (weight > 0.0)
        {
            float profile;
            if (_StockingSplitTearMasks > 0.5)
            {
                float2 size = abs(_SkinTearPressureTear[i].zw);
                float4 bounds = _SkinTearDomeBounds[i];
                float2 radialUV = (local - bounds.xy) / max(bounds.zw, 0.001);
                float dome = saturate(1.0 - dot(radialUV, radialUV));
                dome *= smoothstep(0.0, 0.35, dome);
                float amplitude = saturate(min(bounds.z * size.x, bounds.w * size.y) / 0.016);
                profile = dome * amplitude;
                if (!largeMergedOpening)
                {
                    float distanceUV = SAMPLE_TEXTURE2D_ARRAY_LOD(_SkinTearDistanceSlices,
                        stocking_linear_clamp_sampler, local, i, 2.0).r * (255.0 / 512.0);
                    float radius = distanceUV * min(size.x, size.y) / 0.014;
                    profile = lerp(radius * rsqrt(1.0 + radius * radius), profile, 0.88);
                }
            }
            else
            {
                float broad = SAMPLE_TEXTURE2D_LOD(_SkinTearPressureMask, sampler_SkinTearPressureMask, local, 6.0).a;
                float wider = SAMPLE_TEXTURE2D_LOD(_SkinTearPressureMask, sampler_SkinTearPressureMask, local, 7.0).a;
                profile = smoothstep(0.0, 1.0, lerp(wider, broad, 0.65));
            }
            profileSum += weight * profile;
            profileWeight += weight;
        }
    }

    // Shape the outer contour from the same combined cutout as the cloth.
    float cutout = StockingMergedCutout(strongest, second);
    float opening = shadingOnly ? smoothstep(0.18, 0.82, cutout) : smoothstep(STOCKING_TEAR_CUTOUT, 0.995, cutout);
    float crease = smoothstep(STOCKING_TEAR_CUTOUT - 0.12, STOCKING_TEAR_CUTOUT, cutout)
        * (1.0 - smoothstep(STOCKING_TEAR_CUTOUT, 0.975, cutout));
    float profile = profileSum / max(profileWeight, 1e-5);
    float strength = clamp(BulgeStrength, 0.0, 3.0);
    const float virtualHeight = 0.0045;
    float dome = strength * profile;
    openingWeight = opening * sharedContact;
    // Smoothly approach the height limit so the center stays rounded.
    float outward = virtualHeight * dome * rsqrt(1.0 + dome * dome);
    float inward = min(0.001, strength * 0.00038 * crease) * sharedContact;
    if (shadingOnly) return outward * openingWeight;
    return outward * openingWeight * smoothstep(0.2, 0.85, openingWeight) - inward;
}

// Keep the geometric lift shallow so the skin stays within the cloth clearance.
void StockingSkinDisplacement_float(float3 PositionOS, float3 NormalOS, float BulgeStrength, out float3 Position)
{
    Position = PositionOS;
#ifndef SHADERGRAPH_PREVIEW
    if (_SkinTearPressureCount < 0.5 || BulgeStrength <= 0.0) return;
    float3 positionWS = GetAbsolutePositionWS(TransformObjectToWorld(PositionOS));
    float openingWeight;
    float displacement = StockingPressureHeight(positionWS, positionWS, BulgeStrength, false, openingWeight);
    // The shading dome can be taller than the physical clearance.
    displacement *= clamp(_SkinTearBulgeHeight, 0.0, 0.00065) / 0.0045;
    float3 normalWS = TransformObjectToWorldNormal(NormalOS);
    Position += TransformWorldToObjectDir(normalWS * displacement, false);
#endif
}

float SampleStockingPressureHeight(float3 positionWS, float3 contactPositionWS, float strength)
{
    float openingWeight;
    return StockingPressureHeight(positionWS, contactPositionWS, strength, true, openingWeight);
}

void StockingSkinPressure_float(float3 PositionWS, float3 TangentWS, float3 BitangentWS,
    float3 SkinNormal, float BulgeStrength, out float3 Normal)
{
    Normal = SkinNormal;
#if !defined(SHADERGRAPH_PREVIEW) && defined(SHADERPASS) && ((SHADERPASS == SHADERPASS_FORWARD) || (SHADERPASS == SHADERPASS_GBUFFER))
    if (_SkinTearPressureCount < 0.5 || _SkinTearNormalStrength <= 0.0) return;
    float width = _SkinTearNormalEdgeWidth > 0.0 ? _SkinTearNormalEdgeWidth : 1.0;
    float stepSize = 0.002 * width;
    float3 u = SafeNormalize(TangentWS) * stepSize;
    float3 v = SafeNormalize(BitangentWS) * stepSize;
    // Hold contact at the center so fading the bulge cannot create a new normal ridge.
    float2 slope = float2(
        SampleStockingPressureHeight(PositionWS + u, PositionWS, BulgeStrength) - SampleStockingPressureHeight(PositionWS - u, PositionWS, BulgeStrength),
        SampleStockingPressureHeight(PositionWS + v, PositionWS, BulgeStrength) - SampleStockingPressureHeight(PositionWS - v, PositionWS, BulgeStrength))
        / (2.0 * stepSize);
    slope *= _SkinTearNormalStrength;
    slope *= rsqrt(1.0 + dot(slope, slope) / (0.45 * 0.45));
    Normal = normalize(SkinNormal - float3(slope, 0.0));
#endif
}
#endif
