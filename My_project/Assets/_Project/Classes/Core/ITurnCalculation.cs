using _Project.Scripts.Simulation;
using _Project.Scripts.Thinker;

namespace _Project.Scripts.Core
{
    public interface ITurnCalculation
    {
        // Возвращает систему, для которой записывается движение, либо −1.
        int PrepareTurn(WorldSnapshot source, WorldSnapshot target, int local, ShipTurnPlayback playback);
        bool TryCompleteTurn();
    }
}
