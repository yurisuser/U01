using System;
using System.Collections.Generic;
using _Project.Scripts.Galaxy.Data;
using _Project.Scripts.NPC.Fraction;
using _Project.Scripts.Ships;
using _Project.Scripts.Stations;
using _Project.Scripts.Simulation.Jump;
using UnityEngine;

namespace _Project.Scripts.Thinker
{
    // Только данные N. Поиск пути не использует статический кэш другой галактики.
    internal sealed class TurnIndex
    {
        private readonly Dictionary<int, (int system, Station station)> _stations = new();
        private readonly Dictionary<int, int> _docks = new();
        private readonly HashSet<(int attacker, int victim)> _shots = new();
        public readonly WorldSnapshot Source;
        public readonly Dictionary<(int owner, int station), MarketReport> Markets;
        public readonly HashSet<int> PlayerKnownStations;

        public readonly bool PatrolOnly;

        public TurnIndex(WorldSnapshot source, bool patrolOnly)
        {
            Source = source;
            PatrolOnly = patrolOnly;
            Markets = source.Markets;
            PlayerKnownStations = new HashSet<int>(source.PlayerKnownStations);
            if (patrolOnly) return;
            // События N уже сохранены. Несколько орудий не дают стрелку лишних шансов при выборе цели.
            foreach (var e in source.Events)
                if (e.Command == ECommandType.Fire) _shots.Add((e.ShipId, e.TargetId));
            for (int i = 0; i < source.Systems.Length; i++)
            {
                var stations = source.Systems[i].Stations;
                if (stations == null) continue;
                foreach (var station in stations)
                {
                    _stations.Add(station.Uid.Id, (i, station));
                    if (station.Owner?.FractionType == EFractionTypes.Player) PlayerKnownStations.Add(station.Uid.Id);
                    var dock = station.Module<DockModuleState>();
                    if (dock == null) continue;
                    foreach (var ship in dock.DockedShips) _docks.Add(ship.Uid.Id, station.Uid.Id);
                }
            }
            Markets = new Dictionary<(int, int), MarketReport>(source.Markets);
            ObserveStations(source, PlayerKnownStations, Markets);
        }

        // На старте заполняем карту до публикации. При подготовке хода работаем только с копией.
        internal static void ObserveStations(WorldSnapshot world, HashSet<int> known,
            Dictionary<(int owner, int station), MarketReport> reports = null)
        {
            foreach (var system in world.Systems)
            {
                if (system.Stations == null || system.Stations.Length == 0) continue;
                if (system.State != null)
                    foreach (var ship in system.State.Ships) Observe(ship, ship.Position);
                foreach (var station in system.Stations)
                {
                    var dock = station.Module<DockModuleState>();
                    if (dock == null) continue;
                    foreach (var ship in dock.DockedShips) Observe(ship, station.Position);
                }

                void Observe(Ship ship, Vector3 position)
                {
                    if (!ship.IsActive || ship.Owner == null || ship.Warp.Phase != EShipWarpPhase.Metric) return;
                    bool player = ship.Owner.FractionType == EFractionTypes.Player;
                    if (!player && (reports == null || ship.Work.Behavior != EShipBehavior.Trade)) return;
                    foreach (var station in system.Stations)
                    {
                        if (!station.InRadarRange(position)) continue;
                        if (player) known.Add(station.Uid.Id);
                        else MarketReport.Observe(reports, station, ship.Owner, world.Turn);
                    }
                }
            }
        }

        // Права определяет заказчик. Станции NPC получают заявки напрямую.
        public TradeModuleState MarketForPlanning(in Station station, Fraction owner) =>
            owner?.FractionType == EFractionTypes.Player
                ? StationTradePlanner.PlayerMarket(station, PlayerKnownStations)
                : StationTradePlanner.MarketFor(station, owner);

        public bool FiredAt(int attacker, int victim) => _shots.Contains((attacker, victim));

        // Работу для остальных кораблей Думатель выбирает по общим правилам NPC и автопилота.
        public bool IsPlayerShip(Ship ship) => Source.Player?.Aboard(ship) == true;

        public int DockOf(Ship ship) => _docks.TryGetValue(ship.Uid.Id, out int id) ? id : 0;
        public bool Find(int id, out (int system, Station station) station) => _stations.TryGetValue(id, out station);

        // Обход в ширину от центра рынка. Через пустые системы тоже можно проложить маршрут.
        public IEnumerable<int> StationSystemsWithin(int center, int radius)
        {
            var systems = Source.Systems;
            if ((uint)center >= systems.Length) yield break;
            var visited = new HashSet<int> { center };
            var queue = new Queue<(int system, int distance)>();
            queue.Enqueue((center, 0));
            while (queue.Count > 0)
            {
                var (system, distance) = queue.Dequeue();
                if (systems[system].Stations?.Length > 0) yield return system;
                if (distance >= radius) continue; // Станции на границе доступны, дальше не идём.
                foreach (int next in systems[system].links ?? Array.Empty<int>())
                    if ((uint)next < systems.Length && visited.Add(next)) queue.Enqueue((next, distance + 1));
            }
        }

        public bool Gate(int start, int end, out JumpPoint gate)
        {
            gate = default;
            return TryPath(start, end, out int first, out _, out _) &&
                   JumpPoint.TryCreate(Source.Systems, start, first, out gate);
        }

        // Команде перелёта нужны первые ворота, оценке времени — ещё последние и число переходов.
        public bool TryPath(int start, int end, out int first, out int last, out int jumps)
        {
            first = last = -1;
            jumps = 0;
            var galaxy = Source.Systems;
            if ((uint)start >= galaxy.Length || (uint)end >= galaxy.Length || start == end) return false;
            var seen = new HashSet<int> { start };
            var queue = new Queue<(int index, int first, int hops)>();
            queue.Enqueue((start, -1, 0));
            while (queue.Count != 0)
            {
                var current = queue.Dequeue();
                foreach (int next in galaxy[current.index].links ?? Array.Empty<int>())
                {
                    if ((uint)next >= galaxy.Length || !seen.Add(next)) continue;
                    int via = current.first < 0 ? next : current.first;
                    if (next == end)
                    {
                        first = via;
                        last = current.index;
                        jumps = current.hops + 1;
                        return true;
                    }
                    queue.Enqueue((next, via, current.hops + 1));
                }
            }
            return false;
        }
    }
}
