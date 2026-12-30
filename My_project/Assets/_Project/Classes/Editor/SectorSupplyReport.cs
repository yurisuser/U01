using System.Collections.Generic;
using System.Linq;
using _Project.DataAccess;
using _Project.Items;
using _Project.Scripts.Galaxy.Data;
using _Project.Scripts.Ships;
using _Project.Scripts.Stations;
using _Project.Scripts.Thinker;
using UnityEngine;
using static _Project.Scripts.Editor.StationVerification;

namespace _Project.Scripts.Editor
{
    // Покупка у поставщика и разгрузка у получателя могут приходиться на разные периоды.
    internal sealed class SectorSupplyReport
    {
        private readonly Dictionary<ItemKey, (int bought, int delivered, int trips, int first, int last)> _goods = new();
        private readonly Dictionary<int, Ship> _ships = new();
        private readonly HashSet<int> _destinations = new();
        private readonly HashSet<int> _mineIds = new();
        private readonly Dictionary<int, int> _stops = new();
        private readonly Dictionary<int, TradeModuleState> _markets = new();
        private readonly Dictionary<ItemKey, int> _offers = new();
        private readonly Dictionary<ItemKey, (int blocked, int noSeller)> _shortages = new();
        private readonly Dictionary<ItemKey, int> _toMines = new();
        private readonly HashSet<int> _idleStations = new();
        private int _idle, _idleWithBids, _idleWithoutSeller, _shipTurns, _blockedIdle;
        private int _empty, _full, _mined, _rawSales, _firstStop, _buy, _unload;
        private long _inFlight;

        public void Measure(WorldSnapshot before, WorldSnapshot after, int fleet)
        {
            _ships.Clear();
            _offers.Clear();
            _markets.Clear();
            _idleStations.Clear();
            // Срез в конце хода. Предложение ещё не гарантирует доставку, в том числе из-за дальности.
            foreach (var system in after.Systems)
            foreach (var port in system.Stations)
            {
                var market = StationTradePlanner.MarketFor(port, port.Owner);
                if (market == null) continue;
                _markets.Add(port.Uid.Id, market);
                foreach (var (key, sale) in market.OrdersSell)
                    if (!_offers.TryGetValue(key, out int best) || best > sale.Price) _offers[key] = sale.Price;
                foreach (var module in port.Modules)
                    if (module.State is DockModuleState dock)
                        foreach (var ship in dock.DockedShips) Register(ship);
            }
            foreach (var system in after.Systems)
                foreach (var ship in system.State.Ships) Register(ship);
            foreach (var jump in after.Transit) Register(jump.Ship);
            Check(_ships.Count == fleet, "Изменилось число транспортов Фрихолда");
            _shipTurns += fleet;
            foreach (var ship in _ships.Values)
            {
                if (ship.Work.Mission.Order.Type != EOrderType.None) continue;
                _idle++;
                int home = ship.Work.SupervisorId;
                _idleStations.Add(home);
                if (!_markets.TryGetValue(home, out var market) || market.OrdersBuy.Count == 0) continue;
                _idleWithBids++;
                if (!market.OrdersBuy.Any(b => _offers.TryGetValue(b.Key, out int price) && price <= b.Value.Price))
                    _idleWithoutSeller++;
            }

            for (int i = 0; i < after.Systems.Length; i++)
            {
                var system = after.Systems[i];
                for (int j = 0; j < system.Stations.Length; j++)
                {
                    var port = system.Stations[j];
                    var previous = before.Systems[i].Stations[j];
                    for (int k = 0; k < port.Modules.Length; k++)
                    {
                        var module = port.Modules[k];
                        if (module.Data is not IndustryModuleData line || !line.MiningCategory.HasValue) continue;
                        _mineIds.Add(port.Uid.Id);
                        var state = (IndustryModuleState)module.State;
                        var old = (IndustryModuleState)previous.Modules[k].State;
                        _mined += checked((int)(state.ProducedUnits - old.ProducedUnits));
                        // Готовая партия ждёт места. При нехватке входов прогресс до конца цикла не доходит.
                        if (state.ProductionProgressTurns == line.Recipe.CycleTurns) _full++;
                        else if (old.ProcessedUnits == state.ProcessedUnits &&
                                 old.ProductionProgressTurns == state.ProductionProgressTurns)
                        {
                            _empty++;
                            if (_idleStations.Contains(port.Uid.Id)) _blockedIdle++;
                            var missing = MissingInput(system, port, line, state);
                            _shortages.TryGetValue(missing, out var problem);
                            problem.blocked++;
                            if (!_offers.ContainsKey(missing)) problem.noSeller++;
                            _shortages[missing] = problem;
                            if (_firstStop == 0)
                            {
                                _firstStop = after.Turn;
                                Debug.Log($"SUPPLY_STOP turn={after.Turn} system={system.Name} station={port.Uid.Id} " +
                                    $"resource={state.ResourceId} input={missing.Id} offered={_offers.ContainsKey(missing)}");
                            }
                            _stops.TryGetValue(state.ResourceId, out int idle);
                            _stops[state.ResourceId] = idle + 1;
                        }
                    }
                }
            }
            // События отражают только успешные сделки. В полёте груз всё ещё принадлежит транспорту.
            foreach (var action in after.Events)
            {
                if (action.Command != ECommandType.Buy && action.Command != ECommandType.Unload) continue;
                var key = _ships[action.ShipId].Work.Mission.Order.Goods;
                Check(!key.IsEmpty && action.Value > 0, "Перевозка без груза");
                _goods.TryGetValue(key, out var item);
                if (action.Command == ECommandType.Buy)
                {
                    item.bought += action.Value;
                    _buy += action.Value;
                    _inFlight += action.Value;
                    if (CATALOG.ItemsById[key.Id].IsMineable) _rawSales += action.Value;
                }
                else
                {
                    item.delivered += action.Value;
                    item.trips++;
                    if (item.first == 0) item.first = after.Turn;
                    item.last = after.Turn;
                    _unload += action.Value;
                    _inFlight -= action.Value;
                    if (_mineIds.Contains(action.TargetId))
                    {
                        _destinations.Add(action.TargetId);
                        _toMines.TryGetValue(key, out int n);
                        _toMines[key] = n + action.Value;
                    }
                }
                _goods[key] = item;
            }
        }

        // Ищем первый недостающий вход по фактической следующей партии, включая дробный остаток.
        private static ItemKey MissingInput(StarSys system, Station port, IndustryModuleData line, IndustryModuleState state)
        {
            var body = system.PlanetSysArr[port.PlanetIndex.Value];
            var deposits = port.MoonIndex.HasValue ? body.Moons[port.MoonIndex.Value].ResourceDeposits : body.Planet.ResourceDeposits;
            var deposit = deposits.Single(d => d.DepositId == state.DepositId && d.ResourceId == state.ResourceId);
            var recipe = line.Recipe;
            int volume = recipe.Outputs[0].Quantity;
            int output = System.Math.Max(1, (int)(volume * deposit.ResourcePurity + state.Remainder));
            for (int i = 0; i < recipe.Inputs.Length; i++)
            {
                var part = recipe.Inputs[i];
                var rate = recipe.InputRates[i];
                int need = rate.Required(part.Quantity, rate.ByOutput ? state.ProducedUnits : state.ProcessedUnits,
                    rate.ByOutput ? output : volume, deposit.Availability);
                if (port.Storage.GetAmount(part.Key) < need) return part.Key;
            }
            throw new System.InvalidOperationException("Простой шахты не объясняется остатками или местом на складе");
        }

        private void Register(Ship ship) => _ships.Add(ship.Uid.Id, ship);

        // Сводка за период. Товары в пути и остатки переходят в следующий период.
        public void Finish(string mode, int period, int quota, int fleet, long pending)
        {
            Check(_ships.Values.Sum(s => (long)s.Cargo.Stock.Values.Sum()) == _inFlight, "Нарушен баланс перевозок");
            Check(_buy > 0 && _unload > 0 && _rawSales > 0, "Прекращение перевозок в секторе");
            var inputs = string.Join(",", _shortages.Select(x => $"{x.Key.Id}:{x.Value.blocked}/{x.Value.noSeller}"));
            string mines = string.Join(",", _toMines.Select(x => $"{x.Key.Id}:{x.Value}"));
            var flows = string.Join(" ", _goods.OrderBy(x => x.Key.Id).Select(x =>
                $"{x.Key.Id}={x.Value.bought}/{x.Value.delivered}/{x.Value.trips}/{x.Value.first}/{x.Value.last}"));
            var stops = string.Join(",", _stops.OrderByDescending(x => x.Value).Select(x => $"{x.Key}:{x.Value}"));
            Debug.Log($"SUPPLY_PERIOD mode={mode} period={period} quota={quota} fleet={fleet} mined={_mined} rawSales={_rawSales} " +
                $"idle={_idle} shipTurns={_shipTurns} withBids={_idleWithBids} withoutSeller={_idleWithoutSeller} " +
                $"blockedIdle={_blockedIdle} inputs={inputs} mineSupply={mines} " +
                $"bought={_buy} delivered={_unload} cargo={_inFlight} mines={_destinations.Count}/{_mineIds.Count} " +
                $"empty={_empty} full={_full} firstStop={_firstStop} pending={pending} stops={stops} flows={flows}");
            _goods.Clear();
            _toMines.Clear();
            _shortages.Clear();
            _idle = _idleWithBids = _idleWithoutSeller = _shipTurns = _blockedIdle = 0;
            _destinations.Clear();
            _stops.Clear();
            _empty = _full = _mined = _rawSales = _firstStop = _buy = _unload = 0;
        }
    }
}
