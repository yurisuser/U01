using System;
using System.Collections.Generic;
using _Project.CONST;
using _Project.Items;
using _Project.Scripts.NPC.Fraction;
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
                var need = StationTradePlanner.SupplyNeeds(station, market);
                // Свободный транспорт нужен и тогда, когда входы полностью обеспечены.
                HashSet<ItemKey> blocked = null;
                if (market != null)
                {
                    foreach (var module in station.Modules)
                    {
                        if (module.State is not IndustryModuleState state ||
                            state.BlockedTurns < IndustryTradeConstants.BlockedOutputTurns) continue;
                        var key = StationTickService.BlockedProduct(index.Source.Systems[home.system], station,
                            (IndustryModuleData)module.Data, state);
                        if (!key.IsEmpty && market.OrdersSell.ContainsKey(key))
                            (blocked ??= new()).Add(key);
                    }
                }

                // Вычитаем свои рейсы из прогноза станции. Публичные заявки и реальные запасы остаются прежними.
                Dictionary<(int seller, ItemKey goods), int> planned = null;
                Dictionary<(int buyer, ItemKey goods), int> sales = null;
                bool hasCargo = false;
                foreach (var (ship, _) in group.Value)
                {
                    if (!ship.IsActive || ship.Work.Behavior != EShipBehavior.Supply) continue;
                    hasCargo |= ship.Cargo.Stock.Count > 0;
                    // У приостановленного рейса остаётся назначение. Одну партию учитываем максимум один раз.
                    Dictionary<ItemKey, int> counted = null;
                    AccountTask(ship.Work.Mission);
                    for (var item = ship.Work.Suspended; item != null; item = item.Next) AccountTask(item.Frame);

                    void AccountTask(in TaskFrame task)
                    {
                        var order = task.Order;
                        if (!order.IsRoute || task.Command.Status == ECommandStatus.Failed) return;
                        bool success = task.Command.Status == ECommandStatus.Success;
                        if (success && task.Command.Type is ECommandType.Unload or ECommandType.Sell) return;
                        bool loaded = RouteProgram.Returning(task.Step) ||
                            (success && task.Command.Type is ECommandType.Buy or ECommandType.Load);
                        if (loaded)
                        {
                            int used = 0;
                            counted?.TryGetValue(order.Goods, out used);
                            order.Amount = Math.Min(order.Amount, ship.Cargo.GetAmount(order.Goods) - used);
                            if (order.Amount <= 0) return;
                            if (ship.Work.Suspended != null)
                                (counted ??= new())[order.Goods] = used + order.Amount;
                        }
                        if (order.Type == EOrderType.Trade && (order.TargetId == 0 || order.LoadFromHome))
                            AccountSale(order);
                        if (order.Type != EOrderType.Deliver || order.DestinationId != group.Key ||
                            need == null || !need.ContainsKey(order.Goods)) return;
                        if (loaded) Account(order.Goods, order.Amount);
                        else if (index.Find(order.TargetId, out _)) Account(order.Goods, order.Amount, order.TargetId);
                    }
                }
                bool HasWork() => need?.Count > 0 || blocked?.Count > 0;
                if (!hasCargo && !HasWork()) continue;

                // Сначала возвращаем свой груз. В каждой группе порядок задаёт ID.
                group.Value.Sort(CompareTransports);
                foreach (var (ship, system) in group.Value)
                {
                    if (system < 0 || !ShipDecisions.RequestsSupply(ship, index)) continue;
                    bool loaded = ship.Cargo.Stock.Count > 0;
                    if (!loaded && !HasWork()) break; // Все гружёные уже рассмотрены.
                    ShipOrder order = loaded ? ReturnCargo(station, ship, need, market) : default;
                    if (order.Type == EOrderType.None && market != null)
                    {
                        // Область поиска строим от заказчика, даже если транспорт далеко от него.
                        if (!areas.TryGetValue(home.system, out var area))
                        {
                            area = new List<int>(index.StationSystemsWithin(home.system, IndustryTradeConstants.MaxSupplyRadius));
                            areas.Add(home.system, area);
                        }
                        if (loaded || blocked?.Count > 0)
                            order = SellCargo(index, home, area, ship, system, sales, loaded ? null : blocked);
                        if (!loaded && order.Type == EOrderType.None && need?.Count > 0)
                            order = Select(index, home, area, market, ship, system, need, planned);
                    }

                    if (order.Type == EOrderType.None) continue;
                    result.Add(ship.Uid.Id, order);
                    if (order.Type == EOrderType.Trade) AccountSale(order);
                    else Account(order.Goods, order.Amount, order.TargetId);
                }

                // Только свои продажи по пути к этому покупателю. Конкуренты могут закрыть спрос раньше.
                void AccountSale(ShipOrder order)
                {
                    if (order.LoadFromHome) blocked?.Remove(order.Goods);
                    sales ??= new();
                    var key = (order.DestinationId, order.Goods);
                    sales.TryGetValue(key, out int previous);
                    sales[key] = previous + order.Amount;
                }

                // После каждой ожидаемой поставки проверяем и остаток заявки, и расстояние до нижней границы.
                void Account(ItemKey goods, int amount, int seller = 0)
                {
                    // Свой ресурс возвращается и при закрытой заявке, которую уже нечего уменьшать.
                    if (amount <= 0 || need == null || !need.TryGetValue(goods, out var left)) return;
                    left.Amount -= amount;
                    left.UntilLower -= amount;
                    left.Space -= amount;
                    if (left.Amount <= 0 || left.UntilLower <= 0 || left.Space <= 0)
                    {
                        need.Remove(goods);
                        return;
                    }
                    need[goods] = left;
                    if (seller == 0) return; // Уже купленный груз исключён из предложения самим продавцом.
                    planned ??= new();
                    planned.TryGetValue((seller, goods), out int previous);
                    planned[(seller, goods)] = previous + amount;
                }
            }
            return result;
        }

        private static int CompareTransports((Ship ship, int system) a, (Ship ship, int system) b)
        {
            int byLoad = (a.ship.Cargo.Stock.Count == 0).CompareTo(b.ship.Cargo.Stock.Count == 0);
            return byLoad != 0 ? byLoad : a.ship.Uid.Id.CompareTo(b.ship.Uid.Id);
        }

        // Ресурс возвращаем даже при закрытой закупке. Фактическое место проверяется при разгрузке.
        private static ShipOrder ReturnCargo(in Station home, Ship ship,
            Dictionary<ItemKey, (int Amount, int UntilLower, int Space)> need, TradeModuleState market)
        {
            foreach (var (key, amount) in ship.Cargo.Stock)
            {
                if (amount > 0 && home.Storage.FreeFor(key) > 0 &&
                    (StationTradePlanner.IsProductionInput(home, key) || need?.ContainsKey(key) == true ||
                     (home.Owner?.FractionType != EFractionTypes.Player && market?.OrdersBuy.ContainsKey(key) == true)))
                    return ShipOrder.DeliverFromHold(home.Uid.Id, key, amount);
            }
            return default;
        }

        // Один поиск для остатка в трюме и вывоза со склада. При простое ценового порога нет,
        // зато до погрузки нужен покупатель на всю партию. Другие станции место не резервируют.
        private static ShipOrder SellCargo(TurnIndex index, (int system, Station station) home, List<int> area,
            Ship ship, int system, Dictionary<(int buyer, ItemKey goods), int> sales, HashSet<ItemKey> blocked)
        {
            var station = home.station;
            var trade = station.Module<TradeModuleData>();
            var travel = new TradeTravel(index, ship);
            int dock = index.DockOf(ship);
            var position = index.Find(dock, out var berth) ? berth.station.Position : ship.Position;
            bool load = blocked != null;
            ShipOrder best = default;
            (int price, int amount, long distance, int buyer, int item) bestScore = default;
            if (load)
            {
                if (dock != station.Uid.Id && travel.Turns(system, position, home.system, station.Position) < 0)
                    return default;
                var offers = station.Module<TradeModuleState>().OrdersSell;
                foreach (var key in blocked)
                {
                    int available = Math.Min(offers[key].Amount, StationTradePlanner.AvailableForSale(station, key));
                    Consider(key, Math.Min(ship.Cargo.Capacity, available));
                }
            }
            else
                foreach (var (key, stock) in ship.Cargo.Stock)
                    if (!StationTradePlanner.IsProductionInput(station, key)) Consider(key, stock);
            return best;

            void Consider(ItemKey key, int stock)
            {
                int minimum = load ? 0 : StationTradePlanner.SalePrice(trade, key);
                if (stock <= 0 || (!load && minimum <= 0)) return;
                foreach (int number in area)
                foreach (var buyer in index.Source.Systems[number].Stations)
                {
                    int id = buyer.Uid.Id;
                    if (id == station.Uid.Id) continue;
                    var market = index.MarketForPlanning(buyer, station.Owner);
                    if (market == null || !market.OrdersBuy.TryGetValue(key, out var bid) ||
                        bid.Price <= 0 || bid.Price < minimum) continue;
                    int demand = bid.Amount;
                    if (sales != null && sales.TryGetValue((id, key), out int pending)) demand -= pending;
                    if (demand <= 0 || (load && demand < stock)) continue;
                    long turns = load ? travel.Turns(home.system, station.Position, number, buyer.Position)
                        : dock == id ? 0 : travel.Turns(system, position, number, buyer.Position);
                    if (turns < 0) continue;
                    int amount = Math.Min(stock, demand);
                    var score = (load ? 0 : bid.Price, load ? 0 : amount, -turns, -id, -key.Id);
                    if (best.Type != EOrderType.None && score.CompareTo(bestScore) <= 0) continue;
                    best = new ShipOrder { Type = EOrderType.Trade, TargetId = load ? station.Uid.Id : 0,
                        LoadFromHome = load, DestinationId = id, Goods = key, Amount = amount };
                    bestScore = score;
                }
            }
        }

        // Один проход по доступным предложениям. Цена ограничивает выбор, окончательный расчёт выполняет Settlement.
        private static ShipOrder Select(TurnIndex index, in (int system, Station station) home, List<int> area,
            TradeModuleState market, Ship ship, int system, Dictionary<ItemKey, (int Amount, int UntilLower, int Space)> need,
            Dictionary<(int seller, ItemKey goods), int> planned)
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
                foreach (var request in need)
                {
                    var key = request.Key;
                    if (!offers.TryGetValue(key, out var sale)) continue;
                    int limit = market.OrdersBuy[key].Price;
                    if (sale.Price > limit) continue;
                    int available = sale.Amount;
                    if (planned != null && planned.TryGetValue((id, key), out int pending)) available -= pending;
                    int amount = Math.Min(request.Value.Space, Math.Min(capacity, available));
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
