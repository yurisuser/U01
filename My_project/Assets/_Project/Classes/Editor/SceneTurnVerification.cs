using System;
using _Project.Scripts.Core;
using _Project.Scripts.Core.GameState;
using _Project.Scripts.SystemMap;
using _Project.Scripts.NPC.Fraction;
using _Project.Scripts.Thinker;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace _Project.Scripts.Editor
{
    // Только для запуска из командной строки на изолированной копии.
    [InitializeOnLoad]
    public static class SceneTurnVerification
    {
        private static int _stage;
        private static double _start;
        private static int _expected;
        private static int _player;

        static SceneTurnVerification()
        {
            if (Application.isBatchMode && SessionState.GetBool(nameof(SceneTurnVerification), false))
                Register();
        }

        public static void Run()
        {
            if (!Application.isBatchMode) throw new InvalidOperationException("Запускайте проверку в пакетном режиме");
            SessionState.SetBool(nameof(SceneTurnVerification), true);
            EditorSceneManager.OpenScene("Assets/_Project/Scenes/Boot.unity");
            // Даём редактору завершить инициализацию индекса до смены домена.
            EditorApplication.delayCall += StartWhenReady;
        }

        private static void StartWhenReady()
        {
            if (EditorApplication.isUpdating || EditorApplication.isCompiling)
            {
                EditorApplication.delayCall += StartWhenReady;
                return;
            }
            Register();
            EditorApplication.EnterPlaymode();
        }

        private static void Register()
        {
            _start = EditorApplication.timeSinceStartup;
            EditorApplication.update -= Poll;
            EditorApplication.update += Poll;
        }

        private static void Poll()
        {
            try
            {
                if (EditorApplication.timeSinceStartup - _start > 120)
                    throw new TimeoutException($"Переход между сценами, шаг {_stage}");
                if (!EditorApplication.isPlaying || !GameBootstrap.Instance) return;
                var state = GameBootstrap.GameState;
                string scene = SceneManager.GetActiveScene().name;
                switch (_stage)
                {
                    case 0 when scene == "GalaxyMap":
                        state.SetRequestedRunMode(ERunMode.Paused);
                        _stage++;
                        break;
                    case 1 when state.AtBoundary:
                        int system = Array.FindIndex(state.Galaxy, s =>
                            s.State.Ships.Exists(x => x.Owner?.FractionType == EFractionTypes.Player));
                        if (system < 0 || !state.SelectSystemByIndex(system)) throw new InvalidOperationException("Нет системы");
                        SceneManager.LoadSceneAsync("SystemMap");
                        _stage++;
                        break;
                    case 2 when scene == "SystemMap" && state.AtBoundary:
                        var player = state.Galaxy[state.SelectedSystemIndex].State.Ships.Find(x =>
                            x.Owner?.FractionType == EFractionTypes.Player);
                        _player = player.Uid.Id;
                        if (!state.TryOrder(_player, ShipOrder.Move(Vector3.up)) ||
                            !state.TryOrder(_player, ShipOrder.Move(Vector3.right)))
                            throw new InvalidOperationException("Не принят приказ на локальной карте");
                        _expected = state.CurrentTurnNumber + 1;
                        state.SetRequestedRunMode(ERunMode.Step);
                        _stage++;
                        break;
                    case 3 when state.CurrentTurnNumber == _expected && state.TurnProgress > 0 && state.TurnProgress < 1:
                        var map = UnityEngine.Object.FindFirstObjectByType<SystemMapRenderer>();
                        if (!map || state.GetActiveLocalSystem()?.State.CurrShipSnapshots.Count == 0)
                            throw new InvalidOperationException("Снимок кораблей не передан карте");
                        var result = state.GetActiveLocalSystem().Value.State.Ships.Find(x => x.Uid.Id == _player);
                        if (result.Work.Mission.Order.Point != Vector3.right || state.Orders.TryGet(_player, out _))
                            throw new InvalidOperationException("Корабль не получил последний приказ");
                        map.SendMessage("OnEscPressed", SendMessageOptions.RequireReceiver);
                        _stage++;
                        break;
                    case 4 when scene == "GalaxyMap":
                        if (state.CurrentTurnNumber != _expected || !state.AtBoundary || state.TurnProgress != 1)
                            throw new InvalidOperationException("Возврат с карты вне границы хода");
                        Debug.Log("SCENE_VERIFICATION_PASS");
                        Finish(0);
                        break;
                }
            }
            catch (Exception error)
            {
                Debug.LogException(error);
                Finish(1);
            }
        }

        private static void Finish(int result)
        {
            SessionState.EraseBool(nameof(SceneTurnVerification));
            EditorApplication.update -= Poll;
            EditorApplication.Exit(result);
        }
    }
}
