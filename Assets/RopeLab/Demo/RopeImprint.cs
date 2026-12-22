#if UNITY_EDITOR
using System;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Forest.RopeLab
{
    // Each row is sampled at its own height on the posed stocking. +Z runs down the leg.
    sealed class RopeSection
    {
        public const int Samples = 80;
        public readonly Transform Bone;
        public readonly Matrix4x4 ToBand;
        public readonly Vector3 Other;
        public readonly int Rows;
        public readonly float Pitch;
        public readonly Vector3[] Relaxed, Pressed;
        readonly Vector3 localCenter;
        readonly Quaternion localFrame;
        public Vector3 Center => Bone.TransformPoint(localCenter);
        public Quaternion Frame => Bone.rotation * localFrame;
        public float HalfSpan => (Rows-1)*Pitch*.5f;
        // One spare profile on either side lets the outer strands slide over the shoulders.
        public int Padding => Rows > 1 ? 1 : 0;

        public RopeSection(Transform bone, Vector3 center, Vector3 axis, Vector3 other, Vector3 radial,
            int rows = 1, float pitch = 0)
        {
            Bone = bone;
            localCenter = bone.InverseTransformPoint(center);
            var frame = Quaternion.LookRotation(axis, Vector3.Cross(axis,radial));
            localFrame = Quaternion.Inverse(bone.rotation)*frame;
            ToBand = Matrix4x4.TRS(center,frame,Vector3.one).inverse;
            Other = ToBand.MultiplyPoint3x4(other);
            Rows = rows;
            Pitch = pitch;
            Relaxed = new Vector3[Samples*(rows+2*Padding)];
            Pressed = new Vector3[Relaxed.Length];
        }

        public Vector3 Surface(int row, int sample, float pressure)
        {
            int i = (row+Padding)*Samples + (sample+Samples)%Samples;
            return Vector3.Lerp(Relaxed[i],Pressed[i],pressure);
        }
    }

    // One temporary blend shape, built in the posed leg's cross-section frame (+Z along the bone).
    // Original topology, UVs, material slots and the indices of existing shapes stay intact.
    sealed class RopeImprint : IDisposable
    {
        readonly SkinnedMeshRenderer target;
        readonly Mesh source, copy;
        readonly int index;
        public bool Valid => target && source && target.sharedMesh == copy;

        public RopeImprint(SkinnedMeshRenderer renderer, float width, bool cloth, params RopeSection[] sections)
        {
            target = renderer;
            source = renderer.sharedMesh;
            if (!source || !source.isReadable) throw new InvalidOperationException("Rope Lab 需要可读的蒙皮网格。");
            index = source.blendShapeCount;
            var baked = new Mesh();
            Vector3[] posed;
            try
            {
                renderer.BakeMesh(baked);
                posed = baked.vertices;
            }
            finally { Object.Destroy(baked); }
            var triangles = cloth ? source.triangles : null;
            var bones = renderer.bones;
            var bind = source.bindposes;
            var matrices = new Matrix4x4[bind.Length];
            using var counts = source.GetBonesPerVertex();
            using var weights = source.GetAllBoneWeights();
            var normals = source.normals;
            var points = new Vector3[posed.Length];
            var offsets = new Vector3[posed.Length];
            var normalOffsets = new Vector3[posed.Length];
            foreach (var section in sections) ApplySection(section);
            copy = Object.Instantiate(source);
            try
            {
                copy.name = source.name + " • Rope Lab";
                copy.AddBlendShapeFrame("RopeLab_Pressure", 100, offsets, normalOffsets, null);
                Swap(copy);
            }
            catch { Dispose(); throw; }

            // Both legs share one renderer and one shape. Always sample from the original pose.
            void ApplySection(RopeSection section)
            {
                var toBand = section.ToBand * renderer.localToWorldMatrix;
                for (int i = 0; i < points.Length; i++) points[i] = toBand.MultiplyPoint3x4(posed[i]);
                if (cloth) SliceRows(points,triangles,section,section.Relaxed);
                for (int i = 0; i < bind.Length; i++)
                    matrices[i] = i < bones.Length && bones[i] ? section.ToBand * bones[i].localToWorldMatrix * bind[i] : toBand;
                Displace(section,width,cloth,points,normals,offsets,normalOffsets,toBand,matrices,counts,weights);
                if (cloth) SliceRows(points,triangles,section,section.Pressed);
            }
        }

        static void Displace(RopeSection section, float width, bool cloth, Vector3[] points, Vector3[] normals,
            Vector3[] offsets, Vector3[] normalOffsets, Matrix4x4 toBand, Matrix4x4[] matrices,
            Unity.Collections.NativeArray<byte> counts, Unity.Collections.NativeArray<BoneWeight1> weights)
        {
            int affected = 0;
            for (int i = 0, start = 0; i < points.Length; start += counts[i], i++)
            {
                Vector3 p = points[i];
                if (Mathf.Abs(p.z) > section.HalfSpan + .046f*width || p.sqrMagnitude > .15f*.15f ||
                    p.sqrMagnitude >= (p-section.Other).sqrMagnitude) continue;
                Vector3 radial = new Vector3(p.x, p.y, 0).normalized;
                // The inside sector opens into a bridge. There is no pressure across the air gap.
                float contact = section.Rows == 1 ? 1 : 1-Mathf.SmoothStep(0,1,Mathf.InverseLerp(.68f,.91f,radial.x));
                float height = contact * Profile(p.z,width,cloth,section);
                if (height == 0) continue;
                var skin = counts[i] == 0 ? toBand : new Matrix4x4();
                for (int j = 0; j < counts[i]; j++)
                {
                    var w = weights[start+j];
                    var matrix = matrices[w.boneIndex];
                    for (int k = 0; k < 16; k++) skin[k] += matrix[k] * w.weight;
                }
                Vector3 direction = skin.inverse.MultiplyVector(radial);
                offsets[i] = direction * height;
                // Inverse transpose of the local radial displacement gradient, in bind space.
                float slope = contact * (Profile(p.z+.001f,width,cloth,section)-Profile(p.z-.001f,width,cloth,section)) / .002f;
                Vector3 n = normals[i];
                Vector3 gradient = skin.transpose.MultiplyVector(Vector3.forward);
                normalOffsets[i] = (n - gradient * (slope * Vector3.Dot(n,direction))).normalized - n;
                points[i] += radial * height;
                affected++;
            }
            if (affected == 0) throw new InvalidOperationException("Rope Lab 未找到受压区域。");
        }

        // A broader seat on the coarser inner mesh keeps the outer crease clear of the skin.
        static float Profile(float z, float width, bool cloth, RopeSection section)
        {
            // Use one bounded envelope for the bundle. Only its two outer edges have shoulders.
            float scale = section.Rows == 1 ? 1 : section.Pitch / .012f;
            float d = Mathf.Max(0,Mathf.Abs(z)-section.HalfSpan)/width;
            if (!cloth) return scale*Mathf.SmoothStep(-.0075f, 0, Mathf.InverseLerp(.016f,.046f,d));
            d /= scale;
            if (d < .021f) return scale*Mathf.SmoothStep(-LegRopeLoop.MaxDepth, .0014f, Mathf.InverseLerp(.004f,.021f,d));
            return scale*Mathf.SmoothStep(.0014f, 0, Mathf.InverseLerp(.021f,.039f,d));
        }

        static void SliceRows(Vector3[] points, int[] triangles, RopeSection section, Vector3[] output)
        {
            for (int row = -section.Padding; row < section.Rows+section.Padding; row++)
                Slice(points,triangles,output,(row+section.Padding)*RopeSection.Samples,row*section.Pitch-section.HalfSpan);
        }

        // Intersect triangles with z=height. For each spoke the first positive hit belongs to this leg.
        static void Slice(Vector3[] vertices, int[] triangles, Vector3[] ring, int start, float height)
        {
            const int count = RopeSection.Samples;
            var rays = new Vector2[count];
            for (int i = 0; i < count; i++)
            {
                float a = i * (2*Mathf.PI / count);
                rays[i] = new Vector2(Mathf.Cos(a),Mathf.Sin(a));
            }
            for (int t = 0; t < triangles.Length; t += 3)
            {
                Vector3 a = vertices[triangles[t]], b = vertices[triangles[t+1]], c = vertices[triangles[t+2]];
                a.z -= height;
                b.z -= height;
                c.z -= height;
                if ((a.z < 0) == (b.z < 0) && (b.z < 0) == (c.z < 0)) continue;
                // Put the isolated vertex first so both edges incident to it cross the plane.
                if ((a.z < 0) == (b.z < 0)) (a,c) = (c,a);
                else if ((a.z < 0) == (c.z < 0)) (a,b) = (b,a);
                Vector2 p = a + (b-a)*(a.z/(a.z-b.z));
                Vector2 q = a + (c-a)*(a.z/(a.z-c.z));
                Vector2 edge = q-p;
                for (int i = 0; i < rays.Length; i++)
                {
                    Vector2 ray = rays[i];
                    float det = Cross(ray,edge);
                    if (Mathf.Abs(det) < 1e-9f) continue;
                    float u = Cross(p,ray)/det;
                    if (u < -.0001f || u > 1.0001f) continue;
                    float r = Cross(p,edge)/det;
                    if (r > 0 && (ring[start+i] == Vector3.zero || r*r < ring[start+i].sqrMagnitude))
                        ring[start+i] = ray*r;
                }
            }
            for (int i = start; i < start+count; i++)
            {
                if (ring[i].magnitude < .01f || ring[i].magnitude > .15f)
                    throw new InvalidOperationException("Rope Lab 无法在当前姿势取得完整截面。");
                ring[i].z = height;
            }
        }

        static float Cross(Vector2 a, Vector2 b) => a.x*b.y - a.y*b.x;

        void Swap(Mesh next)
        {
            var originalWeights = new float[index];
            var bounds = target.localBounds;
            for (int i = 0; i < index; i++) originalWeights[i] = target.GetBlendShapeWeight(i);
            target.sharedMesh = next;
            target.localBounds = bounds;
            for (int i = 0; i < index; i++) target.SetBlendShapeWeight(i,originalWeights[i]);
        }

        public void SetPressure(float value) => target.SetBlendShapeWeight(index,100*value);

        public void Dispose()
        {
            if (Valid) Swap(source);
            if (copy) Object.Destroy(copy);
        }
    }
}
#endif
