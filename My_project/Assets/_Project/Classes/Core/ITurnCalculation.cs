using System.Collections.Generic;
using _Project.Scripts.Simulation;
using _Project.Scripts.Thinker;

namespace _Project.Scripts.Core
{
    public interface ITurnCalculation
    {
        void PrepareTurn(WorldSnapshot source, WorldSnapshot target, int local, ShipTurnPlayback playback,
            IReadOnlyDictionary<int, ShipOrder> manual);
        void Revise(IReadOnlyDictionary<int, ShipOrder> manual);
        void CloseInput();
        bool TryCompleteTurn();
    }
}
