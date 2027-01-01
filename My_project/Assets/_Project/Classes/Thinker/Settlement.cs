using System;
using System.Collections.Generic;
using _Project.Items;
using _Project.Scripts.Const;
using _Project.Scripts.Stations;
using _Project.Trade;

namespace _Project.Scripts.Thinker
{
    internal static class Settlement
    {
        private static readonly IComparer<TradeRequest> ByShip = Comparer<TradeRequest>.Create(
            (a, b) => a.Ship.Uid.Id.CompareTo(b.Ship.Uid.Id));

        // Один обход в порядке снимка. Никаких резервов и зависимости от порядка завершения потоков.
        public static void Apply(WorldSnapshot target, SystemTurn[] plans, TurnIndex index)
        {
            for (int i = 0; i < plans.Length; i++)
            {
                var plan = plans[i];
                target.Events.AddRange(plan.Events);
                target.Transit.AddRange(plan.Departures);
                var trades = plan.Trades;
                if (trades.Count == 0) continue;
                int end = 0;
                foreach (var station in target.Systems[i].Stations)
                {
                    // SystemTurn собирает команды по докам в порядке станций исходного снимка.
                    int start = end;
                    while (end < trades.Count && trades[end].Command.Target == station.Uid.Id) end++;
                    if (start == end) continue;
                    if (end == start + 1) Execute(target, i, station, trades[start], index);
                    else SettleQueue(target, i, station, trades, start, end, index);
                    if (end == trades.Count) break;
                }
                if (end != trades.Count) throw new InvalidOperationException($"Нарушен порядок заявок в системе {i}");
            }
        }

        // Один жребий на весь док. ID задают исходный порядок независимо от обхода кораблей.
        internal static void Shuffle(List<TradeRequest> trades, int start, int end, int turn, int stationId)
        {
            trades.Sort(start, end - start, ByShip);
            var random = new Random(unchecked(turn * ThinkerConsts.SeedMultiplier ^ stationId ^ ThinkerConsts.TradeQueueSeed));
            for (int i = end - 1; i > start; i--) // Фишер — Йетс только внутри очереди этой станции.
            {
                int j = random.Next(start, i + 1);
                (trades[i], trades[j]) = (trades[j], trades[i]);
            }
        }

        private static void SettleQueue(WorldSnapshot target, int system, Station station, List<TradeRequest> trades,
            int start, int end, TurnIndex index)
        {
            Shuffle(trades, start, end, target.Turn, station.Uid.Id);
            // До первой продажи конфликтов за место нет. У дока без продавцов не создаём индекс разгрузок.
            while (start < end && trades[start].Command.Type != ECommandType.Sell)
                Execute(target, system, station, trades[start++], index);

            // Сохраняем позиции оставшихся разгрузок в порядке жребия, без бронирования места и товара.
            Dictionary<ItemKey, List<int>> deliveries = null;
            for (int i = start; i < end; i++)
            {
                var request = trades[i];
                if (!request.IsHomeDelivery) continue;
                deliveries ??= new();
                if (!deliveries.TryGetValue(request.Goods, out var positions))
                    deliveries.Add(request.Goods, positions = new());
                positions.Add(i);
            }

            for (int i = start; i < end; i++)
            {
                var request = trades[i];
                if (deliveries != null)
                {
                    if (request.IsHomeDelivery && !deliveries.ContainsKey(request.Goods)) continue; // Уже обработана перед продажей.
                    if (request.Command.Type == ECommandType.Sell && deliveries.Remove(request.Goods, out var positions))
                    {
                        // Перед первой продажей исполняем оставшиеся свои разгрузки только этого товара.
                        foreach (int position in positions)
                            if (position > i) Execute(target, system, station, trades[position], index);
                    }
                }
                Execute(target, system, station, request, index);
            }
        }

        private static void Execute(WorldSnapshot target, int system, Station station, TradeRequest request, TurnIndex index)
        {
            var ship = request.Ship;
            ref var task = ref ship.Work.Mission;
            var order = task.Order;
            ref var command = ref task.Command;
            command = request.Command;
            command.Status = ECommandStatus.Failed;
            command.Reason = null;
            command.Available = 0;
            command.TradeAmount = 0;
            command.TradeTotalCents = 0;
            if (station.Cargo == null || order.Amount <= 0 || order.Goods.IsEmpty)
            {
                command.Reason = "Некорректная партия или нет склада";
                return;
            }
            int transferred;
            if (command.Type == ECommandType.Load)
            {
                if (!order.LoadFromHome || order.Type != EOrderType.Trade || ship.Work.SupervisorId != station.Uid.Id ||
                    order.TargetId != station.Uid.Id || ship.Owner?.Id != station.Owner?.Id ||
                    station.Module<TradeModuleState>() is not { } market ||
                    !market.OrdersSell.TryGetValue(order.Goods, out var sale))
                {
                    command.Reason = "Нет поручения своей станции на вывоз продукции";
                    return;
                }
                command.Available = Math.Min(sale.Amount, StationTradePlanner.AvailableForSale(station, order.Goods));
                if (ship.Cargo.Stock.Count != 0 || !ship.Cargo.CanAdd(order.Goods, order.Amount) ||
                    command.Available < order.Amount)
                {
                    command.Reason = "Невозможно погрузить всю партию";
                    return;
                }
                // В очереди уже мог пройти другой покупатель. Повторно проверяем место без выпуска.
                bool blocked = false;
                foreach (var module in station.Modules)
                    if (module.State is IndustryModuleState state &&
                        StationTickService.BlockedProduct(target.Systems[system], station,
                            (IndustryModuleData)module.Data, state) == order.Goods)
                    {
                        blocked = true;
                        break;
                    }
                if (!blocked)
                {
                    command.Reason = "Вывоз продукции больше не нужен";
                    return;
                }
                transferred = order.Amount;
                station.Storage.Remove(order.Goods, transferred);
                ship.Cargo.Add(order.Goods, transferred);
                sale.Amount -= transferred;
                if (sale.Amount > 0) market.OrdersSell[order.Goods] = sale;
                else market.OrdersSell.Remove(order.Goods);
            }
            else if (command.Type is ECommandType.Buy or ECommandType.Sell)
            {
                // Прямой приказ меняет рейс, но транспорт по-прежнему торгует от имени своей станции.
                int homeId = ship.Work.SupervisorId;
                if (homeId != 0)
                {
                    if (!index.Find(homeId, out var home) || home.station.Module<TradeModuleState>() == null)
                    {
                        command.Reason = "У станции-заказчика нет торгового модуля";
                        return;
                    }
                    // Пока транспорт летел, его станция могла начать потреблять этот товар.
                    if (command.Type == ECommandType.Sell && StationTradePlanner.IsProductionInput(home.station, order.Goods))
                    {
                        command.Reason = "Станция-заказчик расходует этот товар";
                        return;
                    }
                }
                var market = StationTradePlanner.MarketFor(station, ship.Owner);
                if (market == null)
                {
                    command.Reason = "Торговля недоступна";
                    return;
                }

                TradeOffer offer;
                if (command.Type == ECommandType.Buy) // Закупка требует всей указанной партии.
                {
                    if (!market.OrdersSell.TryGetValue(order.Goods, out var sale))
                    {
                        command.Reason = "Нет предложения";
                        return;
                    }
                    command.Available = Math.Min(sale.Amount, StationTradePlanner.AvailableForSale(station, order.Goods));
                    if (command.Available < order.Amount)
                    {
                        command.Reason = "Недостаточно товара";
                        return;
                    }
                    offer = new TradeOffer(station, ship, order.Goods, order.Amount, sale.Price, system);
                }
                else // Спрос мог измениться за время полёта.
                {
                    if (!market.OrdersBuy.TryGetValue(order.Goods, out var bid) || bid.Amount <= 0)
                    {
                        command.Reason = "Нет спроса";
                        return;
                    }
                    command.Available = bid.Amount;
                    offer = new TradeOffer(ship, station, order.Goods, Math.Min(order.Amount, bid.Amount), bid.Price, system);
                }

                var result = ExchangeService.Execute(offer);
                if (!result.Success)
                {
                    command.Reason = result.FailReason.ToString();
                    return;
                }
                command.TradeAmount = result.MovedAmount;
                command.TradeTotalCents = result.TotalCents;
                transferred = result.MovedAmount;
            }
            else // Своя разгрузка меняет запасы без продажи и оплаты.
            {
                transferred = Math.Min(order.Amount, Math.Min(ship.Cargo.GetAmount(order.Goods), station.Storage.FreeFor(order.Goods)));
                if (transferred == 0)
                {
                    command.Reason = "Невозможно разгрузить партию";
                    return;
                }
                ship.Cargo.Remove(order.Goods, transferred);
                station.Cargo.Add(order.Goods, transferred);
                var market = station.Module<TradeModuleState>();
                if (market != null && market.OrdersBuy.TryGetValue(order.Goods, out var demand))
                {
                    demand.Amount -= transferred;
                    if (demand.Amount > 0) market.OrdersBuy[order.Goods] = demand;
                    else market.OrdersBuy.Remove(order.Goods);
                }
            }
            command.Status = ECommandStatus.Success;
            target.Events.Add(new TurnEvent { Command = command.Type, ShipId = ship.Uid.Id, TargetId = command.Target,
                Value = transferred, Time = 1 });
        }
    }
}
