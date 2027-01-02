using System;
using System.Collections.Generic;
using _Project.Items;
using _Project.Scripts.Ships;
using _Project.Scripts.Stations;
using UnityEngine;

namespace _Project.Scripts.Thinker
{
    // Одна область рынка и одна оценка пути для всех товаров рассматриваемого транспорта.
    internal sealed class StationSaleSearch
    {
        private readonly TurnIndex _index;
        private readonly (int system, Station station) _home;
        private readonly List<int> _area;
        private readonly SupplyForecast _forecast;
        private readonly Ship _ship;
        private readonly TradeTravel _travel;
        private readonly int _system;
        private readonly int _dock;
        private readonly Vector3 _position;

        internal StationSaleSearch(TurnIndex index, (int system, Station station) home, List<int> area,
            SupplyForecast forecast, Ship ship, int system)
        {
            _index = index;
            _home = home;
            _area = area;
            _forecast = forecast;
            _ship = ship;
            _travel = new TradeTravel(index, ship);
            _system = system;
            _dock = index.DockOf(ship);
            _position = index.Find(_dock, out var berth) ? berth.station.Position : ship.Position;
        }

        // Остаток продаём по лучшей допустимой цене, затем выбираем объём и время рейса.
        internal ShipOrder SellFromHold()
        {
            var trade = _home.station.Module<TradeModuleData>();
            ShipOrder best = default;
            (int price, int amount, long distance, int buyer, int item) bestScore = default;
            foreach (var (goods, stock) in _ship.Cargo.Stock)
            {
                if (stock <= 0 || StationTradePlanner.IsProductionInput(_home.station, goods)) continue;
                int minimum = StationTradePlanner.SalePrice(trade, goods);
                if (minimum <= 0) continue;
                foreach (var buyer in Buyers(goods, minimum, 1, _system, _position, _dock))
                {
                    int amount = Math.Min(stock, buyer.demand);
                    var score = (buyer.price, amount, -buyer.turns, -buyer.id, -goods.Id);
                    if (best.IsRoute && score.CompareTo(bestScore) <= 0) continue;
                    best = new ShipOrder { Type = EOrderType.Trade, DestinationId = buyer.id, Goods = goods, Amount = amount };
                    bestScore = score;
                }
            }
            return best;
        }

        // При простое ищем ближайшего покупателя на всю партию, по любой положительной цене.
        internal ShipOrder ExportBlockedOutput()
        {
            var station = _home.station;
            if (_dock != station.Uid.Id && _travel.Turns(_system, _position, _home.system, station.Position) < 0)
                return default;
            var offers = station.Module<TradeModuleState>().OrdersSell;
            ShipOrder best = default;
            (long distance, int buyer, int item) bestScore = default;
            foreach (var goods in _forecast.BlockedProducts)
            {
                int available = Math.Min(offers[goods].Amount, StationTradePlanner.AvailableForSale(station, goods));
                int amount = Math.Min(_ship.Cargo.Capacity, available);
                if (amount <= 0) continue;
                foreach (var buyer in Buyers(goods, 1, amount, _home.system, station.Position, station.Uid.Id))
                {
                    var score = (-buyer.turns, -buyer.id, -goods.Id);
                    if (best.IsRoute && score.CompareTo(bestScore) <= 0) continue;
                    best = new ShipOrder { Type = EOrderType.Trade, LoadFromHome = true, TargetId = station.Uid.Id,
                        DestinationId = buyer.id, Goods = goods, Amount = amount };
                    bestScore = score;
                }
            }
            return best;
        }

        // Обе продажи используют сведения своей станции и вычитают только собственные рейсы.
        private IEnumerable<(int id, int price, int demand, long turns)> Buyers(ItemKey goods,
            int minimumPrice, int minimumDemand, int fromSystem, Vector3 from, int dock)
        {
            foreach (int system in _area)
            foreach (var station in _index.Source.Systems[system].Stations)
            {
                int id = station.Uid.Id;
                if (id == _home.station.Uid.Id) continue;
                var market = _index.MarketForPlanning(station, _home.station.Owner);
                if (market == null || !market.OrdersBuy.TryGetValue(goods, out var bid) || bid.Price < minimumPrice) continue;
                int demand = _forecast.BuyerDemand(id, goods, bid.Amount);
                if (demand < minimumDemand) continue;
                long turns = dock == id ? 0 : _travel.Turns(fromSystem, from, system, station.Position);
                if (turns >= 0) yield return (id, bid.Price, demand, turns);
            }
        }
    }
}
