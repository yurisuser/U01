using System.Collections.Generic;
using _Project.Scripts.Const;
using _Project.Scripts.Core.GameState;
using _Project.Scripts.Galaxy.Data;
using _Project.Scripts.Ships;
using _Project.Scripts.Simulation;
using _Project.Scripts.Simulation.Core;
using _Project.Scripts.Simulation.Jump;
using UnityEngine;

namespace _Project.Scripts.Simulation.Continuum
{
    /// <summary>Сервис Continuum: хранит активные транзиты и тикается в глобальной симуляции.</summary>
    public sealed class ContinuumService
    {
        public static ContinuumService Instance { get; private set; }
        private readonly object _sync = new object(); // Единый lock для транзитов.

        private readonly List<ContinuumTransit> _transits = new(32); // Активные прыжки.

        public IReadOnlyList<ContinuumTransit> Transits => _transits;

        public ContinuumService()
        {
            Instance ??= this;
        }

        /// <summary>Тик глобальной симуляции: уменьшает таймеры и шлёт события прибытия.</summary>
        public void Tick(in SimulationStepContext context)
        {
            if (context.IsPaused || context.GameState == null)
                return;

            lock (_sync)
            {
                var eventBus = context.EventBus;
                for (int i = _transits.Count - 1; i >= 0; i--)
                {
                    var transit = _transits[i];
                    transit.RemainingTurns -= 1;

                    if (transit.RemainingTurns <= 0)
                    {
                        TryPlaceArrivedShip(in transit, in context);
                        _transits.RemoveAt(i);
                        continue;
                    }

                    _transits[i] = transit;
                }
            }
        }

        /// <summary>Поставить прыжок в очередь.</summary>
        public void Enqueue(in ContinuumTransit transit)
        {
            lock (_sync)
            {
                _transits.Add(transit);
            }
        }

        /// <summary>Создать транзит и выставить кораблю ориентацию/скорость по линии прыжка.</summary>
        public ContinuumTransit CreateTransit(Ship ship, int fromSystemIndex, int toSystemIndex, StarSys[] galaxy)
        {
            if (ship != null && galaxy != null &&
                IsValidSystemIndex(fromSystemIndex, galaxy) &&
                IsValidSystemIndex(toSystemIndex, galaxy))
            {
                if (JumpPoint.TryCreate(galaxy, fromSystemIndex, toSystemIndex, out var jumpPoint))
                {
                    ship.Rotation = Quaternion.LookRotation(jumpPoint.Direction);
                    ship.CurrentSpeed = ShipSpeed.GetWarpSpeed(in ship);
                }
            }

            return ContinuumTransit.Create(
                ship,
                fromSystemIndex,
                toSystemIndex,
                ContinuumConsts.JumpDurationTurns);
        }

        private static bool IsValidSystemIndex(int index, StarSys[] galaxy)
        {
            return index >= 0 && index < galaxy.Length;
        }

        private void TryPlaceArrivedShip(in ContinuumTransit transit, in SimulationStepContext context)
        {
            var gameState = context.GameState;
            var galaxy = gameState?.Galaxy;
            if (galaxy == null)
                return;

            int toIndex = transit.ToSystemIndex;
            int fromIndex = transit.FromSystemIndex;
            if (!IsValidSystemIndex(toIndex, galaxy) || !IsValidSystemIndex(fromIndex, galaxy))
                return;

            var targetSys = galaxy[toIndex];
            var fromSys = galaxy[fromIndex];

            var runtime = targetSys.State ?? new LocalSysRuntimeContext();
            var ship = transit.Ship;

            Vector3 dirBA = (fromSys.GalaxyPosition - targetSys.GalaxyPosition).normalized;
            if (dirBA.sqrMagnitude <= 0f)
                dirBA = Vector3.up;

            float radius = GetOrbitRadius(targetSys, 3);
            ship.Position = dirBA * radius;
            ship.CurrentSpeed = ShipSpeed.GetMetricMaxSpeed(in ship); // После прибытия корабль движется внутри системы в метрике.
            runtime.Ships.Add(ship);

            targetSys.State = runtime;
            galaxy[toIndex] = targetSys;
        }

        private static float GetOrbitRadius(in StarSys system, int orbitIndex)
        {
            var orbits = system.PlanetOrbits;
            if (orbits != null && orbits.Length >= orbitIndex && orbits[orbitIndex - 1] > 0f)
                return orbits[orbitIndex - 1] * StarSysemConstants.PlanetOrbitUnit;

            return Mathf.Max(system.Star.radius, ContinuumConsts.JumpPointOffset * orbitIndex);
        }
    }
}
