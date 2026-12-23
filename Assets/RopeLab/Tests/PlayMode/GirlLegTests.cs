#if UNITY_EDITOR
using System.Collections;
using System.Linq;
using Forest.Ropes;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.UI;

namespace Forest.RopeLab.Tests
{
    public sealed class GirlLegTests
    {
        const string Menu = "Tools/Rope Lab/Girl_P 腿部测试";
        const string LoopMenu = "Tools/Rope Lab/Girl_P 单圈压痕";
        const string PairMenu = "Tools/Rope Lab/Girl_P 双腿多圈";

        [UnityTest]
        public IEnumerator SlowPreviewFramesKeepFullContactsWithoutAccumulatingCatchup()
        {
            yield return EditorSceneManager.LoadSceneInPlayMode("Assets/Scene/Girl_P.unity",
                new LoadSceneParameters(LoadSceneMode.Single));
            yield return null;
            yield return null;
            var views = new SerializedObject(GameObject.Find("Camera View UI").GetComponent("StockingCameraViewSwitcher"));
            var pull = (Component)views.FindProperty("pulls").GetArrayElementAtIndex(0).objectReferenceValue;
            var camera = (Camera)new SerializedObject(pull).FindProperty("interactionCamera").objectReferenceValue;
            var cloth = pull.GetComponent<SkinnedMeshRenderer>();
            var original = camera.targetTexture;
            var rt = RenderTexture.GetTemporary(1800,1080,24,RenderTextureFormat.ARGB32);
            float capture = Time.captureDeltaTime;
            try
            {
                camera.targetTexture = rt;
                Time.captureDeltaTime = 1f/60;
                for (int i = 0; i < 12; i++) yield return null;
                Assert.IsTrue(EditorApplication.ExecuteMenuItem(PairMenu));
                var loop = Object.FindAnyObjectByType<LegRopeLoop>();
                var band = loop.GetComponent<RopeTubeRenderer>();
                var ties = loop.transform.GetChild(0).GetComponent<RopeTubeRenderer>();
                // Replay 12 FPS input with a running Animator. A fixed pose hides
                // the catch-up problem by letting every solver go to sleep.
                Time.captureDeltaTime = 1f/12;
                int peak = 0, discarded = 0;
                for (int i = 0; i < 36; i++)
                {
                    loop.testMotion = i >= 24;
                    yield return null;
                    var stats = loop.ContactStats;
                    peak = Mathf.Max(peak,stats.ticks);
                    discarded += stats.droppedTicks;
                    Assert.AreEqual(0,stats.rollbacks);
                    Assert.AreEqual(0,stats.invalid);
                    if (i == 11 || i == 23 || i == 35)
                    {
                        Assert.Greater(stats.between,0);
                        Assert.Less(SurfaceIntrusion(band,ties,cloth),.003f);
                    }
                }
                Assert.IsTrue(loop.FullContact);
                Assert.AreEqual(RopeFinish.Plies,band.Finish);
                Assert.Greater(loop.RequestedSpan,loop.ActualSpan);
                Assert.AreEqual(loop.tightness,loop.Pressure,.0001f);
                Assert.Greater(discarded,0);
                Assert.LessOrEqual(peak,2,"Repeated contact solves for a single rendered pose");
                // The in-flight LateUpdate still has the old Time.deltaTime.
                // Supply a normal frame directly to check the very next solve.
                loop.Advance(1f/60);
                Assert.AreEqual(2,loop.ContactStats.ticks);
                Assert.AreEqual(0,loop.ContactStats.droppedTicks);
            }
            finally
            {
                if (Object.FindAnyObjectByType<LegRopeLoop>()) EditorApplication.ExecuteMenuItem(PairMenu);
                camera.targetTexture = original;
                RenderTexture.ReleaseTemporary(rt);
                Time.captureDeltaTime = capture;
            }
        }

        [UnityTest]
        public IEnumerator RenderedPairFollowsTheStockingFromFirstTightening()
        {
            yield return EditorSceneManager.LoadSceneInPlayMode("Assets/Scene/Girl_P.unity",
                new LoadSceneParameters(LoadSceneMode.Single));
            yield return null;
            yield return null;
            var views = new SerializedObject(GameObject.Find("Camera View UI").GetComponent("StockingCameraViewSwitcher"));
            var pull = (Component)views.FindProperty("pulls").GetArrayElementAtIndex(0).objectReferenceValue;
            var host = new SerializedObject(pull);
            var cloth = pull.GetComponent<SkinnedMeshRenderer>();
            var body = (SkinnedMeshRenderer)host.FindProperty("legRenderer").objectReferenceValue;
            var camera = (Camera)host.FindProperty("interactionCamera").objectReferenceValue;
            var original = camera.targetTexture;
            float capture = Time.captureDeltaTime;
            // Keep the character visible. With an unrendered camera in batch mode
            // the starting leg pose and gap can differ from the actual Game view.
            var rt = RenderTexture.GetTemporary(1800,1080,24,RenderTextureFormat.ARGB32);
            try
            {
                camera.targetTexture = rt;
                Time.captureDeltaTime = 1f/60;
                for (int i = 0; i < 12; i++) yield return null;
                Assert.IsTrue(EditorApplication.ExecuteMenuItem(PairMenu));
                var loop = Object.FindAnyObjectByType<LegRopeLoop>();
                var band = loop.GetComponent<RopeTubeRenderer>();
                var ties = loop.transform.GetChild(0).GetComponent<RopeTubeRenderer>();
                for (int view = 0; view < 2; view++)
                {
                    if (view == 1) ((Button)views.FindProperty("secondButton").objectReferenceValue).onClick.Invoke();
                    int holds = 0;
                    for (int frame = 1; frame <= 80; frame++)
                    {
                        if (frame == 50) loop.testMotion = true;
                        yield return null;
                        Assert.IsTrue(loop.FullContact);
                        holds += loop.ContactStats.rollbacks;
                        if (frame != 5 && frame != 45 && frame != 80) continue;
                        float outer = SurfaceIntrusion(band,ties,cloth);
                        float inner = SurfaceIntrusion(band,ties,body);
                        TestContext.WriteLine($"View {view}, frame {frame}, cloth {outer*1000:F2} mm, body {inner*1000:F2} mm, holds {holds}");
                        Assert.Less(outer,.003f,"Rope buried inside the stocking");
                        Assert.Less(inner,.003f,"Rope buried inside the leg");
                        Assert.AreEqual(0,holds,"Pose stuck on an earlier contact step");
                    }
                    loop.testMotion = false;
                }
                // Drive the same temporary Cinemachine lens as the C shortcut.
                var rig = (Component)views.FindProperty("secondCamera").objectReferenceValue;
                Quaternion originalRotation = rig.transform.localRotation;
                float originalFov = camera.fieldOfView;
                var materialPath = loop.Band;
                Assert.Greater(loop.FlyawayCount,0,"Default calf camera must show the fringe");
                loop.SendMessage("ToggleCloseup");
                for (int i = 0; i < 10; i++) yield return null;
                Assert.Greater(loop.FlyawayCount,0);
                Assert.Less(camera.fieldOfView,originalFov*.5f);
                loop.SendMessage("ToggleCloseup");
                for (int i = 0; i < 10; i++) yield return null;
                Assert.AreSame(materialPath,loop.Band);
                Assert.Greater(loop.FlyawayCount,0,"Fringe must survive returning to the normal camera");
                Assert.AreEqual(originalFov,camera.fieldOfView,.01f);
                Assert.Less(Quaternion.Angle(originalRotation,rig.transform.localRotation),.05f);
            }
            finally
            {
                if (Object.FindAnyObjectByType<LegRopeLoop>()) EditorApplication.ExecuteMenuItem(PairMenu);
                camera.targetTexture = original;
                RenderTexture.ReleaseTemporary(rt);
                Time.captureDeltaTime = capture;
            }
        }

        [UnityTest]
        public IEnumerator IdleThighBindingsFollowTheAnimatedPairWithoutSnapping()
        {
            yield return EditorSceneManager.LoadSceneInPlayMode("Assets/Scene/Girl_P.unity",
                new LoadSceneParameters(LoadSceneMode.Single));
            yield return null;
            yield return null;
            var views = new SerializedObject(GameObject.Find("Camera View UI").GetComponent("StockingCameraViewSwitcher"));
            var pull = views.FindProperty("pulls").GetArrayElementAtIndex(0).objectReferenceValue;
            var camera = (Camera)new SerializedObject(pull).FindProperty("interactionCamera").objectReferenceValue;
            var original = camera.targetTexture;
            var rt = RenderTexture.GetTemporary(1800,1080,24,RenderTextureFormat.ARGB32);
            float capture = Time.captureDeltaTime;
            try
            {
                camera.targetTexture = rt;
                Time.captureDeltaTime = 1f/60;
                for (int i = 0; i < 12; i++) yield return null;
                Assert.IsTrue(EditorApplication.ExecuteMenuItem(PairMenu));
                var loop = Object.FindAnyObjectByType<LegRopeLoop>();
                var ties = loop.transform.GetChild(0).GetComponent<RopeTubeRenderer>();
                for (int i = 0; i < 45; i++) yield return null;
                Assert.Greater(loop.FlyawayCount,0,"Default thigh camera must show the fringe");
                loop.SendMessage("ToggleCloseup");
                Assert.IsTrue(loop.FullContact);
                var mesh = ties.GetComponent<MeshFilter>().sharedMesh;
                int stride = ties.sides+1, count = mesh.vertexCount/stride;
                int turn = (count-1)/loop.Ties.Count;
                Assert.Greater(turn,0);
                var points = new System.Collections.Generic.List<Vector3>(mesh.vertexCount);
                var last = new Vector3[count];
                var velocity = new Vector3[count];
                float peakChange = 0, peakStep = 0;
                // The back splice is at the turn boundary. Track the visible middle
                // of each turn relative to both anchors during the idle sway.
                for (int frame = 0; frame < 180; frame++)
                {
                    yield return null;
                    var stats = loop.ContactStats;
                    Assert.AreEqual(0,stats.rollbacks);
                    Assert.AreEqual(0,stats.invalid);
                    mesh.GetVertices(points);
                    Assert.AreEqual(count*stride,points.Count);
                    Vector3 center = loop.Center;
                    for (int j = 0; j < count-1; j++)
                    {
                        if (Mathf.Abs(j%turn-turn/2) > turn/5) continue;
                        int k = j*stride;
                        Vector3 p = ties.transform.TransformPoint((points[k]+points[k+ties.sides/2])*.5f)-center;
                        Vector3 delta = p-last[j];
                        if (frame >= 20) peakChange = Mathf.Max(peakChange,(delta-velocity[j]).magnitude);
                        last[j] = p;
                        velocity[j] = delta;
                    }
                    if (frame >= 20) peakStep = Mathf.Max(peakStep,stats.peakMotion);
                }
                Assert.Greater(peakStep,0,"Expected live idle animation");
                TestContext.WriteLine($"Idle binding change {peakChange*1000:F3} mm, largest contact step {peakStep*1000:F3} mm");
                Assert.Less(peakChange,.00035f,"Front of a binding jerked relative to the leg pair");
                Assert.Less(peakStep,.002f,"A fitted arc jumped during idle motion");
            }
            finally
            {
                if (Object.FindAnyObjectByType<LegRopeLoop>()) EditorApplication.ExecuteMenuItem(PairMenu);
                camera.targetTexture = original;
                RenderTexture.ReleaseTemporary(rt);
                Time.captureDeltaTime = capture;
            }
        }

        static float SurfaceIntrusion(RopeTubeRenderer band, RopeTubeRenderer ties, SkinnedMeshRenderer layer)
        {
            var surface = BakeCollider(layer);
            try { return Mathf.Max(Depth(band),Depth(ties)); }
            finally
            {
                Object.Destroy(surface.sharedMesh);
                Object.Destroy(surface.gameObject);
            }

            float Depth(RopeTubeRenderer tube)
            {
                var v = tube.GetComponent<MeshFilter>().sharedMesh.vertices;
                int stride = tube.sides+1;
                float peak = 0;
                for (int i = 0; i < v.Length; i += stride)
                {
                    var p = tube.transform.TransformPoint(.5f*(v[i]+v[i+tube.sides/2]));
                    // A ray starting on a buried centre line misses the front
                    // face. Start outside, and retain near-normal hits only.
                    for (int j = 0; j < tube.sides; j++)
                    {
                        var spoke = tube.transform.TransformPoint(v[i+j])-p;
                        var dir = spoke.normalized;
                        const float reach = .026f;
                        if (!surface.Raycast(new Ray(p+reach*dir,-dir),out var hit,reach+.008f)) continue;
                        float q = Vector3.Dot(dir,hit.normal);
                        if (q >= .8f) peak = Mathf.Max(peak,spoke.magnitude+(reach-hit.distance)*q);
                    }
                }
                return peak;
            }
        }

        [UnityTest]
        public IEnumerator ContinuousWrapSharesMaterialAndSwitchesBackToClosed()
        {
            yield return EditorSceneManager.LoadSceneInPlayMode("Assets/Scene/Girl_P.unity",
                new LoadSceneParameters(LoadSceneMode.Single));
            yield return null;
            yield return null;
            float capture = Time.captureDeltaTime;
            Time.captureDeltaTime = 1f/60;
            try
            {
                var views = new SerializedObject(GameObject.Find("Camera View UI").GetComponent("StockingCameraViewSwitcher"));
                var pull = (Component)views.FindProperty("pulls").GetArrayElementAtIndex(0).objectReferenceValue;
                var host = new SerializedObject(pull);
                var camera = (Camera)host.FindProperty("interactionCamera").objectReferenceValue;
                var original = pull.GetComponent<SkinnedMeshRenderer>().sharedMesh;
                Assert.IsTrue(EditorApplication.ExecuteMenuItem(PairMenu));
                var loop = Object.FindAnyObjectByType<LegRopeLoop>();
                var tube = loop.GetComponent<RopeTubeRenderer>();
                var ties = loop.transform.GetChild(0).GetComponent<RopeTubeRenderer>();
                var flax = tube.GetComponent<MeshRenderer>().sharedMaterial;
                Assert.AreEqual("RopeLab/Flax",flax.shader.name);
                Assert.IsTrue(flax.IsKeywordEnabled("_MATERIAL_FEATURE_ANISOTROPY"));
                Assert.IsFalse(ShaderUtil.ShaderHasError(flax.shader));
                Assert.AreEqual(RopeFinish.Plies,tube.Finish);
                Assert.AreSame(flax,ties.GetComponent<MeshRenderer>().sharedMaterial);
                for (int view = 0; view < 2; view++)
                {
                    if (view == 1) ((Button)views.FindProperty("secondButton").objectReferenceValue).onClick.Invoke();
                    for (int i = 0; i < 75; i++) yield return null;
                    Assert.IsTrue(loop.Continuous);
                    Assert.IsTrue(loop.FullContact);
                    var stats = loop.ContactStats;
                    TestContext.WriteLine($"Full contact {view}: {stats.self} self, {stats.between} between, {stats.retained} retained, {stats.pairs} candidates, {stats.rebuilds} rebuilds, {stats.rollbacks} rollback, overlap={1000*stats.peakOverlap:F3} mm, peak strain={stats.peakStrain:P1}");
                    Assert.AreEqual(0,stats.rollbacks);
                    Assert.Greater(stats.between,0);
                    Assert.Greater(stats.self,0);
                    Assert.Greater(stats.retained,0);
                    Assert.LessOrEqual(stats.peakStrain,loop.dynamics.strainLimit);
                    var band = loop.Band;
                    var binding = loop.Ties;
                    Assert.AreEqual(7,band.Count);
                    Assert.AreEqual(3,binding.Count);
                    CheckContinuous(tube,band);
                    CheckContinuous(ties,binding);
                    CheckProfile(loop);
                    CheckRestAndWake(loop,ties);
                    CheckFinishes(loop,tube,ties,flax);
                    CheckDistanceDetail(loop,tube,ties,view == 0 ? .0082f : .0062f);
                    Assert.AreEqual(binding.Budget.Active,3*loop.TargetLength,.0001);
                    double before = binding.Budget.Active;
                    float origin = band.Coordinate(3,0);
                    loop.heatMap = true;
                    yield return null;
                    var material = tube.GetComponent<MeshRenderer>().sharedMaterial;
                    Assert.AreNotSame(flax,material);
                    Assert.IsFalse(ShaderUtil.ShaderHasError(material.shader));
                    var mesh = tube.GetComponent<MeshFilter>().sharedMesh;
                    Assert.AreEqual(mesh.vertexCount,mesh.colors32.Length);
                    var points = mesh.vertices;
                    int stride = tube.sides+1, samples = (points.Length/stride-1)/7;
                    Vector3 ScreenPoint(int j)
                    {
                        int k = j*stride;
                        var p = (points[k]+points[k+tube.sides/2])*.5f;
                        return camera.WorldToScreenPoint(tube.transform.TransformPoint(p));
                    }
                    int pick = 3*samples+2;
                    for (int j = pick+1; j < 4*samples-2; j++)
                        if (ScreenPoint(j).z < ScreenPoint(pick).z) pick = j;
                    Vector2 pos = ScreenPoint(pick);
                    Assert.IsTrue(loop.TryGrab(camera,pos,true));
                    Assert.IsTrue(band.Held);
                    loop.Drag(pos+((Vector2)(ScreenPoint(pick+1)-ScreenPoint(pick-1))).normalized*65);
                    yield return null;
                    Assert.IsFalse(loop.Sleeping);
                    for (int i = 1; i < 25; i++) yield return null;
                    Assert.Greater(Mathf.Abs(band.Coordinate(3,0)-origin),.0001f);
                    Assert.AreEqual(band.Coordinate(3,0),mesh.uv[3*samples*stride].y*tube.repeatLength,.00001f);
                    Assert.AreEqual(before,binding.Budget.Active,.00001);
                    loop.Release();
                    Assert.IsFalse(band.Held);
                    var rig = pull.GetComponentInParent<Animator>();
                    CheckBindingDrag(loop,ties,camera,rig,view == 1);
                    CheckAlongBinding(loop,ties,camera);
                    loop.heatMap = false;
                    loop.released = loop.hideRope = true;
                    for (int i = 0; i < 100; i++) yield return null;
                    Assert.Greater(binding.Budget.Active,before+.005);
                    Assert.AreSame(flax,tube.GetComponent<MeshRenderer>().sharedMaterial);
                    loop.released = loop.hideRope = false;
                    loop.testMotion = true;
                    for (int i = 0; i < 60; i++) yield return null;
                    Assert.Greater(loop.RequestedSpan-loop.ActualSpan,.02f);
                    CheckContinuous(tube,band);
                    CheckContinuous(ties,binding);
                    loop.testMotion = false;
                    loop.segmentDynamics = false;
                    yield return null;
                    Assert.IsTrue(loop.Continuous);
                    Assert.IsFalse(loop.FullContact);
                    loop.segmentDynamics = true;
                    loop.continuous = false;
                    yield return null;
                    Assert.IsFalse(loop.Continuous);
                    Assert.AreEqual(RopeFinish.Twill,tube.Finish);
                    Assert.IsFalse(loop.Dragging);
                    loop.heatMap = true;
                    loop.continuous = true;
                    yield return null;
                    Assert.AreNotSame(band,loop.Band);
                    Assert.AreSame(material,tube.GetComponent<MeshRenderer>().sharedMaterial);
                    loop.heatMap = false;
                    yield return null;
                    Assert.AreSame(flax,tube.GetComponent<MeshRenderer>().sharedMaterial);
                }
                Assert.IsTrue(EditorApplication.ExecuteMenuItem(PairMenu));
                yield return null;
                Assert.AreSame(original,pull.GetComponent<SkinnedMeshRenderer>().sharedMesh);
            }
            finally
            {
                Time.captureDeltaTime = capture;
                if (Object.FindAnyObjectByType<LegRopeLoop>()) EditorApplication.ExecuteMenuItem(PairMenu);
            }
        }

        static void CheckFinishes(LegRopeLoop loop, RopeTubeRenderer tube, RopeTubeRenderer ties, Material flax)
        {
            var band = loop.Band;
            loop.automaticDetail = false;
            float depth = flax.GetFloat("_Profile");
            var block = new MaterialPropertyBlock();
            foreach (var mode in new[] {RopeFinish.Twill,RopeFinish.Fiber,RopeFinish.Plies})
            {
                loop.finish = mode;
                loop.Advance(1f/60);
                Assert.AreSame(band,loop.Band);
                Assert.IsTrue(loop.Sleeping);
                foreach (var part in new[] {tube,ties})
                {
                    var renderer = part.GetComponent<MeshRenderer>();
                    Assert.AreEqual(mode,part.Finish);
                    Assert.AreEqual(mode != RopeFinish.Twill,renderer.sharedMaterial == flax);
                    renderer.GetPropertyBlock(block);
                    Assert.AreEqual(mode == RopeFinish.Fiber,block.HasFloat("_Profile"));
                    if (mode == RopeFinish.Fiber) Assert.AreEqual(0,block.GetFloat("_Profile"));
                }
            }
            Assert.AreEqual(depth,flax.GetFloat("_Profile"));
            loop.automaticDetail = true;
        }

        static void CheckDistanceDetail(LegRopeLoop loop, RopeTubeRenderer tube, RopeTubeRenderer ties, float pitch)
        {
            var original = loop.detailCamera;
            var camera = new GameObject("Rope detail test").AddComponent<Camera>();
            camera.enabled = false;
            camera.orthographic = true;
            camera.transform.position = loop.Center-Vector3.forward;
            var rt = RenderTexture.GetTemporary(512,512);
            camera.targetTexture = rt;
            var rope = loop.Band;
            double length = rope.Budget.Active;
            loop.detailCamera = camera;
            try
            {
                Sample(5,RopeFinish.Fiber,false);
                Sample(7,RopeFinish.Fiber,false);
                Sample(8.2f,RopeFinish.Plies,true);
                Sample(12,RopeFinish.Plies,true);
                int normalTies = ties.VisibleFlyaways;
                Sample(15,RopeFinish.Plies,true);
                Sample(7,RopeFinish.Plies,true);
                Sample(40,RopeFinish.Plies,true);
                Assert.Greater(ties.VisibleFlyaways,normalTies,"Zoom should fill in the finer hairs");
                var fringe = tube.transform.Find("Flax • loose fibers").GetComponent<MeshFilter>();
                var mesh = fringe.sharedMesh;
                Assert.AreEqual(30*tube.VisibleFlyaways,mesh.GetIndexCount(0));
                var vertices = mesh.vertices;
                var uv = new System.Collections.Generic.List<Vector4>();
                mesh.GetUVs(0,uv);
                Assert.AreEqual(-1,uv[0].z);
                Assert.AreEqual(-3,uv[1].z);
                Assert.Greater(Vector3.Distance(vertices[0],vertices[1]),Vector3.Distance(vertices[10],vertices[11]));
                loop.showFlyaways = false;
                Sample(40,RopeFinish.Plies,false);
                Assert.IsFalse(fringe.GetComponent<Renderer>().enabled);
                loop.showFlyaways = true;
                Sample(40,RopeFinish.Plies,true);
                Assert.AreSame(mesh,fringe.sharedMesh);
                CollectionAssert.AreEqual(vertices,mesh.vertices);
                var position = camera.transform.position;
                camera.transform.position = position+Vector3.right*5;
                Sample(40,RopeFinish.Plies,false);
                camera.transform.position = position;
                Sample(40,RopeFinish.Plies,true);
                CollectionAssert.AreEqual(vertices,mesh.vertices);
                loop.hideRope = true;
                Sample(40,RopeFinish.Plies,false);
                loop.hideRope = false;
                loop.heatMap = true;
                Sample(40,RopeFinish.Twill,false);
                loop.heatMap = false;
                Sample(40,RopeFinish.Plies,true);
                Sample(5,RopeFinish.Fiber,false);
            }
            finally
            {
                loop.detailCamera = original;
                camera.targetTexture = null;
                RenderTexture.ReleaseTemporary(rt);
                Object.Destroy(camera.gameObject);
                loop.Advance(0);
            }

            void Sample(float pixels, RopeFinish expected, bool fuzzy)
            {
                camera.orthographicSize = .5f*rt.height*pitch*RopeBundleSolver.Diameter/pixels;
                loop.Advance(0);
                Assert.AreSame(rope,loop.Band);
                Assert.AreEqual(length,rope.Budget.Active);
                Assert.IsTrue(loop.Sleeping);
                Assert.AreEqual(0,loop.ContactStats.ticks);
                Assert.AreEqual(expected,tube.Finish);
                Assert.AreEqual(expected,ties.Finish);
                Assert.AreEqual(fuzzy,tube.VisibleFlyaways > 0);
                Assert.AreEqual(fuzzy,ties.VisibleFlyaways > 0);
            }
        }

        static void CheckRestAndWake(LegRopeLoop loop, RopeTubeRenderer ties)
        {
            const float dt = 1f/60;
            for (int i = 0; i < 120 && !loop.Sleeping; i++) loop.Advance(dt);
            Assert.IsTrue(loop.Sleeping);
            var mesh = ties.GetComponent<MeshFilter>().sharedMesh;
            var settled = mesh.vertices;
            for (int i = 0; i < 120; i++) loop.Advance(dt);
            Assert.AreEqual(0,loop.ContactStats.ticks);
            CollectionAssert.AreEqual(settled,mesh.vertices);
            float twist = loop.dynamics.twist;
            loop.dynamics.twist *= .8f;
            loop.Advance(dt);
            Assert.IsFalse(loop.Sleeping);
            Assert.AreEqual(2,loop.ContactStats.ticks);
            loop.dynamics.twist = twist;
            for (int i = 0; i < 120 && !loop.Sleeping; i++) loop.Advance(dt);
            Assert.IsTrue(loop.Sleeping);
        }

        static void CheckAlongBinding(LegRopeLoop loop, RopeTubeRenderer tube, Camera camera)
        {
            var v = tube.GetComponent<MeshFilter>().sharedMesh.vertices;
            int stride = tube.sides+1;
            int n = (v.Length/stride-1)/3;
            Vector3 At(int i) => camera.WorldToScreenPoint(tube.transform.TransformPoint(
                (v[i*stride]+v[i*stride+tube.sides/2])*.5f));
            int pick = n+1;
            for (int i = pick+1; i < 2*n; i++) if (At(i).z < At(pick).z) pick = i;
            Vector2 point = At(pick);
            Assert.IsTrue(loop.TryGrab(camera,point,true));
            Assert.IsTrue(loop.Ties.Held);
            float original = loop.Ties.Coordinate(1,.5f);
            double primary = loop.Band.Budget.Active;
            loop.Drag(point+((Vector2)(At(pick+1)-At(pick-1))).normalized*18);
            for (int i = 0; i < 24; i++) loop.Advance(1f/60);
            Assert.Greater(Mathf.Abs(original-loop.Ties.Coordinate(1,.5f)),.0001f);
            Assert.AreEqual(primary,loop.Band.Budget.Active,.00001);
            loop.Release();
        }

        static void CheckContinuous(RopeTubeRenderer tube, RopeInstance rope)
        {
            var mesh = tube.GetComponent<MeshFilter>().sharedMesh;
            int stride = tube.sides+1, count = mesh.vertexCount/stride-1;
            Assert.AreEqual(0,count%rope.Count);
            Assert.AreEqual(count*tube.sides*6,mesh.triangles.Length);
            var uv = mesh.uv;
            var v = mesh.vertices;
            Vector3 Center(int i) => (v[i*stride]+v[i*stride+tube.sides/2])*.5f;
            float peak = 0, stretch = 0;
            int corner = 0, longest = 0;
            for (int i = 1; i <= count; i++)
            {
                Assert.Greater(uv[i*stride].y,uv[(i-1)*stride].y);
                float strain = Vector3.Distance(Center(i),Center(i-1))/((uv[i*stride].y-uv[(i-1)*stride].y)*tube.repeatLength)-1;
                if (strain > stretch) { stretch = strain; longest = i-1; }
                if (i == count) continue;
                float angle = Vector3.Angle(Center(i)-Center(i-1),Center(i+1)-Center(i));
                if (angle > peak) { peak = angle; corner = i; }
            }
            TestContext.WriteLine($"Corner {corner}, highest segment strain {stretch:P1} at {longest}");
            Assert.AreEqual(rope.Budget.Active,uv.Last().y*tube.repeatLength,.00001);
            Assert.AreEqual(rope.Budget.Total,Enumerable.Range(0,rope.Count).Sum(i => rope.Read(i).rest)+rope.Budget.Reserve,.00001);
            TestContext.WriteLine($"Continuous {rope.Count}: sharpest bend {peak:F1} deg, strain [%] "+
                string.Join(", ",Enumerable.Range(0,rope.Count).Select(i => (100*rope.Read(i).strain).ToString("F2"))));
            Assert.Less(peak,35);
        }

        [UnityTest]
        public IEnumerator PairedWrapFollowsBothLegsAndClosesEveryTurn()
        {
            yield return EditorSceneManager.LoadSceneInPlayMode("Assets/Scene/Girl_P.unity",
                new LoadSceneParameters(LoadSceneMode.Single));
            yield return null;
            yield return null;
            var views = new SerializedObject(GameObject.Find("Camera View UI").GetComponent("StockingCameraViewSwitcher"));
            var pull = (Component)views.FindProperty("pulls").GetArrayElementAtIndex(0).objectReferenceValue;
            var host = new SerializedObject(pull);
            var cloth = pull.GetComponent<SkinnedMeshRenderer>();
            var body = (SkinnedMeshRenderer)host.FindProperty("legRenderer").objectReferenceValue;
            var camera = (Camera)host.FindProperty("interactionCamera").objectReferenceValue;
            var originalBody = body.sharedMesh;
            var originalCloth = cloth.sharedMesh;
            bool input = host.FindProperty("enableMouseInput").boolValue;
            float capture = Time.captureDeltaTime;
            Time.captureDeltaTime = 1f/60;
            try
            {
                Assert.IsTrue(EditorApplication.ExecuteMenuItem(PairMenu));
                var loop = Object.FindAnyObjectByType<LegRopeLoop>();
                Assert.IsTrue(loop && loop.Paired);
                // Keep the original closed-loop checks as the A/B reference.
                loop.continuous = false;
                for (int view = 0; view < 2; view++)
                {
                    if (view == 1) ((Button)views.FindProperty("secondButton").objectReferenceValue).onClick.Invoke();
                    for (int f = 0; f < 75; f++) yield return null;
                    Assert.IsTrue(loop.Ready);
                    Assert.AreEqual(originalBody.blendShapeCount+1,body.sharedMesh.blendShapeCount);
                    Assert.AreEqual(originalCloth.blendShapeCount+1,cloth.sharedMesh.blendShapeCount);
                    var band = loop.GetComponent<RopeTubeRenderer>();
                    var cinch = loop.transform.GetChild(0).GetComponent<RopeTubeRenderer>();
                    CheckTurns(band,7);
                    CheckTurns(cinch,3);
                    TestContext.WriteLine($"Cinch: length={loop.BindingLength*1000:F1} mm, target={loop.TargetLength*1000:F1} mm, load={loop.BindingLoad:F3}");
                    Assert.Greater(loop.TargetLength,0);
                    Assert.Greater(loop.BindingLoad,0);
                    Assert.Less(Mathf.Abs(loop.BindingLength/loop.TargetLength-1),.025f);
                    float tightLength = loop.BindingLength, tightLoad = loop.BindingLoad;
                    float repeats = cinch.GetComponent<MeshFilter>().sharedMesh.uv.Last().y;
                    CheckProfile(loop);
                    var viewport = camera.WorldToViewportPoint(cinch.GetComponent<MeshRenderer>().bounds.center);
                    Assert.That(viewport.x,Is.InRange(0f,1f));
                    Assert.That(viewport.y,Is.InRange(0f,1f));
                    Assert.Greater(viewport.z,0);
                    CheckBothSides(band,cloth,body);
                    Assert.Greater(loop.Contacts,0);
                    CheckStrandDrag(loop,band,camera);
                    var animator = pull.GetComponentInParent<Animator>();
                    CheckBindingDrag(loop,cinch,camera,animator,view == 1);
                    var hip = animator.GetBoneTransform(HumanBodyBones.LeftUpperLeg);
                    var knee = animator.GetBoneTransform(HumanBodyBones.LeftLowerLeg);
                    var foot = animator.GetBoneTransform(HumanBodyBones.LeftFoot);
                    float thighLength = Vector3.Distance(hip.position,knee.position);
                    float shinLength = Vector3.Distance(knee.position,foot.position);
                    float initial = loop.ActualSpan;
                    loop.testMotion = true;
                    for (int f = 0; f < 48; f++) yield return null;
                    float limited = loop.ActualSpan;
                    TestContext.WriteLine($"View {view}: requested={loop.RequestedSpan:F4}, limited={limited:F4} m");
                    Assert.Greater(loop.RequestedSpan-limited,.020f);
                    Assert.Less(Mathf.Abs(initial-limited),.004f);
                    Assert.AreEqual(thighLength,Vector3.Distance(hip.position,knee.position),.0001f);
                    Assert.AreEqual(shinLength,Vector3.Distance(knee.position,foot.position),.0001f);
                    CheckBothSides(band,cloth,body);
                    loop.released = true;
                    for (int f = 0; f < 65; f++) yield return null;
                    TestContext.WriteLine($"View {view}: released={loop.ActualSpan:F4} m");
                    Assert.AreEqual(loop.RequestedSpan,loop.ActualSpan,.0001f);
                    Assert.Greater(loop.ActualSpan-limited,.020f);
                    Assert.Greater(loop.BindingLength,tightLength*1.15f);
                    Assert.Less(loop.BindingLoad,tightLoad);
                    Assert.AreEqual(repeats,cinch.GetComponent<MeshFilter>().sharedMesh.uv.Last().y,.0001f);
                    loop.RestorePose();
                    var unmodified = hip.localRotation;
                    var ankle = foot.localRotation;
                    for (int f = 0; f < 10; f++) loop.Advance(1f/60);
                    Assert.Greater(Quaternion.Angle(unmodified,hip.localRotation),1);
                    loop.RestorePose();
                    Assert.Less(Quaternion.Angle(unmodified,hip.localRotation),.08f);
                    Assert.Less(Quaternion.Angle(ankle,foot.localRotation),.08f);
                    loop.released = loop.testMotion = false;
                    for (int f = 0; f < 55; f++) yield return null;
                }
                loop.released = loop.hideRope = true;
                for (int i = 0; i < 65; i++) yield return null;
                Assert.IsTrue(loop.GetComponentsInChildren<MeshRenderer>().All(r => !r.enabled));
                Assert.Less(cloth.GetBlendShapeWeight(originalCloth.blendShapeCount),.3f);
                Assert.IsTrue(EditorApplication.ExecuteMenuItem(LoopMenu));
                yield return null;
                Assert.IsFalse(Object.FindAnyObjectByType<LegRopeLoop>().Paired);
                Assert.IsTrue(EditorApplication.ExecuteMenuItem(LoopMenu));
                yield return null;
                Assert.AreSame(originalBody,body.sharedMesh);
                Assert.AreSame(originalCloth,cloth.sharedMesh);
                host.Update();
                Assert.AreEqual(input,host.FindProperty("enableMouseInput").boolValue);
            }
            finally
            {
                Time.captureDeltaTime = capture;
                var active = Object.FindAnyObjectByType<LegRopeLoop>();
                if (active) EditorApplication.ExecuteMenuItem(active.Paired ? PairMenu : LoopMenu);
            }
        }

        static void CheckProfile(LegRopeLoop loop)
        {
            var spans = new Vector2[RopeGatherSolver.Spans];
            var ring = new Vector2[RopeGatherSolver.RingNodes];
            Assert.IsTrue(loop.ReadSection(spans,ring));
            float turn = 0, clearance = float.MaxValue;
            for (int i = 0; i < ring.Length; i++)
            {
                Vector2 p = ring[i], d = ring[(i+1)%ring.Length]-p;
                Vector2 next = ring[(i+2)%ring.Length]-ring[(i+1)%ring.Length];
                turn = Mathf.Max(turn,Vector2.Angle(d,next));
                foreach (Vector2 center in spans)
                {
                    Vector2 closest = p+d*Mathf.Clamp01(Vector2.Dot(center-p,d)/d.sqrMagnitude);
                    clearance = Mathf.Min(clearance,Vector2.Distance(closest,center));
                }
            }
            float contact = .5f*(RopeBundleSolver.Diameter+RopeBundleSolver.TieDiameter);
            TestContext.WriteLine($"Binding profile: peak turn {turn:F1} degrees, center distance {clearance:F3} pitches");
            Assert.Less(turn,35);
            Assert.That(clearance,Is.InRange(contact-.05f,contact+.05f));
        }

        static void CheckStrandDrag(LegRopeLoop loop, RopeTubeRenderer band, Camera camera)
        {
            var mesh = band.GetComponent<MeshFilter>().sharedMesh;
            var before = mesh.vertices;
            int block = before.Length/7, stride = band.sides+1;
            Vector3 Center(Vector3[] vertices, int i) => band.transform.TransformPoint(
                (vertices[i]+vertices[i+band.sides/2])*.5f);
            int front = 2*block;
            for (int i = front+stride; i < 3*block; i += stride)
                if (camera.WorldToScreenPoint(Center(before,i)).z < camera.WorldToScreenPoint(Center(before,front)).z)
                    front = i;
            Vector2 start = camera.WorldToScreenPoint(Center(before,front));
            Assert.IsTrue(loop.TryGrab(camera,start));
            loop.Drag(camera.WorldToScreenPoint(Center(before,front)+loop.Axis*.015f));
            for (int i = 0; i < 20; i++) loop.Advance(1f/60);
            var after = mesh.vertices;
            float move = Vector3.Dot(Center(after,front+block)-Center(before,front+block),loop.Axis);
            TestContext.WriteLine($"Drag: neighbouring row moved {move*1000:F2} mm");
            Assert.Greater(move,.0005f);
            loop.Release();
            Assert.IsFalse(loop.Dragging);
        }

        static void CheckBindingDrag(LegRopeLoop loop, RopeTubeRenderer cinch, Camera camera, Animator rig, bool calf)
        {
            var mesh = cinch.GetComponent<MeshFilter>().sharedMesh;
            var before = mesh.vertices;
            int block = before.Length/3, stride = cinch.sides+1;
            Vector3 Center(Vector3[] vertices, int i) => cinch.transform.TransformPoint(
                (vertices[i]+vertices[i+cinch.sides/2])*.5f);
            // Pick the foremost visible segment. A curved closed loop need not have a long straight edge.
            Vector3 front = default;
            float depth = float.PositiveInfinity;
            for (int i = 0; i < block-stride; i += stride)
            {
                Vector3 p = (Center(before,i)+Center(before,i+stride))*.5f;
                float z = camera.WorldToScreenPoint(p).z;
                if (z >= depth) continue;
                front = p;
                depth = z;
            }
            Vector3 across = (Center(before,block)-Center(before,0)).normalized;
            Assert.IsTrue(loop.TryGrab(camera,camera.WorldToScreenPoint(front)));
            loop.Drag(camera.WorldToScreenPoint(front+across*.015f));
            for (int i = 0; i < 20; i++) loop.Advance(1f/60);
            float move = Vector3.Dot(Center(mesh.vertices,block)-Center(before,block),across);
            TestContext.WriteLine($"Drag: neighbouring binding moved {move*1000:F2} mm");
            Assert.Greater(move,.0005f);
            // Maintain the sideways pull while closing and staggering the two legs.
            Transform a = rig.GetBoneTransform(HumanBodyBones.LeftUpperLeg);
            Transform b = rig.GetBoneTransform(HumanBodyBones.RightUpperLeg);
            Transform knee = rig.GetBoneTransform(HumanBodyBones.LeftLowerLeg);
            loop.RestorePose();
            Quaternion qa = a.rotation, qb = b.rotation;
            Vector3 lateral = (b.position-a.position).normalized;
            Vector3 forward = Vector3.Cross(knee.position-a.position,lateral).normalized;
            float penetration = 0;
            var overlaps = new float[81];
            try
            {
                for (int frame = 0; frame <= 80; frame++)
                {
                    loop.RestorePose();
                    float t = Mathf.Sin(frame*Mathf.PI/80);
                    float angle = t*(calf ? 1.7f : 3.7f);
                    a.rotation = Quaternion.AngleAxis(angle,forward)*Quaternion.AngleAxis(1.4f*t,lateral)*qa;
                    b.rotation = Quaternion.AngleAxis(-angle,forward)*Quaternion.AngleAxis(-1.4f*t,lateral)*qb;
                    loop.Drag(camera.WorldToScreenPoint(front+across*(.015f*Mathf.Cos(frame*.09f))));
                    loop.Advance(1f/60);
                    if (loop.FullContact)
                    {
                        Assert.IsFalse(loop.Sleeping);
                        Assert.AreEqual(0,loop.ContactStats.rollbacks);
                        Assert.AreEqual(0,loop.ContactStats.invalid);
                        overlaps[frame] = loop.ContactStats.peakOverlap;
                    }
                    if (frame%5 == 0)
                        penetration = Mathf.Max(penetration,CheckCrossings(loop.GetComponent<RopeTubeRenderer>(),cinch,lateral,loop.Continuous));
                }
            }
            finally
            {
                loop.Release();
                loop.RestorePose();
                a.rotation = qa;
                b.rotation = qb;
            }
            TestContext.WriteLine($"Inward motion: maximum sampled binding overlap {penetration*1000:F3} mm");
            Assert.Less(penetration,.0005f);
            if (loop.FullContact)
            {
                System.Array.Sort(overlaps);
                float radius = .5f*Vector3.Distance(before[0],before[cinch.sides/2]);
                TestContext.WriteLine($"All contacts: frame P95 {overlaps[76]*1000:F3} mm, peak {overlaps[80]*1000:F3} mm, radius {radius*1000:F3} mm");
                Assert.LessOrEqual(overlaps[76],.1f*radius);
                Assert.LessOrEqual(overlaps[80],.3f*radius);
            }
        }

        static float CheckCrossings(RopeTubeRenderer band, RopeTubeRenderer cinch, Vector3 lateral, bool continuous)
        {
            // Measure the rendered centre lines, including the closed seam and the
            // entire leg arcs. Checking only the solver's free nodes misses the joins.
            Vector3[] Centers(RopeTubeRenderer tube, out float radius)
            {
                var v = tube.GetComponent<MeshFilter>().sharedMesh.vertices;
                radius = Vector3.Distance(v[0],v[tube.sides/2])*.5f;
                var points = new Vector3[v.Length/(tube.sides+1)];
                for (int i = 0; i < points.Length; i++)
                {
                    int k = i*(tube.sides+1);
                    points[i] = tube.transform.TransformPoint((v[k]+v[k+tube.sides/2])*.5f);
                }
                return points;
            }
            var turns = Centers(band,out float r);
            var rings = Centers(cinch,out float t);
            int stride = rings.Length/3, turn = turns.Length/7;
            float worst = 0;
            for (int i = 0; i < rings.Length-1; i++)
            {
                if (!continuous && (i+1)%stride == 0) continue;
                Vector3 p = rings[i], q = rings[i+1];
                float Gap(Vector3 a, Vector3 b)
                {
                    var uv = RopeSolver.Closest(p,q,a,b);
                    return Vector3.Distance(Vector3.Lerp(p,q,uv.x),Vector3.Lerp(a,b,uv.y));
                }
                int next = continuous ? i+stride/2 : (i/stride+1)*stride;
                for (int j = next; j < rings.Length-1; j++)
                {
                    if (!continuous && (j+1)%stride == 0) continue;
                    worst = Mathf.Max(worst,2*t-Gap(rings[j],rings[j+1]));
                }
                if (i+stride < rings.Length)
                    Assert.Greater(Vector3.Dot(rings[i+stride]-p,lateral),0);
                for (int j = 0; j < turns.Length-1; j++)
                {
                    if (!continuous && (j+1)%turn == 0) continue;
                    worst = Mathf.Max(worst,r+t-Gap(turns[j],turns[j+1]));
                }
            }
            return worst;
        }

        static void CheckTurns(RopeTubeRenderer tube, int turns)
        {
            var mesh = tube.GetComponent<MeshFilter>().sharedMesh;
            var v = mesh.vertices;
            var uv = mesh.uv;
            int stride = tube.sides+1, block = v.Length/turns;
            Assert.AreEqual(0,v.Length%(turns*stride));
            Assert.AreEqual(turns*(block/stride-1)*tube.sides*6,mesh.triangles.Length);
            Vector3 Center(int i) => (v[i]+v[i+tube.sides/2])*.5f;
            float peak = 0;
            for (int i = 0; i < turns; i++)
            {
                int first = i*block, last = first+block-stride;
                for (int j = 0; j < stride; j++)
                    Assert.Less(Vector3.Distance(v[first+j],v[last+j]),1e-6f);
                Assert.AreEqual(Mathf.Round(uv[last].y),uv[last].y,.0001f);
                float min = float.PositiveInfinity, max = 0;
                for (int k = first; k < last; k += stride)
                {
                    Vector3 p = Center(k), prev = Center(k == first ? last-stride : k-stride);
                    Vector3 edge = Center(k+stride)-p;
                    peak = Mathf.Max(peak,Vector3.Angle(p-prev,edge));
                    float density = (uv[k+stride].y-uv[k].y)/edge.magnitude;
                    min = Mathf.Min(min,density);
                    max = Mathf.Max(max,density);
                }
                Assert.Greater(min,0);
                Assert.Less(max/min,1.01f);
            }
            TestContext.WriteLine($"{turns} turns: peak rendered bend {peak:F1} degrees");
            Assert.Less(peak,turns == RopeBundleSolver.Bindings ? 16f : 24f);
        }

        static void CheckBothSides(RopeTubeRenderer tube, SkinnedMeshRenderer cloth, SkinnedMeshRenderer body)
        {
            var v = tube.GetComponent<MeshFilter>().sharedMesh.vertices;
            int stride = tube.sides+1, samples = v.Length/stride/7-1;
            var surface = BakeCollider(cloth);
            var skin = BakeCollider(body);
            try
            {
                float error = 0, gap = float.PositiveInfinity, spacing = float.PositiveInfinity;
                int contacts = 0;
                Vector3 Center(int i) => tube.transform.TransformPoint((v[i]+v[i+tube.sides/2])*.5f);
                for (int row = 0; row < 7; row++)
                for (int half = 0; half < 2; half++)
                {
                    int touches = 0;
                    for (int k = 0; k < samples/2; k++)
                    {
                        int index = (row*(samples+1)+half*samples/2+k)*stride;
                        Vector3 center = Center(index);
                        if (row > 0) spacing = Mathf.Min(spacing,Vector3.Distance(center,Center(index-(samples+1)*stride)));
                        Vector3 inner = tube.transform.TransformPoint(v[index+3*tube.sides/4]);
                        var ray = new Ray(center,inner-center);
                        float radius = Vector3.Distance(inner,center);
                        if (!surface.Raycast(ray,out var hit,radius+.0015f)) continue;
                        error = Mathf.Max(error,radius-hit.distance);
                        Assert.IsTrue(skin.Raycast(ray,out var under,.03f));
                        gap = Mathf.Min(gap,under.distance-hit.distance);
                        touches++;
                    }
                    Assert.Greater(touches,samples/4,$"Row {row}, side {half}");
                    contacts += touches;
                }
                TestContext.WriteLine($"Pair: {contacts}/{7*samples} contacts, overlap={error*1000:F2} mm, gap={gap*1000:F2} mm, spacing={spacing*1000:F2} mm");
                Assert.Greater(gap,0);
                Assert.Less(error,.0015f);
                Assert.Greater(spacing,.005f);
            }
            finally
            {
                Object.Destroy(surface.sharedMesh);
                Object.Destroy(surface.gameObject);
                Object.Destroy(skin.sharedMesh);
                Object.Destroy(skin.gameObject);
            }
        }

        [UnityTest]
        public IEnumerator SingleLoopCompressesBothLayersAndRestores()
        {
            yield return EditorSceneManager.LoadSceneInPlayMode("Assets/Scene/Girl_P.unity",
                new LoadSceneParameters(LoadSceneMode.Single));
            yield return null;
            yield return null;
            var views = new SerializedObject(GameObject.Find("Camera View UI").GetComponent("StockingCameraViewSwitcher"));
            var pull = (Component)views.FindProperty("pulls").GetArrayElementAtIndex(0).objectReferenceValue;
            var host = new SerializedObject(pull);
            var cloth = pull.GetComponent<SkinnedMeshRenderer>();
            var body = (SkinnedMeshRenderer)host.FindProperty("legRenderer").objectReferenceValue;
            var camera = (Camera)host.FindProperty("interactionCamera").objectReferenceValue;
            var originalCloth = cloth.sharedMesh;
            var originalBody = body.sharedMesh;
            bool input = host.FindProperty("enableMouseInput").boolValue;
            float capture = Time.captureDeltaTime;
            Time.captureDeltaTime = 1f/60;
            try
            {
                Assert.IsTrue(EditorApplication.ExecuteMenuItem(LoopMenu));
                var loop = Object.FindAnyObjectByType<LegRopeLoop>();
                Assert.IsNotNull(loop);
                host.Update();
                Assert.IsFalse(host.FindProperty("enableMouseInput").boolValue);
                for (int i = 0; i < 4; i++)
                {
                    if (i == 2) ((Button)views.FindProperty("secondButton").objectReferenceValue).onClick.Invoke();
                    loop.rightLeg = i%2 == 1;
                    for (int frame = 0; frame < 55; frame++) yield return null;
                    Assert.IsTrue(loop.Ready);
                    Assert.AreEqual(loop.tightness,loop.Pressure,.001f);
                    Assert.AreEqual(originalBody.blendShapeCount+1,body.sharedMesh.blendShapeCount);
                    Assert.AreEqual(originalCloth.blendShapeCount+1,cloth.sharedMesh.blendShapeCount);
                    CheckIndent(body,loop,false);
                    CheckIndent(cloth,loop,true);
                    CheckLoopContact(cloth,body,loop);
                    var tie = loop.transform.GetChild(0).GetComponent<MeshRenderer>();
                    var viewport = camera.WorldToViewportPoint(tie.bounds.center);
                    Assert.That(viewport.x,Is.InRange(0f,1f));
                    Assert.That(viewport.y,Is.InRange(0f,1f));
                    Assert.Greater(viewport.z,0);
                    Assert.Greater(Vector3.Dot(camera.transform.position-loop.Center,tie.bounds.center-loop.Center),0);
                }
                loop.hideRope = true;
                yield return null;
                Assert.IsTrue(loop.GetComponentsInChildren<MeshRenderer>().All(r => !r.enabled));
                Assert.Greater(loop.Pressure,.8f);
                loop.released = true;
                yield return null;
                Assert.That(loop.Pressure,Is.InRange(.1f,.84f));
                for (int f = 0; f < 60; f++) yield return null;
                Assert.Less(cloth.GetBlendShapeWeight(originalCloth.blendShapeCount),.3f);
                Assert.Less(body.GetBlendShapeWeight(originalBody.blendShapeCount),.3f);
                loop.hideRope = loop.released = false;
                loop.tightness = 1;
                for (int f = 0; f < 55; f++) yield return null;
                Assert.AreEqual(1f,loop.Pressure,.001f);
                Assert.IsTrue(loop.GetComponentsInChildren<MeshRenderer>().All(r => r.enabled));
                CheckLoopContact(cloth,body,loop);
                // Refit at the narrowest setting while fully tightened, including the coarser skin.
                loop.imprintWidth = .6f;
                for (int i = 0; i < 4; i++)
                {
                    if (i == 2) ((Button)views.FindProperty("firstButton").objectReferenceValue).onClick.Invoke();
                    loop.rightLeg = i%2 == 1;
                    for (int frame = 0; frame < 55; frame++) yield return null;
                    CheckIndent(cloth,loop,true);
                    CheckLoopContact(cloth,body,loop);
                }
                Assert.IsTrue(EditorApplication.ExecuteMenuItem(Menu));
                yield return null;
                Assert.IsFalse(loop);
                Assert.AreSame(originalBody,body.sharedMesh);
                Assert.AreSame(originalCloth,cloth.sharedMesh);
                Assert.IsNotNull(Object.FindAnyObjectByType<RopeSimulationDriver>());
                Assert.IsTrue(EditorApplication.ExecuteMenuItem(Menu));
                yield return null;
                host.Update();
                Assert.AreEqual(input,host.FindProperty("enableMouseInput").boolValue);
            }
            finally
            {
                Time.captureDeltaTime = capture;
                if (Object.FindAnyObjectByType<LegRopeLoop>()) EditorApplication.ExecuteMenuItem(LoopMenu);
                if (Object.FindAnyObjectByType<RopeSimulationDriver>()) EditorApplication.ExecuteMenuItem(Menu);
            }
        }

        // Compare two bakes in exactly the same pose, including the actor's own corrective shapes.
        static void CheckIndent(SkinnedMeshRenderer layer, LegRopeLoop loop, bool cloth)
        {
            var mesh = new Mesh();
            int index = layer.sharedMesh.GetBlendShapeIndex("RopeLab_Pressure");
            float weight = layer.GetBlendShapeWeight(index);
            try
            {
                layer.BakeMesh(mesh);
                var pressed = mesh.vertices;
                layer.SetBlendShapeWeight(index,0);
                layer.BakeMesh(mesh);
                var free = mesh.vertices;
                var toWorld = layer.localToWorldMatrix;
                float deepest = 0, raised = 0, shoulderDistance = 0;
                for (int i = 0; i < free.Length; i++)
                {
                    Vector3 d = toWorld.MultiplyVector(free[i]-pressed[i]);
                    if (d.sqrMagnitude < 1e-10f) continue;
                    Vector3 offset = toWorld.MultiplyPoint3x4(free[i])-loop.Center;
                    float distance = Mathf.Abs(Vector3.Dot(offset,loop.Axis));
                    Assert.Less(distance,(cloth ? .039f : .046f)*loop.imprintWidth+.0005f);
                    Assert.Less(offset.magnitude,.15f);
                    float depth = Vector3.Dot(d,Vector3.ProjectOnPlane(offset,loop.Axis).normalized);
                    deepest = Mathf.Max(deepest,depth);
                    if (-depth > raised)
                    {
                        raised = -depth;
                        shoulderDistance = distance;
                    }
                }
                TestContext.WriteLine($"{layer.name} depth={deepest*1000:F2} mm, shoulder={raised*1000:F2} mm");
                Assert.That(deepest,Is.InRange(.004f,.008f));
                if (cloth)
                {
                    TestContext.WriteLine($"Shoulder distance from rope center={shoulderDistance*1000:F2} mm");
                    Assert.AreEqual(.021f*loop.imprintWidth,shoulderDistance,.002f);
                    Assert.AreEqual(LegRopeLoop.MaxDepth*loop.Pressure,deepest,.0002f);
                }
            }
            finally
            {
                layer.SetBlendShapeWeight(index,weight);
                Object.Destroy(mesh);
            }
        }

        static MeshCollider BakeCollider(SkinnedMeshRenderer layer)
        {
            var mesh = new Mesh();
            layer.BakeMesh(mesh);
            var toWorld = layer.localToWorldMatrix;
            mesh.vertices = mesh.vertices.Select(v => toWorld.MultiplyPoint3x4(v)).ToArray();
            mesh.RecalculateBounds();
            var surface = new GameObject("Baked contact check").AddComponent<MeshCollider>();
            surface.sharedMesh = mesh;
            return surface;
        }

        static void CheckLoopContact(SkinnedMeshRenderer cloth, SkinnedMeshRenderer body, LegRopeLoop loop)
        {
            var tube = loop.GetComponent<RopeTubeRenderer>();
            var vertices = tube.GetComponent<MeshFilter>().sharedMesh.vertices;
            int stride = tube.sides+1;
            for (int j = 0; j < stride; j++)
                Assert.Less(Vector3.Distance(vertices[j],vertices[vertices.Length-stride+j]),1e-6f);
            var surface = BakeCollider(cloth);
            var skin = BakeCollider(body);
            try
            {
                float maxError = 0, clearance = .025f, neighbour = .025f;
                int samples = vertices.Length/stride-1;
                for (int i = 0; i < samples; i++)
                {
                    int first = i*stride;
                    Vector3 center = tube.transform.TransformPoint((vertices[first]+vertices[first+tube.sides/2])*.5f);
                    Vector3 inner = tube.transform.TransformPoint(vertices[first+3*tube.sides/4]);
                    var ray = new Ray(center,inner-center);
                    Assert.IsTrue(surface.Raycast(ray,out var hit,.025f), $"Spoke {i}");
                    maxError = Mathf.Max(maxError,Vector3.Distance(inner,hit.point));
                    if (surface.Raycast(new Ray(center,center-inner),out var other,.031f))
                        neighbour = Mathf.Min(neighbour,other.distance-Vector3.Distance(inner,center));
                    for (int mm = -20; mm <= 20; mm += 5)
                    {
                        var across = new Ray(center+loop.Axis*(mm*.001f)-ray.direction*.012f,ray.direction);
                        Assert.IsTrue(surface.Raycast(across,out var outer,.05f));
                        Assert.IsTrue(skin.Raycast(across,out var under,.05f));
                        clearance = Mathf.Min(clearance,under.distance-outer.distance);
                    }
                }
                TestContext.WriteLine($"Loop center={loop.Center:F3} pressure={loop.Pressure:P0} samples={samples} " +
                    $"max error={maxError*1000:F2} mm, min layer gap={clearance*1000:F2} mm, " +
                    $"outer clearance (capped at 25 mm)={neighbour*1000:F2} mm");
                Assert.Less(maxError,.002f);
                Assert.GreaterOrEqual(clearance,0);
                Assert.GreaterOrEqual(neighbour,0);
            }
            finally
            {
                Object.Destroy(surface.sharedMesh);
                Object.Destroy(surface.gameObject);
                Object.Destroy(skin.sharedMesh);
                Object.Destroy(skin.gameObject);
            }
        }

        [UnityTest]
        public IEnumerator GirlLegToggle()
        {
            yield return EditorSceneManager.LoadSceneInPlayMode("Assets/Scene/Girl_P.unity",
                new LoadSceneParameters(LoadSceneMode.Single));
            yield return null;
            yield return null;
            var switcher = GameObject.Find("Camera View UI").GetComponent("StockingCameraViewSwitcher");
            var so = new SerializedObject(switcher);
            var target = so.FindProperty("pulls").GetArrayElementAtIndex(0).objectReferenceValue;
            var host = new SerializedObject(target);
            bool input = host.FindProperty("enableMouseInput").boolValue;
            float capture = Time.captureDeltaTime;
            Time.captureDeltaTime = 1f/60;
            try
            {
                Assert.IsTrue(EditorApplication.ExecuteMenuItem(Menu));
                var driver = Object.FindAnyObjectByType<RopeSimulationDriver>();
                Assert.IsNotNull(driver);
                Assert.AreEqual(4,driver.rig.Count);
                host.Update();
                Assert.IsFalse(host.FindProperty("enableMouseInput").boolValue);
                var camera = (Camera)host.FindProperty("interactionCamera").objectReferenceValue;
                for(int level=0;level<2;level++)
                {
                    if(level==1)
                    {
                        var b=(Button)so.FindProperty("secondButton").objectReferenceValue;
                        b.onClick.Invoke();
                    }
                    int hits = 0;
                    for(int f=0; f<90;f++)
                    {
                        yield return null;
                        if (driver.Solver.Contacts.Any(c=>c.correction>0)) hits++;
                    }
                    int mid=driver.Solver.Count/2;
                    Vector3 p=driver.Solver.Positions[mid];
                    Vector3 viewport=camera.WorldToViewportPoint(p);
                    var left = CharacterRopeRig.Sample(driver.rig.proxies[level*2]);
                    var right = CharacterRopeRig.Sample(driver.rig.proxies[level*2+1]);
                    TestContext.WriteLine($"View {level+1} contacts={hits}/90, radii={left.radius:F3} {right.radius:F3}, viewport={viewport}");
                    Assert.Greater(hits,15);
                    Assert.Greater(viewport.z,0);
                    Assert.That(viewport.x,Is.InRange(0f,1f));
                    Assert.That(viewport.y,Is.InRange(0f,1f));
                    var pointer=new RopePointer();
                    Vector2 screen=camera.WorldToScreenPoint(p);
                    Assert.IsTrue(pointer.TryGrab(driver,camera,screen));
                    pointer.Drag(driver,camera,screen+Vector2.up*camera.pixelHeight*.14f);
                    for(int f=0;f<16;f++)yield return null;
                    Assert.IsTrue(driver.IsGrabbing);
                    pointer.Release(driver);
                    Assert.IsFalse(driver.IsGrabbing);
                    TestContext.WriteLine($"View {level+1} grab deltaY={driver.Solver.Positions[mid].y-p.y:F4}");
                    Assert.Greater(driver.Solver.Positions[mid].y-p.y,.008f);
                }
                Assert.IsTrue(EditorApplication.ExecuteMenuItem(Menu));
                yield return null;
                host.Update();
                Assert.AreEqual(input,host.FindProperty("enableMouseInput").boolValue);
                Assert.IsTrue(!driver);
            }
            finally
            {
                Time.captureDeltaTime = capture;
                if (Object.FindAnyObjectByType<RopeSimulationDriver>())
                    EditorApplication.ExecuteMenuItem(Menu);
            }
        }
    }
}
#endif
