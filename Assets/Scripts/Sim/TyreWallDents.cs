using UnityEngine;

namespace Draftmaster.Sim
{
    // The shape of one straight tyre wall as cars press into it.
    //
    // The wall lies along x from 0 to Length and is Half thick either side of y = 0. Each long face is a row of
    // columns that can be pushed in, never further than MaxDent, so the two faces can't meet and the wall can't open
    // up: LeastLeft of each half always stays standing. Each end can be pushed in as far.
    // Dents only ever deepen - tyres that have been hit stay hit until the track is built again.
    //
    // Nothing here moves the wall: what a car runs into (TyreWall's collider) is a fixed box.
    public class TyreWallDents
    {
        public const float ColumnMetres = 0.25f;
        // How steeply a dent runs out into the tyres beside it: metres of dent lost per metre along the wall.
        public const float ShoulderSlope = 0.5f;
        // How far along the wall a pushed-in end squashes up the tyres behind it.
        public const float EndRunMetres = 2f;
        // At least this share of the wall's half-thickness is always left standing behind a dent.
        public const float LeastLeft = 0.3f;

        public readonly float Length, Half, MaxDent;
        public readonly float[] Right, Left;      // dent (m) at each column of the +y and the -y face
        public float StartIn { get; private set; }
        public float EndIn { get; private set; }

        public int Columns => Right.Length;

        public TyreWallDents(float length, float thickness, float maxDent)
        {
            Length = Mathf.Max(0.01f, length);
            Half = Mathf.Max(0.01f, thickness * 0.5f);
            MaxDent = Mathf.Clamp(maxDent, 0f, Half * (1f - LeastLeft));
            int n = Mathf.Max(2, Mathf.CeilToInt(Length / ColumnMetres) + 1);
            Right = new float[n];
            Left = new float[n];
        }

        // Where a column stands along the undented wall.
        public float ColumnAt(int i) => Length * i / (Columns - 1);

        // Where it is drawn: shifted along by a pushed-in end.
        public float DrawnAt(int i)
        {
            float x = ColumnAt(i), run = Mathf.Min(EndRunMetres, Length * 0.5f);
            return x + StartIn * Mathf.Clamp01(1f - x / run) - EndIn * Mathf.Clamp01(1f - (Length - x) / run);
        }

        // A car's box (centre, unit vector along its length, half length and half width) against the wall. Any tyre it
        // is standing in is pushed back to its bodywork, and `extra` metres beyond for how hard it hit. `endOn`: it ran
        // into an end of the wall, not a face. True when the shape changed.
        public bool Press(Vector2 centre, Vector2 forward, Vector2 half, float extra, bool endOn)
        {
            extra = Mathf.Max(0f, extra);
            if (endOn) return PressEnd(centre.x < Length * 0.5f, extra);

            float side = centre.y >= 0f ? 1f : -1f;
            var face = side > 0f ? Right : Left;
            Vector2 f = forward * half.x, s = new Vector2(-forward.y, forward.x) * half.y;
            Vector2 a = centre + f + s, b = centre + f - s, c = centre - f - s, d = centre - f + s;

            bool changed = false;
            for (int i = 0; i < face.Length; i++)
            {
                float x = ColumnAt(i), near = float.MaxValue;
                Nearest(a, b, x, side, ref near);
                Nearest(b, c, x, side, ref near);
                Nearest(c, d, x, side, ref near);
                Nearest(d, a, x, side, ref near);
                if (near >= Half) continue;
                float dent = Mathf.Min(MaxDent, Half - near + extra);
                if (dent <= face[i] + 1e-4f) continue;
                face[i] = dent;
                changed = true;
            }
            if (changed) Shoulder(face);
            return changed;
        }

        bool PressEnd(bool start, float extra)
        {
            float dent = Mathf.Min(MaxDent, Mathf.Min(extra, Length * 0.25f));
            if (dent <= (start ? StartIn : EndIn) + 1e-4f) return false;
            if (start) StartIn = dent; else EndIn = dent;
            return true;
        }

        // How near the wall's middle line the box edge p-q comes at column x, measured out on the car's side.
        static void Nearest(Vector2 p, Vector2 q, float x, float side, ref float near)
        {
            if (x < Mathf.Min(p.x, q.x) || x > Mathf.Max(p.x, q.x)) return;
            float dx = q.x - p.x;
            if (Mathf.Abs(dx) < 1e-5f) { near = Mathf.Min(near, Mathf.Min(p.y * side, q.y * side)); return; }
            near = Mathf.Min(near, Mathf.Lerp(p.y, q.y, (x - p.x) / dx) * side);
        }

        // Tyres are strapped together: a dent pulls its neighbours in with it instead of ending in a step.
        void Shoulder(float[] face)
        {
            float drop = ShoulderSlope * Length / (Columns - 1);
            for (int i = 1; i < face.Length; i++) face[i] = Mathf.Max(face[i], face[i - 1] - drop);
            for (int i = face.Length - 2; i >= 0; i--) face[i] = Mathf.Max(face[i], face[i + 1] - drop);
        }
    }
}
