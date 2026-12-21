using System;
using System.Collections.Generic;
using UnityEngine;

// Tracks the actual projected silhouette of the deformed patch, independently
// of its interpolated shading normals. All data belongs to runtime materials.
internal sealed class StockingPullPearlEdges
{
    const int Capacity=64;
    const int GridSize=32;
    const float CoverPadding=.0002f;
    struct Edge { public int a,b,t0,t1; }
    struct Segment { public int a,b; public Segment(int a,int b){this.a=a;this.b=b;} }
    readonly int[] triangles;
    readonly List<Edge> edges=new List<Edge>(), candidates=new List<Edge>();
    readonly List<Segment> segments=new List<Segment>();
    readonly Comparison<Segment> segmentLengthComparison;
    float sortingAspect;
    readonly List<int> contourVertices=new List<int>();
    readonly HashSet<int> occluderFaces=new HashSet<int>();
    readonly List<int>[] faceGrid=new List<int>[GridSize*GridSize];
    readonly Vector4[] faceBounds;
    readonly float[] inverseArea;
    Vector2 gridOrigin,gridScale;
    readonly Vector3[] world,viewport;
    readonly int[] vertexStamp,faceStamp,degree,first,second;
    readonly bool[] facing;
    readonly Vector4[] packed=new Vector4[Capacity];
    readonly List<Material> materials=new List<Material>();
    readonly Material[] sourceMaterials;
    readonly SkinnedMeshRenderer renderer;
    int stamp;
    bool contourCached;
    int cachedSurfaceVersion,cachedCount;
    Camera cachedCamera;
    Matrix4x4 cachedView,cachedProjection;
    Vector4 cachedRect;
    static readonly int EdgesId=Shader.PropertyToID("_StockingPullEdges");
    static readonly int CountId=Shader.PropertyToID("_StockingPullEdgeCount");
    static readonly int RectId=Shader.PropertyToID("_StockingPullEdgeRect");
    static readonly int FadeId=Shader.PropertyToID("_StockingPullEdgeFade");

    public StockingPullPearlEdges(Mesh mesh, SkinnedMeshRenderer renderer, Material[] originals)
    {
        segmentLengthComparison=CompareSegmentLength;
        this.renderer=renderer;sourceMaterials=originals;triangles=mesh.triangles;
        var rest=mesh.vertices;int count=rest.Length;
        world=new Vector3[count];viewport=new Vector3[count];vertexStamp=new int[count];
        degree=new int[count];first=new int[count];second=new int[count];
        faceStamp=new int[triangles.Length/3];facing=new bool[faceStamp.Length];
        faceBounds=new Vector4[faceStamp.Length];inverseArea=new float[faceStamp.Length];
        for(int i=0;i<faceGrid.Length;i++)faceGrid[i]=new List<int>();
        // Weld UV seams for silhouette adjacency without changing the mesh itself.
        var weld=new Dictionary<Vector3,int>();var canonical=new int[count];
        for(int i=0;i<count;i++)
        {if(!weld.TryGetValue(rest[i],out int v)){v=i;weld.Add(rest[i],v);}canonical[i]=v;}
        var lookup=new Dictionary<ulong,int>();
        for(int t=0;t<triangles.Length;t+=3)for(int j=0;j<3;j++)
        {
            int a=canonical[triangles[t+j]],b=canonical[triangles[t+(j+1)%3]];
            if(a==b)continue;if(a>b){int swap=a;a=b;b=swap;}
            ulong key=((ulong)(uint)a<<32)|(uint)b;
            if(lookup.TryGetValue(key,out int e))
            {var edge=edges[e];edge.t1=t/3;edges[e]=edge;}
            else{lookup.Add(key,edges.Count);edges.Add(new Edge{a=a,b=b,t0=t/3,t1=-1});}
        }
    }
    public void Configure(float[] influence)
    {
        contourCached=false;
        candidates.Clear();occluderFaces.Clear();
        foreach(int v in contourVertices)degree[v]=0;
        contourVertices.Clear();
        foreach(var e in edges)
            if(Mathf.Max(influence[e.a],influence[e.b])>.002f)
            {
                candidates.Add(e);occluderFaces.Add(e.t0);if(e.t1>=0)occluderFaces.Add(e.t1);
                if(degree[e.a]++==0)contourVertices.Add(e.a);
                if(degree[e.b]++==0)contourVertices.Add(e.b);
            }
    }
    void Sample(int v,Camera camera,Func<int,Vector3> position)
    {
        if(vertexStamp[v]==stamp)return;
        vertexStamp[v]=stamp;world[v]=position(v);viewport[v]=camera.WorldToViewportPoint(world[v]);
    }
    bool Facing(int t,Camera camera,Func<int,Vector3> position)
    {
        if(faceStamp[t]==stamp)return facing[t];
        int k=t*3,a=triangles[k],b=triangles[k+1],c=triangles[k+2];
        Sample(a,camera,position);Sample(b,camera,position);Sample(c,camera,position);
        Vector3 view=camera.orthographic ? -camera.transform.forward : camera.transform.position-world[a];
        facing[t]=Vector3.Dot(Vector3.Cross(world[b]-world[a],world[c]-world[a]),view)>=0;
        faceStamp[t]=stamp;return facing[t];
    }
    int GridX(float x)=>Mathf.Clamp((int)((x-gridOrigin.x)*gridScale.x),0,GridSize-1);
    int GridY(float y)=>Mathf.Clamp((int)((y-gridOrigin.y)*gridScale.y),0,GridSize-1);
    static readonly Unity.Profiling.ProfilerMarker StockingEdgeGridMarker = new Unity.Profiling.ProfilerMarker("Stocking.EdgeGrid");
    void BuildOcclusionGrid(Camera camera,Func<int,Vector3> position)
    {
        using var perfScope = StockingEdgeGridMarker.Auto();
        foreach(var cell in faceGrid)cell.Clear();
        Vector2 min=Vector2.one*float.PositiveInfinity,max=Vector2.one*float.NegativeInfinity;
        foreach(int t in occluderFaces)
        {
            Facing(t,camera,position);
            int k=t*3;var a=viewport[triangles[k]];var b=viewport[triangles[k+1]];var c=viewport[triangles[k+2]];
            inverseArea[t]=0;
            if(a.z<=camera.nearClipPlane||b.z<=camera.nearClipPlane||c.z<=camera.nearClipPlane)continue;
            float area=(b.x-a.x)*(c.y-a.y)-(b.y-a.y)*(c.x-a.x);
            if(Mathf.Abs(area)<1e-12f)continue;
            inverseArea[t]=1/area;
            var rect=new Vector4(Mathf.Min(a.x,Mathf.Min(b.x,c.x))-CoverPadding,
                Mathf.Min(a.y,Mathf.Min(b.y,c.y))-CoverPadding,
                Mathf.Max(a.x,Mathf.Max(b.x,c.x))+CoverPadding,
                Mathf.Max(a.y,Mathf.Max(b.y,c.y))+CoverPadding);
            faceBounds[t]=rect;min=Vector2.Min(min,new Vector2(rect.x,rect.y));max=Vector2.Max(max,new Vector2(rect.z,rect.w));
        }
        if(float.IsInfinity(min.x))return;
        gridOrigin=min;gridScale=new Vector2(GridSize/Mathf.Max(max.x-min.x,1e-6f),GridSize/Mathf.Max(max.y-min.y,1e-6f));
        foreach(int t in occluderFaces)
        {
            if(inverseArea[t]==0)continue;
            var rect=faceBounds[t];int x1=GridX(rect.z),y1=GridY(rect.w);
            for(int y=GridY(rect.y);y<=y1;y++)for(int x=GridX(rect.x);x<=x1;x++)faceGrid[y*GridSize+x].Add(t);
        }
    }
    bool Occluded(int u,int v,Camera camera)
    {
        Vector3 p=camera.WorldToViewportPoint((world[u]+world[v])*.5f);
        Vector2 edge=(Vector2)(viewport[v]-viewport[u]);
        Vector2 side=new Vector2(-edge.y,edge.x).normalized*.0001f;
        bool coveredLeft=false,coveredRight=false;
        foreach(int t in faceGrid[GridY(p.y)*GridSize+GridX(p.x)])
        {
            var bounds=faceBounds[t];
            if(p.x<bounds.x||p.x>bounds.z||p.y<bounds.y||p.y>bounds.w)continue;
            int k=t*3,ia=triangles[k],ib=triangles[k+1],ic=triangles[k+2];
            Vector3 a=viewport[ia],b=viewport[ib],c=viewport[ic];
            float inv=inverseArea[t];
            float wb=((p.x-a.x)*(c.y-a.y)-(p.y-a.y)*(c.x-a.x))*inv;
            float wc=((b.x-a.x)*(p.y-a.y)-(b.y-a.y)*(p.x-a.x))*inv;float wa=1-wb-wc;
            float db=(side.x*(c.y-a.y)-side.y*(c.x-a.x))*inv;
            float dc=((b.x-a.x)*side.y-(b.y-a.y)*side.x)*inv;
            coveredLeft|=wa-db-dc>=0&&wb+db>=0&&wc+dc>=0;
            coveredRight|=wa+db+dc>=0&&wb-db>=0&&wc-dc>=0;
            if(coveredLeft&&coveredRight)return true; // An internal fold, not the outer outline.
            if(wa<0||wb<0||wc<0)continue;
            float depth=camera.orthographic ? wa*a.z+wb*b.z+wc*c.z : 1f/(wa/a.z+wb/b.z+wc/c.z);
            if(depth<p.z-.001f)return true;
        }
        return false;
    }
    Vector2 Point(int v,float aspect)=>new Vector2(viewport[v].x*aspect,viewport[v].y);
    int CompareSegmentLength(Segment a,Segment b)=>(Point(b.a,sortingAspect)-Point(b.b,sortingAspect)).sqrMagnitude
        .CompareTo((Point(a.a,sortingAspect)-Point(a.b,sortingAspect)).sqrMagnitude);
    static float DistanceSquared(Vector2 p,Vector2 a,Vector2 b)
    {var d=b-a;float t=Mathf.Clamp01(Vector2.Dot(p-a,d)/Mathf.Max(d.sqrMagnitude,1e-12f));return (p-a-d*t).sqrMagnitude;}
    void Simplify(float aspect,float tolerance)
    {
        // Merge connected, almost-collinear contour edges; retain curved arc ends and tips.
        bool changed=true;int passes=0;
        while(changed && passes++<16)
        {
            changed=false;foreach(int v in contourVertices)degree[v]=0;
            for(int i=0;i<segments.Count;i++)
            {
                var e=segments[i];if(e.a<0)continue;
                if(degree[e.a]++==0)first[e.a]=i;else second[e.a]=i;
                if(degree[e.b]++==0)first[e.b]=i;else second[e.b]=i;
            }
            foreach(int v in contourVertices)if(degree[v]==2)
            {
                int i=first[v],j=second[v];var a=segments[i];var b=segments[j];
                if(a.a<0||b.a<0 || (a.a!=v&&a.b!=v) || (b.a!=v&&b.b!=v))continue;
                int u=a.a==v?a.b:a.a,w=b.a==v?b.b:b.a;if(u==w)continue;
                if(DistanceSquared(Point(v,aspect),Point(u,aspect),Point(w,aspect))>tolerance*tolerance)continue;
                segments[i]=new Segment(u,w);segments[j]=new Segment(-1,-1);changed=true;
            }
            segments.RemoveAll(e=>e.a<0);
        }
    }
    static readonly Unity.Profiling.ProfilerMarker StockingPearlEdgesMarker = new Unity.Profiling.ProfilerMarker("Stocking.PearlEdges");
    public void Update(Camera camera,Func<int,Vector3> position,float pullDistance,int surfaceVersion)
    {
        using var perfScope = StockingPearlEdgesMarker.Auto();
        if(!camera||pullDistance<.0002f||candidates.Count==0){Clear();return;}
        var view=camera.worldToCameraMatrix;var projection=camera.projectionMatrix;
        if(contourCached&&cachedCamera==camera&&cachedSurfaceVersion==surfaceVersion
            &&cachedView.Equals(view)&&cachedProjection.Equals(projection))
        {Bind(cachedCount,cachedRect,Mathf.SmoothStep(0,1,pullDistance/.015f));return;}
        if(++stamp==int.MaxValue){Array.Clear(vertexStamp,0,vertexStamp.Length);Array.Clear(faceStamp,0,faceStamp.Length);stamp=1;}
        segments.Clear();float aspect=camera.aspect;
        BuildOcclusionGrid(camera,position);
        foreach(var e in candidates)
        {
            bool front=Facing(e.t0,camera,position);
            if(e.t1>=0 && front==Facing(e.t1,camera,position))continue;
            if(e.t1<0&&!front)continue;
            Sample(e.a,camera,position);Sample(e.b,camera,position);
            if(viewport[e.a].z<=camera.nearClipPlane||viewport[e.b].z<=camera.nearClipPlane)continue;
            // Interior/back folds must not be painted onto the front fabric as a bright ridge.
            if(Occluded(e.a,e.b,camera))continue;
            segments.Add(new Segment(e.a,e.b));
        }
        float tolerance=.0007f;
        do{Simplify(aspect,tolerance);tolerance*=2;}while(segments.Count>Capacity&&tolerance<.025f);
        if(segments.Count>Capacity)
        {sortingAspect=aspect;segments.Sort(segmentLengthComparison);segments.RemoveRange(Capacity,segments.Count-Capacity);}
        Vector2 min=Vector2.one*float.PositiveInfinity,max=Vector2.one*float.NegativeInfinity;
        for(int i=0;i<segments.Count;i++)
        {
            Vector2 a=Point(segments[i].a,aspect),b=Point(segments[i].b,aspect);
            packed[i]=new Vector4(a.x,a.y,b.x,b.y);min=Vector2.Min(min,Vector2.Min(a,b));max=Vector2.Max(max,Vector2.Max(a,b));
        }
        cachedRect=new Vector4(min.x,min.y,max.x,max.y);cachedCount=segments.Count;
        cachedCamera=camera;cachedView=view;cachedProjection=projection;cachedSurfaceVersion=surfaceVersion;contourCached=true;
        Bind(cachedCount,cachedRect,Mathf.SmoothStep(0,1,pullDistance/.015f));
    }
    void Bind(int count,Vector4 rect,float fade)
    {
        if(!renderer)return;renderer.GetSharedMaterials(materials);
        foreach(var material in materials)
        {
            if(!material)continue;bool original=false;
            foreach(var source in sourceMaterials)if(material==source){original=true;break;}
            if(original)continue; // Never write per-pull state into a material asset.
            material.SetFloat(CountId,count);material.SetFloat(FadeId,fade);
            if(count>0){material.SetVectorArray(EdgesId,packed);material.SetVector(RectId,rect);}
        }
    }
    public void Clear(){contourCached=false;Bind(0,Vector4.zero,0);}
}
