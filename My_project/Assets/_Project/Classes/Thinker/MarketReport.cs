using System.Collections.Generic;
using System.Linq;
using _Project.Scripts.NPC.Fraction;
using _Project.Scripts.Stations;

namespace _Project.Scripts.Thinker
{
    // Снимки заявок нужны только свободным торговцам NPC.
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

        // Несколько торговцев одной фракции получают одну копию предложений на ход.
        public static void Observe(Dictionary<(int owner, int station), MarketReport> reports,
            in Station station, Fraction owner, int turn)
        {
            var key = (owner.Id, station.Uid.Id);
            if (reports.TryGetValue(key, out var previous) && previous.Turn == turn) return;
            var market = StationTradePlanner.MarketFor(station, owner);
            if (market == null) reports.Remove(key);
            else reports[key] = new MarketReport(turn, market.OrdersBuy.Values.ToArray(), market.OrdersSell.Values.ToArray());
        }
    }
}
