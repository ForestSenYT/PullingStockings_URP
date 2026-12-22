#ifndef TENSION_HELPERS_INCLUDED
#define TENSION_HELPERS_INCLUDED

#if defined(SHADERGRAPH_PREVIEW) || defined(SHADERGRAPH_PREVIEW_MAIN)

// Shader Graph's material/node preview has no SkinnedMeshRenderer and cannot
// provide these SRVs. Keep the preview deterministic and resource-free; the
// real Game/Scene shader uses the implementation below.
void SampleTension_float(uint vertexID, float3 position, out float2 tension)
{
	tension = float2(0, 0);
}

void SampleTension_half(uint vertexID, float3 position, out float2 tension)
{
	tension = float2(0, 0);
}

#else

StructuredBuffer<int> _EdgeBuffer;
StructuredBuffer<float3> _RawEdgeDeltaBuffer;
ByteAddressBuffer _VertexBuffer;
uint _VertexBufferStride;
uint _VertexBufferPositionOffset;
int _VertexCount;
float _SquashIntensity;
float _SquashLimit;
float _SquashPower;
float _StretchIntensity;
float _StretchLimit;
float _StretchPower;
float3 _Scale;

static const float TENSION_EPSILON = 1e-6;
// Keep the existing response of a typical six-neighbour triangulated surface.
// Averaging first prevents valence (e.g. Girl's alternating 4/8 edges) from
// changing opacity and wrinkle normals when the physical strain is identical.
static const float TENSION_REFERENCE_VALENCE = 6.0;

float3 GetPosition(uint vertexID)
{
	return asfloat(_VertexBuffer.Load3(vertexID * _VertexBufferStride + _VertexBufferPositionOffset));
}

float3 GetRawEdgeDelta(uint edgeID)
{
	return _RawEdgeDeltaBuffer[edgeID];
}

int2 GetRange(uint vertexID)
{
	int2 range;
	range.y = _EdgeBuffer[vertexID];
	if (vertexID == 0)
		range.x = 0;
	else
		range.x = _EdgeBuffer[vertexID - 1];
	return range;
}

float2 MeasureTension(uint vertexID)
{
	int2 range = GetRange(vertexID);
	float2 tension = float2(0, 0);

	// Use the final renderer position after GPU skinning/lattice deformation.
	// Shader Graph's position input can still be the pre-skinning position.
	float3 currentPosition = GetPosition(vertexID);
	float validEdgeCount = 0.0;
	for (int i = range.x; i < range.y; i++)
	{
		// rawEdgeDelta is baked from mesh.vertices in local space.
		// _Scale (lossyScale) converts it to world space.
		// Both d0 and d1 must be in the same coordinate space.
		float3 rawEdgeDelta = GetRawEdgeDelta(i) * _Scale;
		float d0 = length(rawEdgeDelta);
		if (d0 <= TENSION_EPSILON)
			continue;
		validEdgeCount += 1.0;

		float3 neighborPos = GetPosition(_EdgeBuffer[i + _VertexCount]);
		// Apply _Scale to d1 as well to keep both in world space
		float d1 = length((neighborPos - currentPosition) * _Scale);
		float delta = (d0 - d1);
		if (delta > 0)
		{
			tension.r += abs(delta) / d0;
		}
		else
		{
		    tension.g += (abs(delta) / d0);
		}
	}
	// Count all valid edges, including unstretched ones, rather than averaging
	// only positive/negative edges separately. Isolated/degenerate vertices stay zero.
	return tension * (TENSION_REFERENCE_VALENCE / max(validEdgeCount, 1.0));
}

void SampleTension(uint vertexID, float3 position, out float2 tension)
{
	float2 centre = MeasureTension(vertexID);
	int2 range = GetRange(vertexID);
	float2 neighbours = float2(0, 0);
	float count = 0.0;
	for (int i = range.x; i < range.y; i++)
	{
		float3 restEdge = GetRawEdgeDelta(i) * _Scale;
		if (dot(restEdge, restEdge) <= TENSION_EPSILON * TENSION_EPSILON)
			continue;
		neighbours += MeasureTension(_EdgeBuffer[i + _VertexCount]);
		count += 1.0;
	}
	// Filter the physical strain before powers and opacity can amplify its grid.
	// Keep some of the centre response so the pinch still reads as local stretch.
	tension = count > 0.0 ? lerp(centre, neighbours / count, 0.65) : centre;
	tension.r = min(pow(max(0, tension.r), _SquashPower) * _SquashIntensity, _SquashLimit);
	tension.g = min(pow(max(0, tension.g), _StretchPower) * _StretchIntensity, _StretchLimit);
}

void SampleTension_float(uint vertexID, float3 position, out float2 tension)
{
	SampleTension(vertexID, position, tension);
}

void SampleTension_half(uint vertexID, float3 position, out float2 tension)
{
	SampleTension(vertexID, position, tension);
}

#endif

#endif
