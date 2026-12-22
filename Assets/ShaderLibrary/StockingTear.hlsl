#ifndef STOCKING_TEAR_INCLUDED
#define STOCKING_TEAR_INCLUDED

#define STOCKING_TEAR_CUTOUT 0.94
TEXTURE2D(_StockingRunSmall);
TEXTURE2D(_StockingPartialRunSecond);
TEXTURE2D(_StockingPartialRunThird);
TEXTURE2D(_StockingContinuousRunDetail);
float _StockingHasContinuousRunDetail;
SAMPLER(stocking_linear_clamp_sampler);
float4 _StockingSavedRuns[32];
int _StockingSavedRunCount;
float _StockingSplitTearMasks;
float4 _StockingTearEdgeLayers;
float _StockingTearPreviewTransparencyOffset;
float _StockingWhiteTearEdgeSoftening;
float _StockingRunLength[16];
float4 _StockingRuntimeTears[16];
int _StockingRuntimeTearCount;

TEXTURE2D_ARRAY(_StockingHoleSlices);
TEXTURE2D_ARRAY(_StockingHighResolutionTearSlices);
float _StockingHighResolutionHoleSlots[16];
float _StockingHighResolutionRunSlots[16];
TEXTURE2D_ARRAY(_StockingRunSlices);

float2 SamplePartialRun(float2 uv, int variant)
{
    float2 result = 0.0;
    if (variant == 1)
        result = SAMPLE_TEXTURE2D_LOD(_StockingPartialRunSecond, stocking_linear_clamp_sampler, uv, 0.75).ag;
    else if (variant == 2)
        result = SAMPLE_TEXTURE2D_LOD(_StockingPartialRunThird, stocking_linear_clamp_sampler, uv, 0.75).ag;
    else
        result = SAMPLE_TEXTURE2D_LOD(_StockingRunSmall, stocking_linear_clamp_sampler, uv, 0.75).ag;
    return result;
}

float4 StockingHoleSlotSample(int slot, float2 uv, float lod)
{
    float highSlice = _StockingHighResolutionHoleSlots[slot];
    float4 result = 0.0;
    if (highSlice > 0.0)
        result = SAMPLE_TEXTURE2D_ARRAY_LOD(_StockingHighResolutionTearSlices, stocking_linear_clamp_sampler,
            uv, highSlice - 1.0, lod > 0.0 ? lod + 1.0 : 0.0);
    else
        result = SAMPLE_TEXTURE2D_ARRAY_LOD(_StockingHoleSlices, stocking_linear_clamp_sampler, uv, slot, lod);
    return result;
}

float StockingHoleSlotAlpha(int slot, float2 uv, float lod)
{
    return StockingHoleSlotSample(slot, uv, lod).a;
}

float4 StockingRunSlotSample(int slot, float2 uv, float lod)
{
    float highSlice = _StockingHighResolutionRunSlots[slot];
    float4 result = 0.0;
    if (highSlice > 0.0)
        result = SAMPLE_TEXTURE2D_ARRAY_LOD(_StockingHighResolutionTearSlices, stocking_linear_clamp_sampler,
            uv, highSlice - 1.0, lod);
    else
        result = SAMPLE_TEXTURE2D_ARRAY_LOD(_StockingRunSlices, stocking_linear_clamp_sampler, uv, slot, lod);
    return result;
}

float StockingRunSlotAlpha(int slot, float2 uv, float lod)
{
    return StockingRunSlotSample(slot, uv, lod).a;
}

float StockingMergedCutout(float strongest, float second)
{
    const float blendWidth = 0.24;
    float blend = max(0.0, blendWidth - (strongest - second));
    return strongest + blend * blend / (4.0 * blendWidth);
}

void StockingTrackCutout(float cutout, inout float strongest, inout float second)
{
    second = max(second, min(strongest, cutout));
    strongest = max(strongest, cutout);
}
float2 StockingTearWarpUV(float2 uv, float4 data, out float lowerTail, out float upperTail, out float seed)
{
    float2 localUV = (uv - data.xy) / float2(data.z, abs(data.w)) + 0.5;
    if (_StockingSplitTearMasks > 0.5)
    {
        lowerTail = upperTail = seed = 0.0;
        return float2(localUV.x, localUV.y - 0.17);
    }
    // Stretch the run tails while retaining the original UVs around the openings.
    lowerTail = max(0.0, 0.34 - localUV.y);
    upperTail = max(0.0, localUV.y - 0.81);
    localUV.y += lowerTail * 0.64 * smoothstep(0.0, 0.09, lowerTail);
    localUV.y -= upperTail * 0.48 * smoothstep(0.0, 0.06, upperTail);
    float tailTaper = max(smoothstep(0.0, 0.48, lowerTail), smoothstep(0.0, 0.20, upperTail));
    localUV.x = 0.5 + (localUV.x - 0.5) / lerp(1.0, 0.58, tailTaper);
    // Warp around the main opening so its center stays at the grab point.
    seed = frac(sin(dot(data.xy, float2(113.5, 259.3))) * 43758.5453);
    float2 relative = localUV - float2(0.5, 0.67);
    float tilt = lerp(-0.24, 0.24, seed);
    localUV.x += tilt * relative.y;
    localUV.y -= tilt * relative.x;
    localUV.x += (seed - 0.5) * relative.y * relative.y * 0.55;
    return localUV;
}

float StockingTearDamage(float2 uv, UnityTexture2D mask, UnityTexture2D edgeMask, float4 data, int slot, out float rim, out float cutout, out float3 edgeLayers)
{
    cutout = 0.0;
    rim = 0.0;
    edgeLayers = 0.0;
    if (abs(data.z) < 0.00001 || data.w == 0.0)
        return 0.0;

    float lowerTail, upperTail, seed;
    float2 localUV = StockingTearWarpUV(uv, data, lowerTail, upperTail, seed);
    bool insideHoleUV = all(localUV > 0.0) && all(localUV < 1.0);
    if (_StockingSplitTearMasks > 0.5)
    {
        float2 runUV = localUV;
        float lengthScale = max(1.0, _StockingRunLength[slot]);
        if (data.z < 0.0) lengthScale /= 0.78;
        runUV.y = 0.5 + (runUV.y - 0.5) / lengthScale;
        bool insideRunUV = all(runUV > 0.0) && all(runUV < 1.0);
        if (!insideHoleUV && !insideRunUV) return 0.0;

        if (insideHoleUV) cutout = StockingHoleSlotAlpha(slot, localUV, 0.0);
        rim = 0.25 * smoothstep(0.45, 0.85, cutout) * (1.0 - smoothstep(0.85, 0.94, cutout));
        float2 runMask = insideRunUV ? StockingRunSlotSample(slot, runUV, 0.75).ag : float2(0.0, 0.0);
        float run = runMask.x;
        edgeLayers.y = runMask.y;
        if (insideHoleUV && data.w < 0.0 && cutout < STOCKING_TEAR_CUTOUT)
        {
            float nearbyOpening = StockingHoleSlotAlpha(slot, localUV, 4.0);
            float rolledEdge = smoothstep(0.10, 0.64, nearbyOpening);
            rim = max(rim, 0.48 * rolledEdge);
        }

#if defined(SHADER_STAGE_FRAGMENT) && defined(SHADERPASS) && (SHADERPASS == SHADERPASS_FORWARD)
        if (insideRunUV && run > 0.0 && _StockingRunLength[slot] > 1.0)
        {
            float2 detailUV = float2(runUV.x, 1.0 - abs(frac(localUV.y * 0.5) * 2.0 - 1.0));
            float extension = smoothstep(1.0, 2.0, _StockingRunLength[slot]);
            float envelope = StockingRunSlotAlpha(slot, runUV, lerp(0.75, 3.0, extension));
            if (_StockingHasContinuousRunDetail > 0.5)
            {
                // The authored fibers occupy the central strip. Use RGB for the fine weave;
                // alpha mainly describes the strip's coverage.
                detailUV.x = lerp(0.37, 0.63, detailUV.x);
                float4 fine = SAMPLE_TEXTURE2D_LOD(_StockingContinuousRunDetail, stocking_linear_clamp_sampler, detailUV, 0);
                float4 broad = SAMPLE_TEXTURE2D_LOD(_StockingContinuousRunDetail, stocking_linear_clamp_sampler, detailUV, 4);
                const float3 luminance = float3(0.2126, 0.7152, 0.0722);
                float darkFiber = saturate(3.5 * dot(broad.rgb - fine.rgb, luminance));
                float contrast = saturate(0.25 + extension) * fine.a;
                run = min(0.72, envelope) * (1.0 - 0.8 * darkFiber * contrast);
            }
            else
            {
                float detail = StockingRunSlotAlpha(slot, detailUV, 0.75);
                float lowFrequency = StockingRunSlotAlpha(slot, detailUV, 4.0);
                run = saturate(envelope + (detail - lowFrequency) * extension * smoothstep(0.0, 0.25, envelope));
            }
        }
#endif
#if defined(SHADER_STAGE_FRAGMENT) && defined(SHADERPASS) && ((SHADERPASS == SHADERPASS_FORWARD) || (SHADERPASS == SHADERPASS_GBUFFER))
        if (insideHoleUV && cutout < STOCKING_TEAR_CUTOUT && any(_StockingTearEdgeLayers.xy > 0.0))
        {
            // R grades the outer edge, G marks the inner edge, and A defines the opening.
            float2 authoredEdges = StockingHoleSlotSample(slot, localUV, 0.0).rg;
            edgeLayers.x = saturate(authoredEdges.g);
            float width = saturate((_StockingTearEdgeLayers.z - 2.0) / 4.0);
            // Keep dark gradients usable after sRGB decoding into the linear array.
            float outerMask = saturate(authoredEdges.r);
            float outerFalloff = lerp(1.0, 0.25, width);
            edgeLayers.z = pow(outerMask, outerFalloff) * (1.0 - cutout);
        }
#endif
        return min(0.72, run) * (1.0 - cutout);
    }

    if (!insideHoleUV) return 0.0;
    cutout = SAMPLE_TEXTURE2D_LOD(mask.tex, mask.samplerstate, localUV, 0).a;

#if defined(SHADERPASS) && ((SHADERPASS == SHADERPASS_FORWARD) || (SHADERPASS == SHADERPASS_SHADOWS))
    float nearOpening = SAMPLE_TEXTURE2D_LOD(mask.tex, mask.samplerstate, localUV, 3.0).a;
    float4 edge = SAMPLE_TEXTURE2D_LOD(edgeMask.tex, edgeMask.samplerstate, localUV, 0.75);
    float darkYarn = edge.a * (1.0 - edge.r);
    rim = smoothstep(0.32, 0.66, nearOpening) * smoothstep(0.012, 0.13, darkYarn);
#endif

    // Keep the authored yarn contrast. Bound filtering by the local texel so
    // a nearby white opening cannot create a broad translucent halo.
    float filtered = SAMPLE_TEXTURE2D_LOD(mask.tex, mask.samplerstate, localUV, 0.75).a;
    float yarn = lerp(cutout, min(filtered, cutout + 0.04), 0.4);
    // Break up the lower run after it leaves the last opening.
    float tail = smoothstep(0.04, 0.19, lowerTail) * (1.0 - smoothstep(0.26, 0.33, localUV.y));
    float bundleUV = localUV.x * 8.0 + 0.12 * sin(lowerTail * 11.0 + seed * 6.28);
    float bundle = floor(bundleUV);
    float bundleSeed = frac(sin(bundle * 73.17 + seed * 89.21) * 43758.5453);
    float bundleWidth = lerp(0.24, 0.44, bundleSeed);
    float bundleShape = 1.0 - smoothstep(bundleWidth * 0.55, bundleWidth, abs(frac(bundleUV) - 0.5));
    float endDistance = lerp(0.16, 0.56, bundleSeed);
    float endFade = 1.0 - smoothstep(endDistance * 0.58, endDistance, lowerTail);
    yarn *= lerp(1.0, bundleShape * endFade * lerp(0.46, 0.83, bundleSeed), tail);
    return min(0.82, pow(saturate(yarn), 0.85) * 0.92);
}

void StockingTear_float(float2 UV, float OriginalAlpha, UnityTexture2D TearMask,
    float4 TearData, float4 TearData2, float4 TearData3, float4 TearData4,
    float4 TearData5, float4 TearData6, float4 TearData7, float4 TearData8,
    float FrontFace, float4 PullClearance, float ViewCosine, UnityTexture2D TearEdgeMask,
    float3 OriginalColor, float EdgeDarkness, float4 TearPreview, float CastShadowStrength,
    float3 OriginalNormal, out float Alpha, out float3 Color, out float3 TearNormal)
{
    TearNormal = OriginalNormal;
    Alpha = OriginalAlpha;
    Color = OriginalColor;
#ifndef SHADERGRAPH_PREVIEW
#if defined(_SURFACE_TYPE_TRANSPARENT) && defined(SHADERPASS) && (SHADERPASS == SHADERPASS_FORWARD)
    float hasPullData = step(-8.01, PullClearance.y) * step(PullClearance.y, -6.99);
    float detached = hasPullData * smoothstep(0.003, 0.020, PullClearance.x);
    if (FrontFace < 0.5)
    {
        clip(detached - 0.01);
        Alpha *= detached;
    }
    else
    {
        // Reduce the dark shell silhouette where a grazing ray misses the skin.
        float grazing = 1.0 - smoothstep(0.025, 0.18, abs(ViewCosine));
        Alpha *= 1.0 - 0.55 * grazing * (1.0 - detached);
    }
#endif
    float partialRunEdge = 0.0;
#if defined(_SURFACE_TYPE_TRANSPARENT) && defined(SHADERPASS) && (SHADERPASS == SHADERPASS_FORWARD)
    if (FrontFace > 0.5)
    {
        float2 retainedRun = 0.0;
        [loop] for (int i = 0; i < min(_StockingSavedRunCount, 32); ++i)
        {
            float4 data = _StockingSavedRuns[i];
            if (data.z <= 0.0) continue;
            float2 runUV = (UV - data.xy) / (data.w * float2(0.45, 1.0)) + float2(0.5, 0.67);
            if (any(runUV <= 0.0) || any(runUV >= 1.0)) continue;
            int variant = (int)(data.z * 0.5);
            float2 run = SamplePartialRun(runUV, variant);
            retainedRun = max(retainedRun, run * lerp(0.25, 0.75, data.z - 2.0 * variant));
        }
        Alpha *= 1.0 - retainedRun.x;
        partialRunEdge = retainedRun.y;
    }
    if (TearPreview.z > 0.0 && FrontFace > 0.5)
    {
        float2 runUV = (UV - TearPreview.xy) / max(TearPreview.w, 0.001);
        float along = abs(runUV.y);
        // The current CPU payload also packs the retained-run texture variant.
        int variant = (int)(TearPreview.z * 0.5);
        float progress = saturate(TearPreview.z - 2.0 * variant);
        float extent = progress * (runUV.y < 0.0 ? 0.78 : 0.22);
        float drift = 0.014 * sin(runUV.y * 9.0) + 0.008 * sin(runUV.y * 23.0);
        float rowUV = runUV.y * 48.0 + 0.23 * sin(runUV.y * 31.0);
        float row = floor(rowUV);
        float seed = frac(sin(row * 73.17 + dot(TearPreview.xy, float2(113.5, 259.3))) * 43758.5453);
        float width = lerp(0.012, 0.052, seed) * (1.0 - 0.65 * saturate(along));
        float x = abs(runUV.x - drift - (seed - 0.5) * 0.025);
        float thread = 1.0 - smoothstep(0.04, 0.18, abs(frac(rowUV) - 0.5));
        float brokenLoop = thread * (1.0 - smoothstep(width * 0.35, width, x));
        float growth = (1.0 - smoothstep(extent * 0.55, max(extent, 0.001), along))
            * smoothstep(0.08, 0.65, progress);
        float run = 1.0 - smoothstep(0.007, 0.022, abs(runUV.x - drift));
        float previewThinning = growth * (0.11 * run + brokenLoop * lerp(0.07, 0.36, seed));
        Alpha *= 1.0 - saturate(previewThinning * (1.0 + _StockingTearPreviewTransparencyOffset));
    }
#endif
    float4 tears[8] = { TearData, TearData2, TearData3, TearData4,
        TearData5, TearData6, TearData7, TearData8 };
    float damage = 0.0;
    float strongest = 0.0;
    float second = 0.0;
    float tearRim = 0.0;
    float3 tearEdgeLayers = 0.0;
    bool runtimeTears = _StockingRuntimeTearCount > 0;
    int count = runtimeTears ? min(_StockingRuntimeTearCount - 1, 16) : 8;
    [loop] for (int i = 0; i < count; i++)
    {
        float rim, cutout;
        float3 edgeLayers;
        damage = max(damage, StockingTearDamage(UV, TearMask, TearEdgeMask, runtimeTears ? _StockingRuntimeTears[i] : tears[min(i, 7)], i, rim, cutout, edgeLayers));
        tearEdgeLayers = max(tearEdgeLayers, edgeLayers);
        tearRim = max(tearRim, rim);
        StockingTrackCutout(cutout, strongest, second);
    }
#if defined(SHADER_STAGE_FRAGMENT) && defined(SHADERPASS) && (SHADERPASS == SHADERPASS_FORWARD)
    float height = 0.8 * tearRim - 0.12 * damage;
    float2 dx = ddx_fine(UV), dy = ddy_fine(UV);
    float hx = ddx_fine(height), hy = ddy_fine(height);
    float det = dx.x * dy.y - dx.y * dy.x;
    if (abs(det) > 1e-10 && height != 0.0)
    {
        float2 slope = float2(hx * dy.y - hy * dx.y, hy * dx.x - hx * dy.x) * (0.00035 / det);
        slope *= rsqrt(1.0 + dot(slope, slope) / 0.09);
        TearNormal = normalize(OriginalNormal - float3(slope, 0.0));
    }
#endif
    float openingCoverage = saturate(StockingMergedCutout(strongest, second));
    // Discard the opening in the color pass too: preserved specular can remain
    // visible on nearly transparent fabric fragments.
    clip(STOCKING_TEAR_CUTOUT - openingCoverage);
#if defined(SHADERPASS) && (SHADERPASS == SHADERPASS_SHADOWS)
    // The opaque leg already casts the shadow of the fitted silhouette.
    // Only fabric separated from the leg contributes additional coverage.
    float hasShadowPullData = step(-8.01, PullClearance.y) * step(PullClearance.y, -6.99);
    float shadowSeparation = hasShadowPullData * smoothstep(0.005, 0.025, PullClearance.x);
    // Give the shadow its own coverage floor so sheer fabric can still block direct light.
    float shadowOpacity = lerp(0.55, 0.92, saturate(OriginalAlpha));
    float rimSeparation = hasShadowPullData * smoothstep(0.0005, 0.006, PullClearance.x);
    shadowSeparation = max(shadowSeparation, tearRim * rimSeparation);
    float shadowCoverage = shadowOpacity * (1.0 - damage) * (1.0 - openingCoverage) * shadowSeparation * saturate(CastShadowStrength);
    // Anchor the coverage pattern to the cloth so it follows the deformation.
    float2 shadowCell = floor(UV * 2048.0);
    float shadowThreshold = frac(52.9829189 * frac(dot(shadowCell, float2(0.06711056, 0.00583715))));
    clip(shadowCoverage - max(shadowThreshold, 0.0001));
#endif
    float rim = tearRim * saturate(EdgeDarkness);
    tearEdgeLayers.y = max(tearEdgeLayers.y, partialRunEdge);
    float3 edgeDarkening = saturate(tearEdgeLayers * _StockingTearEdgeLayers.xwy);
#if defined(_SURFACE_TYPE_TRANSPARENT) && defined(SHADERPASS) && (SHADERPASS == SHADERPASS_FORWARD)
    edgeDarkening *= 1.0 - detached;
#endif
    float edgeTone = (1.0 - 0.94 * rim) * (1.0 - edgeDarkening.x) * (1.0 - edgeDarkening.y) * (1.0 - edgeDarkening.z);
    Color *= lerp(edgeTone, 1.0, saturate(_StockingWhiteTearEdgeSoftening));
    Alpha *= 1.0 - damage;
    // Keep the dark yarn visible where the run's alpha thins the cloth.
    float strongestEdge = max(rim, max(edgeDarkening.x, max(edgeDarkening.y, edgeDarkening.z)));
    Alpha = lerp(Alpha, 1.0, 0.65 * strongestEdge);
    Alpha *= 1.0 - openingCoverage;
#endif
}
#endif
