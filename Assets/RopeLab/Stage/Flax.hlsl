#ifndef FOREST_ROPE_FLAX_INCLUDED
#define FOREST_ROPE_FLAX_INCLUDED

// UV0.xy retain the stock texture coordinates. z is the radius, w the
// material distance in metres. x already contains the solver's axial spin.
#define FLAX_TAU 6.28318530718

float3 FlaxPhase(float4 uv, float plies, float lay, float reverse)
{
    float count = clamp(round(plies), 2.0, 5.0);
    float radius = max(0.0001, uv.z);
    float turns = (reverse >= 0.5 ? -1.0 : 1.0) / (2.0 * radius * max(2.5, lay));
    return float3(count * (uv.x - uv.w * turns), count, FLAX_TAU * radius * turns);
}

void FlaxProfile_float(float3 positionOS, float3 normalOS, float4 uv,
    float plies, float lay, float reverse, float depth, out float3 displaced)
{
    // Loose fibers carry a negative radius. Their geometry is already bent.
    if (uv.z < 0) { displaced = positionOS; return; }
    float phase = FlaxPhase(uv, plies, lay, reverse).x;
    // Rounded ply shoulders meet at a much narrower root. The square root
    // stays above 0.2 so both the displacement and its gradient are finite.
    float valley = 0.5 - 0.5 * cos(FLAX_TAU * phase);
    float profile = (1.0 - sqrt(1.0 - 0.96 * valley)) * 1.25;
    displaced = positionOS - normalOS * (max(0.0, uv.z) * clamp(depth, 0.0, 0.24)
        * profile);
}

float FlaxFilter(float cycles)
{
#if defined(SHADER_STAGE_FRAGMENT)
    return 1.0 - smoothstep(0.17, 0.55, fwidth(cycles));
#else
    return 1.0;
#endif
}

// Continuous, periodic over the U seam. Filter before wrapping the coordinate.
float FlaxThread(float x)
{
    return sin(FLAX_TAU * x) * FlaxFilter(x);
}

// Elongated, irregular bundles of pale and dark fibers. Wrap the lattice
// indices around the tube, never the interpolated material distance.
float FlaxGrain(float2 p, float period)
{
    float2 cell = floor(p);
    float2 f = frac(p);
    float2 x = cell.xx + float2(0,1);
    x -= period * floor(x / period);
    float4 y = cell.yyyy + float4(0,0,1,1);
    float4 h = frac(x.xyxy * 0.1031 + y * 0.11369);
    h *= h + 33.33;
    h = frac(h * (h + 17.17));
    f = f*f*(3.0 - 2.0*f);
    float2 row = lerp(h.xz,h.yw,f.x);
    return (2.0 * lerp(row.x,row.y,f.y) - 1.0) * FlaxFilter(p.x * 0.5);
}

void FlaxSurface_float(float4 uv, float plies, float lay, float reverse, float4 flax,
    float relief, float fibers, float cavity, float gloss, float direction,
    out float3 albedo, out float3 normalTS, out float ao,
    out float smoothness, out float3 tangentTS, out float anisotropy)
{
    if (uv.z < 0)
    {
        // The ribbon carries a signed lateral coordinate in z and the
        // exposed fraction of the fiber in y. Round its two edges in light.
        float edge = uv.z + 2.0;
        albedo = saturate(flax.rgb * uv.x * lerp(0.75,1.15,uv.y));
        tangentTS = float3(1,0,0);
        normalTS = normalize(float3(0,edge*0.82,1));
        smoothness = saturate(gloss * 0.88 + 0.06 * uv.y);
        ao = lerp(0.66,1.0,uv.y);
        anisotropy = clamp(direction,-1.0,1.0);
        return;
    }
    float3 phase = FlaxPhase(uv, plies, lay, reverse);
    float visible = FlaxFilter(phase.x);
    float sine, cosine;
    sincos(FLAX_TAU * phase.x, sine, cosine);
    float t = 0.5 - 0.5 * cosine;
    float shoulder = sqrt(1.0 - 0.96 * t);
    float profile = (1.0 - shoulder) * 1.25;
    float groove = lerp(0.20, profile * profile, visible);
    float core = lerp(0.10, profile * profile * profile * profile, visible);
    // Gradient of the rounded cross-section in the helical frame.
    float2 across = float2(1.0, -phase.z);
    float slope = 0.101 * phase.y * sine / shoulder * visible * relief;

    // Fine yarns counter-twist slightly within a ply. Harmonics have integral
    // circumferential periods and drift with material, never with world space.
    float longCoord = uv.w / max(uv.z, 0.0001);
    float wander = 0.11 * sin(FLAX_TAU * (uv.x * 2.0 + longCoord * 0.091))
                 + 0.06 * sin(FLAX_TAU * (uv.x * 5.0 - longCoord * 0.133));
    // Counter-lay is relative to the pitch. Reversing the rope reverses
    // all three scales together, without changing the seam period.
    float counter = phase.z * 0.34;
    float strand = phase.x + longCoord * (counter * phase.y / FLAX_TAU);
    float lockPhase = strand * 5.0 + wander + 0.10 * sine * visible;
    float lockNoise = FlaxGrain(float2(lockPhase, longCoord * 0.34),phase.y * 5.0);
    float yarnPhase = lockPhase * 2.0 + 0.20 * lockNoise;
    float yarn = FlaxGrain(float2(yarnPhase, longCoord * 0.58),phase.y * 10.0);
    float filaments = FlaxGrain(float2(yarnPhase * 2.4 + 0.24 * yarn, longCoord * 1.6),phase.y * 24.0);
    // Short slivers in each tow catch the light and taper as they cross a
    // yarn boundary. This finer layer has its own material-space wander.
    float threadPhase = strand * 14.0 + wander * 1.4 + 0.32 * yarn;
    float streak = FlaxThread(threadPhase);
    float fleck = FlaxGrain(float2(strand * 34.0 - 2.2 * wander, longCoord * 1.88),phase.y * 34.0);
    float yarnLight = FlaxThread(lockPhase + 0.25);
    float yarnSlope = FlaxThread(lockPhase);
    float detail = fibers * (0.36 * yarnLight + 0.48 * lockNoise + 0.75 * yarn
        + 1.15 * filaments + 0.54 * streak + 0.90 * fleck);
    float2 fiberAcross = float2(1.0, -phase.z + counter);
    float micro = fibers * (0.15 * yarnSlope + 0.15 * FlaxThread(yarnPhase)
                + 0.17 * yarn + 0.32 * filaments + 0.14 * FlaxThread(threadPhase + 0.25)
                + 0.16 * fleck);
    float2 n = across * slope + fiberAcross * micro;
    normalTS = normalize(float3(n,1.0));

    // Orthogonalize the helical tangent after perturbing the normal.
    float3 thread = float3(-fiberAcross.y + wander * 0.31 + 0.10 * phase.z * cosine * visible, 1.0, 0.0);
    tangentTS = normalize(thread - dot(thread,normalTS)*normalTS);
    anisotropy = clamp(direction, -1.0, 1.0) * (1.0 - 0.54 * groove);
    ao = saturate(1.0 - cavity * (0.84 * groove + 0.36 * core));
    float dye = 0.085 * FlaxGrain(float2(phase.x, longCoord * 0.12),phase.y);
    float shade = 1.0 - cavity * (0.37 * groove + 0.29 * core);
    float3 straw = flax.rgb * (1.0 + float3(0.8,1.0,1.35) * dye);
    albedo = saturate(straw * (max(0.32,1.0 + 0.32 * detail) * shade));
    smoothness = clamp(gloss + 0.094 * detail - 0.135 * groove + 0.23 * dye,0.06,0.76);
}
#endif
