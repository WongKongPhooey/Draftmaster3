using UnityEngine;

namespace Draftmaster.Sim
{
    // Tyre wear, scaled to the fuel. Josh, 2026-11-29: a full tank and a set of tyres last the same stint; 2026-12-06:
    // the tyres come off a full tank at about 3/10, and 3/10 is as slow as 0/10 used to be (GripLoss). So a tyre loses
    // StintWear of its life over the distance a full tank really takes this car: wear per metre is StintWear times the
    // share of a tank it burns per metre, measured as it goes (FuelTank.GreenLitresPerMetre). It was planned against the
    // flat-out stint (FuelPlan.StintLaps), but nobody is flat out all lap and a driver's FuelManagement stretches a tank
    // too: at Texas the tank went ~24 laps to the plan's 14.5 and the tyres were gone two thirds of the way through it.
    //
    // How hard a car works its tyres still decides how fast they go: each step's wear is the planned rate, WorkInfluence
    // of it times that tyre's work over the field's average work per metre (a cumulative mean across every car since the
    // green) and the rest by distance alone. A car sliding about or carrying more speed through the turns than the rest
    // wears faster; a car cruising, slower - but not so much faster that a hard driver's set won't last the tank. The
    // average car comes off a stint at StintWear whatever the track - a superspeedway's long, lightly loaded turns and
    // a short track's hard ones both normalise to the same stint - and how much that wear COSTS stays a per-track
    // matter (TrackConditions.TyreGripLossScale: little at Daytona, the full loss at Texas).
    public static class TyrePlan
    {
        // Share of a tyre's life an average car uses over one full fuel stint.
        public const float StintWear = 0.7f;

        // Planned wear per metre for an average-working tyre: StintWear over the stint's length. 0 = no plan. For a car
        // with no fuel tank to go by.
        public static float WearPerMetre(float stintLaps, float lapLengthM)
            => stintLaps > 0f && lapLengthM > 0f ? StintWear / (stintLaps * lapLengthM) : 0f;

        // The same from the fuel: StintWear over the distance a full tank lasts at this burn. 0 = no plan.
        public static float WearPerMetreOnFuel(float litresPerMetre, float tankLitres)
            => litresPerMetre > 0f && tankLitres > 0f ? StintWear * litresPerMetre / tankLitres : 0f;

        // How much of a tyre's wear goes by how hard it is worked against the field; the rest goes by distance.
        public const float WorkInfluence = 0.5f;
        // Most an overheated tyre's wear is multiplied by on a planned stint.
        public const float MaxOverheatWear = 1.15f;

        // Share of the worn-tyre grip loss (VehicleInfo.tireMinGrip) a tyre this worn has taken: all of it by the end of a
        // stint (StintWear, the gauge's 3/10), and carrying on past it - 1.43 at 0/10.
        public static float GripLoss(float wear01) => Mathf.Clamp01(wear01) / StintWear;

        // ---- Blowouts ----
        // An axle worn to 0/10 on the gauge (which rounds) is on borrowed time: each lap run like that, a front tyre may
        // let go (TireModel).
        public const float BlowoutWear = 0.95f;
        public const float BlowoutChancePerLap = 0.08f;
        // Front grip left with a tyre gone: the car pushes straight on.
        public const float BlownFrontGrip = 0.25f;

        // Runs the metres driven on tyres past BlowoutWear: true when a lap of them has just been completed, which is
        // when to roll for a blowout. Starts again from nothing on fresher tyres.
        public static bool WornLapDone(ref float wornMetres, float axleWear, float metres, float lapLengthM)
        {
            if (axleWear < BlowoutWear || lapLengthM <= 0f) { wornMetres = 0f; return false; }
            wornMetres += Mathf.Max(0f, metres);
            if (wornMetres < lapLengthM) return false;
            wornMetres -= lapLengthM;
            return true;
        }

        // A tyre's wear on one step: the planned rate over the metres driven, times its work against the field's
        // average (1 when that average is not known yet). Never negative.
        public static float StepWear(float wearPerMetre, float metres, float work, float fieldAverageWork)
        {
            if (wearPerMetre <= 0f || metres <= 0f) return 0f;
            float share = fieldAverageWork > 1e-6f ? Mathf.Max(0f, work) / fieldAverageWork : 1f;
            return wearPerMetre * metres * (1f + (share - 1f) * WorkInfluence);
        }

        // The field's average tyre work per metre, from whole laps only: each car keeps its own lap's running total and
        // hands it over as it completes the lap. A mean that took partial laps read the part of the lap the field had
        // just driven - all in turn 1 together at the start, and still bunched for laps after - and a stint came out
        // short. 0 until the first car has a lap in; until then wear goes by distance alone.
        public struct FieldWork
        {
            public double workMetres;   // sum of work x metres
            public double metres;

            public void Add(float work, float stepMetres)
            {
                if (stepMetres <= 0f) return;
                workMetres += Mathf.Max(0f, work) * (double)stepMetres;
                metres += stepMetres;
            }

            public float Average => metres > 0.0 ? (float)(workMetres / metres) : 0f;
        }

        // One step of a car's running: into its own lap's total, which joins the field's once it is a whole lap.
        public static void AddStep(ref FieldWork carLap, ref FieldWork field, float work, float stepMetres, float lapLengthM)
        {
            carLap.Add(work, stepMetres);
            if (lapLengthM <= 0f || carLap.metres < lapLengthM) return;
            field.workMetres += carLap.workMetres;
            field.metres += carLap.metres;
            carLap = default;
        }
    }
}
