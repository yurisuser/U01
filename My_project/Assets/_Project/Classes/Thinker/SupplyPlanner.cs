using System.Collections.Generic;
using _Project.CONST;
using _Project.Items;
using _Project.Scripts.Ships;
using _Project.Scripts.Stations;

namespace _Project.Scripts.Thinker
{
    // Выдача до применения ручных приказов. Распределение одинаково при любом порядке расчёта систем.
    internal static class SupplyPlanner
    {
        public static Dictionary<int, ShipOrder> Assign(TurnIndex index, Dictionary<int, List<Ship>> groups)
        {
            var result = new Dictionary<int, ShipOrder>();
            foreach (var group in groups)
            {
                if (!index.Find(group.Key, out var home)) continue;
                var requests = home.station.Module<TradeModuleState>()?.OrdersBuy;
                if (requests == null || requests.Count == 0) continue;
                var need = new Dictionary<ItemKey, int>();
                foreach (var pair in requests) need[pair.Key] = pair.Value.Amount;
                // Распределяем только текущую потребность. Груз прошлых рейсов учтётся при разгрузке.
                group.Value.Sort((a,b) => a.Uid.Id.CompareTo(b.Uid.Id));
                foreach (var ship in group.Value)
                {
                    var work = ship.Work;
                    if (work.Behavior != EShipBehavior.Supply || work.Escaping || work.RetryAt > index.Source.Turn + 1 ||
                        (work.Mission.Order.Type != EOrderType.None && !Delivered(work.Mission)) ||
                        ship.Cargo.Used > 0 || index.IsPlayerShip(ship)) continue;
                    var order = Select(index, home.station, ship, need);
                    if (order.Type == EOrderType.None) continue;
                    result.Add(ship.Uid.Id, order);
                    need[order.Goods] = System.Math.Max(0, need[order.Goods] - order.Amount);
                }
            }
            return result;
        }

        // Разгрузка уже изменила остаток N. В следующем расчёте транспорт свободен.
        private static bool Delivered(TaskFrame task) => task.Command.Type == ECommandType.Unload &&
            task.Command.Status == ECommandStatus.Success;

        // Размер рейса ограничен трюмом и предложением. Сравнение без округления защищает порог для малых трюмов.
        private static int SupplyLoad(int capacity, int available, int minimumPercent)
        {
            int amount = System.Math.Min(capacity, available);
            return (long)amount * IndustryTradeConstants.FullPercent >= (long)capacity * minimumPercent ? amount : 0;
        }

        private static ShipOrder Select(TurnIndex index, Station home, Ship ship, Dictionary<ItemKey,int> need)
        {
            if (!index.Find(home.Uid.Id, out var port)) return default;
            // На закупку отправляем только пустой транспорт.
            int capacity = ship.Cargo.Capacity;
            if (capacity <= 0) return default;
            var galaxy = index.Source.Systems;
            // Ищем сначала у себя и только затем в соседних системах с воротами.
            var links = galaxy[port.system].links ?? System.Array.Empty<int>();
            for (int i = -1; i < links.Length; i++)
            {
                int number = i < 0 ? port.system : links[i];
                if ((uint)number >= galaxy.Length) continue;
                var system = galaxy[number];
                if (system.Stations == null) continue;
                foreach (var seller in system.Stations)
                {
                    if (seller.Uid.Id == home.Uid.Id) continue;
                    var offers = seller.Module<TradeModuleState>()?.OrdersSell;
                    if (offers == null) continue;
                    foreach (var pair in offers)
                    {
                        if (!need.TryGetValue(pair.Key, out int amount) || amount <= 0) continue;
                        int load = SupplyLoad(capacity, pair.Value.Amount, IndustryTradeConstants.MinSupplyLoadPercent);
                        if (load <= 0) continue;
                        return ShipOrder.Deliver(seller.Uid.Id, home.Uid.Id, pair.Key, load);
                    }
                }
            }
            return default;
        }
    }
}
