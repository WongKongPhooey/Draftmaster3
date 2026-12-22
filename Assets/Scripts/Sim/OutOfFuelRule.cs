namespace Draftmaster.Sim
{
    // A car whose tank has run dry (PlayerVehicleController.FuelDry), whoever is driving it: no engine, forwards or in
    // reverse. It coasts, and once it is down to a crawl the brakes hold it there, so a nudge from the car behind does
    // not start it rolling again. It moves again only once it has fuel (a tow or a pit stop).
    public static class OutOfFuelRule
    {
        // At or below this (mph) the brakes are held on.
        public const float HoldBelowMph = 5f;

        // The pedals as the car answers them.
        public static void Pedals(bool dry, float speedMph, ref float throttle, ref float brake)
        {
            if (!dry) return;
            throttle = 0f;
            if (speedMph <= HoldBelowMph) brake = 1f;
        }

        // Reverse is the engine's too.
        public static bool MayReverse(bool dry) => !dry;
    }
}
