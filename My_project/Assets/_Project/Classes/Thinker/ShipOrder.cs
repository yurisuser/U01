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
        // Только для поручения материнской станции. Обычная торговля начинается с покупки.
        internal bool LoadFromHome;
        public bool IsRoute => Type == EOrderType.Deliver || Type == EOrderType.Trade;

        public static ShipOrder Move(Vector3 point) => new() { Type = EOrderType.Move, Point = point };
        // Для партии в трюме задан только получатель. Продавец и покупка не нужны.
        internal static ShipOrder DeliverFromHold(int receiver, ItemKey goods, int amount) => new()
        {
            Type = EOrderType.Deliver, DestinationId = receiver, Goods = goods, Amount = amount
        };

        public static ShipOrder Deliver(int seller, int receiver, ItemKey goods, int amount) => new()
        {
            Type = EOrderType.Deliver, TargetId = seller, DestinationId = receiver, Goods = goods, Amount = amount
        };
    }
}
