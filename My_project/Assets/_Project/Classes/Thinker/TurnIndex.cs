using System;
using System.Collections.Generic;
using _Project.Scripts.Galaxy.Data;
using _Project.Scripts.Ships;
using _Project.Scripts.Stations;
using _Project.Scripts.Simulation.Jump;

namespace _Project.Scripts.Thinker
{
    // Только данные N. Поиск пути не использует статический кэш другой галактики.
    internal sealed class TurnIndex
    {
        private readonly Dictionary<int, (int system, Station station)> _stations = new();
        private readonly Dictionary<int, int> _docks = new();
        public readonly WorldSnapshot Source;

        public readonly bool PatrolOnly;

        public TurnIndex(WorldSnapshot source, bool patrolOnly)
        {
            Source = source;
            PatrolOnly = patrolOnly;
            if (patrolOnly) return;
            for (int i = 0; i < source.Systems.Length; i++)
            {
                var stations = source.Systems[i].Stations;
                if (stations == null) continue;
                foreach (var station in stations)
                {
                    _stations.Add(station.Uid.Id, (i, station));
                    var dock = station.Module<DockModuleState>();
                    if (dock == null) continue;
                    foreach (var ship in dock.DockedShips) _docks.Add(ship.Uid.Id, station.Uid.Id);
                }
            }
        }

        // Владелец и источник приказа не определяют, кто сейчас пилотирует корабль.
        public bool HasNpcPilot(Ship ship) =>
            ship.HasPilot && Source.Player?.Aboard(ship) != true;

        public int DockOf(Ship ship) => _docks.TryGetValue(ship.Uid.Id, out int id) ? id : 0;
        public bool Find(int id, out (int system, Station station) station) => _stations.TryGetValue(id, out station);

        public bool Gate(int start, int end, out JumpPoint gate)
        {
            gate = default;
            var galaxy = Source.Systems;
            if ((uint)end >= galaxy.Length || start == end) return false;
            var seen = new HashSet<int> { start };
            var queue = new Queue<(int index, int first)>();
            queue.Enqueue((start, -1));
            while (queue.Count != 0)
            {
                var current = queue.Dequeue();
                foreach (int next in galaxy[current.index].links ?? Array.Empty<int>())
                {
                    if ((uint)next >= galaxy.Length || !seen.Add(next)) continue;
                    int first = current.first < 0 ? next : current.first;
                    if (next == end) return JumpPoint.TryCreate(galaxy, start, first, out gate);
                    queue.Enqueue((next, first));
                }
            }
            return false;
        }
    }
}
