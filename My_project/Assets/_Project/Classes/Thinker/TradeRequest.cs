using _Project.Scripts.Ships;
using _Project.Scripts.Const;

namespace _Project.Scripts.Thinker
{
    internal readonly struct TradeRequest
    {
        public readonly Ship Ship;
        public readonly ShipCommand Command;
        public readonly int Priority;

        public TradeRequest(Ship ship, int turn)
        {
            Ship = ship;
            Command = ship.Work.Mission.Command;
            // Жребий для равных заявок повторяется при пересчёте того же хода.
            Priority = new System.Random(unchecked(turn * ThinkerConsts.SeedMultiplier ^ ship.Uid.Id)).Next();
        }
    }
}
