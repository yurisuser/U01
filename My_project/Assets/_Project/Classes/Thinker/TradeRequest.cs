using _Project.Scripts.Ships;
using _Project.Scripts.Const;

namespace _Project.Scripts.Thinker
{
    internal readonly struct TradeRequest
    {
        public readonly Ship Ship;
        public readonly ShipCommand Command;
        public readonly _Project.Items.Cargo OriginalCargo;
        public readonly int Priority;

        public TradeRequest(Ship ship, int turn)
        {
            Ship = ship;
            OriginalCargo = new _Project.Items.Cargo();
            OriginalCargo.CopyFrom(ship.Cargo);
            Command = ship.Work.Mission.Command;
            // Жребий для равных заявок повторяется при замене локального приказа.
            Priority = new System.Random(unchecked(turn * ThinkerConsts.SeedMultiplier ^ ship.Uid.Id)).Next();
        }
    }
}
