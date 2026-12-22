using System;
using System.Collections.Generic;
using UnityEngine;

internal sealed class StockingLegClearance : IDisposable
{
    struct Node
    {
        public Bounds bounds;
        public int first, count, left, right;
    }

    readonly Mesh baked = new Mesh();
    readonly List<Vector3> points = new();
    readonly List<Node> nodes = new();
    int[] indices, triangles;
    Mesh topology;

    public void UpdateSurface(SkinnedMeshRenderer leg)
    {
        leg.BakeMesh(baked);
        baked.GetVertices(points);
        Matrix4x4 world = leg.transform.localToWorldMatrix;
        for (int i = 0; i < points.Count; i++)
            points[i] = world.MultiplyPoint3x4(points[i]);

        if (topology != leg.sharedMesh)
        {
            topology = leg.sharedMesh;
            indices = baked.triangles;
            triangles = new int[indices.Length / 3];
            for (int i = 0; i < triangles.Length; i++) triangles[i] = i * 3;
            nodes.Clear();
            if (triangles.Length > 0) Build(0, triangles.Length);
        }

        for (int i = nodes.Count - 1; i >= 0; i--)
        {
            Node node = nodes[i];
            if (node.count > 0)
            {
                node.bounds = new Bounds(points[indices[triangles[node.first]]], Vector3.zero);
                for (int j = node.first; j < node.first + node.count; j++)
                    for (int k = 0; k < 3; k++)
                        node.bounds.Encapsulate(points[indices[triangles[j] + k]]);
            }
            else
            {
                node.bounds = nodes[node.left].bounds;
                node.bounds.Encapsulate(nodes[node.right].bounds);
            }
            nodes[i] = node;
        }
    }

    int Build(int first, int count)
    {
        int index = nodes.Count;
        nodes.Add(default);
        var node = new Node { first = first, count = count };
        if (count > 8)
        {
            var centers = new Bounds(Center(triangles[first]), Vector3.zero);
            for (int i = first + 1; i < first + count; i++) centers.Encapsulate(Center(triangles[i]));
            var size = centers.size;
            int axis = size.x >= size.y && size.x >= size.z ? 0 : size.y >= size.z ? 1 : 2;
            Array.Sort(triangles, first, count, Comparer<int>.Create((a, b) => Center(a)[axis].CompareTo(Center(b)[axis])));
            int half = count / 2;
            node.left = Build(first, half);
            node.right = Build(first + half, count - half);
            node.count = 0;
        }
        nodes[index] = node;
        return index;
    }

    Vector3 Center(int t) => (points[indices[t]] + points[indices[t + 1]] + points[indices[t + 2]]) / 3f;

    public Vector3 LimitPull(Vector3 start, Vector3 movement)
    {
        const float clearance = .0012f;
        float length = movement.magnitude;
        if (nodes.Count == 0 || length <= clearance) return movement;
        var ray = new Ray(start, movement / length);
        float nearest = length + clearance;
        bool exitsSkin = false;
        FindSurface(0, ray, ref nearest, ref exitsSkin, enteringOnly: true);
        return ray.direction * Mathf.Min(length, Mathf.Max(0f, nearest - clearance));
    }

    public float OutwardCorrection(Vector3 point, Vector3 normal, float reach)
    {
        const float clearance = .0012f;
        if (nodes.Count == 0 || normal.sqrMagnitude < .5f) return 0f;
        // Trace outward from a point slightly beneath the cloth's desired clearance.
        var ray = new Ray(point - normal * clearance, normal);
        float nearest = reach + clearance;
        bool exitsSkin = false;
        FindSurface(0, ray, ref nearest, ref exitsSkin);
        return exitsSkin ? nearest : 0f;
    }

    void FindSurface(int index, Ray ray, ref float nearest, ref bool exitsSkin, bool enteringOnly = false)
    {
        Node node = nodes[index];
        if (!node.bounds.IntersectRay(ray, out float entry) || entry > nearest) return;
        if (node.count == 0)
        {
            FindSurface(node.left, ray, ref nearest, ref exitsSkin, enteringOnly);
            FindSurface(node.right, ray, ref nearest, ref exitsSkin, enteringOnly);
            return;
        }

        for (int i = node.first; i < node.first + node.count; i++)
        {
            int t = triangles[i];
            Vector3 a = points[indices[t]];
            Vector3 ab = points[indices[t + 1]] - a, ac = points[indices[t + 2]] - a;
            Vector3 p = Vector3.Cross(ray.direction, ac);
            float det = Vector3.Dot(ab, p);
            if (Mathf.Abs(det) < 1e-10f || (enteringOnly && det < 0f)) continue;
            Vector3 fromA = ray.origin - a;
            float u = Vector3.Dot(fromA, p) / det;
            if (u < 0f || u > 1f) continue;
            Vector3 q = Vector3.Cross(fromA, ab);
            float v = Vector3.Dot(ray.direction, q) / det;
            float distance = Vector3.Dot(ac, q) / det;
            if (v < 0f || u + v > 1f || distance < 0f || distance >= nearest) continue;
            nearest = distance;
            // An entering face can belong to the other leg. Do not pull cloth through it.
            exitsSkin = -det >= .25f * Vector3.Cross(ab, ac).magnitude;
        }
    }

    public void Dispose() => UnityEngine.Object.Destroy(baked);
}
