using UnityEngine;

namespace Draftmaster.Sim
{
    // Leaving a pit box with a car stopped close in front: the driver lights up the rear tyres and steers, the front
    // tyres hold, and the tail slides round them until the car points out at the lane - then it drives out at that angle.
    // On grip a car turns about its rear axle on a 5 m radius at best, and has to roll most of a car length before its
    // nose is across; turned on the throttle it is pointing out before it has rolled anywhere.
    //
    // Everything is measured in the car's own frame as it stands in its box: x down pit road, y across it towards the
    // lane it is leaving for, angles from pit road towards that lane.
    public static class PitSpinOut
    {
        // The car pulling out: half its width and length, and how far its front axle is ahead of its centre (m).
        public struct Body
        {
            public float halfWidth, halfLength, frontAxle;
            public Body(float halfWidth, float halfLength, float frontAxle)
            { this.halfWidth = halfWidth; this.halfLength = halfLength; this.frontAxle = frontAxle; }
        }

        const float SampleM = 0.1f;
        const float SampleDeg = 3f;

        // Least room (m) between the car and one stopped ahead of it - `gap` m down pit road, `across` m towards the lane,
        // both centre to centre, `otherHalfAcross` m to either side, square to the road - as the car turns from `fromDeg`
        // to `toDeg` about its front axle, rolling `roll` m down the road as it does, and drives out at `toDeg`. Negative:
        // it runs into it.
        public static float Clearance(float gap, float across, float otherHalfAcross, Body body, float fromDeg, float toDeg, float roll)
        {
            float turn = Mathf.Max(0f, toDeg - fromDeg);
            toDeg = fromDeg + turn;
            Vector2 other = new Vector2(gap, across);
            Vector2 otherHalf = new Vector2(body.halfLength, otherHalfAcross);

            float worst = float.PositiveInfinity;
            Vector2 axle = Forward(fromDeg) * body.frontAxle;
            int turns = Mathf.Max(1, Mathf.CeilToInt(turn / SampleDeg));
            for (int i = 0; i <= turns; i++)
            {
                float t = (float)i / turns;
                float deg = fromDeg + turn * t;
                Vector2 centre = axle + new Vector2(roll * t, 0f) - Forward(deg) * body.frontAxle;
                worst = Mathf.Min(worst, Room(centre, deg, body, other, otherHalf));
            }
            if (toDeg < 1f) return turn > 0f || fromDeg < 1f ? Mathf.Min(worst, Straight(across, otherHalfAcross, body)) : worst;

            // Out at that angle until the whole car is past the other one's side, or its tail is past its nose.
            Vector2 dir = Forward(toDeg);
            Vector2 at = axle + new Vector2(roll, 0f) - dir * body.frontAxle;
            float far = gap + 2f * (body.halfLength + body.halfWidth) + otherHalf.x;
            for (float s = SampleM; s < 40f; s += SampleM)
            {
                Vector2 c = at + dir * s;
                if (c.x > far) break;
                float room = Room(c, toDeg, body, other, otherHalf);
                worst = Mathf.Min(worst, room);
                if (c.y > across && room > 2f) break;
            }
            return worst;
        }

        // Never turned at all: what there is between the two side by side.
        static float Straight(float across, float otherHalfAcross, Body body)
            => Mathf.Abs(across) - otherHalfAcross - body.halfWidth;

        // The least angle (deg, from `minDeg` to `maxDeg`) that leaves `margin` m to a car stopped ahead; -1 when none does.
        public static float AngleToClear(float gap, float across, float otherHalfAcross, Body body, float fromDeg, float roll,
                                         float margin, float minDeg, float maxDeg)
        {
            for (float deg = minDeg; deg <= maxDeg + 0.01f; deg += 2.5f)
                if (Clearance(gap, across, otherHalfAcross, body, fromDeg, deg, roll) >= margin) return deg;
            return -1f;
        }

        // How fast (deg/s) to be turning with `remainingDeg` still to go: as fast as the tail will slide, and slowing in
        // time to stop there at `decelDeg` deg/s².
        public static float YawRateDeg(float remainingDeg, float maxRateDeg, float decelDeg)
            => remainingDeg <= 0f ? 0f : Mathf.Min(maxRateDeg, Mathf.Sqrt(2f * Mathf.Max(1f, decelDeg) * remainingDeg));

        // The way to point (deg) with `remaining` m still to go across: out at the angle it was turned to, then round onto
        // the lane, aimed `aimM` m down it.
        public static float HeadingDeg(float remaining, float outDeg, float aimM)
            => Mathf.Min(outDeg, Mathf.Atan2(Mathf.Max(0f, remaining), Mathf.Max(0.5f, aimM)) * Mathf.Rad2Deg);

        static Vector2 Forward(float deg)
        {
            float r = deg * Mathf.Deg2Rad;
            return new Vector2(Mathf.Cos(r), Mathf.Sin(r));
        }

        // Gap (m) between the car and one square to the road, separating axes; negative = overlapping by that much.
        static float Room(Vector2 centre, float deg, Body body, Vector2 other, Vector2 otherHalf)
        {
            Vector2 f = Forward(deg), side = new Vector2(-f.y, f.x), d = other - centre;
            float fx = Mathf.Abs(f.x), fy = Mathf.Abs(f.y);
            float alongRoad = Mathf.Abs(d.x) - otherHalf.x - (body.halfLength * fx + body.halfWidth * fy);
            float acrossRoad = Mathf.Abs(d.y) - otherHalf.y - (body.halfLength * fy + body.halfWidth * fx);
            float alongCar = Mathf.Abs(Vector2.Dot(d, f)) - body.halfLength - (otherHalf.x * fx + otherHalf.y * fy);
            float acrossCar = Mathf.Abs(Vector2.Dot(d, side)) - body.halfWidth - (otherHalf.x * fy + otherHalf.y * fx);
            return Mathf.Max(Mathf.Max(alongRoad, acrossRoad), Mathf.Max(alongCar, acrossCar));
        }
    }
}
