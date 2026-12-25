using System;
using System.Linq;
using System.Threading;
using _Project.DataAccess;
using _Project.Scripts.Core;
using _Project.Scripts.Core.GameState;
using _Project.Scripts.Galaxy.Generation;
using _Project.Scripts.Thinker;
using UnityEngine;

namespace _Project.Scripts.Editor
{
    // Проверка запуска на данных игры в отдельной копии проекта.
    public static class GalaxyTurnVerification
    {
        public static void Run()
        {
            TurnControllerVerification.Run();
            CatalogPreloader.PreloadAll(forceReload: true);
            StarNameCatalog.Initialize();
            var galaxy = GalaxyCreator.Create();
            int local = FleetSetup.Populate(galaxy);
            if (galaxy.Sum(s => s.State.Ships.Count(ship => ship.Owner.FractionType == EFractionTypes.Player)) != 1 ||
                !galaxy.Any(s => s.State.Ships.Any(ship => ship.Work.Behavior == ShipBehavior.Supply)))
                throw new InvalidOperationException("Проверьте начальное назначение игрока и снабженцев");
            if (local < 0) throw new InvalidOperationException("При создании мира нет кораблей");
            var state = new GameStateService();
            state.SetGalaxy(galaxy);
            using var calc = new TurnCalculation();
            var controller = new TurnController(state, calc);
            state.SetRequestedRunMode(ERunMode.Auto);
            int count = galaxy.Sum(s => s.State.Ships.Count);
            Debug.Log($"GALAXY_START systems={galaxy.Length} ships={count}");
            int jobs = 0;
            for (int turn = 1; turn <= 4; turn++)
            {
                if (turn == 2)
                {
                    state.SelectSystemByIndex(local);
                    state.ActivateLocalFromSelectedSystem();
                }
                if (turn == 4) state.DeactivateLocalSystem();
                controller.Tick(2);
                if (!SpinWait.SpinUntil(() => { controller.Tick(0); return state.CurrentTurnNumber == turn; },
                    TimeSpan.FromSeconds(120))) throw new TimeoutException("Не завершён ход галактики");
                if (state.Previous.Turn != turn - 1 || state.Current.Turn != turn)
                    throw new InvalidOperationException("Неверная пара снимков");
                jobs = Math.Max(jobs, state.Galaxy.Sum(s => s.State.Ships.Count(ship =>
                    ship.Work.Mission.Order.Type == OrderType.Deliver)));
                Debug.Log($"GALAXY_TURN {turn} events={state.Current.Events.Count} jobs={jobs}");
            }
            state.SetRequestedRunMode(ERunMode.Paused);
            controller.Tick(2);
            if (!SpinWait.SpinUntil(() => { controller.Tick(0); return controller.CanSave; }, TimeSpan.FromSeconds(120)))
                throw new TimeoutException("Нет готового следующего хода");
            using var stream = new System.IO.MemoryStream();
            var clock = System.Diagnostics.Stopwatch.StartNew();
            controller.Save(stream);
            long saveMs = clock.ElapsedMilliseconds;
            clock.Restart();
            stream.Position = 0;
            controller.Load(stream);
            Debug.Log($"GALAXY_IO write={saveMs}ms read={clock.ElapsedMilliseconds}ms");
            state.SetRequestedRunMode(ERunMode.Step);
            controller.Tick(0);
            if (state.CurrentTurnNumber != 5 || state.Galaxy.Length != galaxy.Length)
                throw new InvalidOperationException("Ошибка загрузки галактики");
            Debug.Log($"GALAXY_LOADED bytes={stream.Length} local={local} transports=" +
                state.Galaxy.Sum(s => s.State.Ships.Count(ship => ship.Work.Behavior == ShipBehavior.Supply)));
            Debug.Log("GALAXY_VERIFICATION_PASS");
        }
    }
}
