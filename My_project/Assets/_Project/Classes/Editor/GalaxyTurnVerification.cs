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
            CatalogPreloader.PreloadAll(forceReload: true);
            StarNameCatalog.Initialize();
            var galaxy = GalaxyCreator.Create();
            FleetSetup.Populate(galaxy);
            int local = Array.FindIndex(galaxy, s => s.State.Ships.Count > 0);
            if (local < 0) throw new InvalidOperationException("При создании мира нет кораблей");
            var state = new GameStateService();
            state.SetGalaxy(galaxy);
            using var calc = new TurnCalculation();
            var controller = new TurnController(state, calc);
            state.SetRequestedRunMode(ERunMode.Auto);
            int count = galaxy.Sum(s => s.State.Ships.Count);
            Debug.Log($"GALAXY_START systems={galaxy.Length} ships={count}");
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
                Debug.Log($"GALAXY_TURN {turn} events={state.Current.Events.Count}");
            }
            Debug.Log("GALAXY_VERIFICATION_PASS");
        }
    }
}
