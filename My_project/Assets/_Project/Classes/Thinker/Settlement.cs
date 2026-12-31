using System;
using _Project.Scripts.Stations;
using _Project.Trade;

namespace _Project.Scripts.Thinker
{
    internal static class Settlement
    {
        // Один обход в порядке снимка. Никаких резервов и зависимости от порядка завершения потоков.
        public static void Apply(WorldSnapshot target, SystemTurn[] plans, TurnIndex index)
        {
            for (int i = 0; i < plans.Length; i++)
            {
                var plan = plans[i];
                target.Events.AddRange(plan.Events);
                target.Transit.AddRange(plan.Departures);
                if (plan.Trades.Count == 0) continue;
                foreach (var station in target.Systems[i].Stations)
                    foreach (var item in plan.Trades)
                        if (item.Command.Target == station.Uid.Id) Execute(target, i, station, item, index);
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
            if (command.Type is ECommandType.Buy or ECommandType.Sell)
            {
                // Прямой приказ меняет рейс, но транспорт по-прежнему торгует от имени своей станции.
                int homeId = ship.Work.SupervisorId;
                if (homeId != 0 && (!index.Find(homeId, out var home) || home.station.Module<TradeModuleState>() == null))
                {
                    command.Reason = "У станции-заказчика нет торгового модуля";
                    return;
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
