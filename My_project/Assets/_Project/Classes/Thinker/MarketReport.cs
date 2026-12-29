using System.Collections.Generic;
using System.Linq;
using _Project.Scripts.Const;
using _Project.Scripts.Ships;
using _Project.Scripts.Stations;

namespace _Project.Scripts.Thinker
{
    // Копии заявок принадлежат фракции. После публикации их не меняем даже при пересчёте хода.
    internal sealed class MarketReport
    {
        public readonly int Turn;
        public readonly OrderBy[] Buy;
        public readonly OrderSell[] Sell;

        public MarketReport(int turn, OrderBy[] buy, OrderSell[] sell)
        {
            Turn = turn;
            Buy = buy;
            Sell = sell;
        }

        public static Dictionary<(int owner, int station), MarketReport> Observe(TurnIndex index)
        {
            var world = index.Source;
            var reports = new Dictionary<(int, int), MarketReport>(world.Markets);
            float rangeSquared = ThinkerConsts.DetectionRadius * ThinkerConsts.DetectionRadius;
            foreach (var system in world.Systems)
            {
                if (system.Stations == null || system.Stations.Length == 0) continue;
                foreach (var ship in system.Residents())
                {
                    if (!ship.IsActive || ship.Warp.Phase != EShipWarpPhase.Metric || ship.Owner == null ||
                        (ship.Owner.FractionType != EFractionTypes.Player &&
                        ship.Work.Behavior != EShipBehavior.Trade)) continue;
                    int dock = index.DockOf(ship);
                    foreach (var station in system.Stations)
                    {
                        if (dock != station.Uid.Id && (ship.Position - station.Position).sqrMagnitude > rangeSquared) continue;
                        var key = (ship.Owner.Id, station.Uid.Id);
                        if (reports.TryGetValue(key, out var previous) && previous.Turn == world.Turn) continue;
                        var market = StationTradePlanner.MarketFor(station, ship.Owner);
                        if (market == null) reports.Remove(key);
                        else reports[key] = new MarketReport(world.Turn, market.OrdersBuy.Values.ToArray(),
                            market.OrdersSell.Values.ToArray());
                    }
                }
            }
            return reports;
        }
    }
}
