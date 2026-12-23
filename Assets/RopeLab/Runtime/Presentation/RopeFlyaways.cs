using System;
using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Rendering;
using static Unity.Mathematics.math;
using Vertex = Forest.Ropes.RopeFiberMesh.Vertex;

namespace Forest.Ropes
{
    // Short tapered ribbons rooted in material space. Neither the camera nor
    // the nearest simulation sample determines a fiber's identity.
    internal sealed class RopeFlyaways : IDisposable
    {
        const float Spacing = .00145f;
        const int Segments = 5, Stride = 2*(Segments+1);
        const int MaxFibers = 65535/Stride;
        readonly Mesh mesh;
        readonly MeshRenderer renderer;
        readonly Plane[] planes = new Plane[6];
        NativeArray<int> visible;
        NativeArray<Vertex> vertices;
        public int Count { get; private set; }

        [BurstCompile(CompileSynchronously = true)]
        struct Build : IJob
        {
            [ReadOnly] public NativeArray<Vertex> rings;
            [WriteOnly] public NativeArray<Vertex> output;
            [WriteOnly] public NativeArray<int> visible;
            public float4x4 sides;
            public int stride, count;
            public float3 eye, towardEye;
            public uint seed;
            public float amount, plies, lay, detail, widthScale;
            public bool ortho;

            public void Execute()
            {
                int k = 0, last = rings.Length-stride, written = 0;
                for (int i = 0; i < count; i++)
                {
                    var rng = Unity.Mathematics.Random.CreateFromIndex(seed+(uint)i);
                    float s = (i+rng.NextFloat(.05f,.95f))*Spacing;
                    while (k+stride < last && rings[k+stride].uv.w < s) k += stride;
                    var a = rings[k];
                    var b = rings[k+stride];
                    float f = saturate((s-a.uv.w)/max(1e-7f,b.uv.w-a.uv.w));
                    float radius = a.uv.z;
                    float3 center = lerp(a.position,b.position,f)-lerp(a.normal,b.normal,f)*radius;
                    // Reject only when even the longest tip is outside the crop.
                    // Keep i as the seed so panning cannot shuffle visible fibers.
                    if (any(mul(sides,new float4(center,1)) < -3*radius)) continue;
                    float3 up = normalizesafe(lerp(a.normal,b.normal,f),a.normal);
                    float3 side = normalizesafe(lerp(a.tangent.xyz,b.tangent.xyz,f),a.tangent.xyz);
                    float3 axis = normalizesafe(cross(up,side))*a.tangent.w;
                    // Invert FlaxPhase at a random crest, including the solver's spin.
                    float turn = (floor(rng.NextFloat()*plies)+rng.NextFloat(-.19f,.19f))/plies;
                    float angle = 2*PI*(turn+s/(2*radius*lay)-lerp(a.uv.x,b.uv.x,f));
                    sincos(angle,out float sn,out float cs);
                    float3 radial = up*cs+side*sn;
                    float3 around = side*cs-up*sn;
                    float3 view = ortho ? towardEye : normalizesafe(eye-center,towardEye);
                    // Keep a stable subset at normal viewing distance. Favor the
                    // silhouette, fading each curl independently as the view changes.
                    float facing = dot(radial,view);
                    float rim = 1-smoothstep(.14f,.78f,abs(facing));
                    float rank = rng.NextFloat();
                    float type = rng.NextFloat();
                    bool loop = type < .28f, longTip = type > .78f;
                    float density = lerp(.20f+.31f*rim+(longTip ? .24f : 0),1f,detail);
                    float fade = smoothstep(0,.15f,density-rank*.85f)
                        * smoothstep(-.85f,-.50f,facing);
                    if (fade <= 0) continue;
                    fade *= amount*saturate((rings[last].uv.w-s)/Spacing);
                    float span = longTip ? rng.NextFloat(1.18f,1.82f) : rng.NextFloat(.46f,1.12f);
                    float lift = longTip ? rng.NextFloat(.48f,.86f) : rng.NextFloat(.22f,.52f);
                    float curl = rng.NextFloat(-.24f,.24f);
                    float2 direction = normalize(float2(1,PI/lay*.68f+rng.NextFloat(-.44f,.44f)));
                    direction *= rng.NextBool() ? span : -span;
                    float shade = rng.NextFloat(.87f,1.46f);
                    float halfWidth = radius*rng.NextFloat(.017f,.029f)*widthScale;
                    for (int j = 0; j <= Segments; j++)
                    {
                        float t = j/(float)Segments;
                        float arch = 4*t*(1-t);
                        float height = loop ? arch : t+.32f*arch;
                        float rise = loop ? 4-8*t : 1+.32f*(4-8*t);
                        // Trace the cylinder itself, so even long wisps curve back
                        // around the rope instead of following a straight chord.
                        float arc = direction.y*t+curl*arch;
                        sincos(arc,out float u,out float vcos);
                        float3 outward = radial*vcos+around*u;
                        float distance = .925f+lift*height*fade;
                        float3 p = center+radius*(outward*distance+axis*(direction.x*t));
                        float3 tangent = normalize(axis*direction.x + outward*(lift*rise*fade)
                            +(around*vcos-radial*u)*(distance*(direction.y+curl*(4-8*t))));
                        float3 width = normalizesafe(cross(tangent,view),around)
                            * (halfWidth*fade*(1-.38f*t-.58f*t*t));
                        float3 n = normalizesafe(outward+.55f*view,outward);
                        var v = new Vertex {
                            position = p-width, normal = n,
                            tangent = new float4(normalizesafe(tangent-n*dot(n,tangent),tangent),1),
                            uv = new float4(shade,saturate(height),-1,s)
                        };
                        int index = written*Stride+j*2;
                        output[index] = v;
                        v.position = p+width;
                        v.uv.z = -3;
                        output[index+1] = v;
                    }
                    written++;
                }
                visible[0] = written;
            }
        }

        public RopeFlyaways(Transform parent)
        {
            var go = new GameObject("Flax • loose fibers") { layer = parent.gameObject.layer };
            go.transform.SetParent(parent,false);
            mesh = new Mesh { name = "Rope • loose fibers" };
            visible = new NativeArray<int>(1,Allocator.Persistent);
            mesh.MarkDynamic();
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            renderer = go.AddComponent<MeshRenderer>();
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.motionVectorGenerationMode = MotionVectorGenerationMode.Camera;
        }

        void Reserve(int count)
        {
            if (vertices.IsCreated && vertices.Length >= count*Stride) return;
            if (vertices.IsCreated) vertices.Dispose();
            Hide();
            int capacity = min(MaxFibers,((count+511)/512)*512);
            vertices = new NativeArray<Vertex>(capacity*Stride,Allocator.Persistent);
            mesh.Clear(false);
            mesh.SetVertexBufferParams(vertices.Length,
                new VertexAttributeDescriptor(VertexAttribute.Position),
                new VertexAttributeDescriptor(VertexAttribute.Normal),
                new VertexAttributeDescriptor(VertexAttribute.Tangent,dimension:4),
                new VertexAttributeDescriptor(VertexAttribute.TexCoord0,dimension:4));
            var indices = new ushort[capacity*Segments*6];
            int index = 0;
            for (int i = 0; i < capacity; i++)
            for (int j = 0; j < Segments; j++)
            {
                int a = i*Stride+j*2;
                indices[index++] = (ushort)a; indices[index++] = (ushort)(a+1); indices[index++] = (ushort)(a+2);
                indices[index++] = (ushort)(a+1); indices[index++] = (ushort)(a+3); indices[index++] = (ushort)(a+2);
            }
            mesh.SetIndices(indices,MeshTopology.Triangles,0,false);
        }

        public void Draw(NativeArray<Vertex> rings, int stride, Bounds bounds, Camera camera, Material material,
            float amount, uint seed, float diameterPixels)
        {
            int count = clamp((int)ceil(rings[rings.Length-stride].uv.w/Spacing),0,MaxFibers);
            if (count == 0) { Hide(); return; }
            Reserve(count);
            var local = renderer.transform.worldToLocalMatrix;
            GeometryUtility.CalculateFrustumPlanes(camera.nonJitteredProjectionMatrix *
                camera.worldToCameraMatrix * renderer.transform.localToWorldMatrix,planes);
            float4 Side(int i) => new float4(planes[i].normal,planes[i].distance);
            new Build {
                rings = rings, output = vertices, stride = stride, count = count,
                visible = visible, sides = transpose(new float4x4(Side(0),Side(1),Side(2),Side(3))),
                eye = local.MultiplyPoint3x4(camera.transform.position),
                towardEye = local.MultiplyVector(-camera.transform.forward).normalized,
                ortho = camera.orthographic, seed = seed, amount = saturate(amount),
                detail = smoothstep(12f,40f,diameterPixels),
                widthScale = clamp(40f/max(1f,diameterPixels),1f,5f),
                plies = clamp(round(material.GetFloat("_PlyCount")),2,5),
                lay = max(2.5f,material.GetFloat("_LayRatio")) * (material.GetFloat("_ReverseLay") >= .5f ? -1 : 1)
            }.Run();
            count = visible[0];
            if (count == 0) { Hide(); return; }
            mesh.SetVertexBufferData(vertices,0,0,count*Stride);
            // Exclude unused buffer capacity and reserve two radii on each side.
            bounds.Expand(4*rings[0].uv.z);
            if (Count != count)
                mesh.SetSubMesh(0,new SubMeshDescriptor(0,count*Segments*6) {
                    vertexCount = count*Stride, bounds = bounds
                },MeshUpdateFlags.DontRecalculateBounds);
            mesh.bounds = bounds;
            Count = count;
            if (renderer.sharedMaterial != material) renderer.sharedMaterial = material;
            renderer.enabled = true;
        }

        public void Hide()
        {
            if (Count > 0) renderer.enabled = false;
            Count = 0;
        }

        public void Dispose()
        {
            if (visible.IsCreated) visible.Dispose();
            if (vertices.IsCreated) vertices.Dispose();
            if (mesh) UnityEngine.Object.Destroy(mesh);
            if (renderer) UnityEngine.Object.Destroy(renderer.gameObject);
        }
    }
}
