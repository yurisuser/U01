using System.Collections.Generic;
using _Project.Scripts.Galaxy.Data;
using _Project.Scripts.Simulation.Continuum;

namespace _Project.Scripts.Thinker
{
    public sealed class WorldSnapshot
    {
        public int Turn;
        public StarSys[] Systems;
        public List<ContinuumTransit> Transit = new();
        public List<TurnEvent> Events = new();
    }
}
