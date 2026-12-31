using System;
using System.Collections.Generic;
using System.Linq;
using _Project.CONST;
using _Project.Items;
using _Project.Scripts.Galaxy.Data;
using _Project.Scripts.Ships;
using _Project.Scripts.Stations;
using _Project.Scripts.Thinker;
using UnityEngine;
using static _Project.Scripts.Editor.StationVerification;
using static _Project.Scripts.Const.StationVerificationConsts;

namespace _Project.Scripts.Editor
{
    // Диагностика одного прогона. Читаем результат хода до отбора условным покупателем.
    internal sealed class SectorSupplyTrace
    {
        private readonly ItemKey _emitter = Goods("field_emitter");
        private readonly ItemKey _defense = Goods("defense_core");
        private readonly ItemKey _blocks = Goods("field_control_units");
        private readonly ItemKey _super = Goods("superconductors");
        private readonly ItemKey _composites = Goods("structural_composites");
        private readonly Dictionary<(int home, int seller), int> _distance = new();
        private readonly Dictionary<(int station, int item, string name), int> _totals = new();
        private readonly HashSet<(int home, ItemKey key)> _assigned = new(), _loaded = new();
        private readonly HashSet<int> _idle = new(), _empty = new();
        private readonly Dictionary<(int station, ItemKey key), int> _arrivals = new();
        private readonly Dictionary<(int station, ItemKey key), int> _balance = new();
        private readonly ItemKey[] _trackedStock;
        public bool Split { get; }

        public SectorSupplyTrace(bool split)
        {
            Split = split;
            _trackedStock = new[] { _blocks, _super, _emitter };
        }

        // В сценарии стадии разделены. Для сравнения объединяем их после выдачи тех же кораблей.
        public void Prepare(WorldSnapshot world)
        {
            int pairs = 0;
            for (int i = 0; i < world.Systems.Length; i++)
            {
                ref var system = ref world.Systems[i];
                int target = Array.FindIndex(system.Stations, p => p.Modules.Any(m => Makes(m, _emitter)));
                if (target < 0) continue;
                int source = Array.FindIndex(system.Stations, p => p.Modules.Any(m => Makes(m, _defense)));
                Check(source >= 0 && source != target, $"В {system.Name} нужен отдельный завод защитных подсистем");
                var module = system.Stations[source].Modules.Single(m => Makes(m, _defense));
                pairs++;
                if (Split) continue;
                Refit(ref system, source, module, false);
                Refit(ref system, target, module, true);
                StationTradePlanner.Refresh(system);
            }
            Check(pairs >= MinimumSourceCount,
                "Недостаточно систем с парой заводов излучателей и защитных подсистем");
            // Граф в опыте постоянен. Считаем направленные расстояния от станции-заказчика один раз.
            for (int i = 0; i < world.Systems.Length; i++)
            {
                var hops = new Dictionary<int, int> { [i] = 0 };
                var queue = new Queue<int>();
                queue.Enqueue(i);
                while (queue.Count > 0)
                {
                    int current = queue.Dequeue();
                    foreach (int next in world.Systems[current].links)
                        if (hops.TryAdd(next, hops[current] + 1)) queue.Enqueue(next);
                }
                foreach (var home in world.Systems[i].Stations)
                foreach (var (index, jumps) in hops)
                foreach (var other in world.Systems[index].Stations)
                    _distance.Add((home.Uid.Id, other.Uid.Id), jumps);
            }
        }

        private static bool Makes(StationModule module, ItemKey key) =>
            module.Data is IndustryModuleData line && line.Recipe?.Outputs[0].Key == key;

        // При переносе пересчитываем склады и проверяем корпус и мощность штатным способом.
        private static void Refit(ref StarSys system, int index, StationModule moved, bool add)
        {
            var port = system.Stations[index];
            Check(port.Storage.Stock.Count == 0, "Перекомпоновка допустима только до первых поставок");
            var modules = port.Modules.Where(m => m.Type != EStationModuleType.Storage &&
                m.Type != EStationModuleType.Reactor && m != moved).ToList();
            if (add) modules.Add(moved);
            var plan = new ProductionStoragePlan();
            foreach (var line in modules.Select(m => m.Data).OfType<IndustryModuleData>()) plan.AddLine(line.Recipe);
            modules.AddRange(plan.Stores());
            StationFactory.AddReactors(modules);
            Check(StationFactory.TryRefit(ref system, index, modules.ToArray()), "Нельзя перенести линию на этот завод");
            plan.Apply(system.Stations[index].Storage);
        }

        // Различаем выпуск, местный расход и продажи. У заводов счётчик добычи не ведётся.
        public void Measure(WorldSnapshot before, WorldSnapshot after, Dictionary<int, Ship> ships,
            Dictionary<int, TradeModuleState> markets)
        {
            _assigned.Clear();
            _loaded.Clear();
            _idle.Clear();
            _empty.Clear();
            _balance.Clear();
            foreach (var ship in ships.Values)
            {
                int home = ship.Work.SupervisorId;
                var task = ship.Work.Mission;
                var order = task.Order;
                Count(home, 0, "total");
                if (order.Type == EOrderType.None)
                {
                    _idle.Add(home);
                    Count(home, 0, "idle");
                    if (ship.Cargo.Stock.Count == 0)
                    {
                        _empty.Add(home);
                        Count(home, 0, "empty");
                    }
                    else
                        foreach (var key in ship.Cargo.Stock.Keys) Count(home, key.Id, "holding");
                }
                if (order.Type != EOrderType.Deliver || task.Command.Status == ECommandStatus.Failed ||
                    task.Command.Type == ECommandType.Unload && task.Command.Status == ECommandStatus.Success) continue;
                _assigned.Add((home, order.Goods));
                if (ship.Cargo.GetAmount(order.Goods) > 0) _loaded.Add((home, order.Goods));
            }
            for (int i = 0; i < after.Systems.Length; i++)
            for (int j = 0; j < after.Systems[i].Stations.Length; j++)
            {
                var port = after.Systems[i].Stations[j];
                var previous = before.Systems[i].Stations[j];
                int id = port.Uid.Id;
                // Сверяем три товара цепочки на заводах. У шахт свой расчёт дробного расхода.
                if (!port.Modules.Any(m => m.Data is IndustryModuleData line && !line.MiningCategory.HasValue)) continue;
                foreach (var key in _trackedStock) _balance[(id, key)] = previous.Storage.GetAmount(key);
                for (int k = 0; k < port.Modules.Length; k++)
                {
                    var module = port.Modules[k];
                    if (module.Data is not IndustryModuleData line || line.MiningCategory.HasValue ||
                        line.Recipe is not { } recipe) continue;
                    var output = recipe.Outputs[0];
                    if (!Tracked(output.Key)) continue;
                    var old = (IndustryModuleState)previous.Modules[k].State;
                    var state = (IndustryModuleState)module.State;
                    Check(recipe.CycleTurns > 1, "Для одноходового цикла нужен отдельный учёт выпуска");
                    int key = output.Key.Id;
                    if (old.ProductionProgressTurns > 0 && state.ProductionProgressTurns == 0)
                    {
                        Count(id, key, "made", output.Quantity);
                        if (output.Key != _defense) _balance[(id, output.Key)] += output.Quantity;
                        foreach (var input in recipe.Inputs)
                        {
                            if (!Tracked(input.Key)) continue;
                            Count(id, input.Key.Id, "used", input.Quantity);
                            _balance[(id, input.Key)] -= input.Quantity;
                        }
                    }
                    else if (old.ProductionProgressTurns == state.ProductionProgressTurns)
                    {
                        if (state.ProductionProgressTurns == recipe.CycleTurns) Count(id, key, "full");
                        else foreach (var part in recipe.Inputs)
                            if (port.Storage.GetAmount(part.Key) < part.Quantity) Count(id, key, "lack" + part.Key.Id);
                    }
                    // На предприятии только одна линия каждого из наблюдаемых изделий.
                    if (markets[id].OrdersSell.ContainsKey(output.Key)) Count(id, key, "offered");
                }
            }
        }

        private bool Tracked(ItemKey key) => key == _emitter || key == _defense || key == _blocks || key == _super;

        // По каждому пропущенному ходу линии фиксируем состояние её снабжения на конец хода.
        public void Shortage(Station port, ItemKey key, Dictionary<int, TradeModuleState> markets)
        {
            if (key != _composites && key != _emitter) return;
            int id = port.Uid.Id;
            Count(id, key.Id, "blocked");
            if (_idle.Contains(id)) Count(id, key.Id, "idle");
            if (!markets[id].OrdersBuy.TryGetValue(key, out var bid))
            {
                Count(id, key.Id, "noBid");
                return;
            }
            int nearest = int.MaxValue;
            bool exists = false, affordable = false;
            foreach (var (seller, market) in markets)
            {
                if (seller == id || !market.OrdersSell.TryGetValue(key, out var offer)) continue;
                exists = true;
                if (offer.Price > bid.Price) continue;
                affordable = true;
                if (_distance.TryGetValue((id, seller), out int hops)) nearest = Math.Min(nearest, hops);
            }
            if (nearest > IndustryTradeConstants.MaxSupplyRadius)
                Count(id, key.Id, !exists ? "absent" : !affordable ? "price" : "far");
            else
            {
                Count(id, key.Id, "hops" + nearest);
                Count(id, key.Id, _loaded.Contains((id, key)) ? "return" :
                    _assigned.Contains((id, key)) ? "outbound" : _empty.Contains(id) ? "emptyIdle" :
                    _idle.Contains(id) ? "cargoIdle" : "busy");
            }
        }

        // Для каждой точки учитываем первые две выгрузки за весь прогон, в том числе в разных периодах.
        public void Trade(int turn, int id, ItemKey key, ECommandType action, int amount)
        {
            if (!Tracked(key)) return;
            Count(id, key.Id, action == ECommandType.Buy ? "sold" : "received", amount);
            if (_balance.ContainsKey((id, key))) _balance[(id, key)] += action == ECommandType.Buy ? -amount : amount;
            if (action == ECommandType.Buy) return;
            // Перепродажа уже входит в полученный объём. Сохраняем её долю отдельно.
            if (action == ECommandType.Sell) Count(id, key.Id, "resale", amount);
            _arrivals.TryGetValue((id, key), out int n);
            _arrivals[(id, key)] = n + 1;
            if (n < 2) Count(id, key.Id, n == 0 ? "first" : "second", turn);
        }

        public void Collect(int id, ItemKey key, int amount)
        {
            if (!Tracked(key)) return;
            Count(id, key.Id, "collected", amount);
            if (_balance.ContainsKey((id, key))) _balance[(id, key)] -= amount;
        }

        // Начальный запас + выпуск + разгрузка − расход − продажа − вывоз равны запасу в конце хода.
        public void VerifyStocks(WorldSnapshot world)
        {
            foreach (var system in world.Systems)
            foreach (var port in system.Stations)
            foreach (var key in _trackedStock)
                if (_balance.TryGetValue((port.Uid.Id, key), out int expected) && expected != port.Storage.GetAmount(key))
                    throw new InvalidOperationException($"Ход {world.Turn}, станция {port.Uid.Id}, товар {key.Id}, ожидалось {expected}");
        }

        private void Count(int station, int item, string name, int amount = 1)
        {
            var key = (station, item, name);
            _totals.TryGetValue(key, out int n);
            _totals[key] = checked(n + amount);
        }

        public void Finish(string mode, int period, int fleet)
        {
            foreach (var group in _totals.GroupBy(x => (x.Key.station, x.Key.item)))
            {
                string stats = string.Join(" ", group.Select(x => x.Key.name + "=" + x.Value));
                Debug.Log($"SUPPLY_CHAIN mode={mode} period={period} fleet={fleet} station={group.Key.station} item={group.Key.item} {stats}");
            }
            _totals.Clear();
        }
    }
}
