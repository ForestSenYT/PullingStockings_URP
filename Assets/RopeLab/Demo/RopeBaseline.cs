#if UNITY_STANDALONE && !UNITY_EDITOR
using System;
using System.Diagnostics;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace Forest.RopeLab
{
    // Opt-in test Player only. One animation tick per rendered frame in both cases.
    [DefaultExecutionOrder(320)]
    public sealed class RopeBaseline : MonoBehaviour
    {
        const int Passes = 6;
        const double Warmup = 10, Duration = 60;
        readonly FrameTiming[] timings = new FrameTiming[1];
        readonly double[] frame = new double[16384], main = new double[16384],
            render = new double[16384], gpu = new double[16384], rope = new double[16384];
        RopeLabControls stage;
        double start, previous;
        int pass, tick, count, mainCount, renderCount, gpuCount;
        long maxBytes;
        bool Active => (pass & 1) != 0;

        public void Begin(RopeLabControls controls)
        {
            stage = controls;
            stage.enabled = false;
            stage.animator.speed = 0;
            Application.runInBackground = true;
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = 60;
            Debug.Log($"RopeBaseline {Application.unityVersion} {SystemInfo.processorType} / {SystemInfo.graphicsDeviceName} {SystemInfo.graphicsDeviceType} {Screen.width}x{Screen.height} quality={QualitySettings.names[QualitySettings.GetQualityLevel()]} dev={Debug.isDebugBuild} timing={FrameTimingManager.IsFeatureEnabled()}");
            Next();
        }

        void Next()
        {
            stage.rope.enabled = false;
            stage.rope.settings.nodes = 64;
            stage.Sample(0);
            stage.rope.Paused = true;
            stage.rope.enabled = Active;
            tick = count = mainCount = renderCount = gpuCount = 0;
            maxBytes = 0;
            start = previous = Time.realtimeSinceStartupAsDouble;
            Debug.Log($"RopeBaseline start {pass+1}/{Passes} B{pass%2} nodes={stage.rope.Solver?.Count ?? 0}");
        }

        void LateUpdate()
        {
            double now = Time.realtimeSinceStartupAsDouble;
            stage.Sample(++tick);
            long bytes = GC.GetAllocatedBytesForCurrentThread();
            long t = Stopwatch.GetTimestamp();
            if (Active) stage.rope.Advance(Forest.Ropes.RopeSimulationDriver.Tick);
            double ms = (Stopwatch.GetTimestamp()-t)*1000.0/Stopwatch.Frequency;
            bytes = GC.GetAllocatedBytesForCurrentThread()-bytes;
            FrameTimingManager.CaptureFrameTimings();
            if (now-start >= Warmup && count < frame.Length)
            {
                frame[count] = (now-previous)*1000;
                rope[count++] = ms;
                maxBytes = Math.Max(bytes,maxBytes);
                if (FrameTimingManager.GetLatestTimings(1,timings) == 1)
                {
                    var f = timings[0];
                    if (f.cpuMainThreadFrameTime > 0) main[mainCount++] = f.cpuMainThreadFrameTime;
                    if (f.cpuRenderThreadFrameTime > 0) render[renderCount++] = f.cpuRenderThreadFrameTime;
                    if (f.gpuFrameTime > 0) gpu[gpuCount++] = f.gpuFrameTime;
                }
            }
            previous = now;
            if (now-start < Warmup+Duration) return;
            Debug.Log($"RopeBaseline B{pass%2} run={pass/2+1} frames={count} elapsed={now-start-Warmup:F2} scale={ScalableBufferManager.widthScaleFactor:F2}x{ScalableBufferManager.heightScaleFactor:F2} frame={Stats(frame,count)} main={Stats(main,mainCount)} render={Stats(render,renderCount)} gpu={Stats(gpu,gpuCount)} advance={Stats(rope,count)} maxAdvanceBytes={maxBytes}");
            if (++pass < Passes) Next();
            else { enabled = false; Application.Quit(); }
        }

        static string Stats(double[] values, int n)
        {
            if (n == 0) return "N/A";
            Array.Sort(values,0,n);
            return $"{values[(n-1)/2]:F4}/{values[(n-1)*95/100]:F4}/{values[(n-1)*99/100]:F4}";
        }
    }
}
#endif
