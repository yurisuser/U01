using _Project.Items;
using UnityEngine;

namespace _Project.Scripts.Thinker
{
    // Все параметры передаются значениями, ссылки на объекты другого снимка запрещены.
    public struct ShipOrder
    {
        public EOrderType Type;
        public int TargetId;
        public int DestinationId;
        public int TargetSystem;
        public Vector3 Point;
        public ItemKey Goods;
        public int Amount;

        public static ShipOrder Move(Vector3 point) => new() { Type = EOrderType.Move, Point = point };
        public static ShipOrder Deliver(int seller, int receiver, ItemKey goods, int amount) => new()
        {
            Type = EOrderType.Deliver, TargetId = seller, DestinationId = receiver, Goods = goods, Amount = amount
        };
    }
}
