using Forest.Ropes;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Forest.RopeLab
{
    public sealed class RopeLabControls : MonoBehaviour
    {
        public RopeSimulationDriver rope;
        public ArmMotion motion;
        public Animator animator;
        public Camera view;
        public bool showDebug, showHelp = true;
        public bool IsPaused { get; set; }
        public bool Replaying { get; private set; }
        public int ContactCount { get; private set; }

        float clock, distance, yaw, pitch;
        readonly RopePointer pointer = new RopePointer();
        Vector3 pivot;
        static readonly int cycle = Animator.StringToHash("Base Layer.Lift");
        const int CycleTicks = 360;

        void OnEnable()
        {
            rope.Paused = true;
            animator.speed = 0;
        }

        void Start()
        {
            // This sample advances Animator and rope together for single-step/replay.
            Home();
            Restart(false);
#if UNITY_STANDALONE && !UNITY_EDITOR
            if (System.Array.IndexOf(System.Environment.GetCommandLineArgs(), "-ropeBaseline") >= 0)
                gameObject.AddComponent<RopeBaseline>().Begin(this);
#endif
        }

        public void Restart(bool replay)
        {
            CancelGrab();
            Replaying = replay;
            clock = 0;
            IsPaused = false;
            Sample(0);
            rope.ResetRope();
            ContactCount = 0;
        }

        internal void Sample(int tick)
        {
            animator.Play(cycle, 0, (tick % CycleTicks) / (float)CycleTicks);
            animator.Update(0);
            motion.Apply();
        }

        void Home(bool close = false)
        {
            pivot = close ? new Vector3(0,1.33f,.25f) : new Vector3(0,1.035f,.14f);
            yaw = -24f;
            pitch = 18;
            distance = close ? 2.28f : 4.25f;
            MoveCamera();
        }

        void MoveCamera()
        {
            Quaternion orbit = Quaternion.Euler(-pitch, yaw, 0);
            view.transform.position = pivot + orbit * Vector3.forward * distance;
            view.transform.LookAt(pivot);
        }

        void Update()
        {
            if (!rope || rope.Solver == null) return;
            var keys = Keyboard.current;
            if (keys != null)
            {
                if (keys.rKey.wasPressedThisFrame) Restart(false);
                if (keys.pKey.wasPressedThisFrame) Restart(true);
                if (keys.dKey.wasPressedThisFrame) showDebug = !showDebug;
                if (keys.hKey.wasPressedThisFrame) showHelp = !showHelp;
                if (keys.fKey.wasPressedThisFrame) Home();
                if (keys.cKey.wasPressedThisFrame) Home(true);
                if (keys.spaceKey.wasPressedThisFrame) IsPaused = !IsPaused;
                if (IsPaused && keys.periodKey.wasPressedThisFrame) StepOnce();
            }
            var mouse = Mouse.current;
            if (mouse == null) return;
            Vector2 pos = mouse.position.ReadValue();
            if (!pointer.Dragging)
            {
                if (mouse.rightButton.isPressed)
                {
                    var delta = mouse.delta.ReadValue();
                    yaw += .22f * delta.x;
                    pitch = Mathf.Clamp(pitch - .2f * delta.y,-12f,72f);
                }
                distance = Mathf.Clamp(distance * Mathf.Exp(-.001f * mouse.scroll.y.ReadValue()),1.4f,6);
                MoveCamera();
            }
            if (mouse.leftButton.wasPressedThisFrame) TryGrab(pos);
            if (pointer.Dragging)
            {
                if (!mouse.leftButton.isPressed) CancelGrab();
                else Drag(pos);
            }
        }

        public bool TryGrab(Vector2 screen)
        {
            if (!pointer.TryGrab(rope,view,screen)) return false;
            Replaying = false;
            return true;
        }

        public void Drag(Vector2 screen) => pointer.Drag(rope,view,screen);
        public void CancelGrab() => pointer.Release(rope);

        void OnApplicationFocus(bool focus) { if (!focus) CancelGrab(); }
        void OnDisable()
        {
            CancelGrab();
            if (rope) rope.Paused = false;
            if (animator) animator.speed = 1;
        }

        void LateUpdate()
        {
            // Animator can write its reference pose even on a frame without a physics tick.
            // Keep the visible pose in sync with the last proxy snapshot at pause and >60 Hz.
            motion.Apply();
            if (IsPaused || !rope || rope.Solver == null) return;
            clock += Mathf.Min(Time.deltaTime,6 * RopeSimulationDriver.Tick);
            while (clock >= RopeSimulationDriver.Tick)
            {
                StepOnce();
                clock -= RopeSimulationDriver.Tick;
            }
        }

        public void StepOnce()
        {
            if (!rope || rope.Solver == null) return;
            int tick = rope.Steps + 1;
            Sample(tick);
            if (Replaying)
            {
                float t = Mathf.Clamp01((tick-75)/120f);
                if (tick >= 75 && tick < 195)
                {
                    float w = Mathf.Sin(t*Mathf.PI);
                    rope.Grab(.5f, new Vector3(0,1.17f+.32f*w,.27f+.12f*w));
                }
                if (tick == 195) rope.Release();
                if (tick == CycleTicks) Replaying = false;
            }
            rope.Advance(RopeSimulationDriver.Tick);
            ContactCount = 0;
            var contacts = rope.Solver.Contacts;
            for (int i=0; i<contacts.Length; i++)
                if (contacts[i].correction > 0) ContactCount++;
        }

        GUIStyle label, hint;
        void OnGUI()
        {
            if (Event.current.type != EventType.Repaint || !rope || rope.Solver == null) return;
            if (showDebug) DrawDebug();
            if (!showHelp) return;
            if (label == null)
            {
                label = new GUIStyle(GUI.skin.label) {fontSize=15, fontStyle=FontStyle.Bold};
                label.normal.textColor = Color.white;
                hint = new GUIStyle(label) {fontSize=12,fontStyle=FontStyle.Normal};
                hint.normal.textColor = new Color(.76f,.87f,.92f);
            }
            Box(new Rect(20,20,224,61),new Color(.033f,.064f,.088f,.94f));
            Box(new Rect(20,20,4,61),new Color(1,.42f,.13f));
            GUI.Label(new Rect(36,27,208,25),"ROPE LAB   /   " + (IsPaused ? "PAUSED" : Replaying ? "REPLAY" : "LIVE"),label);
            GUI.Label(new Rect(36,51,204,22),$"{rope.Solver.Count} nodes     {ContactCount} contacts     60 Hz",hint);
            string controls = Screen.width >= 820 ?
                "Drag rope    RMB orbit    Scroll zoom    Space pause    . step    P replay    R reset    D debug    C close    F full    H hide" :
                "Drag rope    P replay    R reset    D debug    H hide";
            Box(new Rect(20,Screen.height-52,Mathf.Min(785,Screen.width-40),32),new Color(.033f,.064f,.088f,.9f));
            GUI.Label(new Rect(32,Screen.height-47,Screen.width-52,23),controls,hint);
        }

        static void Box(Rect r,Color c)
        {
            Color old = GUI.color;
            GUI.color = c;
            GUI.DrawTexture(r, Texture2D.whiteTexture);
            GUI.color = old;
        }

        void Dot(Vector3 world, float pixels, Color color)
        {
            Vector3 p = view.WorldToScreenPoint(world);
            if (p.z > 0) Box(new Rect(p.x-pixels*.5f,Screen.height-p.y-pixels*.5f,pixels,pixels),color);
        }

        void DrawDebug()
        {
            var x = rope.Solver.Positions;
            var contacts = rope.Solver.Contacts;
            for (int i=0; i<x.Length; i++) Dot(x[i],4,Color.yellow);
            for (int i=0; i<contacts.Length; i++)
            {
                var c = contacts[i];
                if (c.correction <= 0) continue;
                Dot(c.point,8,Color.cyan);
                for (int j=1;j<9;j++) Dot(c.point + c.normal * (.01f*j),2,Color.cyan);
            }
            foreach (var proxy in rope.rig.proxies)
            {
                RopeCapsule c = CharacterRopeRig.Sample(proxy);
                if (c.radius <= 0) continue;
                for (int j=0;j<20;j++)
                {
                    float a = 2f*Mathf.PI*j/20;
                    Vector3 d = (Mathf.Sin(a)*view.transform.right+Mathf.Cos(a)*view.transform.up)*c.radius;
                    Dot((Vector3)c.a+d,2,Color.green);
                    Dot((Vector3)c.b+d,2,Color.green);
                    Dot(Vector3.Lerp(c.a,c.b,j/20f),2,Color.green);
                }
            }
        }
    }
}
