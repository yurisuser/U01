using System;
using _Project.Scripts.Core;
using _Project.Scripts.Core.GameState;
using _Project.Scripts.SystemMap;
using _Project.Scripts.Const;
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
                        if (!state.SelectSystemByIndex(0)) throw new InvalidOperationException("Нет системы");
                        SceneManager.LoadSceneAsync("SystemMap");
                        _stage++;
                        break;
                    case 2 when scene == "SystemMap" && state.AtBoundary:
                        _expected = state.CurrentTurnNumber + 1;
                        state.SetRequestedRunMode(ERunMode.Step);
                        _stage++;
                        break;
                    case 3 when state.CurrentTurnNumber == _expected && state.TurnProgress > 0 && state.TurnProgress < 1:
                        var map = UnityEngine.Object.FindFirstObjectByType<SystemMapRenderer>();
                        var snapshots = state.GetActiveLocalSystem()?.State.CurrShipSnapshots;
                        if (!map || snapshots == null || snapshots.Count != SimulationConsts.ShipsPerSystem)
                            throw new InvalidOperationException("Неверное число кораблей на карте");
                        foreach (var ship in snapshots)
                            if (ship.Work.Behavior != ShipBehavior.Patrol || ship.Work.Current.Command.Type != CommandType.Move)
                                throw new InvalidOperationException($"Корабль №{ship.Uid.Id} не патрулирует");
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
