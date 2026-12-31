using _Project.Items;
using _Project.Scripts.Ships;

namespace _Project.Scripts.Thinker
{
    internal readonly struct TradeRequest
    {
        public readonly Ship Ship;
        public readonly ShipCommand Command;
        public ItemKey Goods => Ship.Work.Mission.Order.Goods;
        // Даже у одного владельца станции могут быть разные подчинённые транспорты.
        public bool IsHomeDelivery => Command.Type == ECommandType.Unload && Ship.Work.SupervisorId == Command.Target;

        public TradeRequest(Ship ship)
        {
            Ship = ship;
            Command = ship.Work.Mission.Command;
        }
    }
}
