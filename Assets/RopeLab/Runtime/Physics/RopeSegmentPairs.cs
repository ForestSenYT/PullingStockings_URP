using Unity.Collections;
using Unity.Mathematics;
using static Unity.Mathematics.math;

namespace Forest.Ropes
{
    // Vertex IDs are also the IDs of their outgoing edges. No edge at an open end.
    internal struct RopeLink
    {
        public int prior, next, strand;
        public float radius, weight, arc, length, perimeter;
        public float2 friction;
    }

    // Reused by the single-writer contact job. Each edge queries only older
    // edges; a query stamp deduplicates both repeated cells and hash aliases.
    internal struct RopeSegmentPairs
    {
        struct Box { public float3 lo, hi; }
        NativeArray<Box> bounds;
        NativeArray<int> heads, stamp;
        NativeList<int2> entries;
        NativeList<int> oversized;
        public NativeList<int2> pairs;
        public int LongCount => oversized.Length;

        public RopeSegmentPairs(int n)
        {
            bounds = new NativeArray<Box>(n,Allocator.Persistent);
            heads = new NativeArray<int>(ceilpow2(8*n),Allocator.Persistent);
            stamp = new NativeArray<int>(n,Allocator.Persistent);
            entries = new NativeList<int2>(12*n,Allocator.Persistent);
            oversized = new NativeList<int>(n,Allocator.Persistent);
            pairs = new NativeList<int2>(12*n,Allocator.Persistent);
        }

        public void Dispose()
        {
            bounds.Dispose();
            heads.Dispose();
            stamp.Dispose();
            entries.Dispose();
            oversized.Dispose();
            pairs.Dispose();
        }

        public void Build(NativeArray<RopeLink> links, NativeArray<float3> start,
            NativeArray<float3> x, float cellWidth, float margin)
        {
            for (int i = 0; i < heads.Length; i++) heads[i] = -1;
            for (int i = 0; i < stamp.Length; i++) stamp[i] = -1;
            entries.Clear();
            pairs.Clear();
            oversized.Clear();
            for (int i = 0; i < links.Length; i++)
            {
                var edge = links[i];
                int j = edge.next;
                if (j < 0) continue;
                float padding = edge.radius+margin;
                var box = new Box {
                    lo = min(min(start[i],start[j]),min(x[i],x[j]))-padding,
                    hi = max(max(start[i],start[j]),max(x[i],x[j]))+padding
                };
                bounds[i] = box;
                int3 a = (int3)floor(box.lo/cellWidth), b = (int3)floor(box.hi/cellWidth);
                float3 size = floor(box.hi/cellWidth)-floor(box.lo/cellWidth)+1;
                // Sweeps covering many cells use an exact scan, never a truncated grid.
                if (size.x*size.y*size.z > 96 || any(abs(box.hi/cellWidth) > 1e8f) ||
                    any(abs(box.lo/cellWidth) > 1e8f))
                {
                    for (int k = 0; k < i; k++)
                        if (links[k].next >= 0) AddIfOverlapping(k,i,box,links);
                    oversized.Add(i);
                    continue;
                }
                for (int k = 0; k < oversized.Length; k++)
                    AddIfOverlapping(oversized[k],i,box,links);
                for (int z = a.z; z <= b.z; z++)
                for (int y = a.y; y <= b.y; y++)
                for (int u = a.x; u <= b.x; u++)
                {
                    int slot = (int)hash(int3(u,y,z)) & (heads.Length-1);
                    int first = heads[slot];
                    for (int pos = first; pos >= 0; pos = entries[pos].y)
                    {
                        int k = entries[pos].x;
                        if (k == i || stamp[k] == i) continue;
                        stamp[k] = i;
                        AddIfOverlapping(k,i,box,links);
                    }
                    heads[slot] = entries.Length;
                    entries.Add(int2(i,first));
                }
            }
        }

        void AddIfOverlapping(int k, int i, Box box, NativeArray<RopeLink> links)
        {
            var other = bounds[k];
            if (any(other.hi < box.lo) || any(other.lo > box.hi)) return;
            var a = links[k];
            var b = links[i];
            if (a.next == i || b.next == k) return;
            pairs.Add(int2(k,i));
        }
    }
}
