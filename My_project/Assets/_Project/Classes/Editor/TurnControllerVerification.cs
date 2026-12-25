using System;
using System.Threading;
using _Project.Scripts.Const;
using _Project.Scripts.Core;
using _Project.Scripts.Core.GameState;
using _Project.Scripts.Galaxy.Data;
using _Project.Scripts.NPC.Fraction;
using _Project.Scripts.Ships;
using _Project.Scripts.Simulation;
using _Project.Scripts.Simulation.AI;
using _Project.Scripts.Simulation.Core;
using UnityEditor;
using UnityEngine;

namespace _Project.Scripts.Editor
{
    /// <summary>Управляемая задержка расчёта и проверка обоих действующих обработчиков на малой галактике.</summary>
    public sealed class TurnControllerVerification : ITurnCalculation
    {
        private int _target;
        private int _closed;
        private bool _ready;

        public void PrepareTurn(int turn)
        {
            Check(turn == _target + 1, "Повтор или пропуск подготовки");
            _target = turn;
        }

        public void CloseInput(ERunMode mode)
        {
            Check(++_closed == _target, "Повтор закрытия ввода");
        }

        public bool TryCompleteTurn() => _ready;

        [MenuItem("Tools/Tests/Verify Turn Controller")]
        public static void Run()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
                throw new InvalidOperationException("Проверку запускают в режиме редактирования.");

            VerifyBoundary();
            var slow = VerifyFlight(2);
            var fast = VerifyFlight(1);
            Check(slow == fast, "Темп показа изменил путь за игровой день");
            Debug.Log("TURN_VERIFICATION_PASS");
        }

        private static void VerifyBoundary()
        {
            var state = new GameStateService();
            var calculation = new TurnControllerVerification();
            var turns = new TurnController(state, calculation, 2);
            int published = 0;
            state.StateChanged += () =>
            {
                if (state.CurrentTurnNumber == published)
                    return;
                Check(state.CurrentTurnNumber == ++published && state.TurnProgress == 0, "Раннее уведомление");
            };

            turns.Tick(5);
            Check(calculation._target == 0, "Самопроизвольный старт с паузы");
            state.SetRequestedRunMode(ERunMode.Auto);
            turns.Tick(0);
            turns.Tick(3);
            Check(state.CurrentTurnNumber == 0 && calculation._closed == 1, "Номер изменён до готовности");
            calculation._ready = true;
            turns.Tick(0);
            Check(published == 1 && calculation._target == 2, "Подготовка второго хода");
            turns.Tick(1);
            Check(state.TurnProgress == 0.5 && published == 1, "Досрочный переход");
            state.SetRequestedRunMode(ERunMode.Paused);
            turns.Tick(0.5);
            Check(state.RunMode == ERunMode.Auto, "Пауза в середине хода");
            turns.Tick(0.5);
            turns.Tick(20);
            Check(state.RunMode == ERunMode.Paused && calculation._closed == 1, "Ввод закрыт на паузе");

            state.SetRequestedRunMode(ERunMode.Step);
            calculation._ready = false;
            turns.Tick(0);
            turns.Tick(0.4);
            Check(published == 1 && state.TurnProgress == 1, "Ожидание на границе");
            calculation._ready = true;
            state.SetRequestedRunMode(ERunMode.Paused);
            turns.Tick(10);
            Check(state.CurrentTurnNumber == 1 && state.RunMode == ERunMode.Paused, "Готовность обошла паузу");
            state.SetRequestedRunMode(ERunMode.Step);
            turns.Tick(10);
            turns.Tick(1);
            Check(state.TurnProgress == 0.5 && published == 2, "Долг времени после ожидания");
            turns.Tick(1);
            turns.Tick(10);
            Check(published == 2 && state.RunMode == ERunMode.Paused, "Повтор одиночного хода");
            state.SetRequestedRunMode(ERunMode.Auto);
            turns.Tick(0);
            turns.Tick(30);
            Check(published == 4 && state.TurnProgress == 0, "Пропуск хода после длинного кадра");
        }

        private static Vector3 VerifyFlight(double seconds)
        {
            var state = new GameStateService();
            var system = new LocalSysRuntimeContext();
            // Заполняем локальную систему без случайного спавна и загрузки каталога игры.
            for (int i = 0; i < SimulationConsts.ShipsPerSystem; i++)
            {
                var ship = new Ship(new UID(EntityType.Ship, i + 1), default, new Fraction(1, "Test"),
                    default, Vector3.zero, Quaternion.identity, 100, 50, 50, 3, true, 8, 1, "", 200);
                ship.CurrentSpeed = 0.05f;
                ship.Ai.ReplaceOrder(ShipAiOrder.MoveToPoint(Vector3.up * 0.4f, 0.0001f, true));
                system.Ships.Add(ship);
            }

            state.SetGalaxy(new[] { new StarSys { State = system }, new StarSys() });
            state.SelectSystemByIndex(0);
            state.ActivateLocalFromSelectedSystem();
            using var calculation = new SimulationTurnCalculation(state);
            var turns = new TurnController(state, calculation, seconds);
            state.SetRequestedRunMode(ERunMode.Auto);
            turns.Tick(0);
            // Глобальный расчёт уже получил индекс. Выбор на карте не меняет этот расчёт.
            state.SelectSystemByIndex(1);
            state.ActivateLocalFromSelectedSystem();
            WaitForTurn(turns, state, 1);
            Check(state.ActiveLocalSystemIndex == 0 && state.RunMode == ERunMode.Auto, "Смена системы внутри расчёта");
            var end = system.Ships[0].Position;
            Check(Mathf.Abs(end.y - 0.1f) < 0.0001f && system.CurrShipSnapshots[0].Position == Vector3.zero,
                "За день должен пройти расчётный интервал движения");
            turns.Tick(seconds / 2);
            var half = system.CurrShipSnapshots[0].Position;
            Check(half.y > 0 && half.y < end.y && system.Ships[0].Position == end, "Показ изменяет расчёт");
            state.SetRequestedRunMode(ERunMode.Paused);
            turns.Tick(seconds / 2);
            Check(system.CurrShipSnapshots[0].Position == end && state.RunMode == ERunMode.Paused, "Последний кадр");
            state.DeactivateLocalSystem();
            state.SetRequestedRunMode(ERunMode.Auto);
            WaitForTurn(turns, state, 2);
            Check(state.ActiveLocalSystemIndex == -1 && system.Ships[0].Position.y > end.y, "Переход к глобальному расчёту");
            return end;
        }

        private static void WaitForTurn(TurnController turns, GameStateService state, int expected)
        {
            // Реальный фоновый поток. Искусственное время показа во время проверки не идёт.
            var timer = System.Diagnostics.Stopwatch.StartNew();
            while (state.CurrentTurnNumber < expected && timer.Elapsed < TimeSpan.FromSeconds(5))
            {
                turns.Tick(0);
                Thread.Yield();
            }
            Check(state.CurrentTurnNumber == expected, "Не завершился расчёт хода " + expected);
        }

        private static void Check(bool success, string message)
        {
            if (!success)
                throw new InvalidOperationException(message);
        }
    }
}
