using UnityEngine;

namespace Draftmaster.Sim
{
    // Tyre wear, scaled to the race like the fuel is (FuelPlan). Josh, 2026-11-29: a full tank and a set of tyres last
    // the same stint - run one tank flat out and the tyres come off it with about a fifth of their life left. So the
    // wear per metre is planned at the green against the fuel stint (FuelPlan.StintLaps): StintWear of a tyre's life
    // over the stint's distance, for a car working its tyres as hard as the field does on average.
    //
    // How hard a car works its tyres still decides how fast they go: each step's wear is the planned rate times that
    // tyre's work over the field's average work per metre (a cumulative mean across every car since the green). A car
    // sliding about or carrying more speed through the turns than the rest wears faster; a car cruising, slower. The
    // average car comes off a stint at StintWear whatever the track - a superspeedway's long, lightly loaded turns and
    // a short track's hard ones both normalise to the same stint - and how much that wear COSTS stays a per-track
    // matter (TrackConditions.TyreGripLossScale: little at Daytona, the full loss at Texas).
    public static class TyrePlan
    {
        // Share of a tyre's life an average car uses over one full fuel stint.
        public const float StintWear = 0.8f;

        // Planned wear per metre for an average-working tyre: StintWear over the stint's length. 0 = no plan.
        public static float WearPerMetre(float stintLaps, float lapLengthM)
            => stintLaps > 0f && lapLengthM > 0f ? StintWear / (stintLaps * lapLengthM) : 0f;

        // A tyre's wear on one step: the planned rate over the metres driven, times its work against the field's
        // average (1 when that average is not known yet). Never negative.
        public static float StepWear(float wearPerMetre, float metres, float work, float fieldAverageWork)
        {
            if (wearPerMetre <= 0f || metres <= 0f) return 0f;
            float share = fieldAverageWork > 1e-6f ? Mathf.Max(0f, work) / fieldAverageWork : 1f;
            return wearPerMetre * metres * share;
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
