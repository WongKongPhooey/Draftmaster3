using UnityEngine;

namespace Draftmaster.Sim
{
    // The fuel man's half of a pit stop, as rules: the part the player plays when they take the fuel can
    // (PitFuelMan). One of these lives for one stop.
    //
    //   Waiting   - the car has stopped in its box and the marker at its left rear is up. Nothing flows until the
    //               fuel man is stood on it; the moment he is, the can goes in.
    //   Connected - fuel pours at a steady rate into whatever room the tank has, and stops on its own once the
    //               tank is full. The can stays in until the player pulls it: that press is the whole decision,
    //               because how long it was in is how much the car got.
    //   Done      - the can is out. The car may go as soon as its tyres are on.
    //
    // The car waits for the fuel man, but not for ever if he never turns up: past connectWaitSeconds without the
    // can going in, the stop finishes without him (and without fuel). Once the can is in, nothing but the
    // player pulls it - the car sits there until they do.
    public sealed class FuelHose
    {
        public enum Phase { Waiting, Connected, Done }

        public Phase State { get; private set; } = Phase.Waiting;
        // Litres put into the car this stop.
        public float Litres { get; private set; }
        // Seconds since the car stopped, while nobody has connected yet.
        public float WaitedSeconds { get; private set; }

        public bool Connected => State == Phase.Connected;
        // The can has been in the car at some point this stop.
        public bool EverConnected => State != Phase.Waiting;

        // One tick of the stop. Returns the litres to pour into the tank on this tick (never more than the room
        // in it). `atMarker`: the fuel man is stood on the marker. `disconnect`: the player pressed the key this
        // tick. A press before the can is in does nothing, so a key mashed on the run over is not a pull.
        public float Step(float dt, bool atMarker, bool disconnect, float tankSpaceLitres, float litresPerSecond)
        {
            if (dt <= 0f) return 0f;
            switch (State)
            {
                case Phase.Waiting:
                    WaitedSeconds += dt;
                    if (atMarker) State = Phase.Connected;
                    return 0f;
                case Phase.Connected:
                    if (disconnect)
                    {
                        State = Phase.Done;
                        return 0f;
                    }
                    float pour = Mathf.Min(Mathf.Max(0f, litresPerSecond) * dt, Mathf.Max(0f, tankSpaceLitres));
                    Litres += pour;
                    return pour;
                default:
                    return 0f;
            }
        }

        // As far as fuel goes, may the car leave? The can is out, or the fuel man never came.
        public bool CarMayGo(float connectWaitSeconds) =>
            State == Phase.Done || (State == Phase.Waiting && WaitedSeconds >= Mathf.Max(0f, connectWaitSeconds));

        // Close enough to the marker to put the can in.
        public static bool AtMarker(Vector2 body, Vector2 marker, float radius) =>
            (body - marker).sqrMagnitude <= radius * radius;
    }
}
