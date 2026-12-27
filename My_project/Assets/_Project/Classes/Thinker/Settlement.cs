using System;
using _Project.Scripts.Stations;
using _Project.Trade;

namespace _Project.Scripts.Thinker
{
    internal static class Settlement
    {
        // Один обход в порядке снимка. Никаких резервов и зависимости от порядка завершения потоков.
        public static void Apply(WorldSnapshot target, SystemTurn[] plans)
        {
            for (int i = 0; i < plans.Length; i++)
            {
                var plan = plans[i];
                target.Events.AddRange(plan.Events);
                target.Transit.AddRange(plan.Departures);
                if (plan.Trades.Count == 0) continue;
                foreach (var station in target.Systems[i].Stations)
                    foreach (var item in plan.Trades)
                        if (item.Command.Target == station.Uid.Id) Execute(target, i, station, item);
            }
        }

        public static void Produce(WorldSnapshot target)
        {
            foreach (var system in target.Systems)
            {
                StationTickService.TickTurn(system, target.Turn);
                IndustryTradeOrderSynchronizer.Refresh(system);
            }
        }

        private static void Execute(WorldSnapshot target, int system, Station station, TradeRequest request)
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
                var market = station.Module<TradeModuleState>();
                if (market == null || !market.OrdersSell.TryGetValue(order.Goods, out var offer))
                {
                    command.Reason = "Нет предложения";
                    return;
                }
                command.Available = Math.Min(offer.Amount, station.Cargo.GetAmount(order.Goods));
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
                offer.Amount -= order.Amount;
                market.OrdersSell[order.Goods] = offer;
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
                    demand.Amount = Math.Max(0, demand.Amount - transferred);
                    market.OrdersBuy[order.Goods] = demand;
                }
            }
            command.Status = ECommandStatus.Success;
            target.Events.Add(new TurnEvent { Command = command.Type, ShipId = ship.Uid.Id, TargetId = command.Target,
                Value = transferred, Time = 1 });
        }
    }
}
