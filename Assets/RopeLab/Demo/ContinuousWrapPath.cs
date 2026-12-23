#if UNITY_EDITOR
using System;
using Forest.Ropes;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine;

namespace Forest.RopeLab
{
    // Splice the periodic fitting guides into a single open path before contact.
    sealed class ContinuousWrapPath : IDisposable
    {
        readonly int turns, seam, ramp;
        readonly float[] metres, lengths, angles;
        readonly Color32[] heat;
        NativeArray<float3> points;
        NativeList<int> candidates;
        public NativeArray<float3> Points => points;
        public readonly int Samples;
        public int SourceIndex(int sample) => (sample+seam)%Samples;
        public int PathIndex(int turn, int index) => turn*Samples+(index+Samples-seam)%Samples;
        public RopeInstance Rope { get; private set; }

        public ContinuousWrapPath(int count, int turns, int seam, int ramp)
        {
            this.turns = turns;
            this.seam = seam;
            this.ramp = ramp;
            Samples = count/turns;
            points = new NativeArray<float3>(count+1,Allocator.Persistent);
            metres = new float[count+1];
            angles = new float[count+1];
            heat = new Color32[count+1];
            lengths = new float[turns];
        }

        public void Dispose()
        {
            if (candidates.IsCreated) candidates.Dispose();
            if (points.IsCreated) points.Dispose();
        }

        public void Update(NativeArray<float3> source, RopeGatherSolver gather, float pitch,
            RopeContactWorld world, ContinuousWrapPath band = null, Vector3 axis = default)
        {
            bool binding = gather != null;
            for (int turn = 0; turn < turns; turn++)
            {
                int start = turn*Samples;
                for (int j = 0; j <= Samples; j++)
                {
                    int k = start+(seam+j)%Samples;
                    float3 p = source[k];
                    int end = Math.Min(j,Samples-j);
                    if (end < ramp)
                    {
                        int sign = j < ramp ? -1 : 1;
                        float t = .5f*math.smoothstep(0,ramp,ramp-end);
                        if (turn+sign < 0 || turn+sign >= turns)
                            p += (p-source[k-sign*Samples])*t;
                        else p = math.lerp(p,source[k+sign*Samples],t);
                    }
                    points[start+j] = p;
                }
            }
            if (binding && world == null)
            {
                if (!candidates.IsCreated) candidates = new NativeList<int>(band.Points.Length,Allocator.Persistent);
                new RopeTransitionContact {
                    band = band.Points, ties = points, candidates = candidates, axis = axis, samples = Samples, ramp = ramp,
                    clearance = .5f*(RopeBundleSolver.Diameter+RopeBundleSolver.TieDiameter)*pitch
                }.Run();
            }
            for (int turn = 0; turn < turns; turn++)
            {
                int start = turn*Samples;
                float length = 0;
                for (int j = 0; j < Samples; j++)
                {
                    metres[start+j] = length;
                    length += math.distance(points[start+j],points[start+j+1]);
                }
                lengths[turn] = length;
            }
            if (Rope == null)
            {
                var rest = new float[turns];
                for (int i = 0; i < turns; i++)
                    rest[i] = binding ? gather.FittedRingLength(i)*pitch : lengths[i];
                Rope = new RopeInstance(rest,binding ? .36f : .08f,6*pitch,binding ? .85f : 1.1f);
            }
            for (int i = 0; i < turns; i++)
            {
                if (world == null) Rope.Measure(i,lengths[i]);
                for (int j = 0; j < Samples; j++)
                {
                    int k = i*Samples+j;
                    metres[k] = Rope.Coordinate(i,metres[k]/math.max(1e-7f,lengths[i]));
                }
            }
            metres[metres.Length-1] = (float)Rope.Budget.Active;
            world?.Stage(binding ? 1 : 0,points,metres);
        }

        public void ReadSolved(RopeContactWorld world, int strand)
        {
            world.CopyPath(strand,points,angles,metres);
            for (int i = 0; i < turns; i++)
            {
                float length = 0;
                for (int j = i*Samples; j < (i+1)*Samples; j++)
                    length += math.distance(points[j],points[j+1]);
                Rope.Measure(i,length);
            }
        }

        public float Fraction(int sample) =>
            (metres[sample]-Rope.Coordinate(sample/Samples,0))/Rope.Read(sample/Samples).rest;

        public static Color32 Tint(float strain)
        {
            float t = Mathf.Clamp01(strain/.05f);
            var green = new Color(.16f,.88f,.55f);
            return t < .5f ? Color.Lerp(new Color(.06f,.28f,1),green,t*2) :
                Color.Lerp(green,new Color(1,.08f,.02f),2*t-1);
        }

        public void Draw(RopeTubeRenderer tube, float radius, Vector3 axis, bool showHeat)
        {
            if (showHeat)
            {
                for (int i = 0; i < turns; i++)
                {
                    var color = Tint(Rope.Read(i).Tension);
                    for (int j = 0; j < Samples; j++) heat[i*Samples+j] = color;
                }
                heat[heat.Length-1] = heat[heat.Length-2];
            }
            tube.Render(Points,radius,metres[metres.Length-1],axis,1,metres,showHeat ? heat : null,angles);
        }
    }
}
#endif
