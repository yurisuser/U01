using System;
using System.Collections.Generic;
using System.Threading;
using _Project.DataAccess;
using _Project.Scripts.Const;
using _Project.Scripts.Core;
using _Project.Scripts.Core.GameState;
using _Project.Scripts.Galaxy.Generation;
using _Project.Scripts.Stations;
using _Project.Scripts.Thinker;
using UnityEngine;

namespace _Project.Scripts.Editor
{
    // Проверяем тот же запуск патруля, что и при старте игры.
    public static class GalaxyTurnVerification
    {
        public static void Run() => Verify(20);
        public static void RunExtended() => Verify(100);

        private static void Verify(int turns)
        {
            CatalogPreloader.PreloadAll(forceReload: true);
            StarNameCatalog.Initialize();
            var galaxy = GalaxyCreator.Create();
            FleetSetup.Populate(galaxy);
            if (galaxy.Length == 0) throw new InvalidOperationException("Пустая галактика");
            var ids = new HashSet<int>();
            int unowned = 0;
            foreach (var system in galaxy)
            {
                if (system.OwnerFrac == null || system.OwnerFrac.Id <= 0) unowned++;
                if (system.State.Ships.Count != SimulationConsts.ShipsPerSystem)
                    throw new InvalidOperationException($"Неверный стартовый состав в {system.Name}");
                foreach (var ship in system.State.Ships)
                    if (!ids.Add(ship.Uid.Id)) throw new InvalidOperationException($"Повтор ID {ship.Uid.Id}");
            }
            Debug.Log($"GALAXY_START systems={galaxy.Length} unowned={unowned} ships={ids.Count}");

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
                VerifyTurn(state, turn, continued);
            }
            if (continued.Count != ids.Count)
                throw new InvalidOperationException($"Следующую точку получили {continued.Count} из {ids.Count}");
            Debug.Log($"GALAXY_PATROL turns={turns} shipsWithNextPoint={continued.Count}");
            Debug.Log("GALAXY_VERIFICATION_PASS");
        }

        private static void VerifyTurn(GameStateService state, int turn, HashSet<int> continued)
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
                    if (turn == 1 || task.Order.Point == previous.Work.Current.Order.Point) continue;
                    if (previous.Work.Current.Command.Status != CommandStatus.Success ||
                        previous.Position != previous.Work.Current.Order.Point)
                        throw new InvalidOperationException($"Ранняя смена точки №{ship.Uid.Id}, ход {turn}");
                    continued.Add(ship.Uid.Id);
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
