using System;
using System.Runtime.InteropServices;
using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Rendering;

namespace Forest.Ropes
{
    // Only the display mesh is subdivided. Preserve the solver's chords, material
    // distances and unwrapped spin at every original sample, including the ends.
    internal sealed class RopeFiberMesh : IDisposable
    {
        [StructLayout(LayoutKind.Sequential)]
        internal struct Vertex
        {
            public float3 position, normal;
            public float4 tangent, uv;
        }

        [BurstCompile(CompileSynchronously = true)]
        struct Build : IJob
        {
            [ReadOnly] public NativeArray<float3> points;
            [ReadOnly] public NativeArray<float2> circle;
            [ReadOnly] public NativeArray<float> metres, twist;
            [WriteOnly] public NativeArray<Vertex> vertices;
            public float4x4 inverse, normalMatrix;
            public float3 axis;
            public float radius, invRepeat, handedness;
            public int steps;

            public void Execute()
            {
                int end = points.Length-1, sides = circle.Length-1;
                float3 previous = new float3(1,0,0);
                for (int i = 0; i <= end*steps; i++)
                {
                    int a = i/steps, b = math.min(a+1,end);
                    float t = (i%steps)/(float)steps;
                    float3 p = math.lerp(points[a],points[b],t);
                    float3 incoming = points[b]-points[math.max(0,a-1)];
                    float3 outgoing = points[math.min(end,b+1)]-points[a];
                    float3 along = math.normalizesafe(math.lerp(incoming,outgoing,t),previous);
                    previous = along;
                    float3 up = axis - along*math.dot(axis,along);
                    if (math.lengthsq(up) < 1e-8f)
                        up = math.cross(along, math.abs(along.y)<.9f ? new float3(0,1,0) : new float3(1,0,0));
                    up = math.normalize(up);
                    float3 side = math.cross(along,up);
                    float s = math.lerp(metres[a],metres[b],t);
                    float spin = math.lerp(twist[a],twist[b],t)/(2*math.PI);
                    for (int j = 0; j <= sides; j++)
                    {
                        float2 c = circle[j];
                        float3 radial = up*c.x+side*c.y;
                        float3 tangent = side*c.x-up*c.y;
                        vertices[i*(sides+1)+j] = new Vertex
                        {
                            position = math.transform(inverse,p+radial*radius),
                            normal = math.normalize(math.rotate(normalMatrix,radial)),
                            tangent = new float4(math.normalize(math.rotate(inverse,tangent)),handedness),
                            uv = new float4(j/(float)sides-spin,s*invRepeat,radius,s)
                        };
                    }
                }
            }
        }

        NativeArray<Vertex> vertices;
        internal NativeArray<Vertex> Rings => vertices;
        NativeArray<float2> circle;
        NativeArray<float> metres, twist;
        readonly int steps;

        public RopeFiberMesh(Mesh mesh, int samples, int sides, int subdivisions)
        {
            steps = subdivisions;
            int count = ((samples-1)*steps+1)*(sides+1);
            mesh.indexFormat = count > 65535 ? IndexFormat.UInt32 : IndexFormat.UInt16;
            mesh.SetVertexBufferParams(count,
                new VertexAttributeDescriptor(VertexAttribute.Position),
                new VertexAttributeDescriptor(VertexAttribute.Normal),
                new VertexAttributeDescriptor(VertexAttribute.Tangent,dimension:4),
                new VertexAttributeDescriptor(VertexAttribute.TexCoord0,dimension:4));
            vertices = new NativeArray<Vertex>(count,Allocator.Persistent,NativeArrayOptions.UninitializedMemory);
            metres = new NativeArray<float>(samples,Allocator.Persistent);
            twist = new NativeArray<float>(samples,Allocator.Persistent);
            circle = new NativeArray<float2>(sides+1,Allocator.Persistent);
            for (int j = 0; j < sides; j++)
            {
                float angle = j*(2*math.PI/sides);
                circle[j] = new float2(math.cos(angle),math.sin(angle));
            }
            circle[sides] = circle[0];
        }

        public void Draw(Mesh mesh, Transform transform, NativeArray<float3> points, Vector3 axis,
            float radius, float repeat, float[] distance, float[] angles)
        {
            metres.CopyFrom(distance);
            if (angles != null) twist.CopyFrom(angles);
            else for (int i = 0; i < twist.Length; i++) twist[i] = 0;
            var local = transform.worldToLocalMatrix;
            new Build
            {
                points = points, circle = circle, metres = metres, twist = twist, vertices = vertices,
                inverse = local, normalMatrix = transform.localToWorldMatrix.transpose,
                axis = axis, radius = radius, invRepeat = 1f/Mathf.Max(.001f,repeat),
                handedness = local.determinant < 0 ? -1 : 1, steps = steps
            }.Run();
            mesh.SetVertexBufferData(vertices,0,0,vertices.Length);
        }

        public void Dispose()
        {
            if (vertices.IsCreated) vertices.Dispose();
            if (circle.IsCreated) circle.Dispose();
            if (metres.IsCreated) metres.Dispose();
            if (twist.IsCreated) twist.Dispose();
        }
    }
}
