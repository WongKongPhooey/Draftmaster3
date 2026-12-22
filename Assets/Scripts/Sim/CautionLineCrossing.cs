using System.Collections.Generic;

namespace Draftmaster.Sim
{
    // Has the player crossed the start/finish line since this caution came out? FormationSkip offers its "Skip caution"
    // from then on.
    //
    // Each car's lap count is noted as the caution comes out, and the car the player is in is held to its own: lap
    // counts are a car's, not the player's, so after a swap into a teammate a lap or more behind, one count held against
    // the other car's never read as a crossing and the skip was not offered again for the rest of the caution.
    // Once the player has crossed they have crossed, whichever car they are in afterwards.
    //
    // Engine-free: TCar is the car's Transform in the game.
    public sealed class CautionLineCrossing<TCar> where TCar : class
    {
        readonly Dictionary<TCar, int> _lapAtCaution = new Dictionary<TCar, int>();

        public bool Crossed { get; private set; }

        // A caution is out, or over: nothing noted, nothing crossed.
        public void Reset()
        {
            _lapAtCaution.Clear();
            Crossed = false;
        }

        // A car's lap count as the caution comes out. Only the first note for a car counts.
        public void Note(TCar car, int lap)
        {
            if (car != null && !_lapAtCaution.ContainsKey(car)) _lapAtCaution[car] = lap;
        }

        // Every frame under the caution, with the car the player is in now. A car nobody noted is noted here, and has
        // to cross the line from there.
        public bool Step(TCar playerCar, int lap)
        {
            if (Crossed || playerCar == null) return Crossed;
            Note(playerCar, lap);
            if (lap > _lapAtCaution[playerCar]) Crossed = true;
            return Crossed;
        }
    }
}
