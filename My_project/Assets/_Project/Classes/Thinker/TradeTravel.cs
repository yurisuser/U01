using System;
using System.Collections.Generic;
using _Project.CONST;
using _Project.Scripts.Const;
using _Project.Scripts.Ships;
using _Project.Scripts.Simulation.Jump;
using UnityEngine;

namespace _Project.Scripts.Thinker
{
    // Оценка для одного выбора работы. Разные товары на одном маршруте используют одни ворота.
    internal sealed class TradeTravel
    {
        private readonly TurnIndex _index;
        private readonly float _step;
        private readonly Dictionary<(int, int), (Vector3 entry, Vector3 exit, int jumps)> _paths = new();

        public TradeTravel(TurnIndex index, Ship ship)
        {
            _index = index;
            _step = ShipSpeed.GetMetricMaxSpeed(ship) * SimulationConsts.GlobalStepSeconds;
        }

        public long Turns(int start, Vector3 from, int end, Vector3 to)
        {
            if (_step <= 0) return -1;
            if (start == end) return Direct(from, to);
            if (!_paths.TryGetValue((start, end), out var path))
            {
                var galaxy = _index.Source.Systems;
                if (_index.TryPath(start, end, out int first, out int last, out int jumps) &&
                    JumpPoint.TryCreate(galaxy, start, first, out var entry) &&
                    JumpPoint.TryCreate(galaxy, end, last, out var exit))
                    path = (entry.Center, exit.Center, jumps);
                _paths.Add((start, end), path);
            }
            if (path.jumps == 0) return -1;
            return Direct(from, path.entry) + Direct(path.exit, to) +
                path.jumps * ContinuumConsts.JumpDurationTurns +
                (path.jumps - 1) * IndustryTradeConstants.ThroughSystemTurns;
        }

        private long Direct(Vector3 from, Vector3 to) => (long)Math.Ceiling(Vector3.Distance(from, to) / _step);
    }
}
