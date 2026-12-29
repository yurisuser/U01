using System;
using System.Collections.Generic;
using _Project.CONST;
using _Project.Items;
using _Project.Scripts.Const;
using _Project.Scripts.Ships;
using _Project.Scripts.Stations;

namespace _Project.Scripts.Thinker
{
    // Единственная точка выбора нового свободного рейса. Исполнение не пересматривает его по пути.
    internal static class FreeTradePlanner
    {
        public static ShipOrder Choose(Ship ship, int system, TurnIndex index)
        {
            if (ship.Owner == null || ship.Cargo == null) return default;
            var travel = new TradeTravel(index, ship);
            var buyers = new Dictionary<ItemKey, List<(int system, Station station, OrderBy bid)>>();
            var sellers = new List<(int system, Station station, OrderSell offer)>();
            var best = new List<ShipOrder>();
            decimal score = 0;
            int center = ship.Work.TradeCenter ?? system;
            foreach (int area in Area(index, center, ship.Work.TradeRadius))
            {
                var stations = index.Source.Systems[area].Stations;
                if (stations == null) continue;
                foreach (var station in stations)
                {
                    if (!index.Markets.TryGetValue((ship.Owner.Id, station.Uid.Id), out var report)) continue;
                    foreach (var bid in report.Buy)
                    {
                        if (bid.Amount <= 0 || bid.Price <= 0 || !StationTradePlanner.IsTradable(bid.Key)) continue;
                        if (!buyers.TryGetValue(bid.Key, out var list)) buyers[bid.Key] = list = new();
                        list.Add((area, station, bid));
                        int amount = Math.Min(ship.Cargo.GetAmount(bid.Key), bid.Amount);
                        if (amount > 0 && travel.Turns(system, ship.Position, area, station.Position) >= 0)
                            Consider(bid.Price, 0, station.Uid.Id, bid.Key, amount);
                    }
                    foreach (var offer in report.Sell)
                        if (offer.Amount > 0 && offer.Price > 0) sellers.Add((area, station, offer));
                }
            }

            // Для уже купленного груза важна цена продажи, даже если рейс в итоге убыточен.
            if (best.Count > 0) return Pick(IndustryTradeConstants.CargoSaleSeed);
            int free = ship.Cargo.Capacity - ship.Cargo.Used;
            if (free <= 0) return default;
            foreach (var (area, seller, offer) in sellers)
            {
                if (!buyers.TryGetValue(offer.Key, out var bids)) continue;
                int available = (int)Math.Min(Math.Min(free, offer.Amount), ship.Owner.Money / offer.Price);
                if (available <= 0) continue;
                long outbound = index.DockOf(ship) == seller.Uid.Id ? 0 :
                    travel.Turns(system, ship.Position, area, seller.Position);
                if (outbound < 0) continue;
                foreach (var (destination, buyer, bid) in bids)
                {
                    if (buyer.Uid.Id == seller.Uid.Id || bid.Price <= offer.Price) continue;
                    long delivery = travel.Turns(area, seller.Position, destination, buyer.Position);
                    if (delivery < 0) continue;
                    int amount = Math.Min(available, bid.Amount);
                    long turns = outbound + delivery + IndustryTradeConstants.PurchaseTurns + IndustryTradeConstants.SaleTurns;
                    decimal rate = (decimal)(bid.Price - offer.Price) * amount / turns;
                    Consider(rate, seller.Uid.Id, buyer.Uid.Id, offer.Key, amount);
                }
            }
            return best.Count == 0 ? default : Pick(IndustryTradeConstants.TradeSelectionSeed);

            void Consider(decimal value, int source, int receiver, ItemKey key, int amount)
            {
                if (value < score) return;
                if (value > score) best.Clear();
                score = value;
                best.Add(new ShipOrder { Type = EOrderType.Trade, TargetId = source, DestinationId = receiver,
                    Goods = key, Amount = amount });
            }

            ShipOrder Pick(int seed)
            {
                if (best.Count == 1) return best[0];
                // При равенстве оценок результат не зависит от порядка заполнения словарей и загрузки.
                best.Sort((a, b) => (a.TargetId, a.DestinationId, a.Goods.Id)
                    .CompareTo((b.TargetId, b.DestinationId, b.Goods.Id)));
                int key = unchecked((index.Source.Turn + 1) * ThinkerConsts.SeedMultiplier ^ ship.Uid.Id ^ seed);
                return best[new Random(key).Next(best.Count)];
            }
        }

        private static IEnumerable<int> Area(TurnIndex index, int center, int radius)
        {
            var systems = index.Source.Systems;
            if ((uint)center >= systems.Length) yield break;
            radius = Math.Min(radius, IndustryTradeConstants.MaxTradeRadius);
            var visited = new HashSet<int> { center };
            var queue = new Queue<(int system, int distance)>();
            queue.Enqueue((center, 0));
            while (queue.Count > 0)
            {
                var (system, distance) = queue.Dequeue();
                yield return system;
                if (distance >= radius) continue;
                foreach (int next in systems[system].links ?? Array.Empty<int>())
                    if ((uint)next < systems.Length && visited.Add(next)) queue.Enqueue((next, distance + 1));
            }
        }
    }
}
