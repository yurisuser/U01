using System.Collections.Generic;
using _Project.Scripts.Simulation;
using _Project.Scripts.Thinker;
using _Project.Scripts.Stations;

namespace _Project.Scripts.Core
{
    public interface ITurnCalculation
    {
        // Возвращает систему, для которой записывается движение, либо −1.
        int PrepareTurn(WorldSnapshot source, WorldSnapshot target, int local, ShipTurnPlayback playback,
            IReadOnlyDictionary<int, ShipOrder> manual);
        void Revise(IReadOnlyDictionary<int, ShipOrder> manual);
        void CloseInput(IReadOnlyDictionary<int, StationTradeSettings> trade = null);
        bool TryCompleteTurn();
    }
}
