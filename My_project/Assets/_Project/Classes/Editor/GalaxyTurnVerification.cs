using System;
using System.Collections.Generic;
using System.Threading;
using _Project.DataAccess;
using _Project.Scripts.Const;
using _Project.Scripts.Core;
using _Project.Scripts.Core.GameState;
using _Project.Scripts.Galaxy.Generation;
using _Project.Scripts.Ships;
using _Project.Scripts.Stations;
using _Project.Scripts.Thinker;
using UnityEngine;

namespace _Project.Scripts.Editor
{
    // Проверяем тот же запуск патруля, что и при старте игры.
    public static class GalaxyTurnVerification
    {
        public static void Run() => Verify(20, requireAllArrivals: false);
        public static void RunExtended() => Verify(100, requireAllArrivals: true);

        private static void Verify(int turns, bool requireAllArrivals)
        {
            CatalogPreloader.PreloadAll(forceReload: true);
            StarNameCatalog.Initialize();
            var galaxy = GalaxyCreator.Create();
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
            if (maxStart > StarSysemConstants.OrbitSlots * StarSysemConstants.PlanetOrbitUnit)
            {
                throw new InvalidOperationException($"Старт за внешней орбитой на расстоянии {maxStart}");
            }
            Debug.Log($"GALAXY_START systems={galaxy.Length} unowned={unowned} ships={starts.Count}");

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
                    TimeSpan.FromSeconds(120))) throw new TimeoutException($"Не завершён ход {turn}");
                VerifyTurn(state, turn, continued, ref maxTarget);
                if (turn % 20 == 0) Debug.Log($"GALAXY_PROGRESS turn={turn} shipsWithNextPoint={continued.Count}");
            }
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
                    if (ship.Uid.Id != previous.Uid.Id || !ship.IsActive || ship.Work.Behavior != ShipBehavior.Patrol ||
                        ship.Work.SupervisorId != 0 || task.Order.Type != OrderType.Move ||
                        task.Command.Type != CommandType.Move || task.Command.Point != task.Order.Point ||
                        task.Command.Status == CommandStatus.Failed || ship.Cargo.Used != 0)
                        throw new InvalidOperationException($"Нарушен патруль №{ship.Uid.Id}, ход {turn}");
                    maxTarget = Mathf.Max(maxTarget, task.Order.Point.magnitude);
                    if (maxTarget > StarSysemConstants.OrbitSlots * StarSysemConstants.PlanetOrbitUnit)
                        throw new InvalidOperationException($"Цель за внешней орбитой у №{ship.Uid.Id}, ход {turn}");
                    if (turn == 1) continue;

                    // Учитываем охват в начале хода, пока корабль ещё не пролетел точку по инерции.
                    var oldPoint = previous.Work.Current.Order.Point;
                    bool metric = ship.Warp.Phase == EShipWarpPhase.MetricBrake ||
                        previous.Warp.Phase == EShipWarpPhase.Metric || previous.Warp.Phase == EShipWarpPhase.MetricBrake;
                    bool visited = metric && Vector3.Distance(previous.Position, oldPoint) <= ThinkerConsts.DetectionRadius;
                    if (visited != (task.Order.Point != oldPoint) || visited != (ship.Work.CompletedOn == turn))
                        throw new InvalidOperationException($"Неверная смена точки №{ship.Uid.Id}, ход {turn}");
                    if (visited) continued.Add(ship.Uid.Id);
                    if (ship.Warp.Phase != EShipWarpPhase.Warp &&
                        Mathf.Abs(ship.CurrentSpeed - ShipSpeed.GetMetricMaxSpeed(ship)) > SimulationConsts.MovementSpeedEpsilon)
                        throw new InvalidOperationException($"Потеря скорости у №{ship.Uid.Id}, ход {turn}");
                }

                // Станции остаются декорацией при проверке патруля.
                if (system.Stations == null) continue;
                foreach (var station in system.Stations)
                    if (station.Modules != null)
                        foreach (var module in station.Modules)
                            if (module?.State is IndustryModuleState industry && industry.LastProductionTurn == turn)
                                throw new InvalidOperationException($"Запущено производство на ходу {turn}");
            }
        }
    }
}
