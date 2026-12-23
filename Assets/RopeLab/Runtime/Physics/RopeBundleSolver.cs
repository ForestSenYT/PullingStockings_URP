using System;
using UnityEngine;

namespace Forest.Ropes
{
    // Sliding coordinates on an ordered bundle, in units of the row pitch.
    // Each column spans all turns. Neighbour contacts are unilateral, so pulling
    // away opens a gap instead of dragging the entire bundle like a rigid object.
    public sealed class RopeBundleSolver
    {
        public const int Rows = 7, Bindings = 3;
        public const float Diameter = .96f, TieDiameter = .92f*Diameter;
        public const float TiePitch = TieDiameter*1.025f;
        const float Step = 1f/120;
        const int Stride = 4;
        readonly int columns, gather, tieStart, top, bottom;
        readonly float[] slide, velocity, previous;
        int grabbed = -1;
        float target, remainder;

        public int Contacts { get; private set; }
        public bool Dragging => grabbed >= 0;
        public float BindingCenter => (slide[top]+slide[bottom])*.5f;
        public float BindingHalfSpan => (Rows-1+slide[bottom]-slide[top])*.5f;
        public float BindingOffset => (slide[tieStart]+slide[tieStart+1]+slide[tieStart+2])/3;
        public float TieShift(int turn) => slide[tieStart+turn];
        public float Compression => Mathf.Clamp01((slide[top]-slide[bottom])/((Rows-1)*(1-Diameter)));

        public RopeBundleSolver(int samplesPerTurn, int gatherSample)
        {
            if (samplesPerTurn < 4*Stride || samplesPerTurn%(2*Stride) != 0 ||
                gatherSample < 0 || gatherSample >= samplesPerTurn/2)
                throw new ArgumentOutOfRangeException(nameof(samplesPerTurn));
            columns = samplesPerTurn/Stride;
            gather = gatherSample;
            tieStart = Rows*columns;
            top = tieStart+Bindings;
            bottom = top+1;
            slide = new float[bottom+1];
            velocity = new float[slide.Length];
            previous = new float[slide.Length];
        }

        // Place column zero exactly at the binding. Linear interpolation preserves
        // the ordering between columns as well as at the periodic seam.
        float Column(int sample) => ((sample-gather+columns*Stride)%(columns*Stride))/(float)Stride;

        public float Shift(int row, int sample)
        {
            float u = Column(sample);
            int i = (int)u, start = row*columns;
            return Mathf.LerpUnclamped(slide[start+i],slide[start+(i+1)%columns],u-i);
        }

        // Distribute the reaction to the same two samples used to interpolate Shift.
        // The next fixed step resolves neighbouring rows before rendering the slide.
        public void Push(int row, int sample, float amount)
        {
            if (amount == 0) return;
            float u = Column(sample);
            int i = (int)u, start = row*columns;
            int a = start+i, b = start+(i+1)%columns;
            velocity[a] += amount*(1-(u-i));
            velocity[b] += amount*(u-i);
        }

        public void Grab(bool binding, int turn, int sample)
        {
            if (turn < 0 || turn >= (binding ? Bindings : Rows)) throw new ArgumentOutOfRangeException(nameof(turn));
            grabbed = binding ? tieStart+turn : turn*columns+Mathf.RoundToInt(Column(sample))%columns;
            target = slide[grabbed];
        }

        public void Drag(float offset)
        {
            if (Dragging) target = Mathf.Clamp(offset,-1,1);
        }

        public void Release() => grabbed = -1;

        public void Advance(float dt, float pressure, float motionLoad)
        {
            remainder += Mathf.Clamp(dt,0,8*Step);
            float squeeze = Mathf.Clamp01(pressure + motionLoad*.32f);
            while (remainder >= Step)
            {
                Tick(squeeze);
                remainder -= Step;
            }
        }

        void Tick(float squeeze)
        {
            Array.Copy(slide,previous,slide.Length);
            for (int i = 0; i < slide.Length; i++)
            {
                // Damped return to the fitted path. Along a turn, bending resists a local kink.
                float force = -.026f*previous[i];
                if (i < tieStart)
                {
                    int j = i%columns;
                    int left = j == 0 ? i+columns-1 : i-1;
                    int right = j == columns-1 ? i-columns+1 : i+1;
                    force += .28f*(previous[left]+previous[right]-2*previous[i]);
                }
                else if (i >= top)
                    force = .18f*((i == top ? 1 : -1)*.30f*squeeze-previous[i]);
                else
                    force += .01f*squeeze*(1-(i-tieStart));
                slide[i] = Mathf.Clamp(previous[i]+velocity[i]*.75f+force,-1,1);
            }
            if (Dragging) slide[grabbed] = Mathf.Lerp(slide[grabbed],target,.7f);

            // The binding bears against both outside rows at the front and back.
            // Project both bodies, so the rows can also lift or widen the binding.
            Contacts = 0;
            for (int pass = 0; pass < 16; pass++)
            {
                for (int i = 0; i < columns; i += columns/2)
                {
                    Separate(top,i,0,pass);
                    Separate((Rows-1)*columns+i,bottom,0,pass);
                }
                for (int j = 0; j < Rows-1; j++)
                {
                    int start = ((pass&1) == 0 ? j : Rows-2-j)*columns;
                    for (int i = start; i < start+columns; i++) Separate(i,i+columns,1-Diameter,pass);
                }
                for (int i = tieStart; i < top-1; i++) Separate(i,i+1,TiePitch-TieDiameter,pass);
            }
            for (int i = 0; i < slide.Length; i++) velocity[i] = slide[i]-previous[i];
        }

        void Separate(int a, int b, float clearance, int pass)
        {
            float overlap = slide[a]-slide[b]-clearance;
            if (overlap <= 0) return;
            if (pass == 0) Contacts++;
            slide[a] -= overlap*.5f;
            slide[b] += overlap*.5f;
        }
    }
}
