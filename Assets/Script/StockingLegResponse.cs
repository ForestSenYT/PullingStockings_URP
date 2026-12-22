using System;
using System.Collections.Generic;
using UnityEngine;

// Local soft-tissue display response. It leaves bones and existing blendshape drivers alone.
internal sealed class StockingLegResponse : IDisposable
{
    internal sealed class Topology
    {
        public readonly Mesh Source;
        public readonly HashSet<int>[] Neighbors;
        public readonly StockingDistanceQueue Queue=new StockingDistanceQueue();
        public readonly float[] Distances;
        public Topology(Mesh source,Vector3[] rest)
        {
            Source=source;
            Distances=new float[rest.Length];
        var neighbors=new HashSet<int>[rest.Length];for(int i=0;i<rest.Length;i++)neighbors[i]=new HashSet<int>();
        var tri=source.triangles;
        for(int t=0;t<tri.Length;t+=3)for(int j=0;j<3;j++){int a=tri[t+j],b=tri[t+(j+1)%3];neighbors[a].Add(b);neighbors[b].Add(a);}
        var seams=new Dictionary<Vector3,int>();
        for(int i=0;i<rest.Length;i++)if(seams.TryGetValue(rest[i],out int other)){neighbors[i].Add(other);neighbors[other].Add(i);}else seams[rest[i]]=i;
            Neighbors=neighbors;
        }
    }
    readonly SkinnedMeshRenderer renderer;
    readonly Mesh source,mesh;
    readonly Vector3[] rest,vertices;
    readonly Matrix4x4[] bind,boneMatrices;
    readonly Transform[] bones;
    readonly byte[] counts;
    readonly BoneWeight1[] weights;
    readonly int[] starts,active;
    readonly float[] influence;
    readonly Matrix4x4[] inverseMatrices;
    bool matricesValid;
    Vector3 lastOffset;
    public StockingLegResponse(SkinnedMeshRenderer renderer,Vector3 point,float radius,ref Topology topology)
    {
        this.renderer=renderer;source=renderer.sharedMesh;
        if(!source || !source.isReadable)throw new InvalidOperationException("腿部回弹需要身体网格开启 Read/Write。");
        mesh=UnityEngine.Object.Instantiate(source);mesh.name=source.name+"_SoftResponse";mesh.MarkDynamic();
        rest=mesh.vertices;vertices=(Vector3[])rest.Clone();bind=mesh.bindposes;bones=renderer.bones;boneMatrices=new Matrix4x4[bones.Length];
        using(var values=mesh.GetBonesPerVertex())counts=values.ToArray();
        using(var values=mesh.GetAllBoneWeights())weights=values.ToArray();
        starts=new int[rest.Length];int offset=0;for(int i=0;i<starts.Length;i++){starts[i]=offset;offset+=counts[i];}
        var baked=new Mesh();renderer.BakeMesh(baked,true);var world=baked.vertices;
        for(int i=0;i<world.Length;i++)world[i]=renderer.transform.TransformPoint(world[i]);
        if(Application.isPlaying)UnityEngine.Object.Destroy(baked);else UnityEngine.Object.DestroyImmediate(baked);
        if(topology==null || topology.Source!=source)topology=new Topology(source,rest);
        var neighbors=topology.Neighbors;
        int seed=0;for(int i=1;i<world.Length;i++)if((world[i]-point).sqrMagnitude<(world[seed]-point).sqrMagnitude)seed=i;
        var distances=topology.Distances;for(int i=0;i<rest.Length;i++)distances[i]=float.PositiveInfinity;
        distances[seed]=0;var queue=topology.Queue;queue.Clear();queue.Push(0,seed);
        while(queue.TryPop(out float current,out int vertex))
        {
            if(current!=distances[vertex])continue;
            foreach(int next in neighbors[vertex])
            {
                float distance=current+Vector3.Distance(world[vertex],world[next]);
                if(distance>=distances[next]||distance>radius)continue;
                distances[next]=distance;queue.Push(distance,next);
            }
        }
        influence=new float[rest.Length];var chosen=new List<int>();
        for(int i=0;i<rest.Length;i++)if(distances[i]<radius){float t=1-distances[i]/radius;influence[i]=t*t*(3-2*t);chosen.Add(i);}
        active=chosen.ToArray();renderer.sharedMesh=mesh;
        inverseMatrices=new Matrix4x4[active.Length];
    }
    Matrix4x4 Matrix(int vertex)
    {
        if(counts[vertex]==0)return renderer.transform.localToWorldMatrix;
        var matrix=new Matrix4x4();
        for(int j=0;j<counts[vertex];j++)
        {
            var weight=weights[starts[vertex]+j];if(weight.boneIndex>=bones.Length||weight.boneIndex>=bind.Length||!bones[weight.boneIndex])continue;
            var bone=boneMatrices[weight.boneIndex];
            for(int k=0;k<16;k++)matrix[k]+=bone[k]*weight.weight;
        }
        return matrix;
    }
    static readonly Unity.Profiling.ProfilerMarker StockingTissueMarker = new Unity.Profiling.ProfilerMarker("Stocking.Tissue");
    public void Apply(Vector3 offset)
    {
        using var perfScope = StockingTissueMarker.Auto();
        if(!renderer || !mesh)return;
        bool changed=!matricesValid;
        for(int i=0;i<boneMatrices.Length;i++)
        {
            var next=i<bind.Length && bones[i] ? bones[i].localToWorldMatrix*bind[i] : Matrix4x4.identity;
            if(!boneMatrices[i].Equals(next))changed=true;
            boneMatrices[i]=next;
        }
        // Unweighted vertices use the renderer transform instead of bone matrices.
        var root=renderer.transform.localToWorldMatrix;
        if(!cachedRoot.Equals(root))changed=true;cachedRoot=root;
        if(!changed && lastOffset.Equals(offset))return;
        for(int i=0;i<active.Length;i++)
        {
            int vertex=active[i];if(changed)inverseMatrices[i]=Matrix(vertex).inverse;
            vertices[vertex]=rest[vertex]+inverseMatrices[i].MultiplyVector(offset*influence[vertex]);
        }
        matricesValid=true;lastOffset=offset;
        mesh.vertices=vertices;mesh.RecalculateNormals();mesh.RecalculateBounds();
    }
    Matrix4x4 cachedRoot;

    public void Dispose()
    {
        if(renderer && renderer.sharedMesh==mesh)renderer.sharedMesh=source;
        if(mesh){if(Application.isPlaying)UnityEngine.Object.Destroy(mesh);else UnityEngine.Object.DestroyImmediate(mesh);}
    }
}
