using System;
using System.Collections.Generic;
using _Project.Scripts.Galaxy.Data;
using _Project.Scripts.Ships;
using _Project.Scripts.Simulation;
using _Project.Scripts.Stations;
using _Project.Scripts.NPC.Fraction;

namespace _Project.Scripts.Thinker
{
    // Единственный писатель рабочего буфера. Временные индексы не попадают в сохранение.
    internal sealed class WorldCopy
    {
        private int _turn;
        private readonly Dictionary<int, Ship> _pool = new();
        private readonly Dictionary<Fraction, Fraction> _owners = new();
        public readonly Dictionary<int, List<Ship>> ByOwner = new();
        // Для расчёта рейса нужна фактическая система транспорта. В переходе он только числится за станцией.
        public readonly Dictionary<int, List<(Ship ship, int system)>> BySupervisor = new();

        public void Prepare(WorldSnapshot source, WorldSnapshot target)
        {
            if (ReferenceEquals(source, target)) throw new InvalidOperationException("Снимок занят показом");
            _pool.Clear();
            _owners.Clear();
            ByOwner.Clear();
            BySupervisor.Clear();
            if (target.Systems != null)
                foreach (var system in target.Systems)
                    foreach (var ship in system.Residents())
                        _pool.Add(ship.Uid.Id, ship);
            foreach (var entry in target.Transit)
                _pool.Add(entry.Ship.Uid.Id, entry.Ship);

            _turn = target.Turn = checked(source.Turn + 1);
            target.Player = source.Player;
            target.Events.Clear();
            target.Transit.Clear();
            Array.Resize(ref target.Systems, source.Systems.Length);
            for (int i = 0; i < source.Systems.Length; i++)
                CopySystem(source.Systems[i], ref target.Systems[i], i);

            foreach (var entry in source.Transit)
            {
                var next = entry;
                next.Ship = CopyShip(entry.Ship, -1);
                target.Transit.Add(next);
            }
            _pool.Clear();
        }

        // В пределах снимка объекты фракции ссылаются на одного владельца с общим счётом.
        private Fraction Owner(Fraction from)
        {
            if (from == null) return null;
            if (!_owners.TryGetValue(from, out var copy))
            {
                copy = new Fraction(from.Id, from.Name, from.HomeSector, from.HomeConstellationId,
                    from.Color, from.FractionType, from.Money);
                _owners.Add(from, copy);
            }
            return copy;
        }

        private static void Index<T>(Dictionary<int, List<T>> index, int id, T entry)
        {
            if (!index.TryGetValue(id, out var group)) index.Add(id, group = new List<T>());
            group.Add(entry);
        }

        private Ship CopyShip(Ship from, int system)
        {
            _pool.TryGetValue(from.Uid.Id, out var ship);
            _pool.Remove(from.Uid.Id);
            var maker = Owner(from.MakerFraction);
            ship ??= new Ship(from.Uid, from.PilotUid, maker, from.Type, from.Position, from.Rotation,
                from.Stats.Hp, from.Stats.WarpSpeed, from.Stats.MetricSpeed, from.Stats.Agility, from.IsActive,
                from.Stats.Acceleration, from.PrefabSize, from.PrefabKey, from.Cargo.Capacity);
            ship.MakerFraction = maker;
            ship.Owner = Owner(from.Owner);
            ship.PilotUid = from.PilotUid;
            ship.Position = from.Position;
            ship.Rotation = from.Rotation;
            ship.Stats = from.Stats;
            ship.PrefabSize = from.PrefabSize;
            ship.PrefabKey = from.PrefabKey;
            ship.CurrentSpeed = from.CurrentSpeed;
            ship.Warp = from.Warp;
            ship.IsActive = from.IsActive;
            ship.Equipment = from.Equipment;
            ship.Work = from.Work;
            CopyActive(from.Threats, ship.Threats);
            CopyActive(from.OutlawUntil, ship.OutlawUntil);
            ship.Cargo.CopyFrom(from.Cargo);
            if (_indexing && from.Owner != null) Index(ByOwner, from.Owner.Id, from);
            if (_indexing && from.Work.SupervisorId != 0) Index(BySupervisor, from.Work.SupervisorId, (from, system));
            return ship;
        }

        // Рабочий корабль может использоваться повторно. Последний ход действия включён.
        private void CopyActive(Dictionary<int, int> from, Dictionary<int, int> destination)
        {
            destination.Clear();
            foreach (var pair in from)
                if (pair.Value >= _turn) destination.Add(pair.Key, pair.Value);
        }

        private static T[] Values<T>(T[] from, T[] previous) where T : struct
        {
            if (from == null) return null;
            if (previous == null || previous.Length != from.Length) previous = new T[from.Length];
            Array.Copy(from, previous, from.Length);
            return previous;
        }

        private void CopySystem(StarSys source, ref StarSys destination, int number)
        {
            var old = destination;
            destination = source;
            destination.OwnerFrac = Owner(source.OwnerFrac);
            destination.links = Values(source.links, old.links);
            destination.PlanetOrbits = Values(source.PlanetOrbits, old.PlanetOrbits);
            destination.IndividArr = Values(source.IndividArr, old.IndividArr);
            destination.PlanetSysArr = old.PlanetSysArr;
            CopyPlanets(source.PlanetSysArr, ref destination.PlanetSysArr);
            destination.State = old.State ?? new LocalSysRuntimeContext();
            destination.State.Playback = null;
            destination.State.Ships.Clear();
            destination.State.Signals.Clear();
            if (source.State != null)
            {
                foreach (var ship in source.State.Ships) destination.State.Ships.Add(CopyShip(ship, number));
                destination.State.Signals.AddRange(source.State.Signals);
            }

            if (source.Containers != null)
            {
                Array.Resize(ref old.Containers, source.Containers.Length);
                destination.Containers = old.Containers;
                for (int i = 0; i < source.Containers.Length; i++)
                {
                    ref var container = ref destination.Containers[i];
                    container.Position = source.Containers[i].Position;
                    container.Cargo ??= new _Project.Items.Cargo();
                    container.Cargo.CopyFrom(source.Containers[i].Cargo);
                }
            }

            if (source.Stations == null) return;
            Array.Resize(ref old.Stations, source.Stations.Length);
            destination.Stations = old.Stations;
            for (int i = 0; i < source.Stations.Length; i++)
            {
                var station = source.Stations[i];
                station.Owner = Owner(station.Owner);
                if (station.Storage != null)
                {
                    var storage = destination.Stations[i].Storage ?? new StationStorage();
                    storage.CopyFrom(station.Storage);
                    station.Storage = storage;
                }
                var modules = destination.Stations[i].Modules;
                if (station.Modules != null)
                {
                    Array.Resize(ref modules, station.Modules.Length);
                    for (int j = 0; j < modules.Length; j++)
                        modules[j] = CopyModule(station.Modules[j], modules[j], number);
                    station.Modules = modules;
                }
                destination.Stations[i] = station;
            }
        }

        // Повторная подготовка локального расчёта не меняет группы и выданные поручения.
        public void ResetLocal(WorldSnapshot source, WorldSnapshot target, int number)
        {
            _indexing = false;
            CopySystem(source.Systems[number], ref target.Systems[number], number);
            _indexing = true;
        }

        private bool _indexing = true;

        // После правки на паузе восстанавливаем только то, что изменил общий расчёт сделок и производства.
        public void ResetMarkets(WorldSnapshot source, WorldSnapshot target, SystemTurn[] plans)
        {
            foreach (var owner in _owners) owner.Value.Money = owner.Key.Money;
            for (int i = 0; i < plans.Length; i++)
            {
                foreach (var request in plans[i].Trades)
                {
                    request.Ship.Work.Mission.Command = request.Command;
                    request.Ship.Cargo.CopyFrom(request.OriginalCargo);
                }
                var stations = source.Systems[i].Stations;
                if (stations == null) continue;
                for (int j = 0; j < stations.Length; j++)
                {
                    target.Systems[i].Stations[j].Storage?.CopyFrom(stations[j].Storage);
                    var from = stations[j].Modules;
                    if (from == null) continue;
                    var to = target.Systems[i].Stations[j].Modules;
                    for (int k = 0; k < from.Length; k++)
                        if (from[k]?.State is TradeModuleState or IndustryModuleState)
                            to[k] = CopyModule(from[k], to[k], i);
                }
            }
        }

        private static void CopyPlanets(PlanetSys[] from, ref PlanetSys[] to)
        {
            if (from == null) { to = null; return; }
            Array.Resize(ref to, from.Length);
            for (int i = 0; i < from.Length; i++)
            {
                var old = to[i];
                to[i] = from[i];
                to[i].Planet.ResourceDeposits = Values(from[i].Planet.ResourceDeposits, old.Planet.ResourceDeposits);
                var moons = from[i].Moons;
                if (moons == null) continue;
                Array.Resize(ref old.Moons, moons.Length);
                to[i].Moons = old.Moons;
                for (int j = 0; j < moons.Length; j++)
                {
                    var moon = moons[j];
                    moon.ResourceDeposits = Values(moon.ResourceDeposits, old.Moons[j].ResourceDeposits);
                    to[i].Moons[j] = moon;
                }
            }
        }

        private StationModule CopyModule(StationModule from, StationModule to, int system)
        {
            if (from == null) return null;
            to ??= new StationModule();
            to.Type = from.Type;
            to.Level = from.Level;
            to.Power = from.Power;
            // Параметры модуля копируются, рецепты каталога только читаются.
            to.Data = from.Data switch
            {
                null => null,
                DockModuleData d => new DockModuleData { DockingRange = d.DockingRange,
                    Anchors = Values(d.Anchors, (to.Data as DockModuleData)?.Anchors) },
                IndustryModuleData i => new IndustryModuleData { RecipeId = i.RecipeId, MiningCategory = i.MiningCategory },
                TradeModuleData t => new TradeModuleData { PriceBuyMultiplier = t.PriceBuyMultiplier, PriceSellMultiplier = t.PriceSellMultiplier,
                    Settings = t.Settings,
                    StockTargetPercent = t.StockTargetPercent == null ? null : new(t.StockTargetPercent) },
                StorageModuleData s => new StorageModuleData { Capacity = s.Capacity, Category = s.Category },
                _ => throw new NotSupportedException(from.Data.GetType().FullName)
            };
            switch (from.State)
            {
                case null: to.State = null; break;
                case DockModuleState dock:
                    var berth = to.State as DockModuleState ?? new DockModuleState();
                    berth.DockedShips.Clear();
                    foreach (var ship in dock.DockedShips) berth.DockedShips.Add(CopyShip(ship, system));
                    to.State = berth;
                    break;
                case TradeModuleState trade:
                    var market = to.State as TradeModuleState ?? new TradeModuleState();
                    market.OrdersBuy.Clear();
                    market.OrdersSell.Clear();
                    foreach (var item in trade.OrdersBuy) market.OrdersBuy.Add(item.Key, item.Value);
                    foreach (var item in trade.OrdersSell) market.OrdersSell.Add(item.Key, item.Value);
                    to.State = market;
                    break;
                case IndustryModuleState industry:
                    to.State = industry.Copy();
                    break;
                default: throw new NotSupportedException(from.State.GetType().FullName);
            }
            return to;
        }
    }
}
