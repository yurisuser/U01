using System;
using System.Collections.Generic;
using _Project.CONST;
using _Project.Items;
using _Project.Trade;
using _Project.Scripts.Ships;
using _Project.Scripts.Stations;

namespace _Project.Scripts.Thinker
{
    // Станция видит уже изменённые задачи N до распределения свободного транспорта.
    internal static class SupplyPlanner
    {
        public static Dictionary<int, ShipOrder> Assign(TurnIndex index, Dictionary<int, List<(Ship ship, int system)>> groups)
        {
            var result = new Dictionary<int, ShipOrder>();
            // Переиспользуем только географию. Доступ к продавцам проверяем для каждого владельца.
            var areas = new Dictionary<int, List<int>>();
            foreach (var group in groups)
            {
                if (!index.Find(group.Key, out var home)) continue;
                var station = home.station;
                var market = station.Module<TradeModuleState>();
                var forecast = new SupplyForecast(index, home, market);
                bool hasCargo = false;
                foreach (var (ship, _) in group.Value)
                {
                    if (!ship.IsActive || ship.Work.Behavior != EShipBehavior.Supply) continue;
                    hasCargo |= ship.Cargo.Stock.Count > 0;
                    forecast.AccountShip(ship, index);
                }
                bool HasWork() => forecast.Needs?.Count > 0 || forecast.BlockedProducts?.Count > 0;
                if (!hasCargo && !HasWork()) continue;

                // Сначала возвращаем свой груз. В каждой группе порядок задаёт ID.
                group.Value.Sort(CompareTransports);
                foreach (var (ship, system) in group.Value)
                {
                    if (system < 0 || !ShipDecisions.RequestsSupply(ship, index)) continue;
                    bool loaded = ship.Cargo.Stock.Count > 0;
                    if (!loaded && !HasWork()) break; // Все гружёные уже рассмотрены.
                    ShipOrder order = loaded ? ReturnCargo(station, ship, market) : default;
                    if (order.Type == EOrderType.None && market != null)
                    {
                        // Область поиска строим от заказчика, даже если транспорт далеко от него.
                        if (!areas.TryGetValue(home.system, out var area))
                        {
                            area = new List<int>(index.StationSystemsWithin(home.system, IndustryTradeConstants.MaxSupplyRadius));
                            areas.Add(home.system, area);
                        }
                        if (loaded || forecast.BlockedProducts?.Count > 0)
                        {
                            var sales = new StationSaleSearch(index, home, area, forecast, ship, system);
                            order = loaded ? sales.SellFromHold() : sales.ExportBlockedOutput();
                        }
                        if (!loaded && order.Type == EOrderType.None && forecast.Needs?.Count > 0)
                            order = Select(index, home, area, market, ship, system, forecast);
                    }

                    if (order.Type == EOrderType.None) continue;
                    result.Add(ship.Uid.Id, order);
                    forecast.AccountOrder(order);
                }
            }
            return result;
        }

        private static int CompareTransports((Ship ship, int system) a, (Ship ship, int system) b)
        {
            int byLoad = (a.ship.Cargo.Stock.Count == 0).CompareTo(b.ship.Cargo.Stock.Count == 0);
            return byLoad != 0 ? byLoad : a.ship.Uid.Id.CompareTo(b.ship.Uid.Id);
        }

        // Уже погруженный товар принимаем по физическому месту и запросу базы. Сырьё возвращаем и без заявки.
        private static ShipOrder ReturnCargo(in Station home, Ship ship, TradeModuleState market)
        {
            foreach (var (key, amount) in ship.Cargo.Stock)
            {
                if (amount > 0 && home.Storage.FreeFor(key) > 0 &&
                    (StationTradePlanner.IsProductionInput(home, key) ||
                     (market != null && market.OrdersBuy.TryGetValue(key, out var bid) && bid.Amount > 0)))
                    return ShipOrder.DeliverFromHold(home.Uid.Id, key, amount);
            }
            return default;
        }

        // Один проход по доступным предложениям. Цена ограничивает выбор, окончательный расчёт выполняет Settlement.
        private static ShipOrder Select(TurnIndex index, in (int system, Station station) home, List<int> area,
            TradeModuleState market, Ship ship, int system, SupplyForecast forecast)
        {
            int capacity = ship.Cargo.Capacity;
            if (capacity <= 0) return default;
            var travel = new TradeTravel(index, ship);
            int dock = index.DockOf(ship);
            var position = index.Find(dock, out var berth) ? berth.station.Position : ship.Position;
            int homeId = home.station.Uid.Id;
            ShipOrder best = default;
            (bool complete, decimal savings, decimal coverage, bool local, int seller, int item) bestScore = default;

            foreach (int number in area)
            foreach (var seller in index.Source.Systems[number].Stations)
            {
                int id = seller.Uid.Id;
                if (id == homeId) continue;
                var offers = index.MarketForPlanning(seller, home.station.Owner)?.OrdersSell;
                if (offers == null || offers.Count == 0) continue;
                long turns = 0; // Считаем путь один раз для всех подходящих товаров продавца.
                foreach (var request in forecast.Needs)
                {
                    var key = request.Key;
                    if (!offers.TryGetValue(key, out var sale)) continue;
                    int limit = market.OrdersBuy[key].Price;
                    if (sale.Price > limit) continue;
                    int amount = forecast.PurchaseAmount(id, key, sale.Amount, request.Value.Space, capacity);
                    amount = Credits.AffordableQuantity(ship.Owner?.Money ?? 0, sale.Price, amount);
                    if (amount <= 0) continue;
                    if (turns == 0)
                    {
                        long outbound = dock == id ? 0 : travel.Turns(system, position, number, seller.Position);
                        if (outbound < 0) break;
                        long delivery = travel.Turns(number, seller.Position, home.system, home.station.Position);
                        if (delivery < 0) break;
                        turns = outbound + delivery + IndustryTradeConstants.PurchaseTurns + IndustryTradeConstants.SaleTurns;
                    }

                    // Предпочитаем закрыть заявку или заполнить трюм, затем сравниваем экономию за ход.
                    int remaining = request.Value.Amount;
                    bool complete = amount >= remaining || amount == capacity;
                    decimal savings = ((decimal)limit - sale.Price) * amount / turns;
                    decimal coverage = (decimal)Math.Min(remaining, amount) / turns;
                    // При равенстве выбираем местного продавца, затем меньшие ID станции и товара.
                    var score = (complete, savings, coverage, number == home.system, -id, -key.Id);
                    if (best.Type != EOrderType.None && score.CompareTo(bestScore) <= 0) continue;
                    best = ShipOrder.Deliver(id, homeId, key, amount);
                    bestScore = score;
                }
            }
            return best;
        }
    }
}
