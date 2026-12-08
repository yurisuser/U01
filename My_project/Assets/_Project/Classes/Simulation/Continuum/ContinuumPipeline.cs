using _Project.Scripts.Const;
using _Project.Scripts.Galaxy.Data;
using _Project.Scripts.Ships;
using _Project.Scripts.Simulation.Core;
using UnityEngine;

namespace _Project.Scripts.Simulation.Continuum
{
    /// <summary>Обрабатывает переходы один раз в начале глобального хода.</summary>
    public sealed class ContinuumPipeline : ISimulationPipeline
    {
        private readonly ContinuumService _service;
        public ContinuumPipeline(ContinuumService service) => _service = service;
        public string Name => "Continuum";

        public void RunStep(in SimulationStepContext context)
        {
            var galaxy = context.GameState?.Galaxy;
            if (_service == null || context.IsPaused || galaxy == null)
                return;

            // Локальный шаг использует тот же замок при обходе кораблей.
            lock (_service.SyncRoot)
            {
                var transits = _service.TransitsUnsafe;
                for (int i = transits.Count - 1; i >= 0; i--)
                {
                    var transit = transits[i];
                    if (transit.RemainingTurns > 0)
                        transit.RemainingTurns--;

                    if (transit.RemainingTurns <= 0 && TryPlaceArrivedShip(in transit, galaxy))
                        transits.RemoveAt(i); // Удаляем только после успешного размещения.
                    else
                        transits[i] = transit; // Неудачное прибытие повторим на следующем ходу.
                }
            }
        }

        private static bool TryPlaceArrivedShip(in ContinuumTransit transit, StarSys[] galaxy)
        {
            int to = transit.ToSystemIndex;
            int from = transit.FromSystemIndex;
            if (transit.Ship == null || to < 0 || to >= galaxy.Length || from < 0 || from >= galaxy.Length)
                return false;

            var target = galaxy[to];
            var runtime = target.State ?? new LocalSysRuntimeContext();
            var direction = (galaxy[from].GalaxyPosition - target.GalaxyPosition).normalized;
            if (direction.sqrMagnitude <= 0f)
                direction = Vector3.up;

            int orbitIndex = ContinuumConsts.JumpExitOrbitIndex;
            var orbits = target.PlanetOrbits;
            float radius = orbits != null && orbits.Length >= orbitIndex && orbits[orbitIndex - 1] > 0f
                ? orbits[orbitIndex - 1] * StarSysemConstants.PlanetOrbitUnit
                : Mathf.Max(target.Star.radius, ContinuumConsts.JumpPointOffset * orbitIndex);

            var ship = transit.Ship;
            ship.Position = direction * radius;
            ship.CurrentSpeed = ShipSpeed.GetMetricMaxSpeed(in ship);
            runtime.Ships.Add(ship);
            target.State = runtime;
            galaxy[to] = target;
            return true;
        }
    }
}
