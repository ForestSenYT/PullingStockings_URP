#if UNITY_EDITOR
using Forest.Ropes;
using Unity.Collections;
using Unity.Mathematics;
using UnityEngine;

namespace Forest.RopeLab
{
    // The two +X axes point into the gap. Walking the same arc on both legs therefore
    // traverses the outside of the pair in one direction, with a front and a back bridge.
    static class PairedRopeWrap
    {
        public const int Rows = RopeBundleSolver.Rows, Bindings = RopeBundleSolver.Bindings;
        const int Cut = 9, Steps = 6, CornerSteps = 5;
        const int Arc = RopeSection.Samples-2*Cut+1;
        const int Half = Arc+2*Steps+1;
        public const int Gather = Arc+Steps;
        public const int TurnSamples = 2*Half, BindingSamples = 4*(CornerSteps+1);

        public static RopeSection Section(Transform bone, Vector3 center, Vector3 down, Vector3 other, Vector3 front, float pitch)
        {
            var inward = Vector3.ProjectOnPlane(other-center,down).normalized;
            // Lift the front of each arc and dip towards the gather in the character's frame.
            var axis = (down-.115f*inward+.25f*front).normalized;
            return new RopeSection(bone,center,axis,other,inward,Rows,pitch);
        }

        public static void Render(RopeSection a, RopeSection b, float pressure, RopeBundleSolver solver, NativeArray<float3> turns,
            NativeArray<float3> ties, RopeTubeRenderer band, RopeTubeRenderer binding)
        {
            Quaternion qa = a.Frame, qb = b.Frame;
            Vector3 ca = a.Center, cb = b.Center;
            Vector3 down = (qa*Vector3.forward + qb*Vector3.forward).normalized;
            Vector3 across = Vector3.ProjectOnPlane(cb-ca,down).normalized;
            Vector3 face = Vector3.Cross(down,across);
            float pitch = a.Pitch, radius = pitch*RopeBundleSolver.Diameter*.5f;
            const int mid = Rows/2, quarter = RopeSection.Samples/4;
            // Locate the gather at the actual inner surfaces, even for asymmetric leg radii.
            Vector3 middle = (ca+qa*a.Surface(mid,0,pressure)+cb+qb*b.Surface(mid,0,pressure))*.5f;
            Vector3 near = (ca+qa*a.Surface(mid,quarter,pressure)+cb+qb*b.Surface(mid,-quarter,pressure))*.5f;
            Vector3 far = (ca+qa*a.Surface(mid,-quarter,pressure)+cb+qb*b.Surface(mid,quarter,pressure))*.5f;
            middle += face*Vector3.Dot((near+far)*.5f-middle,face) + down*(.55f*pitch);
            middle += across*(solver.BindingOffset*pitch);
            float depth = Mathf.Max(3*pitch,Vector3.Dot(near-far,face)*.27f);
            for (int row = 0; row < Rows; row++)
            {
                int start = row*TurnSamples;
                WriteArc(turns,start,a,ca,qa,row,pressure,radius,solver);
                WriteArc(turns,start+Half,b,cb,qb,row,pressure,radius,solver);
                Vector3 p = middle + down*((row-mid)*pitch);
                Bridge(turns,start+Arc,start+Half,p-face*depth,across,pitch,down,row,solver);
                Bridge(turns,start+Half+Arc,start,p+face*depth,-across,pitch,down,row,solver);
            }

            float length = 0;
            for (int i = 0; i < TurnSamples; i++)
                length += math.distance(turns[i],turns[(i+1)%TurnSamples]);
            band.Render(turns,radius,length,down,Rows);

            // Three transverse turns around both bridges. Quarter circles around the four
            // outer strands give a rounded rectangular section with a straight visible face.
            float tieRadius = pitch*RopeBundleSolver.TieDiameter*.5f;
            float bend = radius+tieRadius-.00012f;
            float halfSpan = solver.BindingHalfSpan*pitch;
            middle += down*(solver.BindingCenter*pitch);
            int index = 0;
            for (int turn = 0; turn < Bindings; turn++)
            for (int corner = 0; corner < 4; corner++)
            for (int step = 0; step <= CornerSteps; step++)
            {
                float angle = (corner+(float)step/CornerSteps)*(.5f*Mathf.PI);
                float y = (corner == 0 || corner == 3 ? depth : -depth) + bend*Mathf.Cos(angle);
                float z = (corner < 2 ? halfSpan : -halfSpan) + bend*Mathf.Sin(angle);
                float x = ((turn-1)*RopeBundleSolver.TiePitch + solver.TieShift(turn)-solver.BindingOffset)*pitch + .055f*z;
                ties[index++] = middle + across*x + face*y + down*z;
            }
            binding.Render(ties,tieRadius,4*(depth+halfSpan)+2*Mathf.PI*bend,across,Bindings);
        }

        static void WriteArc(NativeArray<float3> points, int start, RopeSection section, Vector3 center,
            Quaternion frame, int row, float pressure, float radius, RopeBundleSolver solver)
        {
            for (int i = 0; i < Arc; i++)
            {
                int k = i+Cut;
                Vector3 p = section.Surface(row,k,pressure);
                float shift = solver.Shift(row,(start+i)%TurnSamples);
                p = Vector3.Lerp(p,section.Surface(row+(shift < 0 ? -1 : 1),k,pressure),Mathf.Abs(shift));
                Vector3 tangent = section.Surface(row,k+1,pressure)-section.Surface(row,k-1,pressure);
                Vector3 normal = Vector3.Cross(tangent,Vector3.forward).normalized;
                points[start+i] = center + frame*(p+normal*(radius-.0002f));
            }
        }

        static void Bridge(NativeArray<float3> points, int start, int next, Vector3 center, Vector3 across, float pitch,
            Vector3 down, int row, RopeBundleSolver solver)
        {
            // Leave the contact arc tangentially, then flatten the bundle underneath the binding.
            Vector3 a = points[start-1], b = points[next];
            float left = solver.Shift(row,(start-1)%TurnSamples);
            float right = solver.Shift(row,next%TurnSamples);
            // Remove the endpoint displacement before applying the sampled slide along the span.
            Vector3 lead = a + Vector3.ProjectOnPlane(a-(Vector3)points[start-2],down).normalized*(Vector3.Distance(a,center)*.29f);
            Vector3 trail = b + Vector3.ProjectOnPlane(b-(Vector3)points[next+1],down).normalized*(Vector3.Distance(b,center)*.29f);
            a -= down*(left*pitch);
            lead -= down*(left*pitch);
            b -= down*(right*pitch);
            trail -= down*(right*pitch);
            Vector3 offset = across*pitch;
            for (int i = 1; i <= Steps; i++)
            {
                float t = (float)i/Steps;
                points[start+i-1] = Cubic(a,lead,center-1.6f*offset,center-offset,t);
                points[start+2*Steps+1-i] = Cubic(b,trail,center+1.6f*offset,center+offset,t);
            }
            points[start+Steps] = center;
            for (int i = start; i <= start+2*Steps; i++)
                points[i] = (Vector3)points[i] + down*(solver.Shift(row,i%TurnSamples)*pitch);
        }

        static Vector3 Cubic(Vector3 a, Vector3 b, Vector3 c, Vector3 d, float t)
        {
            float u = 1-t;
            return u*u*u*a+3*u*u*t*b+3*u*t*t*c+t*t*t*d;
        }
    }
}
#endif
