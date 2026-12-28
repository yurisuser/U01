using System;
using System.Collections.Generic;
using System.Threading;
using _Project.DataAccess;
using _Project.Scripts.Const;
using _Project.Scripts.Core;
using _Project.Scripts.Core.GameState;
using _Project.Scripts.Galaxy.Config;
using _Project.Scripts.Simulation.Jump;
using _Project.Scripts.Galaxy.Generation;
using _Project.Scripts.Galaxy.Data;
using System.Linq;
using _Project.Scripts.Ships;
using _Project.Scripts.Stations;
using _Project.Scripts.Thinker;
using UnityEngine;

namespace _Project.Scripts.Editor
{
    // Проверяем тот же запуск патруля, что и при старте игры.
    public static class GalaxyTurnVerification
    {
        public static void Run() => Verify(VerificationConsts.ShortRunTurns, requireAllArrivals: false);
        public static void RunExtended() => Verify(VerificationConsts.ExtendedRunTurns, requireAllArrivals: true);

        private static void Verify(int turns, bool requireAllArrivals)
        {
            CatalogPreloader.PreloadAll(forceReload: true);
            StarNameCatalog.Initialize();
            var galaxy = GalaxyCreator.Create();
            VerifyPlanetOrbits(galaxy);
            VerifySatelliteOrbits(galaxy);
            FleetSetup.Populate(galaxy);
            if (galaxy.Length == 0) throw new InvalidOperationException("Пустая галактика");
            var starts = new Dictionary<int, Vector3>();
            int unowned = 0;
            float maxStart = 0f, maxTarget = 0f;
            foreach (var system in galaxy)
            {
                if (system.OwnerFrac == null || system.OwnerFrac.Id <= 0) unowned++;
                if (system.State.Ships.Count != SimulationConsts.ShipsPerSystem)
                    throw new InvalidOperationException($"Неверный стартовый состав в {system.Name}");
                foreach (var ship in system.State.Ships)
                {
                    if (!starts.TryAdd(ship.Uid.Id, ship.Position)) throw new InvalidOperationException($"Повтор ID {ship.Uid.Id}");
                    maxStart = Mathf.Max(maxStart, ship.Position.magnitude);
                }
            }
            if (maxStart > ThinkerConsts.PatrolOrbit * StarSysemConstants.PlanetOrbitUnit)
            {
                throw new InvalidOperationException($"Старт за границей патруля на расстоянии {maxStart}");
            }
            Debug.Log($"GALAXY_START systems={galaxy.Length} unowned={unowned} ships={starts.Count}");

            ReportDeposits(galaxy);
            long initialStock = StationStock(galaxy);
            var state = new GameStateService();
            state.SetGalaxy(galaxy);
            using var calc = new TurnCalculation(patrolOnly: true);
            var controller = new TurnController(state, calc);
            state.SetRequestedRunMode(ERunMode.Auto);
            var continued = new HashSet<int>();
            for (int turn = 1; turn <= turns; turn++)
            {
                if (turn == 2 || turn == 12)
                {
                    state.SelectSystemByIndex(turn == 2 ? 0 : galaxy.Length - 1);
                    state.ActivateLocalFromSelectedSystem();
                }
                if (turn == 8) state.DeactivateLocalSystem();
                controller.Tick(SimulationConsts.DefaultPlaybackSeconds);
                if (!SpinWait.SpinUntil(() => { controller.Tick(0); return state.CurrentTurnNumber == turn; },
                    TimeSpan.FromSeconds(VerificationConsts.GalaxyStepTimeoutSeconds))) throw new TimeoutException($"Не завершён ход {turn}");
                VerifyTurn(state, turn, continued, ref maxTarget);
                if (turn % VerificationConsts.LogIntervalTurns == 0) Debug.Log($"GALAXY_PROGRESS turn={turn} shipsWithNextPoint={continued.Count}");
            }
            long finalStock = StationStock(state.Galaxy);
            if (finalStock <= initialStock) throw new InvalidOperationException("Станции не добыли сырьё");
            Debug.Log($"GALAXY_STOCK initial={initialStock} final={finalStock}");
            Debug.Log($"GALAXY_RADII maxStart={maxStart:F2} maxTarget={maxTarget:F2}");
            // За 20 ходов дальний перелёт ещё может продолжаться. Проверяем продвижение каждого корабля.
            foreach (var system in state.Galaxy)
                foreach (var ship in system.State.Ships)
                {
                    if (continued.Contains(ship.Uid.Id)) continue;
                    var point = ship.Work.Current.Order.Point;
                    var left = Vector3.Distance(ship.Position, point);
                    var initial = Vector3.Distance(starts[ship.Uid.Id], point);
                    if (requireAllArrivals || left >= initial)
                        throw new InvalidOperationException($"Корабль №{ship.Uid.Id}, осталось {left} из {initial}, фаза {ship.Warp.Phase}");
                }
            if (continued.Count == 0) throw new InvalidOperationException("Ни один корабль не сменил цель");
            Debug.Log($"GALAXY_PATROL turns={turns} shipsWithNextPoint={continued.Count}");
            Debug.Log("GALAXY_VERIFICATION_PASS");
        }

        // Проверяем все планетные орбиты. Для жёлтых звёзд отдельно показываем границу прежнего исключения.
        private static void VerifyPlanetOrbits(StarSys[] galaxy)
        {
            int planets = 0, yellowMax = 0;
            foreach (var system in galaxy)
            {
                foreach (int orbit in system.PlanetOrbits)
                {
                    if (orbit < 1 || orbit > StarSysemConstants.OrbitSlots)
                        throw new InvalidOperationException($"Орбита {orbit} вне границ системы {system.Name} ({system.Star.type})");
                    if (system.Star.type == EStarType.Yellow)
                        yellowMax = Math.Max(yellowMax, orbit);
                    planets++;
                }
            }
            Debug.Log($"GALAXY_ORBITS planets={planets} yellowMax={yellowMax} limit={StarSysemConstants.OrbitSlots}");
        }

        // У лун проверяем реальные станции, у входов в гиперкоридоры только геометрию будущего размещения.
        private static void VerifySatelliteOrbits(StarSys[] galaxy)
        {
            int stations = 0, entrances = 0;
            for (int i = 0; i < galaxy.Length; i++)
            {
                var system = galaxy[i];
                foreach (var station in system.Stations ?? Array.Empty<Station>())
                {
                    if (!station.MoonIndex.HasValue) continue;
                    int planetIndex = station.PlanetIndex.Value, moonIndex = station.MoonIndex.Value;
                    var planet = system.PlanetSysArr[planetIndex];
                    var moon = planet.Moons[moonIndex];
                    // Восстанавливаем центр луны по орбитам обоих тел независимо от генератора станций.
                    float angle = OrbitMath.MoonAngle(planetIndex, moonIndex, moon.OrbitIndex);
                    var center = new Vector3(Mathf.Cos(planet.OrbitPosition), Mathf.Sin(planet.OrbitPosition), 0f)
                        * OrbitMath.PlanetOrbitIndexToUnits(planet.OrbitIndex)
                        + new Vector3(Mathf.Cos(angle), Mathf.Sin(angle), 0f) * (moon.OrbitIndex * StarSysemConstants.MoonOrbitUnit);
                    CheckRadius(center, station.Position, system.Name);
                    stations++;
                }

                foreach (int target in system.links ?? Array.Empty<int>())
                {
                    if (!JumpPoint.TryCreate(galaxy, i, target, out var gate)) continue;
                    CheckRadius(gate.Center, OrbitMath.FirstSatelliteOrbitPosition(gate.Center, gate.Direction), system.Name);
                    entrances++;
                }
            }
            if (stations == 0 || entrances == 0)
                throw new InvalidOperationException("Для проверки нужны станции у лун и входы в гиперкоридоры");
            Debug.Log($"GALAXY_SATELLITE_ORBITS stations={stations} entrances={entrances} radius={StarSysemConstants.SatelliteOrbitUnit}");

            static void CheckRadius(Vector3 center, Vector3 position, string system)
            {
                float radius = Vector3.Distance(center, position);
                if (!(Mathf.Abs(radius - StarSysemConstants.SatelliteOrbitUnit) <= VerificationConsts.OrbitRadiusTolerance))
                    throw new InvalidOperationException($"Неверный радиус первой орбиты в системе {system}: {radius}");
            }
        }

        // Только для подбора порогов добычи. В игровом ходе эти обходы не выполняются.
        private static void ReportDeposits(StarSys[] galaxy)
        {
            int minerals = CATALOG.Items.Single(item => item.Key == "minerals").Id;
            int ice = CATALOG.Items.Single(item => item.Key == "ice").Id;
            foreach (float threshold in StationVerificationConsts.AvailabilitySamples)
            {
                int deposits = 0, accessible = 0, systems = 0, pairs = 0;
                foreach (var system in galaxy)
                {
                    if (system.PlanetSysArr == null) continue;
                    bool hasOre = false, hasIce = false, hasPair = false;
                    foreach (var body in system.PlanetSysArr)
                    {
                        bool planetOre = false, moonIce = false;
                        Inspect(body.Planet.ResourceDeposits, ref planetOre, ref hasIce);
                        hasOre |= planetOre;
                        if (body.Moons == null) continue;
                        foreach (var moon in body.Moons)
                            Inspect(moon.ResourceDeposits, ref hasOre, ref moonIce);
                        hasIce |= moonIce;
                        hasPair |= planetOre && moonIce;
                    }
                    if (hasOre && hasIce) systems++;
                    if (hasPair) pairs++;
                }
                Debug.Log($"DEPOSIT_ACCESS min={threshold:F2} deposits={accessible}/{deposits} " +
                    $"systemsWithBoth={systems}/{galaxy.Length} planetMoonSystems={pairs}");

                void Inspect(ResourceDeposit[] source, ref bool oreFound, ref bool iceFound)
                {
                    if (source == null) return;
                    foreach (var deposit in source)
                    {
                        if (deposit.ResourceId != minerals && deposit.ResourceId != ice) continue;
                        deposits++;
                        if (deposit.Availability < threshold) continue;
                        accessible++;
                        if (deposit.ResourceId == minerals) oreFound = true;
                        else iceFound = true;
                    }
                }
            }
        }

        private static long StationStock(StarSys[] galaxy)
        {
            long sum = 0;
            foreach (var system in galaxy)
            {
                if (system.Stations == null) continue;
                var orbits = new HashSet<(int, int?)>();
                foreach (var station in system.Stations)
                {
                    if (station.PlanetIndex.HasValue && !orbits.Add((station.PlanetIndex.Value, station.MoonIndex)))
                        throw new InvalidOperationException($"Повторное размещение у одного тела в {system.Name}");
                    sum += station.Cargo.Used;
                }
            }
            return sum;
        }

        private static void VerifyTurn(GameStateService state, int turn, HashSet<int> continued, ref float maxTarget)
        {
            if (state.Previous.Turn != turn - 1 || state.Current.Turn != turn ||
                state.Current.Events.Count != 0 || state.Current.Transit.Count != 0)
                throw new InvalidOperationException($"Посторонние действия на ходу {turn}");
            for (int i = 0; i < state.Galaxy.Length; i++)
            {
                var system = state.Galaxy[i];
                var before = state.Previous.Systems[i];
                var ships = system.State.Ships;
                if (ships.Count != SimulationConsts.ShipsPerSystem || system.State.Signals.Count != 0)
                    throw new InvalidOperationException($"Изменился состав патруля в {system.Name}");
                for (int j = 0; j < ships.Count; j++)
                {
                    var ship = ships[j];
                    var previous = before.State.Ships[j];
                    var task = ship.Work.Current;
                    if (ship.Uid.Id != previous.Uid.Id || !ship.IsActive || ship.Work.Behavior != EShipBehavior.Patrol ||
                        ship.Work.SupervisorId != 0 || task.Order.Type != EOrderType.Move ||
                        task.Command.Type != ECommandType.Move || task.Command.Point != task.Order.Point ||
                        task.Command.Status == ECommandStatus.Failed || ship.Cargo.Used != 0)
                        throw new InvalidOperationException($"Нарушен патруль №{ship.Uid.Id}, ход {turn}");
                    maxTarget = Mathf.Max(maxTarget, task.Order.Point.magnitude);
                    if (maxTarget > ThinkerConsts.PatrolOrbit * StarSysemConstants.PlanetOrbitUnit)
                        throw new InvalidOperationException($"Цель за границей патруля у №{ship.Uid.Id}, ход {turn}");
                    if (turn == 1) continue;

                    // До выхода радар патруля не засчитывает даже близкую точку.
                    var oldPoint = previous.Work.Current.Order.Point;
                    bool metric = previous.Warp.Phase == EShipWarpPhase.Metric ||
                        (previous.Warp.Phase == EShipWarpPhase.Warp && previous.Warp.RemainingTurns == 1);
                    bool visited = metric && Vector3.Distance(previous.Position, oldPoint) <= ThinkerConsts.DetectionRadius;
                    if (visited != (task.Order.Point != oldPoint) || visited != (ship.Work.CompletedOn == turn))
                        throw new InvalidOperationException($"Неверная смена точки №{ship.Uid.Id}, ход {turn}");
                    if (visited) continued.Add(ship.Uid.Id);
                    if (ship.Warp.Phase != EShipWarpPhase.Warp &&
                        Mathf.Abs(ship.CurrentSpeed - ShipSpeed.GetMetricMaxSpeed(ship)) > SimulationConsts.MovementSpeedEpsilon)
                        throw new InvalidOperationException($"Потеря скорости у №{ship.Uid.Id}, ход {turn}");
                }

                // Станции работают независимо от назначения пяти патрульных.
                if (system.Stations == null) continue;
                foreach (var station in system.Stations)
                    if (station.Modules != null)
                        foreach (var module in station.Modules)
                            if (module?.Data is IndustryModuleData { Recipe: not null } &&
                                module.State is IndustryModuleState industry && industry.LastProductionTurn != turn)
                                throw new InvalidOperationException($"Пропущено производство на ходу {turn}");
            }
        }
    }
}
