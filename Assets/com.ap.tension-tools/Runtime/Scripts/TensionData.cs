using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using System.Linq;
using System;
using System.Reflection;
using UnityEngine.Rendering;

namespace TensionTools
{
    [RequireComponent(typeof(SkinnedMeshRenderer)), ExecuteAlways]
    public class TensionData : MonoBehaviour
    {
        public enum Mode
        {
            Baked,
            OnAwake,
        }

        [System.Serializable]
        public class Property
        {
            private const string INTENSITY_FORMAT = "_{0}Intensity";
            private const string LIMIT_FORMAT = "_{0}Limit";
            private const string POWER_FORMAT = "_{0}Power";

            public const string SQUASH = "Squash";
            public const string STRETCH = "Stretch";

            private readonly int LimitProp;
            private readonly int IntensityProp;
            private readonly int PowerProp;
            private readonly string ModeID;

            public Property(string ModeID)
            {
                this.ModeID = ModeID;
                LimitProp = Shader.PropertyToID(string.Format(LIMIT_FORMAT, ModeID));
                IntensityProp = Shader.PropertyToID(string.Format(INTENSITY_FORMAT, ModeID));
                PowerProp = Shader.PropertyToID(string.Format(POWER_FORMAT, ModeID));
            }

            [SerializeField, Min(0)] private float m_Intensity = 1;
            [SerializeField, Range(0, 1)] private float m_Limit = 1;
            [SerializeField, Min(.01f)] private float m_Power = 1;
            internal TensionData m_TensionData;

            public float Intensity
            {
                get => m_Intensity;
                set
                {
                    value = Mathf.Max(0, value);
                    if (value != m_Intensity)
                    {
                        m_Intensity = value;
                        m_TensionData.m_MaterialPropertyBlock.SetFloat(IntensityProp, value);
                    }
                }
            }

            public float Limit
            {
                get => m_Limit;
                set
                {
                    value = Mathf.Clamp01(value);
                    if (value != m_Limit)
                    {
                        m_Limit = value;
                        m_TensionData.m_MaterialPropertyBlock.SetFloat(LimitProp, value);
                    }
                }
            }

            public float Power
            {
                get => m_Power;
                set
                {
                    value = Mathf.Max(0, value);
                    if (value != m_Power)
                    {
                        m_Power = value;
                        m_TensionData.m_MaterialPropertyBlock.SetFloat(PowerProp, value);
                    }
                }
            }

            public void ApplyMaterialProperties()
            {
                UpdateMaterialPropertyBlock(m_TensionData.m_MaterialPropertyBlock);
            }

            public void ForceApplyMaterialProperties()
            {
                UpdateMaterialPropertyBlock(m_TensionData.m_MaterialPropertyBlock);
                m_TensionData.ForceMaterialPropertyBlockUpdate();
            }

            public void UpdateMaterialPropertyBlock(MaterialPropertyBlock propertyBlock)
            {
                propertyBlock.SetFloat(IntensityProp, m_Intensity);
                propertyBlock.SetFloat(LimitProp, m_Limit);
                propertyBlock.SetFloat(PowerProp, m_Power);
            }
        }

        [SerializeField, HideInInspector] SkinnedMeshRenderer m_SkinnedMeshRenderer;
        public SkinnedMeshRenderer Renderer => m_SkinnedMeshRenderer;

        MaterialPropertyBlock m_MaterialPropertyBlock;
        readonly List<Material> runtimeMaterials = new List<Material>();
        readonly List<Material> bindingMaterials = new List<Material>();
        readonly Dictionary<Material, Material> ownedRuntimeMaterials = new Dictionary<Material, Material>();
        readonly List<Vector3> cpuPositions = new List<Vector3>();

        int _VertexCount;
        ComputeBuffer _EdgeBuffer, _RawEdgeDeltaBuffer;
        ComputeBuffer _CpuVertexBuffer;
        float[] _CpuVertexData;
        // The renderer owns the GPU allocation. We own the GraphicsBuffer
        // wrapper returned by each GetVertexBuffer call.
        GraphicsBuffer _RendererVertexBuffer;
        int _VertexBufferStride;
        int _VertexBufferPositionOffset;
        Mesh _bakedMesh;
        [SerializeField, HideInInspector] int[] m_Edges = new int[0];
        [SerializeField, HideInInspector] Vector3[] m_EdgeDeltas = new Vector3[0];
        [SerializeField, HideInInspector] bool m_IsBaked = false;
        [SerializeField, HideInInspector] Mesh m_BakedMesh;

        [NonSerialized] bool isSetUp;

        [SerializeField] Mode m_Mode = Mode.OnAwake;

        [SerializeField]
        private Property m_Squash = new Property(Property.SQUASH);
        [SerializeField]
        private Property m_Stretch = new Property(Property.STRETCH);
        public Property Squash => m_Squash;
        public Property Stretch => m_Stretch;

        private void OnValidate()
        {
            if (m_SkinnedMeshRenderer == null)
                m_SkinnedMeshRenderer = GetComponent<SkinnedMeshRenderer>();

            if (m_SkinnedMeshRenderer == null)
                throw new UnityEngine.MissingComponentException($"This component requires a \"{nameof(SkinnedMeshRenderer)}\"");

            if (m_SkinnedMeshRenderer.sharedMesh == null)
                throw new UnityEngine.MissingReferenceException($"The renderer is missing a \"Shared Mesh\"");

            if (m_SkinnedMeshRenderer.sharedMesh != m_BakedMesh)
                ForceBakeMeshInfo();

            if (m_MaterialPropertyBlock == null)
                m_MaterialPropertyBlock = new MaterialPropertyBlock();

            m_Stretch.m_TensionData = this;
            m_Squash.m_TensionData = this;
            m_Stretch.ApplyMaterialProperties();
            m_Squash.ForceApplyMaterialProperties();

            if (Application.isPlaying)
            {
                if (isSetUp)
                    UpdateVertexBuffer();
                else
                {
                    TearDown();
                    SetUp();
                }
            }
        }

        private void Awake()
        {
#if UNITY_EDITOR
            UnityEditor.AssemblyReloadEvents.beforeAssemblyReload += TearDown;
#endif

            if (m_SkinnedMeshRenderer == null)
                m_SkinnedMeshRenderer = GetComponent<SkinnedMeshRenderer>();

            if (m_SkinnedMeshRenderer == null)
                throw new UnityEngine.MissingComponentException($"This component requires a \"{nameof(SkinnedMeshRenderer)}\"");

            if (m_SkinnedMeshRenderer.sharedMesh == null)
                throw new UnityEngine.MissingReferenceException($"The renderer is missing a \"Shared Mesh\"");

            if (m_MaterialPropertyBlock == null)
                m_MaterialPropertyBlock = new MaterialPropertyBlock();

            m_Stretch.m_TensionData = this;
            m_Squash.m_TensionData = this;

            SetUp();
        }

        private void LateUpdate()
        {
            if (!Application.isPlaying)
                return;

            if (!isSetUp)
            {
                Debug.LogError($"{nameof(TensionData)}:: Attempting to Update Vertex Buffer but the component failed to setup", this);
                return;
            }
            UpdateVertexBuffer();
        }

        // HDRP can refresh a SkinnedMeshRenderer's GPU vertex buffer after
        // LateUpdate and immediately before a camera draw. Rebind at the last
        // safe point before rendering so the custom vertex shader never sees a
        // missing SRV on D3D12.
        private void OnWillRenderObject()
        {
            if (m_SkinnedMeshRenderer == null)
                return;

            if (!isSetUp)
                SetUp();

            if (isSetUp)
                UpdateVertexBuffer();
        }

        private void OnDestroy()
        {
#if UNITY_EDITOR
            UnityEditor.AssemblyReloadEvents.beforeAssemblyReload -= TearDown;
#endif
            if (m_SkinnedMeshRenderer != null && ownedRuntimeMaterials.Count > 0)
            {
                m_SkinnedMeshRenderer.GetSharedMaterials(bindingMaterials);
                for (int i = 0; i < bindingMaterials.Count; i++)
                    if (bindingMaterials[i] != null && ownedRuntimeMaterials.TryGetValue(bindingMaterials[i], out var original))
                        bindingMaterials[i] = original;
                m_SkinnedMeshRenderer.SetSharedMaterials(bindingMaterials);
            }
            foreach (var material in ownedRuntimeMaterials.Keys)
                if (material != null)
                {
                    if (Application.isPlaying) Destroy(material); else DestroyImmediate(material);
                }
            ownedRuntimeMaterials.Clear();
            TearDown();
        }

        public static class Params
        {
            public static readonly int EDGE_BUFFER = Shader.PropertyToID(nameof(_EdgeBuffer));
            public static readonly int VERTEX_BUFFER = Shader.PropertyToID("_VertexBuffer");
            public static readonly int VERTEX_BUFFER_STRIDE = Shader.PropertyToID("_VertexBufferStride");
            public static readonly int VERTEX_BUFFER_POSITION_OFFSET = Shader.PropertyToID("_VertexBufferPositionOffset");
            public static readonly int VERTEX_COUNT = Shader.PropertyToID(nameof(_VertexCount));
            public static readonly int RAW_EDGE_DELTA_BUFFER = Shader.PropertyToID(nameof(_RawEdgeDeltaBuffer));
            public static readonly int SCALE = Shader.PropertyToID("_Scale");
            public static readonly int SQUASH_INTENSITY = Shader.PropertyToID("_SquashIntensity");
            public static readonly int SQUASH_LIMIT = Shader.PropertyToID("_SquashLimit");
            public static readonly int STRETCH_INTENSITY = Shader.PropertyToID("_StretchIntensity");
            public static readonly int STRETCH_LIMIT = Shader.PropertyToID("_StretchLimit");
            public static readonly int STRETCH_POWER = Shader.PropertyToID("_StretchPower");
            public static readonly int SQUASH_POWER = Shader.PropertyToID("_SquashPower");
        }

        bool CanSetUp()
        {
            if (m_SkinnedMeshRenderer == null)
                return false;
            if (m_SkinnedMeshRenderer.sharedMaterial == null)
                Debug.LogError($"{nameof(CanSetUp)} skinnedMeshRenderer.sharedMaterial != null: {m_SkinnedMeshRenderer.sharedMaterial != null}");
            if (m_SkinnedMeshRenderer.sharedMesh == null)
                Debug.LogError($"{nameof(CanSetUp)} skinnedMeshRenderer.sharedMesh != null: {m_SkinnedMeshRenderer.sharedMesh != null}");
            return m_SkinnedMeshRenderer.sharedMaterial != null && m_SkinnedMeshRenderer.sharedMesh != null && m_SkinnedMeshRenderer.sharedMesh.vertexCount > 0 && !isSetUp;
        }

        private void SetUp()
        {
            if (!CanSetUp() || isSetUp)
                return;

            var mesh = m_SkinnedMeshRenderer.sharedMesh;
            var info = GetEdgeInfo(mesh);

            _EdgeBuffer = new ComputeBuffer(info.edges.Length, 4);
            _EdgeBuffer.SetData(info.edges);
            _RawEdgeDeltaBuffer = new ComputeBuffer(info.edgeDeltas.Length, 12);
            _RawEdgeDeltaBuffer.SetData(info.edgeDeltas);

            if (m_MaterialPropertyBlock == null)
                m_MaterialPropertyBlock = new MaterialPropertyBlock();

            _bakedMesh = new Mesh();
            _bakedMesh.hideFlags = HideFlags.HideAndDontSave;

            SetUpMaterialPropertyBlock(mesh.vertexCount, m_Squash, m_Stretch, m_MaterialPropertyBlock, _EdgeBuffer, _RawEdgeDeltaBuffer);

            // Initialize vertex buffer immediately so shader never sees null SRV.
            InitializeVertexBuffer();

            isSetUp = true;
        }

        private void InitializeVertexBuffer()
        {
            if (m_MaterialPropertyBlock == null)
                m_MaterialPropertyBlock = new MaterialPropertyBlock();

            // Prefer the renderer's current GPU buffer when Unity has already
            // created it. This includes GPU skinning/lattice deformation. The
            // owned CPU buffer remains the safe startup fallback.
            if (!UpdateGpuVertexBuffer() && !UpdateCpuVertexBuffer())
                Debug.LogWarning($"[TensionData] Could not initialize the CPU vertex buffer.", this);
        }

        private void ApplyVertexBufferToPropertyBlock()
        {
            if (_CpuVertexBuffer == null && _RendererVertexBuffer == null)
                return;

            if (m_MaterialPropertyBlock == null)
                m_MaterialPropertyBlock = new MaterialPropertyBlock();

            // Bind per-renderer so edit-mode previews do not instantiate materials
            // and multiple TensionData renderers do not overwrite each other.
            if (_RendererVertexBuffer != null)
                m_MaterialPropertyBlock.SetBuffer(Params.VERTEX_BUFFER, _RendererVertexBuffer);
            else
                m_MaterialPropertyBlock.SetBuffer(Params.VERTEX_BUFFER, _CpuVertexBuffer);
            m_MaterialPropertyBlock.SetInteger(Params.VERTEX_BUFFER_STRIDE, _VertexBufferStride);
            m_MaterialPropertyBlock.SetInteger(Params.VERTEX_BUFFER_POSITION_OFFSET, _VertexBufferPositionOffset);

            // Bind directly to the runtime material instance as well as the
            // renderer property block. The buffer is owned by TensionData.
            if (Application.isPlaying)
                ApplyRuntimeMaterialBindings();
        }

        private void ApplyRuntimeMaterialBindings()
        {
            if (!Application.isPlaying || m_SkinnedMeshRenderer == null)
                return;

            // In play mode HDRP may render a renderer-owned material instance
            // rather than the asset returned by sharedMaterials. Tension data
            // is per renderer, so bind to that runtime instance. This is kept
            // strictly inside Application.isPlaying to avoid editor material
            // instantiation/leak warnings.
            // List overloads avoid per-camera/per-frame Material[] allocations.
            // Track only copies instantiated here, never materials owned by another component.
            m_SkinnedMeshRenderer.GetSharedMaterials(bindingMaterials);
            m_SkinnedMeshRenderer.GetMaterials(runtimeMaterials);
            for (int i = 0; i < runtimeMaterials.Count && i < bindingMaterials.Count; i++)
                if (runtimeMaterials[i] != null && runtimeMaterials[i] != bindingMaterials[i])
                    ownedRuntimeMaterials[runtimeMaterials[i]] = bindingMaterials[i];
            var materials = runtimeMaterials;

            Vector3 scale = transform.lossyScale;
            int vertexCount = _VertexCount > 0 && _VertexCount <= int.MaxValue
                ? _VertexCount
                : (m_SkinnedMeshRenderer.sharedMesh != null ? m_SkinnedMeshRenderer.sharedMesh.vertexCount : 0);

            for (int i = 0; i < materials.Count; i++)
            {
                var material = materials[i];
                if (material == null)
                    continue;

                if (_EdgeBuffer != null)
                    material.SetBuffer(Params.EDGE_BUFFER, _EdgeBuffer);
                if (_RawEdgeDeltaBuffer != null)
                    material.SetBuffer(Params.RAW_EDGE_DELTA_BUFFER, _RawEdgeDeltaBuffer);
                if (_RendererVertexBuffer != null)
                {
                    material.SetBuffer(Params.VERTEX_BUFFER, _RendererVertexBuffer);
                    material.SetInteger(Params.VERTEX_BUFFER_STRIDE, _VertexBufferStride);
                    material.SetInteger(Params.VERTEX_BUFFER_POSITION_OFFSET, _VertexBufferPositionOffset);
                }
                else if (_CpuVertexBuffer != null)
                {
                    material.SetBuffer(Params.VERTEX_BUFFER, _CpuVertexBuffer);
                    material.SetInteger(Params.VERTEX_BUFFER_STRIDE, _VertexBufferStride);
                    material.SetInteger(Params.VERTEX_BUFFER_POSITION_OFFSET, _VertexBufferPositionOffset);
                }

                material.SetInteger(Params.VERTEX_COUNT, vertexCount);
                material.SetFloat(Params.SQUASH_INTENSITY, m_Squash.Intensity);
                material.SetFloat(Params.SQUASH_LIMIT, m_Squash.Limit);
                material.SetFloat(Params.SQUASH_POWER, m_Squash.Power);
                material.SetFloat(Params.STRETCH_INTENSITY, m_Stretch.Intensity);
                material.SetFloat(Params.STRETCH_LIMIT, m_Stretch.Limit);
                material.SetFloat(Params.STRETCH_POWER, m_Stretch.Power);
                material.SetVector(Params.SCALE, scale);
            }
        }

        private (int[] edges, Vector3[] edgeDeltas) GetEdgeInfo(Mesh mesh)
        {
            if (m_Mode == Mode.Baked && m_IsBaked && mesh == m_BakedMesh)
                return (m_Edges, m_EdgeDeltas);
            return BakeMeshInfo(mesh);
        }

        private void TearDown()
        {
            ReleaseBuffer(ref _EdgeBuffer);
            ReleaseBuffer(ref _RawEdgeDeltaBuffer);
            ReleaseVertexBuffers();
            if (_bakedMesh != null)
            {
                if (Application.isPlaying)
                    Destroy(_bakedMesh);
                else
                    DestroyImmediate(_bakedMesh);
                _bakedMesh = null;
            }
            isSetUp = false;
        }

        [ContextMenu("Bake Mesh Info")]
        public void ForceBakeMeshInfo()
        {
            if (m_SkinnedMeshRenderer == null)
                throw new UnityEngine.MissingComponentException($"This component requires a \"{nameof(SkinnedMeshRenderer)}\"");

            if (m_SkinnedMeshRenderer.sharedMesh == null)
                throw new UnityEngine.MissingReferenceException($"The renderer is missing a \"Shared Mesh\"");

            var mesh = m_SkinnedMeshRenderer.sharedMesh;
            var info = BakeMeshInfo(mesh);

            if (isSetUp)
            {
                ReleaseBuffer(ref _EdgeBuffer);
                ReleaseBuffer(ref _RawEdgeDeltaBuffer);

                _EdgeBuffer = new ComputeBuffer(info.edges.Length, 4);
                _EdgeBuffer.SetData(info.edges);
                _RawEdgeDeltaBuffer = new ComputeBuffer(info.edgeDeltas.Length, 12);
                _RawEdgeDeltaBuffer.SetData(info.edgeDeltas);

                SetUpMaterialPropertyBlock(mesh.vertexCount, m_Squash, m_Stretch, m_MaterialPropertyBlock, _EdgeBuffer, _RawEdgeDeltaBuffer);
                UpdateVertexBuffer();
            }
        }

        private (int[] edges, Vector3[] edgeDeltas) BakeMeshInfo(Mesh mesh)
        {
            if (mesh == null)
                throw new UnityEngine.MissingReferenceException($"The renderer is missing a \"Shared Mesh\"");

            Debug.Log($"{nameof(TensionData)}: Baking MeshInfo for mesh named \"{mesh.name}\" for \"{this.gameObject.name}\"", this);

            m_Edges = BakeEdges(mesh);
            m_EdgeDeltas = BakeRawVerts(mesh, m_Edges);
            m_BakedMesh = mesh;
            m_IsBaked = true;
            return (m_Edges, m_EdgeDeltas);
        }

        private void SetUpMaterialPropertyBlock(int vertexCount, Property squash, Property stretch, MaterialPropertyBlock propertyBlock, ComputeBuffer edgeBuffer, ComputeBuffer baseEdgeBuffer)
        {
            _VertexCount = vertexCount;
            propertyBlock.SetBuffer(Params.EDGE_BUFFER, edgeBuffer);
            propertyBlock.SetInteger(Params.VERTEX_COUNT, vertexCount);
            propertyBlock.SetInteger(Params.VERTEX_BUFFER_STRIDE, 0);
            propertyBlock.SetInteger(Params.VERTEX_BUFFER_POSITION_OFFSET, 0);
            propertyBlock.SetBuffer(Params.RAW_EDGE_DELTA_BUFFER, baseEdgeBuffer);
            propertyBlock.SetFloat(Params.SQUASH_INTENSITY, squash.Intensity);
            propertyBlock.SetFloat(Params.SQUASH_LIMIT, squash.Limit);
            propertyBlock.SetFloat(Params.SQUASH_POWER, squash.Power);
            propertyBlock.SetFloat(Params.STRETCH_INTENSITY, stretch.Intensity);
            propertyBlock.SetFloat(Params.STRETCH_LIMIT, stretch.Limit);
            propertyBlock.SetFloat(Params.STRETCH_POWER, stretch.Power);
            propertyBlock.SetVector(Params.SCALE, transform.lossyScale);

            Shader.SetGlobalBuffer(Params.EDGE_BUFFER, edgeBuffer);
            Shader.SetGlobalBuffer(Params.RAW_EDGE_DELTA_BUFFER, baseEdgeBuffer);
        }

        private static int[] BakeEdges(Mesh mesh)
        {
            int vertexCount = mesh.vertexCount;
            int[] tris = mesh.triangles;
            HashSet<int>[] edges = new HashSet<int>[vertexCount];
            int edgeCount = 0;
            for (var i = 0; i < tris.Length; i += 3)
            {
                var a = tris[i];
                var b = tris[i + 1];
                var c = tris[i + 2];
                if (edges[a] == null)
                    edges[a] = new HashSet<int>(8);
                if (edges[b] == null)
                    edges[b] = new HashSet<int>(8);
                if (edges[c] == null)
                    edges[c] = new HashSet<int>(8);

                if (edges[a].Add(b))
                    edgeCount++;
                if (edges[a].Add(c))
                    edgeCount++;
                if (edges[b].Add(a))
                    edgeCount++;
                if (edges[b].Add(c))
                    edgeCount++;
                if (edges[c].Add(a))
                    edgeCount++;
                if (edges[c].Add(b))
                    edgeCount++;
            }

            int[] edgeData = new int[vertexCount + edgeCount];
            int iterator = 0;
            for (var i = 0; i < vertexCount; i++)
            {
                var edgeArray = edges[i] == null ? Array.Empty<int>() : edges[i].ToArray();
                for (var j = 0; j < edgeArray.Length; j++)
                {
                    edgeData[iterator + vertexCount + j] = edgeArray[j];
                }
                edgeData[i] = iterator += edgeArray.Length;
            }

            return edgeData;
        }

        private Vector3[] BakeRawVerts(Mesh mesh, int[] edgeData)
        {
            var vertexCount = mesh.vertexCount;
            var edgeCount = edgeData.Length - (vertexCount);
            var vertices = mesh.vertices;
            Vector3[] edges = new Vector3[edgeCount];
            int iterator = 0;
            for (var i = 0; i < vertexCount; i++)
            {
                int end = edgeData[i];
                while (iterator < end)
                {
                    edges[iterator] = vertices[i] - vertices[edgeData[iterator + vertexCount]];
                    iterator++;
                }
            }

            return edges;
        }
        static readonly Unity.Profiling.ProfilerMarker StockingTensionBindMarker = new Unity.Profiling.ProfilerMarker("Stocking.TensionBind");
        public void UpdateVertexBuffer()
        {
            using var perfScope = StockingTensionBindMarker.Auto();
            if (m_SkinnedMeshRenderer == null || m_SkinnedMeshRenderer.sharedMesh == null)
                return;

            // A runtime mesh replacement may have a different topology. Never let
            // the vertex shader index old edge buffers using the new vertex count.
            if (isSetUp && m_SkinnedMeshRenderer.sharedMesh.vertexCount != _VertexCount)
            {
                TearDown();
                SetUp();
                return;
            }

            if (m_MaterialPropertyBlock == null)
                m_MaterialPropertyBlock = new MaterialPropertyBlock();

            m_MaterialPropertyBlock.SetVector(Params.SCALE, transform.lossyScale);
            // Bind the renderer-owned buffer directly. GPU skinning and
            // SkinnedLatticeModifier update this allocation during the frame;
            // copying it here can capture the pre-lattice state and make the
            // tension calculation appear permanently inactive.
            if (!UpdateGpuVertexBuffer())
                UpdateCpuVertexBuffer();

            Shader.SetGlobalBuffer(Params.EDGE_BUFFER, _EdgeBuffer);
            Shader.SetGlobalBuffer(Params.RAW_EDGE_DELTA_BUFFER, _RawEdgeDeltaBuffer);

            // UpdateGpu/UpdateCpu already bind once; do not repeat the same material work.
        }

        public void ForceMaterialPropertyBlockUpdate()
        {
            ApplyRuntimeMaterialBindings();
            ApplyRendererPropertyBlock();
        }

        private void ApplyRendererPropertyBlock()
        {
            if (m_SkinnedMeshRenderer == null || m_MaterialPropertyBlock == null)
                return;

            // Apply explicitly to every material slot. This avoids relying on
            // the renderer-wide overload for SRV properties in HDRP's D3D12
            // vertex pass.
            m_SkinnedMeshRenderer.GetSharedMaterials(bindingMaterials);
            var materials = bindingMaterials;
            if (materials.Count == 0)
            {
                m_SkinnedMeshRenderer.SetPropertyBlock(m_MaterialPropertyBlock);
                return;
            }

            for (int i = 0; i < materials.Count; i++)
                m_SkinnedMeshRenderer.SetPropertyBlock(m_MaterialPropertyBlock, i);
        }
        static readonly Unity.Profiling.ProfilerMarker StockingTensionCpuBakeMarker = new Unity.Profiling.ProfilerMarker("Stocking.TensionCpuBake");
        private bool UpdateCpuVertexBuffer()
        {
            using var perfScope = StockingTensionCpuBakeMarker.Auto();
            if (m_SkinnedMeshRenderer == null || _bakedMesh == null || _VertexCount <= 0)
                return false;

            m_SkinnedMeshRenderer.BakeMesh(_bakedMesh);
            _bakedMesh.GetVertices(cpuPositions);
            return UpdateCpuVertexBuffer(cpuPositions);
        }

        private bool UpdateCpuVertexBuffer(IList<Vector3> vertices)
        {
            if (vertices == null || vertices.Count != _VertexCount || _VertexCount <= 0)
                return false;

            SetRendererVertexBuffer(null);

            // ByteAddressBuffer.Load3 reads three 32-bit values at byte offsets
            // vertexID * 12. A Raw ComputeBuffer therefore uses 3N four-byte
            // elements. Flatten the Vector3 array so SetData's element stride
            // exactly matches the raw buffer's four-byte stride.
            int rawElementCount = _VertexCount * 3;
            if (_CpuVertexBuffer == null || _CpuVertexBuffer.count != rawElementCount)
            {
                ReleaseCpuPositionBuffer();
                _CpuVertexBuffer = new ComputeBuffer(rawElementCount, sizeof(float), ComputeBufferType.Raw);
            }

            if (_CpuVertexData == null || _CpuVertexData.Length != rawElementCount)
                _CpuVertexData = new float[rawElementCount];

            for (int i = 0; i < _VertexCount; i++)
            {
                int offset = i * 3;
                Vector3 vertex = vertices[i];
                _CpuVertexData[offset] = vertex.x;
                _CpuVertexData[offset + 1] = vertex.y;
                _CpuVertexData[offset + 2] = vertex.z;
            }

            _CpuVertexBuffer.SetData(_CpuVertexData);
            _VertexBufferStride = sizeof(float) * 3;
            _VertexBufferPositionOffset = 0;
            ApplyVertexBufferToPropertyBlock();
            Shader.SetGlobalBuffer(Params.VERTEX_BUFFER, _CpuVertexBuffer);
            Shader.SetGlobalInt(Params.VERTEX_BUFFER_STRIDE, _VertexBufferStride);
            Shader.SetGlobalInt(Params.VERTEX_BUFFER_POSITION_OFFSET, _VertexBufferPositionOffset);
            ApplyRendererPropertyBlock();
            return true;
        }
        static readonly Unity.Profiling.ProfilerMarker StockingTensionGpuBindMarker = new Unity.Profiling.ProfilerMarker("Stocking.TensionGpuBind");
        private bool UpdateGpuVertexBuffer()
        {
            using var perfScope = StockingTensionGpuBindMarker.Auto();
            if (m_SkinnedMeshRenderer == null || m_SkinnedMeshRenderer.sharedMesh == null)
                return false;

            m_SkinnedMeshRenderer.vertexBufferTarget |= GraphicsBuffer.Target.Raw;

            GraphicsBuffer source;
            try
            {
                source = m_SkinnedMeshRenderer.GetVertexBuffer();
            }
            catch
            {
                return false;
            }

            if (source == null || !source.IsValid() || source.count <= 0 || source.stride <= 0 || source.stride % sizeof(float) != 0)
            {
                source?.Dispose();
                return false;
            }

            ReleaseCpuPositionBuffer();
            SetRendererVertexBuffer(source);

            _VertexBufferStride = source.stride;
            _VertexBufferPositionOffset = m_SkinnedMeshRenderer.sharedMesh.GetVertexAttributeOffset(VertexAttribute.Position);
            if (_VertexBufferPositionOffset < 0)
                _VertexBufferPositionOffset = 0;

            ApplyVertexBufferToPropertyBlock();
            Shader.SetGlobalBuffer(Params.VERTEX_BUFFER, _RendererVertexBuffer);
            Shader.SetGlobalInt(Params.VERTEX_BUFFER_STRIDE, _VertexBufferStride);
            Shader.SetGlobalInt(Params.VERTEX_BUFFER_POSITION_OFFSET, _VertexBufferPositionOffset);
            ApplyRendererPropertyBlock();
            return true;
        }

        private void SetRendererVertexBuffer(GraphicsBuffer buffer)
        {
            if (ReferenceEquals(_RendererVertexBuffer, buffer))
                return;

            _RendererVertexBuffer?.Dispose();
            _RendererVertexBuffer = buffer;
        }

        private void ReleaseCpuPositionBuffer()
        {
            _CpuVertexBuffer?.Release();
            _CpuVertexBuffer = null;
            _CpuVertexData = null;
        }

        private void ReleaseVertexBuffers()
        {
            ReleaseCpuPositionBuffer();
            SetRendererVertexBuffer(null);
        }

        public bool TryBindPreviewVertexBuffer(Mesh previewMesh)
        {
            if (Application.isPlaying || previewMesh == null || !isSetUp)
                return false;

            if (_VertexCount <= 0 || previewMesh.vertexCount != _VertexCount)
                return false;

            // The inspector preview uses a temporary mesh. Upload its vertices
            // to the same explicit raw buffer instead of borrowing an internal
            // mesh buffer that can be unavailable or invalid on D3D12.
            return UpdateCpuVertexBuffer(previewMesh.vertices);
        }

        public MaterialPropertyBlock GetMaterialPropertyBlock()
        {
            if (m_MaterialPropertyBlock == null)
                m_MaterialPropertyBlock = new MaterialPropertyBlock();
            return m_MaterialPropertyBlock;
        }

        public void RevertToPreviousVertexBuffer()
        {
            UpdateVertexBuffer();
        }

        void ReleaseBuffer(ref ComputeBuffer buffer)
        {
            buffer?.Dispose();
            buffer = null;
        }
    }
}
