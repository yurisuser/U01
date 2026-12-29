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
            if (station.Cargo == null || order.Amount <= 0 || order.Goods.IsEmpty)
            {
                command.Reason = "Некорректная партия или нет склада";
                return;
            }
            int transferred = order.Amount;
            if (command.Type == ECommandType.Buy)
            {
                // Комплектацию заказчика проверяем на ходу покупки, даже если приказ выдан раньше.
                int homeId = ship.Work.SupervisorId;
                if (homeId != 0 && homeId == order.DestinationId &&
                    (!index.Find(homeId, out var home) || home.station.Module<TradeModuleState>() == null))
                {
                    command.Reason = "У станции-заказчика нет торгового модуля";
                    return;
                }
                var market = StationTradePlanner.MarketFor(station, ship.Owner);
                if (market == null || !market.OrdersSell.TryGetValue(order.Goods, out var offer))
                {
                    command.Reason = market == null ? "Торговля недоступна" : "Нет предложения";
                    return;
                }
                command.Available = Math.Min(offer.Amount, StationTradePlanner.AvailableForSale(station, order.Goods));
                if (command.Available < order.Amount)
                {
                    command.Reason = "Недостаточно товара";
                    return;
                }
                var result = ExchangeService.Execute(new TradeOffer(station, ship, order.Goods, order.Amount, offer.Price, system));
                if (!result.Success)
                {
                    command.Reason = result.FailReason.ToString();
                    return;
                }
            }
            else if (command.Type == ECommandType.Sell)
            {
                // За время полёта другой поставщик мог закрыть часть спроса. Остаток остаётся у торговца.
                var market = StationTradePlanner.MarketFor(station, ship.Owner);
                if (market == null || !market.OrdersBuy.TryGetValue(order.Goods, out var bid) || bid.Amount <= 0)
                {
                    command.Reason = market == null ? "Торговля недоступна" : "Нет спроса";
                    return;
                }
                command.Available = bid.Amount;
                transferred = Math.Min(order.Amount, bid.Amount);
                var result = ExchangeService.Execute(new TradeOffer(ship, station, order.Goods, transferred, bid.Price, system));
                if (!result.Success)
                {
                    command.Reason = result.FailReason.ToString();
                    return;
                }
            }
            else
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
