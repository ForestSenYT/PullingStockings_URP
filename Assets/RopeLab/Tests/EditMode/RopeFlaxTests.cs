using System.Collections.Generic;
using NUnit.Framework;
using Unity.Collections;
using Unity.Mathematics;
using UnityEngine;

namespace Forest.Ropes.Tests
{
    public class RopeFlaxTests
    {
        [TestCase(RopeFinish.Fiber,1)]
        [TestCase(RopeFinish.Plies,2)]
        public void FiberFrameFollowsMaterialAndSpinAcrossTheSeam(RopeFinish finish, int steps)
        {
            var root = new GameObject("Flax sample");
            var tube = root.AddComponent<RopeTubeRenderer>();
            var filter = root.GetComponent<MeshFilter>();
            using var points = new NativeArray<float3>(new[] {
                float3.zero,new float3(0,0,.012f),new float3(0,0,.024f)
            },Allocator.TempJob);
            try
            {
                var s = new[] { .01f,.02f,.03f };
                var spin = new[] { 0f,math.PI*.5f,math.PI };
                tube.Finish = finish;
                tube.Render(points,.004f,.02f,Vector3.up,1,s,null,spin);
                var mesh = filter.sharedMesh;
                var uv = new List<Vector4>();
                mesh.GetUVs(0,uv);
                var v = mesh.vertices;
                var n = mesh.normals;
                var t = mesh.tangents;
                int stride = tube.sides+1;
                Assert.AreEqual(stride*(2*steps+1),v.Length);
                for (int ring = 0; ring <= 2*steps; ring++)
                {
                    int k = ring*stride, seam = k+tube.sides;
                    float f = ring/(float)steps;
                    Assert.AreEqual(v[k],v[seam]);
                    Assert.AreEqual(t[k],t[seam]);
                    Assert.AreEqual(1,uv[seam].x-uv[k].x,1e-6f);
                    Assert.AreEqual(-f*.25f,uv[k].x,1e-6f);
                    Assert.AreEqual((1+f)*.01f,uv[k].w,1e-6f);
                    Assert.AreEqual(uv[k].w,uv[k].y*tube.repeatLength,1e-6f);
                    Assert.AreEqual(.004f,uv[k].z);
                    for (int j = k; j <= seam; j++)
                    {
                        Assert.AreEqual(.004f,Vector3.Distance(v[j],Vector3.forward*(f*.012f)),1e-6f);
                        Assert.AreEqual(0,Vector3.Dot(n[j],t[j]),1e-6f);
                        var along = Vector3.Cross(n[j],t[j])*t[j].w;
                        Assert.Less(Vector3.Distance(along,Vector3.forward),1e-5f);
                    }
                }
                s[1] += .002f;
                tube.Render(points,.004f,.02f,Vector3.up,1,s);
                mesh.GetUVs(0,uv);
                Assert.AreEqual(0,uv[steps*stride].x);
                Assert.AreEqual(s[1],uv[steps*stride].w);
                CollectionAssert.AreEqual(v,mesh.vertices);
                tube.Finish = RopeFinish.Twill;
                tube.Render(points,.004f,.02f,Vector3.up,1,s);
                Assert.AreSame(mesh,filter.sharedMesh);
                Assert.AreEqual(3*stride,mesh.vertexCount);
                Assert.IsEmpty(mesh.tangents);
            }
            finally
            {
                tube.Clear();
                Object.DestroyImmediate(filter.sharedMesh);
                Object.DestroyImmediate(root);
            }
        }
    }
}
