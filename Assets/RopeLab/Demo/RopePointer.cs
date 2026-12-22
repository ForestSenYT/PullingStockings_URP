using Forest.Ropes;
using UnityEngine;

namespace Forest.RopeLab
{
    // Screen-space picking is shared by the standalone demo and the temporary scene test.
    public sealed class RopePointer
    {
        public bool Dragging { get; private set; }
        float grabT, depth;
        Vector3 offset;

        public bool TryGrab(RopeSimulationDriver rope, Camera view, Vector2 screen)
        {
            if (!view || !rope || rope.Solver == null) return false;
            var x = rope.Solver.Positions;
            float best = 22 * 22;
            Vector3 hit = default;
            bool found = false;
            for (int i = 0; i < x.Length-1; i++)
            {
                Vector3 a = view.WorldToScreenPoint(x[i]), b = view.WorldToScreenPoint(x[i+1]);
                if (a.z <= 0 || b.z <= 0) continue;
                Vector2 edge = b - a;
                float t = Mathf.Clamp01(Vector2.Dot(screen - (Vector2)a, edge) / Mathf.Max(.00001f,edge.sqrMagnitude));
                float d = ((Vector2)a + edge * t - screen).sqrMagnitude;
                if (d >= best) continue;
                best = d;
                float u = t * a.z / Mathf.Lerp(b.z, a.z, t);
                grabT = Mathf.Clamp((i+u)/(x.Length-1),.02f,.98f);
                hit = Vector3.Lerp(x[i],x[i+1],u);
                found = true;
            }
            if (!found) return false;
            Dragging = true;
            depth = view.WorldToScreenPoint(hit).z;
            offset = hit - view.ScreenToWorldPoint(new Vector3(screen.x,screen.y,depth));
            Drag(rope,view,screen);
            return true;
        }

        public void Drag(RopeSimulationDriver rope, Camera view, Vector2 screen)
        {
            if (!Dragging) return;
            Vector3 p = view.ScreenToWorldPoint(new Vector3(screen.x,screen.y,depth)) + offset;
            rope.Grab(grabT,p);
        }

        public void Release(RopeSimulationDriver rope)
        {
            Dragging = false;
            if (rope) rope.Release();
        }
    }
}
