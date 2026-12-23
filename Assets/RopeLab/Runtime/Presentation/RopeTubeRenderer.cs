using Unity.Collections;
using Unity.Mathematics;
using UnityEngine;

namespace Forest.Ropes
{
    public enum RopeFinish { Twill, Fiber, Plies }

    [RequireComponent(typeof(MeshFilter), typeof(MeshRenderer))]
    public sealed class RopeTubeRenderer : MonoBehaviour
    {
        [Range(4,24)] public int sides = 12;
        [Min(.001f)] public float repeatLength = .06f;
        public RopeFinish Finish { get; set; }
        RopeFiberMesh fibers;
        RopeFlyaways flyaways;
        public int VisibleFlyaways => flyaways?.Count ?? 0;
        int steps;
        Mesh mesh;
        Vector3[] vertices, normals;
        Vector2[] uv, circle;
        Color32[] colors;
        float[] distances;
        int[] indices;
        int rings, edges, paths;
        Vector3 initialNormal = Vector3.up;

        // For a closed curve the caller supplies unique points and the normal of its reference plane.
        // Duplicate the first ring for the UV seam, using the same tangent and frame on both sides.
        public void Render(NativeArray<float3> positions, float radius, float restLength, Vector3 loopAxis = default,
            int pathCount = 1, float[] materialMetres = null, Color32[] heat = null, float[] twist = null)
        {
            bool oriented = loopAxis.sqrMagnitude > 1e-8f;
            bool closed = oriented && materialMetres == null;
            if (materialMetres != null && (materialMetres.Length != positions.Length || pathCount != 1) ||
                heat != null && heat.Length != positions.Length ||
                twist != null && (materialMetres == null || twist.Length != positions.Length))
                throw new System.ArgumentException("Continuous paths require one material coordinate per sample.");
            if (pathCount < 1 || positions.Length % pathCount != 0)
                throw new System.ArgumentException("Tube paths need an equal number of samples.");
            int count = positions.Length / pathCount;
            if (count < (closed ? 3 : 2)) return;
            int subdivisions = oriented && materialMetres != null && heat == null && Finish != RopeFinish.Twill
                ? (Finish == RopeFinish.Plies ? 2 : 1) : 0;
            int required = subdivisions > 0 ? (count-1)*subdivisions+1 : (closed ? count+1 : count);
            if (!mesh || rings != required || edges != sides || paths != pathCount || steps != subdivisions)
                Allocate(required,pathCount,subdivisions);
            if (fibers != null)
            {
                fibers.Draw(mesh,transform,positions,loopAxis,radius,repeatLength,materialMetres,twist);
                UpdateTopology();
                return;
            }
            float repeats = restLength / Mathf.Max(.001f,repeatLength);
            if (closed) repeats = Mathf.Max(1, Mathf.Round(repeats));
            var inv = transform.worldToLocalMatrix;
            var nrm = transform.localToWorldMatrix.transpose;
            Vector3 normal = initialNormal, previous = Vector3.right;
            // Each turn owns a separate seam. No triangle joins adjacent turns in the same mesh.
            for (int path = 0; path < paths; path++)
            for (int i = 0; i < rings; i++)
            {
                int start = path * count;
                // Spacing varies sharply at the bend into a binding. Keep the twist density
                // uniform around each closed path while retaining integral repeats at its seam.
                if (closed && i == 0)
                    for (int k = 1; k < rings; k++)
                        distances[k] = distances[k-1] + math.distance(positions[start+k-1],positions[start+k%count]);
                float v = closed ? distances[i] / Mathf.Max(1e-6f,distances[rings-1]) : (float)i/(rings-1);
                float tex = materialMetres == null ? v*repeats : materialMetres[i]/Mathf.Max(.001f,repeatLength);
                Vector3 p = positions[start + i % count];
                int next = closed ? (i+1)%count : Mathf.Min(i+1,count-1);
                int prior = closed ? (i+count-1)%count : Mathf.Max(i-1,0);
                Vector3 tangent = positions[start+next] - positions[start+prior];
                tangent = tangent.sqrMagnitude < 1e-10f ? previous : tangent.normalized;
                if (oriented) normal = loopAxis;
                else if (i != 0 && Vector3.Dot(previous,tangent) > -.9999f)
                    normal = Quaternion.FromToRotation(previous, tangent) * normal;
                normal = Vector3.ProjectOnPlane(normal, tangent);
                if (normal.sqrMagnitude < 1e-8f)
                    normal = Vector3.Cross(tangent, Mathf.Abs(tangent.y) < .9f ? Vector3.up : Vector3.right);
                normal.Normalize();
                if (i == 0) initialNormal = normal;
                previous = tangent;
                Vector3 bitangent = Vector3.Cross(tangent,normal);
                // Rotation about the tangent is a phase shift on a circular tube.
                float rotation = twist == null ? 0 : twist[i]/(2*Mathf.PI);
                for (int j = 0; j <= edges; j++)
                {
                    int k = (path*rings+i) * (edges+1) + j;
                    Vector3 radial = circle[j].x * normal + circle[j].y * bitangent;
                    vertices[k] = inv.MultiplyPoint3x4(p + radius * radial);
                    normals[k] = nrm.MultiplyVector(radial).normalized;
                    uv[k] = new Vector2((float)j / edges-rotation, tex);
                    if (heat != null) colors[k] = heat[i];
                }
            }
            mesh.vertices = vertices;
            mesh.normals = normals;
            mesh.uv = uv;
            if (heat != null) mesh.colors32 = colors;
            UpdateTopology();
        }

        void UpdateTopology()
        {
            if (mesh.subMeshCount == 0 || mesh.GetIndexCount(0) == 0) mesh.triangles = indices;
            mesh.RecalculateBounds();
        }

        void Allocate(int count, int pathCount, int subdivisions)
        {
            if (!mesh)
            {
                mesh = new Mesh { name = "Rope • Live tube" };
                mesh.MarkDynamic();
                GetComponent<MeshFilter>().sharedMesh = mesh;
            }
            Clear();
            steps = subdivisions;
            rings = count;
            paths = pathCount;
            edges = Mathf.Clamp(sides,4,24);
            if (steps > 0)
                fibers = new RopeFiberMesh(mesh,(rings-1)/steps+1,edges,steps);
            else
            {
                vertices = new Vector3[paths * rings * (edges+1)];
                mesh.indexFormat = vertices.Length > 65535 ? UnityEngine.Rendering.IndexFormat.UInt32 : UnityEngine.Rendering.IndexFormat.UInt16;
                normals = new Vector3[vertices.Length];
                uv = new Vector2[vertices.Length];
                colors = new Color32[vertices.Length];
                circle = new Vector2[edges+1];
                distances = new float[rings];
                for (int j = 0; j <= edges; j++)
                {
                    float a = j * (2*Mathf.PI / edges);
                    circle[j] = new Vector2(Mathf.Cos(a), Mathf.Sin(a));
                }
            }
            indices = new int[paths*(rings-1)*edges*6];
            int k = 0;
            for (int path = 0; path < paths; path++)
            for (int i = 0; i < rings-1; i++)
            for (int j = 0; j < edges; j++)
            {
                int a = (path*rings+i)*(edges+1)+j, b = a+edges+1;
                indices[k++] = a; indices[k++] = a+1; indices[k++] = b;
                indices[k++] = a+1; indices[k++] = b+1; indices[k++] = b;
            }
        }

        // Call after rendering the tube so the filaments sample the same solved pose.
        public void DrawFlyaways(Camera camera, Material material, float amount, uint seed, float diameterPixels = 48)
        {
            if (amount <= 0 || !camera || !material || fibers == null || Finish != RopeFinish.Plies)
            {
                flyaways?.Hide();
                return;
            }
            flyaways ??= new RopeFlyaways(transform);
            flyaways.Draw(fibers.Rings,edges+1,mesh.bounds,camera,material,amount,seed,diameterPixels);
        }

        public void Clear()
        {
            flyaways?.Hide();
            fibers?.Dispose();
            fibers = null;
            if (mesh) mesh.Clear(false);
            rings = 0;
        }

        void OnDestroy()
        {
            flyaways?.Dispose();
            fibers?.Dispose();
            if (mesh) Destroy(mesh);
        }
    }
}
