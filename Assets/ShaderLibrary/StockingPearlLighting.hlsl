#ifndef STOCKING_PEARL_LIGHTING_INCLUDED
#define STOCKING_PEARL_LIGHTING_INCLUDED
int _StockingPearlLightCount;
float4 _StockingPearlLightPositions[32];
float4 _StockingPearlLightDirections[32];
float4 _StockingPearlLightColors[32];
float4 _StockingPearlLightCones[32];

// Artistic brightness envelope for the original glints, not a second HDRP BRDF.
// Absolute world position keeps attenuation correct with camera-relative rendering.
void StockingPearlLighting_float(float3 PositionWS, out float LightResponse)
{
    LightResponse = 1.0;
#ifndef SHADERGRAPH_PREVIEW
    float illuminance = 0.0;
    [loop] for (int i = 0; i < min(_StockingPearlLightCount, 32); ++i)
    {
        float attenuation = 1.0;
        float type = _StockingPearlLightPositions[i].w;
        if (type > 0.5)
        {
            float3 delta = PositionWS - _StockingPearlLightPositions[i].xyz;
            float distanceSquared = max(dot(delta, delta), 0.0001);
            float distanceToLight = sqrt(distanceSquared);
            float range = _StockingPearlLightDirections[i].w;
            float rangeFade = 1.0 - smoothstep(range * 0.8, range, distanceToLight);
            attenuation = rangeFade / distanceSquared;
            if (type > 1.5)
            {
                float cosine = dot(delta / distanceToLight, _StockingPearlLightDirections[i].xyz);
                float outer = _StockingPearlLightCones[i].x;
                float inner = max(_StockingPearlLightCones[i].y, outer + 0.0001);
                attenuation *= smoothstep(outer, inner, cosine);
            }
        }
        illuminance += dot(_StockingPearlLightColors[i].rgb, float3(0.2126, 0.7152, 0.0722)) * attenuation;
    }
    // Well-lit studio conditions preserve the original grain brightness; no lamps = zero.
    LightResponse = 1.0 - exp2(-max(illuminance, 0.0) / 500.0);
#endif
}
#endif
