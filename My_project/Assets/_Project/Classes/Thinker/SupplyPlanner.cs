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
            // На время распределения переиспользуем только географию. Доступ к продавцам проверяем для каждого владельца.
            var areas = new Dictionary<int, List<int>>();
            foreach (var group in groups)
            {
                if (!index.Find(group.Key, out var home)) continue;
                var station = home.station;
                var market = station.Module<TradeModuleState>();
                var need = StationTradePlanner.SupplyNeeds(station, market);
                if (need == null || need.Count == 0) continue;

                // Сначала распределяем уже имеющийся груз. В каждой группе порядок задаёт ID.
                group.Value.Sort(CompareTransports);
                foreach (var ship in group.Value)
                {
                    if (!ShipDecisions.RequestsSupply(ship, index)) continue;
                    ShipOrder order;
                    if (ship.Cargo.Stock.Count > 0) order = ReturnCargo(station, ship, need);
                    else if (market != null)
                    {
                        // Один обход на систему заказчиков, только когда есть пустой транспорт для закупки.
                        if (!areas.TryGetValue(home.system, out var area))
                        {
                            area = new List<int>(index.StationSystemsWithin(home.system, IndustryTradeConstants.MaxSupplyRadius));
                            areas.Add(home.system, area);
                        }
                        order = Select(index, home, area, market, ship, need);
                    }
                    else continue;

                    if (order.Type == EOrderType.None) continue;
                    result.Add(ship.Uid.Id, order);
                    int left = need[order.Goods] - order.Amount;
                    if (left > 0) need[order.Goods] = left;
                    else need.Remove(order.Goods);
                    if (need.Count == 0) break;
                }
            }
            return result;
        }

        private static int CompareTransports(Ship a, Ship b)
        {
            int byLoad = (a.Cargo.Stock.Count == 0).CompareTo(b.Cargo.Stock.Count == 0);
            return byLoad != 0 ? byLoad : a.Uid.Id.CompareTo(b.Uid.Id);
        }

        // Если нужна часть партии, возвращаем всю. Фактическое место повторно проверяется при разгрузке.
        private static ShipOrder ReturnCargo(in Station home, Ship ship, Dictionary<ItemKey, int> need)
        {
            foreach (var pair in need)
            {
                int amount = ship.Cargo.GetAmount(pair.Key);
                if (amount > 0 && home.Storage.FreeFor(pair.Key) > 0)
                    return ShipOrder.DeliverFromHold(home.Uid.Id, pair.Key, amount);
            }
            return default;
        }

        // Размер рейса ограничен трюмом и предложением. Сравнение без округления защищает порог для малых трюмов.
        private static int SupplyLoad(int capacity, int available, int minimumPercent)
        {
            int amount = System.Math.Min(capacity, available);
            return (long)amount * IndustryTradeConstants.FullPercent >= (long)capacity * minimumPercent ? amount : 0;
        }

        // Для очередной потребности ищем лучшую цену среди предложений с достаточной загрузкой.
        private static ShipOrder Select(TurnIndex index, in (int system, Station station) home, List<int> area,
            TradeModuleState market, Ship ship, Dictionary<ItemKey, int> need)
        {
            if (ship.Cargo.Capacity <= 0) return default;
            foreach (var request in market.OrdersBuy)
            {
                if (!need.ContainsKey(request.Key)) continue;
                var order = FindSupplier(index, home, area, ship, request.Key, request.Value.Price);
                if (order.Type != EOrderType.None) return order;
            }
            return default;
        }

        // Предел действует при назначении. В приказ цена не записывается, при покупке её заново читает Settlement.
        private static ShipOrder FindSupplier(TurnIndex index, in (int system, Station station) home, List<int> area,
            Ship ship, ItemKey key, int limit)
        {
            ShipOrder best = default;
            int bestPrice = limit;
            bool bestLocal = false;
            int homeId = home.station.Uid.Id;
            // Сравниваем цены во всей области закупки независимо от текущего положения транспорта.
            foreach (int number in area)
            {
                foreach (var seller in index.Source.Systems[number].Stations)
                {
                    if (seller.Uid.Id == homeId) continue;
                    var offers = StationTradePlanner.MarketFor(seller, ship.Owner)?.OrdersSell;
                    if (offers == null || !offers.TryGetValue(key, out var sale) || sale.Price > bestPrice) continue;
                    int load = SupplyLoad(ship.Cargo.Capacity, sale.Amount, IndustryTradeConstants.MinSupplyLoadPercent);
                    if (load <= 0) continue;
                    // При равной цене предпочитаем рейс без перехода, затем меньший ID станции.
                    bool local = number == home.system;
                    if (best.Type != EOrderType.None && sale.Price == bestPrice)
                    {
                        if (bestLocal && !local) continue;
                        if (local == bestLocal && seller.Uid.Id >= best.TargetId) continue;
                    }
                    best = ShipOrder.Deliver(seller.Uid.Id, homeId, key, load);
                    bestPrice = sale.Price;
                    bestLocal = local;
                }
            }
            return best;
        }
    }
}
