using System;
using System.Collections.Generic;
using _Project.CONST;
using _Project.Items;
using _Project.Trade;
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
            int radius = Math.Min(ship.Work.TradeRadius, IndustryTradeConstants.MaxTradeRadius);
            foreach (int area in index.StationSystemsWithin(center, radius))
            {
                var stations = index.Source.Systems[area].Stations;
                foreach (var station in stations)
                {
                    // Доступ проверяется при поиске и повторно при исполнении сделки.
                    var market = index.MarketForPlanning(station, ship.Owner);
                    if (market == null) continue;
                    IEnumerable<OrderBy> buy;
                    IEnumerable<OrderSell> sell;
                    if (ship.Owner.FractionType == EFractionTypes.Player)
                    {
                        buy = market.OrdersBuy.Values;
                        sell = market.OrdersSell.Values;
                    }
                    else
                    {
                        if (!index.Markets.TryGetValue((ship.Owner.Id, station.Uid.Id), out var report)) continue;
                        buy = report.Buy;
                        sell = report.Sell;
                    }
                    foreach (var bid in buy)
                    {
                        if (bid.Amount <= 0 || bid.Price <= 0 || !StationTradePlanner.IsTradable(bid.Key)) continue;
                        if (!buyers.TryGetValue(bid.Key, out var list)) buyers[bid.Key] = list = new();
                        list.Add((area, station, bid));
                        int amount = Math.Min(ship.Cargo.GetAmount(bid.Key), bid.Amount);
                        if (amount > 0 && travel.Turns(system, ship.Position, area, station.Position) >= 0)
                            Consider(bid.Price, 0, station.Uid.Id, bid.Key, amount);
                    }
                    foreach (var offer in sell)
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
                int available = Credits.AffordableQuantity(ship.Owner.Money, offer.Price, Math.Min(free, offer.Amount));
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

            ShipOrder Pick(int operation) => OrderChoice.Pick(best, index.Source.Turn + 1, ship.Uid.Id, operation);
        }
    }
}
