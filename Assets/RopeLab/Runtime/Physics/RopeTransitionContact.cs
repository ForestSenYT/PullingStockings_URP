using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;
using static Unity.Mathematics.math;

namespace Forest.Ropes
{
    // The splice leaves the periodic solver lanes, most of all at the two
    // free ends. Test those actual segments before measuring material strain.
    [BurstCompile(CompileSynchronously = true)]
    public struct RopeTransitionContact : IJob
    {
        [ReadOnly] public NativeArray<float3> band;
        public NativeArray<float3> ties;
        public NativeList<int> candidates;
        public float3 axis;
        public float clearance;
        public int samples, ramp;

        public void Execute()
        {
            float3 low = ties[0], high = ties[0];
            for (int i = 1; i < ties.Length; i++)
            {
                low = min(low,ties[i]);
                high = max(high,ties[i]);
            }
            float3 centre = (low+high)*.5f;
            low -= 2*clearance;
            high += 2*clearance;
            candidates.Clear();
            for (int i = 0; i < band.Length-1; i++)
                if (all(max(band[i],band[i+1]) >= low) && all(min(band[i],band[i+1]) <= high))
                    candidates.Add(i);

            for (int pass = 0; pass < 4; pass++)
            {
                bool changed = false;
                for (int j = 0; j < ties.Length-1; j++)
                {
                    int i = (pass&1) == 0 ? j : ties.Length-2-j;
                    int phase = i%samples;
                    if (phase >= ramp && phase < samples-ramp) continue;
                    for (int k = 0; k < candidates.Length; k++)
                    {
                        int a = candidates[k];
                        float3 p = ties[i], q = ties[i+1], r = band[a], s = band[a+1];
                        if (any(max(r,s)+clearance < min(p,q)) || any(max(p,q)+clearance < min(r,s))) continue;
                        float2 uv = RopeSolver.Closest(p,q,r,s);
                        float3 point = lerp(p,q,uv.x);
                        float3 delta = point-lerp(r,s,uv.y);
                        if (lengthsq(delta) >= clearance*clearance) continue;
                        // Stay in the current lateral lane. Remove the component
                        // already separated on that axis from the required gap.
                        float lateral = dot(delta,axis);
                        float3 normal = delta-lateral*axis;
                        float3 radial = point-centre;
                        float3 fallback = normalizesafe(radial-axis*dot(radial,axis));
                        float depth = sqrt(max(0,clearance*clearance-lateral*lateral))-length(normal);
                        if (depth < 1e-6f) continue;
                        float3 d = normalizesafe(normal,fallback)*depth;
                        // A smooth compact correction keeps the end from kinking.
                        for (int h = max(0,i-4); h <= min(ties.Length-1,i+5); h++)
                            ties[h] += d*(1-smoothstep(0,5,abs(h-i-uv.x)));
                        changed = true;
                    }
                }
                if (!changed) break;
            }
        }
    }
}
