using UnityEngine;

namespace Draftmaster.Sim
{
    // Engine temperature: a car tucked onto the bumper of the car ahead has its grille in that car's wake, the
    // radiator stops getting air, and the engine heats. It is what stops a superspeedway pack bump-drafting lap
    // after lap: about two laps nose to tail at pack speed and the engine is overheating and losing power.
    //
    // It is a rate model, not a settling one - the gap decides whether the temperature is going up, holding or
    // coming down:
    //
    //   * Bumper to bumper (a push) heats it at the full rate.
    //   * About three quarters of a car length back (HoldCarLengths) it holds whatever temperature it has - half a car
    //     length on the pack tracks (PackHoldCarLengths).
    //   * Further back it cools, quicker the more clean air there is in front of the grille; an empty lane
    //     (nothing ahead within CleanCarLengths, or the car ahead a lane over) cools it quickest.
    //
    // Both ends scale with speed. The heat goes with the work the engine does, so with v² (SpeedShare), and a
    // slow car is cooled by the engine not working: under caution everything comes down, nose to tail or not.
    //
    // Overheated (past OverheatC) the engine loses power and some top speed, which drops the car off the bumper,
    // which cools it - pushing regulates itself. PlayerVehicleController runs it for every dynamic car, player and
    // AI alike; AIRacingBehaviour opens its pack gap when its engine runs hot.
    //
    // In a superspeedway pack there is a second heat: the air is hot and stirred up by every car in front, in this lane
    // and the ones beside it (PackHeat). It lifts where the engine settles, by up to PackRiseC, so a car in the middle of a
    // three-wide pack runs in the amber within a couple of laps without touching anybody, and one at the front does not.
    // And there, bumper to bumper heats twice as quickly (PackHeatRate). Josh, 2026-12-27: several laps in the middle of
    // the pack at half tape never reached the amber, and bump drafting hardly moved the gauge.
    //
    // On top of the wake, the engine's own work warms it: an engine idling in the box sits at NormalC, and flat out
    // in clean air it settles up to LoadRiseC above that (Settle), which never reaches HotC - only someone's wake, a pack, or
    // a heavily taped grille, takes it into the amber. Pinned at MaxC with the throttle down it is living on borrowed
    // time: BlowSeconds of full throttle there and it lets go (StepStrain / Blown).
    public static class EngineTemp
    {
        public const float CarLength = 4.8f;          // metres, nose to tail (AIRacingBehaviour.packFollowGap's car)
        public const float HoldCarLengths = 0.75f;    // bumper gap at which the temperature holds
        // The same on a pack track (TrackConditions.AiPackRacing). At 0.75 a pack following in line, not touching, sat inside
        // it, so most of the field ran hot within four laps and hung back off the bumper. Now it is the pushing that heats.
        public const float PackHoldCarLengths = 0.5f;
        public const float CleanCarLengths = 3f;      // bumper gap at which the grille is in clean air
        public const float HoldGap = CarLength * HoldCarLengths;     // 3.6 m bumper to bumper
        public const float PackHoldGap = CarLength * PackHoldCarLengths;   // 2.4 m
        public const float CleanGap = CarLength * CleanCarLengths;   // 14.4 m bumper to bumper
        // Lateral offset from the car ahead's line within which its wake covers the whole grille (a line of cars
        // wanders a little either side of it), and past which it misses it (DraftAero.TowLateralHalfWidth).
        public const float FullCoverLateral = 1f;
        public const float LateralHalfWidth = 2.5f;

        public const float NormalC = 95f;     // running temperature in clean air; never cools below it
        public const float HotC = 115f;       // the gauge goes amber
        // An AI driver's own amber: backs off the bumper at BackOffFromC, and is back to normal running at CooledC. Both over
        // NormalC + LoadRiseC + PackRiseC (118), where an engine flat out in the middle of a pack settles: under it a car
        // never counts as cooled, and hangs off the bumper for good.
        public const float BackOffFromC = 122f;
        public const float CooledC = 119.5f;
        public const float OverheatC = 125f;  // power starts going

        // Where an AI driver backs off the bumper to cool the engine, and where it goes back in. On the run-in to the end
        // of a stage or the race (StageRules.RunIn01) it pushes on into the red instead: a little power gone, still well
        // short of MaxC, and there is a caution or the flag to cool down after.
        public const float RunInBackOffC = 127f, RunInBackInC = 123f;
        public static float BackOffC(float runIn01) => Mathf.Lerp(BackOffFromC, RunInBackOffC, runIn01);
        public static float BackInC(float runIn01) => Mathf.Lerp(CooledC, RunInBackInC, runIn01);
        public const float MaxC = 135f;       // full overheat loss; the temperature stops here

        // °C/s at full pace: bumper to bumper (the full push) and the empty lane. 30 °C from normal to overheating
        // nose to tail is ~90 s - two laps of Daytona at pack speed; an empty lane takes it back down in a minute.
        public const float HeatRate = 0.33f;
        public const float CoolRate = 0.5f;
        // Bumper to bumper on a pack track: a bar of the gauge every eight seconds or so.
        public const float PackHeatRate = 0.7f;

        // The hot air of a pack: every car ahead within PackReachM (centre to centre), less the further ahead and the
        // further across it is, PackFullCars of it for the whole PackRiseC.
        public const float PackRiseC = 11f;
        public const float PackReachM = 35f, PackHalfWidthM = 8f, PackFullCars = 2.5f;
        public static float PackHeatFrom(float centreGap, float lateralDelta) =>
            centreGap <= 0f ? 0f : Mathf.Clamp01(1f - centreGap / PackReachM) * Mathf.Clamp01(1f - Mathf.Abs(lateralDelta) / PackHalfWidthM);
        public static float PackHeat01(float cars) => Mathf.Clamp01(cars / PackFullCars);

        // Speed (m/s, ~168 mph) at which the engine is working flat out for heat; off a plate track. On a plate
        // track it is the plate speed, where the pack races.
        public const float ReferenceMps = 75f;

        // The engine's own work: flat out in clean air it settles LoadRiseC above NormalC, approached with a time
        // constant of SettleSeconds. Load = throttle x SpeedShare, so idling (or creeping down pit road) is NormalC.
        public const float LoadRiseC = 12f;
        public const float SettleSeconds = 25f;

        // Seconds of full throttle at MaxC before the engine blows. Part throttle wears it proportionally; once the
        // temperature is back under OverheatC the strain bleeds away at StrainRecoverRate of real time.
        public const float BlowSeconds = 10f;
        public const float StrainRecoverRate = 0.5f;

        public const float MaxPowerLoss = 0.15f;     // share of engine pull gone at MaxC
        public const float MaxTopSpeedLoss = 0.03f;  // share of top speed gone at MaxC (~6 mph at Daytona)

        // 0..1: how much of the work an engine at this speed is doing, against the reference speed.
        public static float SpeedShare(float speedMps, float referenceMps)
        {
            if (referenceMps <= 0f || speedMps <= 0f) return 0f;
            float q = speedMps / referenceMps;
            return Mathf.Clamp01(q * q);
        }

        // How much of our grille one car ahead covers (0..1), from the centre-to-centre gap along the track (+ = it
        // is ahead) and the lateral offset between us. 1 = bumper to bumper on its line, 0.5 = the hold distance,
        // 0 = clean air (CleanGap back, a lane over, or behind us).
        public const float HoldCover = 0.5f;
        public static float Cover(float centreGap, float lateralDelta, float holdGap = HoldGap)
        {
            if (centreGap <= 0f) return 0f;
            float lat = 1f - Mathf.Clamp01((Mathf.Abs(lateralDelta) - FullCoverLateral) / (LateralHalfWidth - FullCoverLateral));
            if (lat <= 0f) return 0f;
            float gap = Mathf.Max(0f, centreGap - CarLength);   // bumper to bumper
            float c;
            if (gap <= holdGap) c = 1f - (1f - HoldCover) * gap / holdGap;
            else c = HoldCover * (1f - Mathf.Clamp01((gap - holdGap) / (CleanGap - holdGap)));
            return c * lat;
        }

        // °C per second for a grille this covered (the most any car ahead covers it) at this speed share, with this
        // much grille tape on (GrilleTape; the default half-taped grille is the model as described above). Over half
        // taped it goes by the lap as well: `tapedAir` is that side of it.
        public static float Rate(float cover, float speedShare, float tape = GrilleTape.Default, TapedAir tapedAir = default,
                                 float heatRate = HeatRate)
        {
            cover = Mathf.Clamp01(cover);
            speedShare = Mathf.Clamp01(speedShare);
            const float hold = HoldCover;
            float heat = 0f, clean = 0f;
            if (cover > hold) heat = (cover - hold) / (1f - hold);
            else clean = (hold - cover) / hold;   // cooling goes with the share of the grille in clean air
            // Heat goes with the work; a slow engine cools whatever is in front of it.
            float cool = Mathf.Clamp01(clean + (1f - speedShare));
            float rate = heatRate * GrilleTape.HeatScale(tape) * speedShare * heat - CoolRate * cool;
            return GrilleTape.Rate(tape, rate, tapedAir);
        }

        // Where the engine's own work settles it in clean air: NormalC idling, NormalC + LoadRiseC flat out at speed.
        // In a pack, up to PackRiseC more (packHeat 0..1), by how much of the grille is taped.
        public static float Settle(float load, float packHeat = 0f, float tape = GrilleTape.Default) =>
            NormalC + (LoadRiseC + PackRiseC * Mathf.Clamp01(packHeat) * GrilleTape.HeatScale(tape)) * Mathf.Clamp01(load);

        // One step of the engine's temperature, held between NormalC and MaxC. `load` (throttle x SpeedShare, 0..1)
        // warms it toward Settle(load); the wake heats it past that, and clean air cools it back down - never below
        // what the engine's work holds it at. Load 0 is the wake-only model.
        public static float Step(float tempC, float cover, float speedShare, float dt, float tape = GrilleTape.Default,
                                 float load = 0f, TapedAir tapedAir = default, float heatRate = HeatRate, float packHeat = 0f)
        {
            float settle = Settle(load, packHeat, tape);
            float next = tempC + Rate(cover, speedShare, tape, tapedAir, heatRate) * dt;
            float floor = tempC <= settle ? tempC + (settle - tempC) * Mathf.Clamp01(dt / SettleSeconds) : settle;
            return Mathf.Clamp(Mathf.Max(next, floor), NormalC, MaxC);
        }

        // Wear on an engine pinned at MaxC: grows with the throttle while it is there, bleeds away once the
        // temperature is back under OverheatC, holds in between.
        public static float StepStrain(float strain, float tempC, float throttle, float dt)
        {
            if (tempC >= MaxC - 0.01f) return strain + Mathf.Clamp01(throttle) * dt;
            if (tempC < OverheatC) return Mathf.Max(0f, strain - StrainRecoverRate * dt);
            return strain;
        }

        public static bool Blown(float strain) => strain >= BlowSeconds;

        // 0 at or under OverheatC, 1 at MaxC.
        public static float Overheat01(float tempC) => Mathf.Clamp01((tempC - OverheatC) / (MaxC - OverheatC));

        public static float PowerFactor(float tempC) => 1f - MaxPowerLoss * Overheat01(tempC);
        public static float TopSpeedFactor(float tempC) => 1f - MaxTopSpeedLoss * Overheat01(tempC);

        // The gauge: GaugeIdle (three of its ten bars) at normal running - an engine idling in the box is already
        // warm - and full at MaxC, the temperature where the clock to a blow-up starts.
        public const float GaugeIdle = 0.3f;
        public static float Gauge01(float tempC) =>
            Mathf.Clamp01(GaugeIdle + (1f - GaugeIdle) * (tempC - NormalC) / (MaxC - NormalC));
    }

    // What an engine with more than the default tape on lives on: how fast it is going, round how long a lap, and how
    // far into the wake of the car ahead it is (GrilleTape.Wake). A lap of 0 leaves the tape out of it.
    public struct TapedAir
    {
        public float wake, speedMps, lapMetres;
        public TapedAir(float wake, float speedMps, float lapMetres)
        {
            this.wake = wake;
            this.speedMps = speedMps;
            this.lapMetres = lapMetres;
        }
    }

    // Grille tape, the setup sheet's Tape slider (CarSetup.tape): how much of the radiator opening is taped over.
    // More tape is less drag and a little more straight-line speed, but less air through the radiator.
    //
    //   *   0%  no tape: the engine never overheats, but the open grille costs some straight-line speed.
    //   *  50%  the default, and the car EngineTemp describes (and every AI car runs).
    //   *  70%  a race, for a driver who keeps it in clean air: about three laps close behind another car and the engine
    //           overheats and fails. Clean air takes the heat out again as slowly as it went in.
    //   * 100%  qualifying only: about three laps at speed, alone or not, and it overheats and fails.
    //
    // Over half tape the heat is counted in laps, not seconds, so three laps is three laps at Daytona and at the Glen.
    public static class GrilleTape
    {
        public const float Default = 0.5f;
        public const float CleanAirOnly = 0.7f;
        public const float Qualifying = 1f;

        // °C a lap: what CleanAirOnly tape puts on in a wake and takes off in clean air, and what Qualifying tape puts
        // on in clean air (twice that in a wake). From cold, with the warm-up the engine's own work gives it
        // (EngineTemp.Settle), it is overheating after two and a half laps and pinned at MaxC soon after the third.
        public const float HeatPerLapC = 12f;

        // The wake a taped grille feels, in bumper-to-bumper car lengths: all of it up to WakeCarLengths, half of it -
        // where CleanAirOnly tape neither heats nor cools - at four, none at CleanCarLengths.
        public const float WakeCarLengths = 2f, CleanCarLengths = 6f;
        public const float CleanGap = EngineTemp.CarLength * CleanCarLengths;

        // Taped heat is racing speed: none of it up to SlowMps (70 mph: a caution, pit road), all of it from PaceMps (95).
        public const float SlowMps = 70f / 2.237f, PaceMps = 95f / 2.237f;

        // How far into the wake of one car ahead a taped grille is (0..1): the centre-to-centre gap along the track, and
        // the lateral offset between the two.
        public static float Wake(float centreGap, float lateralDelta)
        {
            if (centreGap <= 0f) return 0f;
            float lat = 1f - Mathf.Clamp01((Mathf.Abs(lateralDelta) - EngineTemp.FullCoverLateral)
                                           / (EngineTemp.LateralHalfWidth - EngineTemp.FullCoverLateral));
            float lengths = Mathf.Max(0f, centreGap - EngineTemp.CarLength) / EngineTemp.CarLength;
            return lat * (1f - Mathf.Clamp01((lengths - WakeCarLengths) / (CleanCarLengths - WakeCarLengths)));
        }

        // °C a second with this much tape on, from what the default tape would be doing (`stock`).
        public static float Rate(float tape, float stock, TapedAir air)
        {
            tape = Clamp(tape);
            if (tape <= Default || air.lapMetres <= 0f) return stock;

            float more = Mathf.Clamp01((tape - CleanAirOnly) / (Qualifying - CleanAirOnly));
            float shares = Mathf.Lerp(Mathf.Lerp(-1f, 1f, more), Mathf.Lerp(1f, 2f, more), Mathf.Clamp01(air.wake));
            float speed = Mathf.Max(0f, air.speedMps);
            float pace = Mathf.Clamp01((speed - SlowMps) / (PaceMps - SlowMps));
            float taped = HeatPerLapC * shares * speed / air.lapMetres * pace - EngineTemp.CoolRate * (1f - pace);
            // Never cooler than the stock car would be.
            return Mathf.Lerp(stock, Mathf.Max(stock, taped), Mathf.Clamp01((tape - Default) / (CleanAirOnly - Default)));
        }

        // Top speed against the default tape: an open grille gives up 2% (~4 mph at Daytona), a fully taped one gains 1%.
        public const float NoTapeTopSpeedLoss = 0.02f;
        public const float FullTapeTopSpeedGain = 0.01f;

        public static float Clamp(float tape) => Mathf.Clamp01(tape);

        // Heating rate in a wake against the default tape, for less of it: (tape / Default)², so 0 with no tape.
        public static float HeatScale(float tape)
        {
            float q = Clamp(tape) / Default;
            return Mathf.Min(1f, q * q);
        }

        public static float TopSpeedFactor(float tape)
        {
            tape = Clamp(tape);
            if (tape <= Default) return 1f - NoTapeTopSpeedLoss * (Default - tape) / Default;
            return 1f + FullTapeTopSpeedGain * (tape - Default) / (1f - Default);
        }

        public static string Label(float tape) => $"{Mathf.RoundToInt(Clamp(tape) * 100f)}%";

        // One line for the setup sheet under the slider.
        public static string Note(float tape)
        {
            tape = Clamp(tape);
            if (tape < 0.15f) return "No tape: never runs hot, but slow on the straights.";
            if (tape < 0.4f) return "Light tape: runs cool, a touch slower on the straights.";
            if (tape < 0.625f) return "Half taped: race trim, runs warm in a pack.";
            if (tape < 0.825f) return "Heavy tape: clean air only, 3 laps behind a car blows it.";
            if (tape < 0.975f) return "Very heavy tape: qualifying, too hot to race in traffic.";
            return "Fully taped: qualifying only, 3 laps blows the engine.";
        }
    }
}
