using UnityEngine;

// Handing a car between the human and the AI without a teleport, on the same dynamic model either way: the
// spline brain re-engages at the car's current pose and SplineInputDriver drives the PlayerVehicleController the
// human was just using, with AIRacingBehaviour's racecraft on top — following distance, passing, the start, the
// cars alongside — exactly as every car GridSpawner builds. Used by the TEAM panel's car swap and by Auto
// (DriveModeController).
public static class AIHandover
{
    // The racing AI takes the car. False when the car has no dynamic model or no brain to hand it to.
    public static bool ToAI(GameObject car, float steerGain, float speedGain)
    {
        if (car == null) return false;
        var pvc = car.GetComponent<PlayerVehicleController>();
        var spline = car.GetComponent<SplineDriver>();
        if (pvc == null || spline == null) return false;

        float mph = pvc.SpeedMph;

        // The AI driving it off is moving a parked (towed, repaired) car on purpose. The pin only lets go when the
        // controller comes back on, and behind the safety car FormationController switches it straight off again.
        ParkedCarPin.Release(pvc);

        pvc.enabled = false;   // drops the RaceObstacles registration while we rewire
        if (spline.track == null) spline.track = pvc.track;
        if (spline.vehicleInfo == null) spline.vehicleInfo = pvc.vehicleInfo;
        spline.spriteFacesUp = pvc.spriteFacesUp;
        spline.angleOffsetDeg = pvc.angleOffsetDeg;
        spline.enabled = true;                 // back into RaceField
        spline.EngageFromCurrentPose(mph);

        if (car.GetComponent<TireState>() == null) car.AddComponent<TireState>();
        var racing = car.GetComponent<AIRacingBehaviour>();
        if (racing == null) racing = car.AddComponent<AIRacingBehaviour>();
        racing.enabled = true;
        // The player's own temperament on Auto: their Aggression is how hard the car forces a lane they pick
        // (SplineDriver.laneAggression01, Draftmaster.Sim.LaneCommit) - not the AI field's difficulty setting.
        if (pvc == PlayerVehicleController.Local)
        {
            var me = PlayerDriver.Row();
            if (me != null)
                racing.aggression01 = Mathf.Clamp01(me.Aggression / (float)Draftmaster.Data.Driver.StatMax);
        }
        racing.JoinRunningRace();             // mid-race under green: not a start (no start-side hold, no restart settle)
        // From where the car is across the road, not swept back onto the line by a merge the AI doesn't steer.
        racing.TakeLateral(spline.FoldMergeIntoTactical());

        var input = car.GetComponent<SplineInputDriver>();
        if (input == null) input = car.AddComponent<SplineInputDriver>();
        input.steerGain = steerGain;
        input.speedGain = speedGain;
        input.enabled = true;                  // OnEnable: HandToModel, externalInput=true, reseeds

        var pit = car.GetComponent<PitStopController>();
        if (pit != null) pit.enabled = true;   // wear-based strategy resumes for the AI

        pvc.externalInput = true;
        pvc.enableWheelspin = false;           // AI parity with GridSpawner-built cars
        pvc.damageImpairsHandling = false;
        // And the AI's tyres: the steering's slide handling is tuned for GridSpawner.aiCorneringStiffness (15). On the
        // human's 11 the car ran 8-10 deg of slip mid-turn, past the 7 deg where the AI countersteers, and the Auto car
        // sawed at the wheel through Texas's Turn 3 about once a second while every AI car ran smooth (Josh,
        // 2026-11-28; lane-car trace: line error 1.12 m on 11, 0.54 m on 15). The human's own value comes back in ToHuman.
        float aiStiffness = AICorneringStiffness();
        if (aiStiffness > 0f)
        {
            if (pvc.humanCorneringStiffness < 0f) pvc.humanCorneringStiffness = pvc.corneringStiffness;
            pvc.corneringStiffness = aiStiffness;
        }
        pvc.enabled = true;                    // OnEnable sees an enabled SplineDriver → not an obstacle
        return true;
    }

    // The tyre stiffness the field's AI cars run (GridSpawner.aiCorneringStiffness; 15, its default, with no spawner); 0 when
    // the spawner leaves the component's own value.
    static float AICorneringStiffness()
    {
        var spawner = Object.FindFirstObjectByType<GridSpawner>();
        return spawner != null ? spawner.aiCorneringStiffness : 15f;
    }

    // The human takes the car: brains off, inputs live, obstacle registration on so the rest of the field brakes
    // for it like they do for any human. Picks up from wherever the AI left it — the dynamic model's pose, or the
    // spline's when the car was being driven kinematically (behind the safety car).
    public static void ToHuman(GameObject car)
    {
        if (car == null) return;
        var pvc = car.GetComponent<PlayerVehicleController>();
        if (pvc == null) return;
        var spline = car.GetComponent<SplineDriver>();

        var input = car.GetComponent<SplineInputDriver>();
        if (input != null) input.enabled = false;
        var racing = car.GetComponent<AIRacingBehaviour>();
        if (racing != null) racing.enabled = false;
        var pit = car.GetComponent<PitStopController>();
        if (pit != null) pit.enabled = false;  // the human decides when to pit
        // A team car's formation brain (GridSpawner fits every field car one) goes off with the rest: left on, the next
        // caution switched the human's car to kinematic under them (PlayerVehicleController off) and the green after it
        // gave the car back to the AI's input driver. Handed back to the AI, it comes on again (FormationController.TakeOver).
        var formation = car.GetComponent<FormationController>();
        if (formation != null) formation.enabled = false;

        float mph = pvc.SpeedMph;
        float heading = pvc.HeadingDeg;
        Vector3 pos = car.transform.position;
        if (spline != null && spline.enabled)
        {
            if (!spline.MovedByModel) // kinematic: the spline owned the transform
            {
                mph = spline.CurrentMph;
                heading = spline.CommandedHeadingDeg;
            }
            spline.enabled = false;            // out of RaceField — this car is the human now
        }

        pvc.externalInput = false;
        pvc.enableWheelspin = true;
        pvc.damageImpairsHandling = true;
        if (pvc.humanCorneringStiffness >= 0f)   // the human's own tyres back (ToAI lent it the AI's)
        {
            pvc.corneringStiffness = pvc.humanCorneringStiffness;
            pvc.humanCorneringStiffness = -1f;
        }
        pvc.enabled = false;
        pvc.enabled = true;                    // OnEnable sees the spline disabled → registers as an obstacle
        pvc.SeedPose(pos, heading, mph / 2.237f);
    }
}
