using System.Collections.Generic;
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
                foreach (var ship in group.Value)
                {
                    var mission = ship.Work.Mission;
                    var order = mission.Order;
                    if (order.Type == OrderType.Deliver && order.DestinationId == group.Key &&
                        mission.Command.Status != CommandStatus.Failed && need.ContainsKey(order.Goods))
                        need[order.Goods] -= order.Amount;
                }
                group.Value.Sort((a,b) => a.Uid.Id.CompareTo(b.Uid.Id));
                foreach (var ship in group.Value)
                {
                    var work = ship.Work;
                    if (work.Behavior != ShipBehavior.Supply || work.Escaping || work.RetryAt > index.Source.Turn + 1 ||
                        work.Mission.Order.Type != OrderType.None || ship.Cargo.Used > 0) continue;
                    var order = Select(index, home.station, ship, need);
                    if (order.Type == OrderType.None) continue;
                    result.Add(ship.Uid.Id, order);
                    need[order.Goods] -= order.Amount;
                }
            }
            return result;
        }

        private static ShipOrder Select(TurnIndex index, Station home, Ship ship, Dictionary<ItemKey,int> need)
        {
            foreach (var system in index.Source.Systems)
            {
                if (system.Stations == null) continue;
                foreach (var seller in system.Stations)
                {
                    if (seller.Uid.Id == home.Uid.Id) continue;
                    var offers = seller.Module<TradeModuleState>()?.OrdersSell;
                    if (offers == null) continue;
                    foreach (var pair in offers)
                    {
                        if (!need.TryGetValue(pair.Key, out int amount) || amount <= 0) continue;
                        amount = System.Math.Min(amount, pair.Value.Amount);
                        if (ship.Cargo.Capacity > 0) amount = System.Math.Min(amount, ship.Cargo.Capacity);
                        if (amount > 0) return ShipOrder.Deliver(seller.Uid.Id, home.Uid.Id, pair.Key, amount);
                    }
                }
            }
            return default;
        }
    }
}
