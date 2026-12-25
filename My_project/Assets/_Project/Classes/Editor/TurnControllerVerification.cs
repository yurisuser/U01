using System;
using System.Collections.Generic;
using System.Threading;
using _Project.Scripts.Core;
using _Project.Scripts.Core.GameState;
using _Project.Scripts.Galaxy.Data;
using _Project.Scripts.Simulation;
using _Project.Scripts.Thinker;
using UnityEditor;
using UnityEngine;

namespace _Project.Scripts.Editor
{
    // Проверяем задержку расчёта без зависимости от частоты кадров редактора.
    public sealed class TurnControllerVerification : ITurnCalculation
    {
        private bool _ready;
        private int _closed;
        private int _target;

        public void PrepareTurn(WorldSnapshot source, WorldSnapshot target, int local, ShipTurnPlayback playback,
            IReadOnlyDictionary<int, ShipOrder> manual)
        {
            target.Turn = source.Turn + 1;
            target.Systems = Array.Empty<StarSys>();
            Check(target.Turn == ++_target, "Повтор или пропуск подготовки");
        }

        public void CloseInput() => _closed++;
        public bool TryCompleteTurn() => _ready;
        public void Revise(IReadOnlyDictionary<int, ShipOrder> orders) => throw new InvalidOperationException();

        [MenuItem("Tools/Tests/Verify Turn Controller")]
        public static void Run()
        {
            VerifyBoundary();
            VerifyOrders(1);
            VerifyOrders(2);
            ThinkerVerification.Run();
            Debug.Log("TURN_VERIFICATION_PASS");
        }

        private static void VerifyBoundary()
        {
            var state = new GameStateService();
            var calculation = new TurnControllerVerification();
            var turns = new TurnController(state, calculation, 1);
            state.SetRequestedRunMode(ERunMode.Auto);
            turns.Tick(5);
            Check(state.TurnProgress == 1 && calculation._closed == 1 && !state.AtBoundary, "Ожидание");
            calculation._ready = true;
            turns.Tick(5);
            Check(state.TurnProgress == 0 && state.CurrentTurnNumber == 1 && calculation._target == 2, "Публикация");
            state.SetRequestedRunMode(ERunMode.Paused);
            turns.Tick(0.5);
            Check(state.TurnProgress == 0.5 && state.RunMode == ERunMode.Auto, "Ранняя пауза");
            turns.Tick(0.5);
            Check(state.AtBoundary && calculation._closed == 2 && state.CurrentTurnNumber == 1, "Пауза без готового хода");
            state.SetRequestedRunMode(ERunMode.Step);
            turns.Tick(0);
            turns.Tick(1);
            Check(state.AtBoundary && state.CurrentTurnNumber == 2 && calculation._closed == 3 &&
                state.RunMode == ERunMode.Paused, "Одиночный шаг");
        }

        private static void VerifyOrders(double seconds)
        {
            var state = new GameStateService();
            state.SetGalaxy(ThinkerVerification.World().Systems);
            state.SelectSystemByIndex(0);
            state.ActivateLocalFromSelectedSystem();
            using var calc = new TurnCalculation();
            var controller = new TurnController(state, calc, seconds);
            state.TryOrder(42, new ShipOrder { Type = OrderType.Hold });
            state.SetRequestedRunMode(ERunMode.Auto);
            Wait(controller, () => state.CurrentTurnNumber == 1);
            controller.Tick(seconds / 2);
            for (int i = 1; i <= 5; i++)
                Check(state.TryOrder(42, ShipOrder.Move(Vector3.up * i)), "Приказ игрока отклонён");
            state.SetRequestedRunMode(ERunMode.Paused);
            controller.Tick(seconds / 2);
            Wait(controller, () => state.AtBoundary);
            Check(state.Galaxy[0].State.Ships[0].Position == Vector3.zero, "Изменено положение в N");
            Check(state.Orders.TryGet(42, out var order) && order.Point.y == 5, "Потерян последний клик");
            state.TryOrder(42, ShipOrder.Move(Vector3.up));
            Check(!state.AtBoundary, "Старый снимок доступен после правки");
            Wait(controller, () => state.AtBoundary);
            bool seen = false;
            state.StateChanged += () =>
            {
                if (state.CurrentTurnNumber != 2 || seen) return;
                seen = true;
                Check(state.Previous.Turn == 1 && state.Current.Turn == 2 && state.TurnProgress == 0 &&
                    !state.Orders.TryGet(42, out _) && state.Galaxy[0].State.CurrShipSnapshots.Count == 1, "Публикация частями");
            };
            state.SetRequestedRunMode(ERunMode.Step);
            controller.Tick(0);
            Check(seen && state.Galaxy[0].State.Ships[0].Position == Vector3.up, "Приказ на паузе не применён");
        }

        private static void Wait(TurnController controller, Func<bool> ready)
        {
            Check(SpinWait.SpinUntil(() => { controller.Tick(0); return ready(); }, TimeSpan.FromSeconds(10)),
                "Превышено время ожидания хода");
        }

        private static void Check(bool success, string reason)
        {
            if (!success) throw new InvalidOperationException(reason);
        }
    }
}
